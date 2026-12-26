using System.Globalization;
using Wsr.Core.Settings;

namespace Wsr.Core.Clips;

/// <summary>What the helper that records shall do. It gets it as one word when it is started.</summary>
/// <param name="Screen">"\\.\DISPLAY1", empty = the main one.</param>
public sealed record ClipOrder(int Seconds, int PerSecond, ClipQuality Quality, bool Sound, bool Microphone, string Screen)
{
    /// <summary>What the two say to each other, a word and what belongs to it on one line. From the app: save it there.</summary>
    public const string Save = "save";
    /// <summary>From the helper: it records now (with what), something for the log, a film is there (how long, where), one could not be saved (why), it has to begin anew at once, and it cannot record (why).</summary>
    public const string Ready = "ready", Note = "note", Saved = "saved", Failed = "failed", Again = "again", Wrong = "wrong";

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Seconds}|{PerSecond}|{(int)Quality}|{(Sound ? 1 : 0)}|{(Microphone ? 1 : 0)}|{Screen}");

    public static ClipOrder Parse(string text)
    {
        var parts = text.Split('|', 6);
        int Number(int i) => parts.Length > i && int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        return new ClipOrder(Math.Clamp(Number(0), 5, 300), Math.Clamp(Number(1), 10, 120), Number(2) == (int)ClipQuality.High ? ClipQuality.High : ClipQuality.Normal, Number(3) == 1, Number(4) == 1, parts.ElementAtOrDefault(5) ?? "");
    }

    /// <summary>Bits for each second of film. A picture has less that is new when there are more of them.</summary>
    public static int BitsFor(int width, int height, int perSecond, ClipQuality quality)
    {
        const double ordinary = 30, perDot = 0.135;
        var bits = width * height * ordinary * perDot * Math.Pow(perSecond / ordinary, 0.6) * (quality == ClipQuality.High ? 2 : 1);
        return (int)Math.Clamp(bits, 2e6, 100e6);
    }

    /// <summary>Bytes of a film of this length.</summary>
    public static long SizeOf(int seconds, int width, int height, int perSecond, ClipQuality quality) => (long)seconds * BitsFor(width, height, perSecond, quality) / 8;

    /// <summary>Bytes in use for everything else: the driver of the card, its encoder, and our own code. Measured with a GeForce RTX 4080.</summary>
    public const int BesideTheRing = 90_000_000;

    /// <summary>Bytes that the ring takes. A crash with smoke needs more than a straight, a whole picture comes only once a second, and what is saved may not be overwritten meanwhile.</summary>
    public static int RoomFor(int seconds, int bitsPerSecond) => (int)Math.Min(1_500_000_000, (seconds + 6L) * bitsPerSecond / 8 * 5 / 4);
}
