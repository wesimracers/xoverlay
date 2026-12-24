using System.Buffers.Binary;
using System.Text;

namespace Wsr.Core.Games.RFactor2;

/// <summary>Takes numbers and texts out of a table. What is not a number the driver could use becomes NaN.</summary>
internal static class Raw
{
    private const double Kelvin = 273.15;
    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    public static double Double(ReadOnlySpan<byte> table, int at) => BinaryPrimitives.ReadDoubleLittleEndian(table[at..]);

    public static int Int(ReadOnlySpan<byte> table, int at) => BinaryPrimitives.ReadInt32LittleEndian(table[at..]);

    public static short Short(ReadOnlySpan<byte> table, int at) => BinaryPrimitives.ReadInt16LittleEndian(table[at..]);

    public static bool Flag(ReadOnlySpan<byte> table, int at) => table[at] != 0;

    /// <summary>A double as a float, NaN when it is infinite or not a number.</summary>
    public static float Number(ReadOnlySpan<byte> table, int at) => Finite((float)Double(table, at));

    public static float Single(ReadOnlySpan<byte> table, int at) => Finite(BinaryPrimitives.ReadSingleLittleEndian(table[at..]));

    /// <summary>The engine writes 0 or -1 where it has nothing.</summary>
    public static float Positive(ReadOnlySpan<byte> table, int at) => Number(table, at) is var value && value > 0 ? value : float.NaN;

    /// <summary>Kelvin to Celsius; 0 K is an instrument that is not running.</summary>
    public static float Celsius(ReadOnlySpan<byte> table, int at) => Double(table, at) is > 100 and < 3000 and var value ? (float)(value - Kelvin) : float.NaN;

    /// <summary>Up to the first zero byte: behind it lies old rubbish that changes all the time.</summary>
    public static ReadOnlySpan<byte> Text(ReadOnlySpan<byte> table, int at, int length)
    {
        var text = table.Slice(at, length);
        return text.IndexOf((byte)0) is >= 0 and var end ? text[..end] : text;
    }

    /// <summary>Is this English word somewhere in the text, whatever its capitals?</summary>
    public static bool Says(ReadOnlySpan<byte> text, ReadOnlySpan<byte> word)
    {
        for (var at = 0; at + word.Length <= text.Length; at++)
            if (Ascii.EqualsIgnoreCase(text.Slice(at, word.Length), word)) return true;
        return false;
    }

    /// <summary>UTF-8, or Windows' old alphabet when it is not. A name that was cut in the middle of a letter loses that letter; control characters go.</summary>
    public static string Decode(ReadOnlySpan<byte> text)
    {
        for (var back = 1; back <= Math.Min(3, text.Length); back++)
        {
            var lead = text[^back];
            if ((lead & 0xC0) == 0x80) continue;
            if (lead >= 0xC0 && back < (lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : 2)) text = text[..^back];
            break;
        }
        string decoded;
        try
        {
            decoded = Strict.GetString(text);
        }
        catch (DecoderFallbackException)
        {
            decoded = Encoding.Latin1.GetString(text);
        }
        return (decoded.AsSpan().ContainsAnyInRange('\0', '\x1f') ? string.Concat(decoded.Where(letter => letter >= ' ')) : decoded).Trim();
    }

    private static float Finite(float value) => float.IsFinite(value) ? value : float.NaN;
}
