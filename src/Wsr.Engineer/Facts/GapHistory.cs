using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>The gap between two cars at the end of a lap.</summary>
/// <param name="Seconds">Below 0 when the car that is behind now was in front then.</param>
internal readonly record struct LapGap(int Lap, float Seconds);

/// <summary>How a gap has come about, lap by lap, from the moments at which both cars crossed the line.</summary>
internal static class GapHistory
{
    /// <summary>Laps that move a gap by many seconds without saying anything about pace.</summary>
    private const LapMarks Broken = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incomplete | LapMarks.First;
    public const int TrendLaps = 5;
    private const int FewestLaps = 3;

    /// <summary>The newest laps both have finished, newest first.</summary>
    /// <param name="untilBroken">Stop at the newest lap with a stop or a yellow in it.</param>
    /// <returns>How many there are.</returns>
    public static int Read(RaceState race, int front, int back, Span<LapGap> gaps, bool untilBroken = false)
    {
        var first = race.Laps[front].All;
        var second = race.Laps[back].All;
        var (a, b, count) = (first.Length - 1, second.Length - 1, 0);
        while (a >= 0 && b >= 0 && count < gaps.Length)
        {
            if (first[a].Number > second[b].Number) a--;
            else if (second[b].Number > first[a].Number) b--;
            else
            {
                gaps[count++] = new LapGap(first[a].Number, (float)(second[b].EndedAt - first[a].EndedAt));
                // The gap at the end of a broken lap is the first one that counts again.
                if (untilBroken && ((first[a].Marks | second[b].Marks) & Broken) != 0) break;
                (a, b) = (a - 1, b - 1);
            }
        }
        return count;
    }

    /// <summary>
    /// Seconds per lap by which the gap usually grows (+) or shrinks (-), over the last laps without a stop or a yellow: the middle one, so a spin
    /// on one of them is not taken for pace. NaN with fewer than three laps, or when two of three disagree.
    /// </summary>
    public static float PerLap(RaceState race, int front, int back)
    {
        const float disagree = 1.5f;
        Span<LapGap> gaps = stackalloc LapGap[TrendLaps];
        var count = Read(race, front, back, gaps, untilBroken: true);
        if (count < FewestLaps) return float.NaN;
        Span<float> steps = stackalloc float[count - 1];
        for (var i = 0; i < steps.Length; i++) steps[i] = (gaps[i].Seconds - gaps[i + 1].Seconds) / (gaps[i].Lap - gaps[i + 1].Lap);
        steps.Sort();
        if (steps.Length == 2 && steps[1] - steps[0] > disagree) return float.NaN;
        return (steps[(steps.Length - 1) / 2] + steps[steps.Length / 2]) / 2;
    }

    /// <summary>
    /// What is to be said about it, in tenths per lap: below 0 = they come together, 0 = it stays as it is. NaN when nobody can tell: one of the two has just lost much more than
    /// that in one go, or the gap goes the other way on this lap, or went so on the last one or in all. Nor is it said when it has not moved that way since the driver has heard of
    /// it: "one point one", and then "you're catching him, one point six".
    /// </summary>
    /// <param name="seconds">The gap now, as it is told.</param>
    /// <param name="told">The gap that he has heard last. Null = none.</param>
    public static float Trend(RaceState race, int front, int back, float seconds, float? told = null)
    {
        const float jump = 1, opposite = 0.2f, heard = 0.25f, farAway = 50;
        Span<LapGap> gaps = stackalloc LapGap[TrendLaps];
        var (change, count) = (PerLap(race, front, back), Read(race, front, back, gaps, untilBroken: true));
        if (float.IsNaN(change) || MathF.Abs(seconds - gaps[0].Seconds) > jump + MathF.Abs(change)) return float.NaN;
        if (IsOpposite(seconds - gaps[0].Seconds) || IsOpposite(gaps[0].Seconds - gaps[1].Seconds) || IsOpposite(seconds - gaps[count - 1].Seconds)) return float.NaN;
        var way = MathF.Sign(change);
        // Fifty laps away at this rate: nobody waits for that.
        change = MathF.Abs(change) * farAway < seconds ? 0 : MathF.Round(change, 1);
        return change != 0 && told is { } before && (seconds - before) * way < heard ? float.NaN : change;

        bool IsOpposite(float moved) => moved * change < 0 && MathF.Abs(moved) > opposite;
    }

    /// <summary>
    /// The gap some laps ago when it was clearly another one: it goes up and down, or turns just now, and still something has become of it in all. Laps 0 = nothing worth a word, or nobody knows.
    /// </summary>
    public static (float Seconds, int Laps) Before(RaceState race, int front, int back, float seconds)
    {
        const float another = 0.5f, share = 0.2f;
        Span<LapGap> gaps = stackalloc LapGap[TrendLaps];
        var count = Read(race, front, back, gaps, untilBroken: true);
        if (count < FewestLaps) return default;
        var then = gaps[SinceWhen(gaps[..count], seconds)];
        return MathF.Abs(then.Seconds - seconds) < Math.Max(another, share * MathF.Abs(then.Seconds)) ? default : (then.Seconds, gaps[0].Lap - then.Lap);
    }

    /// <summary>
    /// The lap from which it counts: the oldest one, or the one on which it has turned when the last laps clearly go against all of them together. Of somebody who was three seconds
    /// away, then one and a half and now is two behind again, "he has come closer" is no answer to "is he catching me?".
    /// </summary>
    private static int SinceWhen(ReadOnlySpan<LapGap> gaps, float seconds)
    {
        const int some = 2;
        const float clearly = 0.3f;
        var (oldest, turned) = (gaps.Length - 1, 0);
        while (turned < oldest && (gaps[turned].Seconds - gaps[turned + 1].Seconds) * (seconds - gaps[oldest].Seconds) < 0) turned++;
        return turned >= some && MathF.Abs(seconds - gaps[turned].Seconds) >= clearly ? turned : oldest;
    }
}
