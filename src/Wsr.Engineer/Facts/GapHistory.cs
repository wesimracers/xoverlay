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
    private const int TrendLaps = 5, FewestLaps = 3;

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

    /// <summary>Seconds per lap by which the gap grows (+) or shrinks (-), over the last laps without a stop or a yellow. NaN with fewer than three.</summary>
    public static float PerLap(RaceState race, int front, int back)
    {
        Span<LapGap> gaps = stackalloc LapGap[TrendLaps];
        var count = Read(race, front, back, gaps, untilBroken: true);
        return count < FewestLaps ? float.NaN : (gaps[0].Seconds - gaps[count - 1].Seconds) / (gaps[0].Lap - gaps[count - 1].Lap);
    }
}
