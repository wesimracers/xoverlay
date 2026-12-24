namespace Wsr.Core.Manuals;

internal enum PdfToken : byte { End, Number, Name, Text, ArrayOpen, ArrayClose, DictionaryOpen, DictionaryClose, Word }

/// <summary>
/// Cuts PDF's notation into pieces, in files and in the drawing commands of a page. Never fails and always moves on, whatever
/// the bytes are: what makes no sense is a word nobody knows.
/// </summary>
internal ref struct PdfTokens(ReadOnlySpan<byte> bytes, int at = 0)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    private static readonly System.Buffers.SearchValues<byte> Ends = System.Buffers.SearchValues.Create("\0\t\n\f\r ()<>[]{}/%"u8);

    /// <summary>Behind the last piece.</summary>
    public int At = at;
    /// <summary>The last number.</summary>
    public double Number;
    /// <summary>The bytes of the last name (without its stroke) or word.</summary>
    public ReadOnlySpan<byte> Word;

    /// <param name="text">The content of a text is added here.</param>
    public PdfToken Next(PdfBytes text)
    {
        SkipSpace();
        if (At >= _bytes.Length) return PdfToken.End;
        var first = _bytes[At++];
        switch (first)
        {
            case (byte)'[': return PdfToken.ArrayOpen;
            case (byte)']': return PdfToken.ArrayClose;
            case (byte)'(':
                ReadText(text);
                return PdfToken.Text;
            case (byte)'/':
                Word = Rest(At);
                return PdfToken.Name;
            case (byte)'<' when Peek() == '<':
                At++;
                return PdfToken.DictionaryOpen;
            case (byte)'>' when Peek() == '>':
                At++;
                return PdfToken.DictionaryClose;
            case (byte)'<':
                ReadHex(text);
                return PdfToken.Text;
            case (byte)')' or (byte)'>' or (byte)'{' or (byte)'}':
                Word = _bytes.Slice(At - 1, 1);
                return PdfToken.Word;
        }
        Word = Rest(At - 1);
        return ReadNumber(Word) ? PdfToken.Number : PdfToken.Word;
    }

    /// <summary>The next piece is this word. Then it is taken, else nothing moves.</summary>
    public bool Take(ReadOnlySpan<byte> word)
    {
        var before = At;
        SkipSpace();
        if (_bytes[At..].StartsWith(word))
        {
            At += word.Length;
            return true;
        }
        At = before;
        return false;
    }

    /// <summary>A number followed by "0 R" is the address of an object.</summary>
    public bool TakeReference()
    {
        var before = At;
        SkipSpace();
        var from = At;
        while (At < _bytes.Length && _bytes[At] is >= (byte)'0' and <= (byte)'9') At++;
        if (At > from && At < _bytes.Length && IsSpace(_bytes[At]))
        {
            SkipSpace();
            if (At < _bytes.Length && _bytes[At] == 'R' && (At + 1 == _bytes.Length || Ends.Contains(_bytes[At + 1])))
            {
                At++;
                return true;
            }
        }
        At = before;
        return false;
    }

    public static bool IsSpace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    private readonly int Peek() => At < _bytes.Length ? _bytes[At] : -1;

    private ReadOnlySpan<byte> Rest(int from)
    {
        var length = _bytes[from..].IndexOfAny(Ends);
        At = length < 0 ? _bytes.Length : from + length;
        return _bytes[from..At];
    }

    private void SkipSpace()
    {
        while (At < _bytes.Length)
        {
            if (IsSpace(_bytes[At])) At++;
            else if (_bytes[At] != '%') return;
            else At = _bytes[At..].IndexOfAny((byte)'\n', (byte)'\r') is >= 0 and var end ? At + end : _bytes.Length;
        }
    }

    private bool ReadNumber(ReadOnlySpan<byte> word)
    {
        var (value, scale, digits, negative) = (0.0, 0.0, 0, false);
        foreach (var letter in word)
        {
            if (letter is >= (byte)'0' and <= (byte)'9')
            {
                digits++;
                if (scale == 0) value = (value * 10) + letter - '0';
                else
                {
                    value += (letter - '0') * scale;
                    scale *= 0.1;
                }
            }
            else if (letter == '.' && scale == 0) scale = 0.1;
            else if (letter == '-') negative = true;
            else if (letter != '+') return false;
        }
        Number = negative ? -value : value;
        return digits > 0;
    }

    private void ReadText(PdfBytes text)
    {
        for (var open = 1; At < _bytes.Length;)
        {
            var letter = _bytes[At++];
            if (letter == '(') open++;
            else if (letter == ')' && --open == 0) return;
            if (letter != '\\') text.Add(letter);
            else if (At < _bytes.Length) ReadEscape(text);
        }
    }

    private void ReadEscape(PdfBytes text)
    {
        var letter = _bytes[At++];
        switch (letter)
        {
            case (byte)'n': text.Add(10); break;
            case (byte)'r': text.Add(13); break;
            case (byte)'t': text.Add(9); break;
            case (byte)'b': text.Add(8); break;
            case (byte)'f': text.Add(12); break;
            case 10: break;
            case 13:
                if (Peek() == 10) At++;
                break;
            case >= (byte)'0' and <= (byte)'7':
                var value = letter - '0';
                for (var i = 0; i < 2 && Peek() is >= '0' and <= '7'; i++) value = (value * 8) + _bytes[At++] - '0';
                text.Add((byte)value);
                break;
            default: text.Add(letter); break;
        }
    }

    private void ReadHex(PdfBytes text)
    {
        var high = -1;
        while (At < _bytes.Length)
        {
            var letter = _bytes[At++];
            if (letter == '>') break;
            if (!char.IsAsciiHexDigit((char)letter)) continue;
            var digit = letter <= '9' ? letter - '0' : (letter | 32) - 'a' + 10;
            if (high < 0) high = digit;
            else
            {
                text.Add((byte)((high << 4) | digit));
                high = -1;
            }
        }
        if (high >= 0) text.Add((byte)(high << 4));
    }
}

/// <summary>A growing row of bytes that is used again and again.</summary>
internal sealed class PdfBytes
{
    private byte[] _bytes = new byte[1024];

    public int Count { get; private set; }

    public ReadOnlySpan<byte> this[Range range] => _bytes.AsSpan(0, Count)[range];

    public void Add(byte value)
    {
        if (Count == _bytes.Length) Array.Resize(ref _bytes, Count * 2);
        _bytes[Count++] = value;
    }

    public void Clear() => Count = 0;
}
