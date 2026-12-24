using System.Globalization;
using System.Text;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// The lines of iRacing's session text. It looks like YAML but keeps none of its rules: names of people stand there as they are,
/// with ": ", "#", quotes or "? " in them. So the key is what stands before the first colon, and the value is all the rest of the line.
/// </summary>
/// <param name="key">Room for the key of the current line; what does not fit is cut off.</param>
internal ref struct TextLines(ReadOnlySpan<byte> text, Span<char> key)
{
    /// <summary>Windows' old alphabet, places 0x80 to 0x9F; the rest is the same as in Unicode. Its five gaps are blanks.</summary>
    private const string Old = "€ ‚ƒ„…†‡ˆ‰Š‹Œ Ž  ‘’“”•–—˜™š›œ žŸ";
    private readonly Span<char> _key = key;
    private ReadOnlySpan<byte> _rest = text;
    private int _keyLength;
    private byte _quote;

    /// <summary>Everything after the current line.</summary>
    public readonly ReadOnlySpan<byte> Rest => _rest;

    /// <summary>Blanks before the key. The dash that opens an entry of a list counts as one.</summary>
    public int Depth { get; private set; }

    public readonly ReadOnlySpan<char> Key => _key[.._keyLength];

    /// <summary>Without the quotes around it.</summary>
    public ReadOnlySpan<byte> Value { get; private set; }

    public bool Next()
    {
        while (!_rest.IsEmpty)
        {
            var line = NextLine(ref _rest);
            var start = line.IndexOfAnyExcept((byte)' ', (byte)'-');
            var colon = line.IndexOf((byte)':');
            if (start < 0 || colon <= start) continue;
            Depth = start;
            _keyLength = Math.Min(colon - start, _key.Length);
            Encoding.Latin1.GetChars(line.Slice(start, _keyLength), _key);
            var value = line[(colon + 1)..].Trim(" \r"u8);
            _quote = value.Length >= 2 && value[0] == value[^1] && value[0] is (byte)'"' or (byte)'\'' ? value[0] : (byte)0;
            Value = _quote == 0 ? value : value[1..^1];
            return true;
        }
        return false;
    }

    public static ReadOnlySpan<byte> NextLine(scoped ref ReadOnlySpan<byte> rest)
    {
        var end = rest.IndexOf((byte)'\n');
        var line = end < 0 ? rest : rest[..end];
        rest = end < 0 ? default : rest[(end + 1)..];
        return line;
    }

    /// <summary>The value as text. Without <paramref name="utf8"/> it is in Windows' old western alphabet.</summary>
    public readonly string Text(bool utf8)
    {
        var text = utf8 ? Encoding.UTF8.GetString(Value) : string.Create(Value.Length, Value, static (chars, bytes) =>
        {
            for (var i = 0; i < chars.Length; i++) chars[i] = bytes[i] is >= 0x80 and < 0xA0 ? Old[bytes[i] - 0x80] : (char)bytes[i];
        });
        return _quote switch
        {
            (byte)'"' => text.Replace("\\\"", "\"", StringComparison.Ordinal),
            (byte)'\'' => text.Replace("''", "'", StringComparison.Ordinal),
            _ => text,
        };
    }

    /// <summary>The number at the start of the value: "5.3959 km" gives 5.3959. NaN for "unlimited" and everything else that is none.</summary>
    public readonly double Number() => double.TryParse(FirstWord(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;

    /// <summary>-1 when it is no whole number, for example "unlimited".</summary>
    public readonly int Whole() => int.TryParse(FirstWord(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : -1;

    public readonly bool Yes() => Whole() > 0;

    /// <summary>"0xffda59" as a number, -1 when it is no colour ("0xundefined" happens).</summary>
    public readonly int Color() => Value.StartsWith("0x"u8) && int.TryParse(Value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color) ? color : -1;

    private readonly ReadOnlySpan<byte> FirstWord()
    {
        var end = Value.IndexOf((byte)' ');
        return end < 0 ? Value : Value[..end];
    }
}

/// <summary>The entries of a list, each as its own piece of text.</summary>
internal ref struct TextEntries
{
    private ReadOnlySpan<byte> _rest;

    public TextEntries(ReadOnlySpan<byte> text, string list)
    {
        var lines = new TextLines(text, stackalloc char[TextParts.LongestKey]);
        while (lines.Next())
        {
            if (!lines.Value.IsEmpty || !lines.Key.SequenceEqual(list)) continue;
            _rest = text[^lines.Rest.Length..];
            return;
        }
    }

    public ReadOnlySpan<byte> Current { get; private set; }

    /// <summary>Nothing follows this entry. In a text that was cut off it may be only half there.</summary>
    public readonly bool IsLast => _rest.IsEmpty;

    public bool Next()
    {
        var dash = _rest.IndexOfAnyExcept((byte)' ');
        if (dash < 0 || _rest[dash] != '-') return false;
        var after = _rest;
        do TextLines.NextLine(ref after);
        while (!after.IsEmpty && after.IndexOfAnyExcept((byte)' ') is var depth && (depth > dash || (depth >= 0 && after[depth] is (byte)'\r' or (byte)'\n')));
        Current = _rest[..^after.Length];
        _rest = after;
        return true;
    }
}

internal static class TextParts
{
    public const int LongestKey = 64;

    /// <summary>One part of the text, from the line after its name to the next name without blanks before it.</summary>
    /// <param name="whole">False when the text ends inside this part.</param>
    public static ReadOnlySpan<byte> Find(ReadOnlySpan<byte> text, scoped ReadOnlySpan<byte> name, out bool whole)
    {
        whole = false;
        for (var rest = text; !rest.IsEmpty;)
        {
            var at = rest.IndexOf(name);
            if (at < 0) break;
            var isName = at == 0 ? rest.Length == text.Length : rest[at - 1] == '\n';
            rest = rest[(at + name.Length)..];
            if (!isName || rest.IsEmpty || rest[0] != ':') continue;
            TextLines.NextLine(ref rest);
            var part = rest;
            while (!rest.IsEmpty && rest[0] is (byte)' ' or (byte)'\r' or (byte)'\n') TextLines.NextLine(ref rest);
            whole = !rest.IsEmpty;
            return part[..^rest.Length];
        }
        return default;
    }
}
