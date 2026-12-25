using System.Runtime.CompilerServices;

namespace Wsr.Core.Util;

/// <summary>
/// Numbers as text without allocating: every method writes into the given buffer and returns the used part. Unknown
/// values become "--". Rounds half away from zero and never cuts; what rounds to zero has no sign.
/// </summary>
public static class Format
{
    public const string Missing = "--";
    /// <summary>In seconds. No lap and no session is longer: such a number is a slip of the game, and it would fit into no buffer.</summary>
    private const float Longest = 1e7f;
    private const char Minus = '\u2212';

    /// <summary>"+0.7", "−2.8", "0.0". The minus is as wide as the plus.</summary>
    public static ReadOnlySpan<char> Signed(Span<char> buffer, float value, int decimals = 1)
    {
        if (float.IsNaN(value)) return Missing;
        var length = Fixed(buffer[1..], MathF.Abs(value), decimals, out var isZero);
        if (isZero) return buffer.Slice(1, length);
        buffer[0] = value < 0 ? Minus : '+';
        return buffer[..(length + 1)];
    }

    public static ReadOnlySpan<char> Number(Span<char> buffer, float value, int decimals = 0)
    {
        if (float.IsNaN(value)) return Missing;
        var length = Fixed(buffer[1..], MathF.Abs(value), decimals, out var isZero);
        if (value >= 0 || isZero) return buffer.Slice(1, length);
        buffer[0] = Minus;
        return buffer[..(length + 1)];
    }

    public static ReadOnlySpan<char> Whole(Span<char> buffer, int value)
    {
        value.TryFormat(buffer, out var length);
        return buffer[..length];
    }

    /// <summary>"1:41.329", or "41.329" below a minute.</summary>
    public static ReadOnlySpan<char> LapTime(Span<char> buffer, float seconds, int decimals = 3)
    {
        if (seconds is not (> 0 and < Longest)) return Missing;
        var unit = (int)MathF.Pow(10, decimals);
        var ticks = (long)Math.Round(seconds * (double)unit, MidpointRounding.AwayFromZero);
        var minutes = ticks / (60L * unit);
        var rest = ticks % (60L * unit);
        var at = 0;
        if (minutes > 0)
        {
            minutes.TryFormat(buffer, out at);
            buffer[at++] = ':';
        }
        at += Pad(buffer[at..], rest / unit, minutes > 0 ? 2 : 1);
        if (decimals == 0) return buffer[..at];
        buffer[at++] = '.';
        at += Pad(buffer[at..], rest % unit, decimals);
        return buffer[..at];
    }

    /// <summary>"1:47:12", or "47:12" below an hour.</summary>
    public static ReadOnlySpan<char> Clock(Span<char> buffer, double seconds)
    {
        if (!(seconds < Longest)) return Missing;
        var total = (long)Math.Max(0, Math.Ceiling(seconds - 0.001));
        var at = 0;
        if (total >= 3600)
        {
            (total / 3600).TryFormat(buffer, out at);
            buffer[at++] = ':';
        }
        at += Pad(buffer[at..], total / 60 % 60, total >= 3600 ? 2 : 1);
        buffer[at++] = ':';
        at += Pad(buffer[at..], total % 60, 2);
        return buffer[..at];
    }

    /// <summary>"5.2k" for ratings.</summary>
    public static ReadOnlySpan<char> Thousands(Span<char> buffer, int value)
    {
        if (value < 0) return Missing;
        var length = Fixed(buffer, value / 1000f, 1, out _);
        buffer[length] = 'k';
        return buffer[..(length + 1)];
    }

    /// <summary>$"P{place} in {laps} laps" without a string. Too long for the buffer: nothing. Decimal numbers go in through <see cref="Number"/>, which rounds as we do.</summary>
    public static ReadOnlySpan<char> Line(Span<char> buffer, [InterpolatedStringHandlerArgument(nameof(buffer))] scoped ref MemoryExtensions.TryWriteInterpolatedStringHandler text) =>
        buffer.TryWrite(ref text, out var length) ? buffer[..length] : default;

    private static int Fixed(Span<char> buffer, float value, int decimals, out bool isZero)
    {
        var unit = decimals switch { 0 => 1, 1 => 10, 2 => 100, 3 => 1000, _ => throw new ArgumentOutOfRangeException(nameof(decimals)) };
        var ticks = (long)Math.Round(Math.Min(value, 1e9f) * (double)unit, MidpointRounding.AwayFromZero);
        isZero = ticks == 0;
        (ticks / unit).TryFormat(buffer, out var at);
        if (decimals == 0) return at;
        buffer[at++] = '.';
        return at + Pad(buffer[at..], ticks % unit, decimals);
    }

    private static int Pad(Span<char> buffer, long value, int digits)
    {
        value.TryFormat(buffer, out var length, digits switch { 1 => "0", 2 => "00", _ => "000" });
        return length;
    }

    /// <summary>"1 lap", "2 laps". Like <see cref="List"/> it allocates: for pages.</summary>
    public static string Count(int number, string what) => number == 1 ? $"1 {what}" : $"{number} {what}s";

    /// <summary>With a capital letter at its beginning, or with a small one for the middle of a sentence.</summary>
    public static string Capital(string text) => text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];
    public static string Small(string text) => text.Length == 0 ? "" : char.ToLowerInvariant(text[0]) + text[1..];

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string List(IReadOnlyList<string> words) => words.Count < 2 ? string.Concat(words) : $"{string.Join(", ", words.Take(words.Count - 1))} and {words[^1]}";
}
