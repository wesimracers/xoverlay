using Wsr.Core.Race;

namespace Wsr.Core.Setup;

/// <summary>What two setups are worth over a race distance: the pace of the clean laps and what the mistakes cost on top.</summary>
internal static class RaceWorth
{
    /// <summary>Under this many laps the word is "leaning" at most.</summary>
    private const int LeastLaps = 6;
    /// <summary>Mistakes are rare, so a few laps without one prove little: every setup starts with this many laps at the driver's average.</summary>
    private const double Pull = 8;
    /// <summary>Seconds. A car that comes back a minute later was parked. A mistake that ended the lap costs what others cost, or this when there are none.</summary>
    private const float MostCost = 60, UsualCost = 5;
    private const LapMarks Trouble = LapMarks.Incident | LapMarks.OffTrack, NotDriven = LapMarks.Out | LapMarks.First | LapMarks.Neutralised | LapMarks.Refuelled, Unfinished = LapMarks.In | LapMarks.Incomplete;

    /// <param name="time">Lap time of the second setup against the first over the same runs.</param>
    public static (RaceLap First, RaceLap Second) Of(IReadOnlyList<RunSide> sides, Evidence time)
    {
        var (one, two) = (Costs(sides.Where(side => !side.Other)), Costs(sides.Where(side => side.Other)));
        var known = one.Concat(two).Where(cost => cost > 0).DefaultIfEmpty(UsualCost).Average();
        List<float> first = [.. one.Select(cost => float.IsNaN(cost) ? known : cost)], second = [.. two.Select(cost => float.IsNaN(cost) ? known : cost)];
        var usual = first.Concat(second).DefaultIfEmpty(0).Average();
        var spread = first.Concat(second).Sum(cost => (double)(cost - usual) * (cost - usual)) / Math.Max(1, first.Count + second.Count - 1);
        var (firstMistakes, secondMistakes) = (Mistakes(first), Mistakes(second));
        var (firstMean, secondMean) = (MeanOf(sides, false), MeanOf(sides, true));
        if (!float.IsNaN(time.Gain)) secondMean = firstMean - time.Gain;

        var gain = time.Gain + firstMistakes - secondMistakes;
        var deviation = Math.Sqrt(Math.Pow((time.High - time.Low) / (2 * Estimate.NineInTen), 2) + (spread / (first.Count + Pull)) + (spread / (second.Count + Pull)));
        return (new RaceLap(firstMean, firstMistakes, first.Count, Verdict.NoRealDifference), new RaceLap(secondMean, secondMistakes, second.Count, VerdictOf(time, gain, deviation, Math.Min(first.Count, second.Count), firstMean * 0.001f)));

        float Mistakes(List<float> costs) => (float)((costs.Sum() + (Pull * usual)) / (costs.Count + Pull));
    }

    private static Verdict VerdictOf(Evidence time, float gain, double deviation, int laps, float small)
    {
        if (time.Verdict == Verdict.NotComparable || float.IsNaN(gain)) return time.Verdict;
        var (better, chance) = (gain > 0, Normal.Below(Math.Abs(gain) / deviation));
        if (Math.Abs(gain) + (Estimate.NineInTen * deviation) < small) return Verdict.NoRealDifference;
        if (chance <= 0.7) return Verdict.TooEarly;
        if (chance <= 0.9 || laps < LeastLaps || (time.Switches < 2 && time.Sessions < 2)) return better ? Verdict.LeaningBetter : Verdict.LeaningWorse;
        // A proof needs the clock: mistakes are too rare for one.
        var proven = chance > 0.975 && time.Verdict == (better ? Verdict.ProvenBetter : Verdict.ProvenWorse);
        return (better, proven) switch { (true, true) => Verdict.ProvenBetter, (true, false) => Verdict.LikelyBetter, (false, true) => Verdict.ProvenWorse, _ => Verdict.LikelyWorse };
    }

    /// <summary>For every lap what it lost through a mistake, 0 for a clean one, NaN when the mistake ended the lap.</summary>
    private static List<float> Costs(IEnumerable<RunSide> sides)
    {
        var costs = new List<float>();
        foreach (var side in sides)
        {
            var clean = (float)Judge.MiddleOf(Judge.Counted(side.Run).Select(lap => (double)lap.Time));
            foreach (var lap in side.Run.Laps)
            {
                var trouble = (lap.Marks & Trouble) != 0;
                if ((lap.Marks & NotDriven) != 0) continue;
                if ((lap.Marks & Unfinished) != 0 || !(lap.Time > 0) || float.IsNaN(clean))
                {
                    if (trouble) costs.Add(float.NaN);
                    continue;
                }
                var slow = lap.Time > clean * 1.03f && (lap.Marks & (LapMarks.Traffic | LapMarks.FreshTyres)) == 0;
                costs.Add(trouble || slow ? Math.Clamp(lap.Time - clean, 0, MostCost) : 0);
            }
        }
        return costs;
    }

    private static float MeanOf(IReadOnlyList<RunSide> sides, bool other) => sides.Where(side => side.Other == other).SelectMany(side => Judge.Counted(side.Run)).Select(lap => lap.Time).DefaultIfEmpty(float.NaN).Average();
}
