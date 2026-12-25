using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Setup;

/// <summary>What is tried in one corner.</summary>
public enum TrialKind : byte
{
    /// <summary>First and Second = gear at the slowest point.</summary>
    Gear,
    /// <summary>First and Second = metres before the corner where braking begins.</summary>
    BrakePoint,
    /// <summary>First and Second = value of an in-car control.</summary>
    Control,
}

/// <summary>"Second or third gear in turn five?"</summary>
/// <param name="First">What he does today.</param>
public sealed record TrialPlan(int Corner, TrialKind Kind, float First, float Second, InCarControl Control = InCarControl.Count);

/// <summary>What the corner says, from the middle of the straight before to the middle of the straight after. Seconds, positive = the second way is quicker.</summary>
/// <param name="First">Passes that count, the first way and the second.</param>
/// <param name="FirstMistakes">Passes far off the usual time: counted, never averaged.</param>
/// <param name="LapsMissing">Laps until a proof, 0 when proven, -1 when it is not worth it.</param>
public sealed record TrialResult(Verdict Verdict, float Gain, float Low, float High, int First, int Second, int FirstMistakes, int SecondMistakes, int LapsMissing);

/// <summary>
/// A test of one corner while driving: two laps the old way, four the new way, two the old way, then again until it is
/// clear. In fixed-setup races there is nothing else to tune, and a tenth in one corner shows long before it shows in the
/// lap time. The app checks that he really did it; laps where he did not, or where another car was in the way, do not count.
/// </summary>
public sealed class CornerTrial(TrialPlan plan)
{
    public const int Round = 8;
    private readonly List<(bool Second, float Time, int Lap)> _passes = [];

    public TrialPlan Plan { get; private set; } = plan;
    /// <summary>What to do on the next lap: the second way. Say it on the straight before.</summary>
    public bool WantsSecond => _passes.Count % Round is >= 2 and < 6;
    public int Done => _passes.Count;

    /// <summary>The corners are counted anew, and this one has another number now. False when it is no corner any more.</summary>
    public bool CallIt(int corner)
    {
        Plan = Plan with { Corner = corner };
        return corner > 0;
    }

    /// <param name="control">Value of the in-car control on that lap, for trials about one.</param>
    /// <returns>Whether the pass counts.</returns>
    public bool Take(CornerPass pass, float control = float.NaN)
    {
        if (pass.Corner != Plan.Corner || pass.Traffic || !(pass.Time > 0) || !IsDone(pass, control)) return false;
        _passes.Add((WantsSecond, pass.Time, pass.Lap));
        return true;
    }

    private bool IsDone(CornerPass pass, float control)
    {
        var wanted = WantsSecond ? Plan.Second : Plan.First;
        // Nearer to what was asked for than to the other way.
        return MathF.Abs(Plan.Kind switch { TrialKind.Gear => pass.Gear, TrialKind.BrakePoint => pass.BrakePoint, _ => control } - wanted) < MathF.Abs(Plan.First - Plan.Second) / 2;
    }

    public TrialResult Result
    {
        get
        {
            const double usualNoise = 0.15, expected = 0.15, small = 0.03;
            var middle = Judge.MiddleOf(_passes.Select(pass => (double)pass.Time));
            var spread = Math.Max(0.02, 1.4826 * Judge.MiddleOf(_passes.Select(pass => Math.Abs(pass.Time - middle))));
            var clean = _passes.Where(pass => pass.Time < middle + (3 * spread)).ToList();
            var (first, second) = (clean.Count(pass => !pass.Second), clean.Count(pass => pass.Second));
            var (firstMistakes, secondMistakes) = (_passes.Count(pass => !pass.Second) - first, _passes.Count(pass => pass.Second) - second);
            if (first < 3 || second < 3) return new TrialResult(Verdict.TooEarly, float.NaN, float.NaN, float.NaN, first, second, firstMistakes, secondMistakes, -1);
            var found = LineOfLaps.Solve([.. clean.Select(pass => (pass.Second, pass.Time - middle, (double)pass.Lap))], expected, usualNoise, out var known);
            var verdict = Judge.VerdictOf(found, swaps: 3, evenings: 2, small);
            var missing = verdict is Verdict.ProvenBetter or Verdict.ProvenWorse ? 0 : Judge.LapsMissing(found, known, expected, runNoise: 0, swaps: 3, evenings: 2);
            return new TrialResult(verdict, (float)found.Mean, (float)found.Low, (float)found.High, first, second, firstMistakes, secondMistakes, missing);
        }
    }
}

/// <summary>Did that click help? One change of an in-car control and up to eight clean laps before and after it.</summary>
/// <param name="Lap">On which it was changed.</param>
/// <param name="Gain">Seconds per lap, positive = better. What the others of his class gained or lost at the same time is taken off.</param>
public sealed record ClickEffect(InCarControl Control, float From, float To, int Lap, float Gain, float Low, float High, Verdict Verdict, int Laps);

/// <summary>Every change in the cockpit during a drive and what came of it. Never announced; it answers when asked and is listed afterwards.</summary>
public sealed class ClickBook
{
    private const int Around = 8, Least = 3, Useless = 4;
    private readonly List<(int Lap, double Time, float Others)> _laps = [];
    private readonly List<(InCarControl Control, float From, float To, int Lap)> _clicks = [];

    public void Clear()
    {
        _laps.Clear();
        _clicks.Clear();
    }

    /// <param name="others">What the others of his class need for a lap at the moment, NaN when unknown. Never with his own pace in it: that would take his gain off again.</param>
    public void Take(in LapRecord lap, float others)
    {
        if (lap.CountsForPace && (lap.Marks & LapMarks.Traffic) == 0) _laps.Add((lap.Number, lap.Time - (float.IsFinite(lap.TrafficCost) ? lap.TrafficCost : 0), others));
    }

    public void Click(InCarControl control, float from, float to, int lap)
    {
        // Two turns at the same knob within two laps are one decision.
        if (_clicks is [.., var last] && last.Control == control && lap - last.Lap <= 1)
        {
            from = last.From;
            _clicks.RemoveAt(_clicks.Count - 1);
        }
        if (from != to) _clicks.Add((control, from, to, lap));
    }

    /// <summary>Oldest first. Between two clicks at least three clean laps are needed on both sides, or there is nothing to say.</summary>
    public IReadOnlyList<ClickEffect> Effects => [.. _clicks.Select((click, i) =>
    {
        const double expected = 0.15, usualNoise = 0.35, small = 0.05;
        var (from, to) = (i == 0 ? int.MinValue : _clicks[i - 1].Lap, i + 1 == _clicks.Count ? int.MaxValue : _clicks[i + 1].Lap);
        var before = _laps.Where(lap => lap.Lap > from && lap.Lap < click.Lap).TakeLast(Around).ToList();
        var after = _laps.Where(lap => lap.Lap > click.Lap && lap.Lap < to).Take(Around).ToList();
        var effect = new ClickEffect(click.Control, click.From, click.To, click.Lap, float.NaN, float.NaN, float.NaN, Verdict.TooEarly, before.Count + after.Count);
        if (before.Count < Least || after.Count < Least) return effect;
        // Known for all of these laps or taken off none of them: anything else would be a gain of a whole lap.
        var known = before.Concat(after).All(lap => float.IsFinite(lap.Others));
        List<(bool Second, double Time, double Lap)> laps = [.. before.Select(lap => (false, Alone(lap), (double)lap.Lap)), .. after.Select(lap => (true, Alone(lap), (double)lap.Lap))];
        var middle = Judge.MiddleOf(laps.Select(lap => lap.Time));
        var found = LineOfLaps.Solve([.. laps.Select(lap => lap with { Time = lap.Time - middle })], expected, usualNoise, out _);
        // There is no way back in a click, so it is never proven.
        return effect with { Gain = (float)found.Mean, Low = (float)found.Low, High = (float)found.High, Verdict = Judge.VerdictOf(found, swaps: 1, evenings: 1, small) };

        double Alone((int Lap, double Time, float Others) lap) => known ? lap.Time - lap.Others : lap.Time;
    })];

    /// <summary>Four clicks in a row that brought nothing: time to go back to what worked.</summary>
    public static bool NothingHelps(IReadOnlyList<ClickEffect> effects) => effects.Where(effect => !float.IsNaN(effect.Gain)).TakeLast(Useless).ToList() is { Count: Useless } last && last.TrueForAll(effect => effect.Verdict != Verdict.LeaningBetter);
}

/// <summary>Two ways compared over laps in a row: a difference, and the drift of tyres, fuel and driver under it.</summary>
internal static class LineOfLaps
{
    /// <param name="known">1 / variance of what the laps alone say.</param>
    public static Estimate Solve(IReadOnlyList<(bool Second, double Time, double Lap)> laps, double expected, double usualNoise, out double known)
    {
        const double driftPerLap = 0.02;
        var model = new LapModel(3);
        model.Expect(0, 0, expected);
        model.Expect(2, 0, driftPerLap * 10);
        var middle = laps.Average(lap => lap.Lap);
        foreach (var (second, time, lap) in laps) model.Add(time, 0, (0, second ? -1 : 0), (1, 1), (2, (lap - middle) / 10));
        var found = model.Solve(usualNoise, 0.5, runNoise: 0);
        known = model.Sharpness(found.Noise, 0);
        return found;
    }
}
