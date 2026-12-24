using System.Text;

namespace Wsr.Core.Web;

/// <summary>
/// A QR code for a web address of up to 106 letters. Only what that needs: plain bytes, the lowest error correction (a
/// screen is clean) and sizes 1 to 5, which keep all data in a single block. ISO 18004.
/// </summary>
public sealed class QrCode
{
    private static readonly (int Data, int Check)[] Sizes = [(19, 7), (34, 10), (55, 15), (80, 20), (108, 26)];
    private readonly bool[] _dark, _fixed;

    /// <exception cref="ArgumentException">The text is too long.</exception>
    public QrCode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var size = Array.FindIndex(Sizes, known => known.Data >= bytes.Length + 2);
        if (size < 0) throw new ArgumentException("Too long for this kind of QR code.", nameof(text));
        Size = 21 + (4 * size);
        _dark = new bool[Size * Size];
        _fixed = new bool[Size * Size];
        DrawFrame(size > 0);
        DrawBits(Encode(bytes, Sizes[size].Data, Sizes[size].Check));
        var plain = (bool[])_dark.Clone();
        int best = 0, least = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            Apply(mask, plain);
            if (Clutter() is var clutter && clutter < least) (best, least) = (mask, clutter);
        }
        Apply(best, plain);
    }

    /// <summary>Squares per side. Around them four more must stay white.</summary>
    public int Size { get; }

    /// <summary>True = black.</summary>
    public bool this[int x, int y] => _dark[(y * Size) + x];

    /// <summary>Mode "bytes" and the length take a nibble and a byte, so everything after them is shifted by half a byte.</summary>
    private static byte[] Encode(byte[] text, int data, int check)
    {
        var words = new byte[data + check];
        words[0] = (byte)(0x40 | (text.Length >> 4));
        words[1] = (byte)(text.Length << 4);
        for (var i = 0; i < text.Length; i++)
        {
            words[i + 1] |= (byte)(text[i] >> 4);
            words[i + 2] = (byte)(text[i] << 4);
        }
        for (var i = text.Length + 2; i < data; i++) words[i] = (byte)((i - text.Length) % 2 == 0 ? 0xEC : 0x11);
        AddCheck(words, data, check);
        return words;
    }

    /// <summary>Reed-Solomon: the check words are the rest of a long division in the field of 256 elements.</summary>
    private static void AddCheck(byte[] words, int data, int check)
    {
        var divisor = new byte[check + 1];
        divisor[0] = 1;
        for (int i = 0, power = 1; i < check; i++, power = Times(power, 2))
            for (var j = i + 1; j > 0; j--) divisor[j] ^= Times(divisor[j - 1], power);
        var rest = (byte[])words.Clone();
        for (var i = 0; i < data; i++)
            for (int j = 1, factor = rest[i]; j <= check; j++) rest[i + j] ^= Times(divisor[j], factor);
        Array.Copy(rest, data, words, data, check);
    }

    private static byte Times(int a, int b)
    {
        var product = 0;
        for (; b > 0; b >>= 1, a = (a << 1) ^ ((a >> 7) * 0x11D))
            if ((b & 1) != 0) product ^= a;
        return (byte)product;
    }

    /// <summary>Everything that is the same in every code of this size.</summary>
    private void DrawFrame(bool hasSmallSquare)
    {
        for (var i = 0; i < Size; i++)
        {
            Fix(i, 6, i % 2 == 0);
            Fix(6, i, i % 2 == 0);
        }
        foreach (var (x, y) in (ReadOnlySpan<(int, int)>)[(3, 3), (Size - 4, 3), (3, Size - 4)]) DrawSquares(x, y, 4, white: 2);
        if (hasSmallSquare) DrawSquares(Size - 7, Size - 7, 2, white: 1);
        DrawMask(0);
    }

    private void DrawSquares(int middleX, int middleY, int reach, int white)
    {
        for (var y = Math.Max(0, middleY - reach); y <= Math.Min(Size - 1, middleY + reach); y++)
            for (var x = Math.Max(0, middleX - reach); x <= Math.Min(Size - 1, middleX + reach); x++)
                Fix(x, y, Math.Max(Math.Abs(x - middleX), Math.Abs(y - middleY)) is var ring && ring != white && ring != 4);
    }

    /// <summary>Tells the reader which mask is used and how much error correction there is; written twice.</summary>
    private void DrawMask(int mask)
    {
        var bits = (0b01 << 3) | mask;
        var rest = bits << 10;
        for (var i = 14; i >= 10; i--)
            if ((rest >> i & 1) != 0) rest ^= 0x537 << (i - 10);
        bits = ((bits << 10) | rest) ^ 0x5412;
        for (var i = 0; i < 15; i++)
        {
            var dark = (bits >> i & 1) != 0;
            if (i < 8) Fix(Size - 1 - i, 8, dark);
            else Fix(8, Size - 15 + i, dark);
            if (i < 8) Fix(8, i < 6 ? i : i + 1, dark);
            else Fix(i == 8 ? 7 : 14 - i, 8, dark);
        }
        Fix(8, Size - 8, true);
    }

    /// <summary>In pairs of columns from the right, up and down in turn, around everything fixed.</summary>
    private void DrawBits(byte[] words)
    {
        var bit = 0;
        var up = true;
        for (var right = Size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right--;
            for (var step = 0; step < Size; step++)
            {
                var row = (up ? Size - 1 - step : step) * Size;
                for (var place = row + right; place >= row + right - 1; place--)
                    if (!_fixed[place] && bit < words.Length * 8) _dark[place] = (words[bit / 8] >> (7 - (bit++ % 8)) & 1) != 0;
            }
        }
    }

    private void Apply(int mask, bool[] plain)
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (!_fixed[(y * Size) + x]) _dark[(y * Size) + x] = plain[(y * Size) + x] != Flips(mask, x, y);
        DrawMask(mask);
    }

    private static bool Flips(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => ((x / 3) + (y / 2)) % 2 == 0,
        5 => (x * y % 2) + (x * y % 3) == 0,
        6 => ((x * y % 2) + (x * y % 3)) % 2 == 0,
        _ => (((x + y) % 2) + (x * y % 3)) % 2 == 0,
    };

    /// <summary>What makes a code hard to read: long runs, blocks, things that look like a corner square, too much of one colour.</summary>
    private int Clutter()
    {
        int sum = 0, black = 0;
        for (var line = 0; line < Size; line++)
        {
            sum += Clutter(line * Size, 1) + Clutter(line, Size);
            for (var i = 0; i < Size; i++)
            {
                var here = this[i, line];
                if (here) black++;
                if (i > 0 && line > 0 && here == this[i - 1, line] && here == this[i, line - 1] && here == this[i - 1, line - 1]) sum += 3;
            }
        }
        return sum + (Math.Abs((black * 20) - (_dark.Length * 10)) / _dark.Length * 10);
    }

    private int Clutter(int place, int step)
    {
        int sum = 0, run = 0, window = 0;
        for (var i = 0; i < Size; i++, place += step)
        {
            run = i > 0 && _dark[place] == _dark[place - step] ? run + 1 : 1;
            sum += run == 5 ? 3 : run > 5 ? 1 : 0;
            window = ((window << 1) | (_dark[place] ? 1 : 0)) & 0x7FF;
            if (i >= 10 && window is 0b10111010000 or 0b00001011101) sum += 40;
        }
        return sum;
    }

    private void Fix(int x, int y, bool dark) => (_dark[(y * Size) + x], _fixed[(y * Size) + x]) = (dark, true);
}
