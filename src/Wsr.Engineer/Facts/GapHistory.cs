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
}
