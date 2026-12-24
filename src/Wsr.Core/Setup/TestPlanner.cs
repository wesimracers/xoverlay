using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <param name="Laps">That must count.</param>
internal readonly record struct PlannedRun(Contender Who, int Laps);

/// <summary>A test evening: who is driven when.</summary>
/// <param name="First">What everything is compared with.</param>
/// <param name="SmallestGain">Seconds per lap that this evening alone can prove in four of five cases, NaN when it can prove nothing.</param>
/// <param name="SmallestHint">Seconds per lap for which it points the right way in four of five cases.</param>
/// <param name="Minutes">What it takes, garage included.</param>
internal sealed record Route(Contender First, IReadOnlyList<PlannedRun> Runs, float SmallestGain, float SmallestHint, int Minutes)
{
    public IEnumerable<Contender> Others => Runs.Select(run => run.Who).Where(who => who != First).Distinct();

    public TestPlan Plan => new([.. Runs.Select((run, i) => new TestStep(i + 1, run.Who.Name, run.Laps, ToDo(run.Who, i == 0 ? null : Runs[i - 1].Who, First), run.Who.Feel))], SmallestGain, Minutes);

    /// <summary>What to do in the garage before this contender drives. A complete setup is loaded, only its fuel may have to be changed.</summary>
    /// <param name="before">Who was on the car.</param>
    public static IReadOnlyList<SettingChange> ToDo(Contender who, Contender? before, Contender first)
    {
        IReadOnlyList<SettingChange> way = who.Changes.Count > 0 ? who.Changes : before is { Changes.Count: > 0 } ? [.. before.Changes.Select(change => change with { From = change.To, To = change.From, Steps = -change.Steps, Words = "back" })] : [];
        return SameFuel(who.Sheet, first.Sheet) is { } fuel ? [.. way, fuel] : way;
    }

    /// <summary>Everybody drives with the fuel of the first setup: ten litres would be worth more than most changes. Null when it is the same already.</summary>
    public static SettingChange? SameFuel(SetupSheet who, SetupSheet first)
    {
        var (mine, common) = (Fuel(who), Fuel(first));
        return mine is null || common is null || !(MathF.Abs(SetupReader.LitresOf(mine) - SetupReader.LitresOf(common)) > 2) ? null : new SettingChange(mine.Path, "Fuel", SetupDifference.Fuel, mine.Text, common.Text, float.NaN, IsReading: false) { Words = "the same for everybody" };

        static SetupLine? Fuel(SetupSheet sheet) => SetupReader.Read(sheet).FirstOrDefault(line => line.Meaning.Id == SetupDifference.Fuel);
    }
}

/// <summary>
/// Turns minutes into runs. Quick: two or three laps for every contender, back to the first setup in between; it points a
/// direction. Thorough: the same two setups in turns until it is proven, or as sure as the evening allows. It never ends on
/// something new: a driver gets better during an evening, and without a way back that looks like a better setup.
/// </summary>
internal static class TestPlanner
{
    /// <summary>Seconds in the garage for every run. The way out and the first lap on fresh tyres cost a little more than two laps.</summary>
    private const double Garage = 90, LapsToWarmUp = 2.15;
    /// <summary>A difference between two setups in percent of the lap: standard deviation.</summary>
    private const double Expected = 0.3;

    public static double RunSeconds(double lap, int laps) => Garage + (lap * (laps + LapsToWarmUp));

    /// <param name="others">The most important one first. Who does not fit into the time is left out.</param>
    /// <param name="lap">A normal lap in seconds.</param>
    /// <param name="noise">The driver's spread in percent of the lap.</param>
    public static Route Plan(Contender first, IReadOnlyList<Contender> others, int minutes, bool thorough, double lap, double noise)
    {
        var (laps, turns) = (3, new List<int>());
        if (thorough && others.Count > 0)
        {
            // One after the other, each in at least two turns: three swaps are the least for a proof. When time is short, one of them once.
            var best = Enumerable.Range(2, 4).Select(each => (Laps: each, Pairs: Pairs(each))).Where(way => way.Pairs >= 1)
                .OrderByDescending(way => way.Pairs >= 2).ThenByDescending(way => Judge.Foresee([false, .. Enumerable.Range(0, way.Pairs).SelectMany(_ => new bool?[] { true, false })], way.Laps, noise)).FirstOrDefault((Laps: 3, Pairs: 0));
            var who = Math.Clamp(best.Pairs / 2, 1, others.Count);
            laps = best.Laps;
            for (var i = 0; i < best.Pairs; i++) turns.Add(Math.Min(who - 1, i / Math.Max(1, best.Pairs / who)));
        }
        else if (others.Count > 0)
        {
            if (Math.Min(others.Count, Pairs(3)) < Math.Min(others.Count, Pairs(2))) laps = 2;
            for (var i = 0; i < Pairs(laps); i++) turns.Add(i % others.Count);
        }
        return Describe(first, [new PlannedRun(first, laps), .. turns.SelectMany(who => new[] { new PlannedRun(others[who], laps), new PlannedRun(first, laps) })], lap, noise);

        // The first run needs no garage time, and every further contender costs two runs: its own and the way back.
        int Pairs(int each) => Math.Max(0, (int)((((minutes * 60) + Garage) / RunSeconds(lap, each)) - 1) / 2);
    }

    /// <summary>What a list of runs takes and can show.</summary>
    public static Route Describe(Contender first, IReadOnlyList<PlannedRun> runs, double lap, double noise)
    {
        var (gain, hint) = (0.0, 0.0);
        foreach (var who in runs.Select(run => run.Who).Where(who => who != first).Distinct())
        {
            var tells = Judge.Foresee([.. runs.Select(run => run.Who == first ? false : run.Who == who ? true : (bool?)null)], runs[0].Laps, noise);
            // In four of five cases the chance to be better comes out above 70%.
            hint = Math.Max(hint, 1.37 / Math.Sqrt(tells));
            gain = Math.Max(gain, runs.Count(run => run.Who == who) >= 2 ? Judge.Provable(tells, Expected, sure: 0.84) : double.PositiveInfinity);
        }
        var minutes = (int)Math.Ceiling((runs.Sum(run => RunSeconds(lap, run.Laps)) - Garage) / 60);
        return new Route(first, runs, gain is 0 or double.PositiveInfinity ? float.NaN : (float)(gain * lap / 100), hint == 0 ? float.NaN : (float)(hint * lap / 100), minutes);
    }

    /// <summary>Minutes for the shortest fair comparison: there, over to the other setup, and back.</summary>
    public static int LeastMinutes(double lap) => (int)Math.Ceiling(((3 * RunSeconds(lap, 2)) - Garage) / 60);

    /// <summary>
    /// What still fits after laps were lost: runs go from the end, always together with their way back. When only something
    /// new would be left, and no time to come back from it, it is not begun.
    /// </summary>
    public static IReadOnlyList<PlannedRun> Shorten(IReadOnlyList<PlannedRun> ahead, Contender first, double seconds, double lap)
    {
        var runs = ahead.ToList();
        while (runs.Count > 1 && runs.Sum(run => RunSeconds(lap, run.Laps)) > seconds)
        {
            runs.RemoveAt(runs.Count - 1);
            if (runs[^1].Who != first) runs.RemoveAt(runs.Count - 1);
        }
        if (runs.Count == 1 && runs[0].Who != first) runs.Clear();
        return runs;
    }
}
