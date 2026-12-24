namespace Wsr.Core.Race;

/// <summary>Where a lap to drive against comes from.</summary>
public enum TargetSource : byte { OwnBest, LapFile, Telemetry }

/// <summary>
/// One lap that somebody has driven, in equal steps of the road from the line to the line. The driver is compared with it at
/// the same place, never at the same time. Never changed after it was made.
/// </summary>
/// <param name="length">Metres of the whole lap, as the game counts them.</param>
/// <param name="seconds">Since the line, at every step; the first is 0, the last one is the lap time. Never falls.</param>
/// <param name="throttle">0 to 255, at every step.</param>
/// <param name="gear">At every step; while he shifts the gear he comes from.</param>
public sealed class TargetLap(float length, float[] seconds, byte[] throttle, byte[] brake, sbyte[] gear)
{
    /// <summary>Metres between two steps, about.</summary>
    public const float Step = 2;

    public TargetSource Source { get; init; }
    /// <summary>Who drove it. For the page only: it is a real name, so it never goes into a log, a report, a recording, a shared picture or to an AI.</summary>
    public string Driver { get; init; } = "";
    /// <summary>The day of the game's version it was driven with, null when unknown. Cars change with updates.</summary>
    public DateOnly? Build { get; init; }
    /// <summary>It may not be his to pass on, see <see cref="TargetChoice.Bought"/>: viewers do not get to see it either.</summary>
    public bool Bought { get; init; }
    /// <summary>Metres beside the middle of the road, positive to the left. Empty when nobody measured it.</summary>
    public float[] Side { get; init; } = [];

    public float Length => length;
    public float Time => seconds[^1];
    public int Steps => seconds.Length - 1;
    public ReadOnlySpan<float> Seconds => seconds;
    public ReadOnlySpan<byte> Throttle => throttle;
    public ReadOnlySpan<byte> Brake => brake;
    public ReadOnlySpan<sbyte> Gear => gear;

    /// <summary>Seconds since the line when he was at this lap fraction.</summary>
    public float SecondsAt(float place)
    {
        var at = Math.Clamp(place, 0, 1) * Steps;
        var step = Math.Min((int)at, Steps - 1);
        return seconds[step] + ((at - step) * (seconds[step + 1] - seconds[step]));
    }

    /// <summary>Lap fraction where he was so many seconds after the line. Goes on into the next lap and back into the one before.</summary>
    public float PlaceAt(float time)
    {
        time -= MathF.Floor(time / Time) * Time;
        var next = Array.BinarySearch(seconds, time);
        if (next < 0) next = ~next;
        if (next <= 0) return 0;
        if (next > Steps) return 1;
        var passed = seconds[next] - seconds[next - 1];
        return (next - 1 + (passed > 0 ? (time - seconds[next - 1]) / passed : 1)) / Steps;
    }

    /// <summary>m/s, over ten metres: closer the clock of the game is too coarse.</summary>
    public float SpeedAt(float place)
    {
        var half = 5 / length;
        var (from, to) = (Math.Max(0, place - half), Math.Min(1, place + half));
        return (to - from) * length / (SecondsAt(to) - SecondsAt(from));
    }

    /// <summary>What his feet and his hand did there.</summary>
    public (byte Throttle, byte Brake, sbyte Gear) PedalsAt(float place)
    {
        var step = Math.Clamp((int)MathF.Round(place * Steps), 0, Steps);
        return (throttle[step], brake[step], gear[step]);
    }
}
