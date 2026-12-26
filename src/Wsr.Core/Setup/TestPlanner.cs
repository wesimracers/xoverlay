using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>A test evening: the first setup, then one of the others and the first again, and so on.</summary>
/// <param name="First">What everything is compared with.</param>
/// <param name="Turns">The others in their order, everyone as often as it gets a turn. After every turn comes the way back.</param>
/// <param name="Laps">That must count, in every run.</param>
/// <param name="SmallestGain">Seconds per lap that this evening alone can prove in four of five cases, NaN when it can prove nothing.</param>
/// <param name="SmallestHint">Seconds per lap for which it points the right way in four of five cases.</param>
/// <param name="Minutes">What it takes, garage included.</param>
internal sealed record Route(Contender First, IReadOnlyList<Contender> Turns, int Laps, float SmallestGain, float SmallestHint, int Minutes)
{
    /// <summary>
    /// One thing after the other, and what he feels decides at once whether it stays: what he has driven just now is the run before, and nothing is driven
    /// twice. It proves nothing, and he does not have to give an evening for it.
    /// </summary>
    public bool ByFeel { get; init; }

    /// <summary>Who is driven when.</summary>
    public IReadOnlyList<Contender> Runs => ByFeel ? [First, .. Turns] : [First, .. ThereAndBack(Turns, First)];

    public TestPlan Plan
    {
        get
        {
            var runs = Runs;
            return new TestPlan([.. runs.Select((who, i) => new TestStep(i + 1, who.Name, ToDo(who, i == 0 ? null : runs[i - 1], First), who.Feel))], SmallestGain);
        }
    }

    public static IEnumerable<Contender> ThereAndBack(IEnumerable<Contender> turns, Contender first) => turns.SelectMany(who => new[] { who, first });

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
        if (!(MathF.Abs(SetupReader.Read(who).Fuel - SetupReader.Read(first).Fuel) > 2)) return null;
        var (mine, common) = (Fuel(who), Fuel(first));
        return new SettingChange(mine.Path, "Fuel", SetupDifference.Fuel, mine.Text, common.Text, float.NaN, IsReading: false) { Words = "the same for everybody" };

        static SetupLine Fuel(SetupSheet sheet) => SetupReader.Read(sheet).All.First(line => line.Meaning.Id == SetupDifference.Fuel);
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
        var (laps, turns) = (3, new List<Contender>());
        if (thorough && others.Count > 0)
        {
            // One after the other, each in at least two turns: three swaps are the least for a proof. When time is short, one of them once.
            var best = Enumerable.Range(2, 4).Select(each => (Laps: each, Turns: Room(each))).Where(way => way.Turns >= 1)
                .OrderByDescending(way => way.Turns >= 2).ThenByDescending(way => Judge.Foresee([false, .. Enumerable.Range(0, way.Turns).SelectMany(_ => new bool?[] { true, false })], way.Laps, noise)).FirstOrDefault((Laps: 3, Turns: 0));
            var who = Math.Clamp(best.Turns / 2, 1, others.Count);
            laps = best.Laps;
            for (var i = 0; i < best.Turns; i++) turns.Add(others[Math.Min(who - 1, i / Math.Max(1, best.Turns / who))]);
        }
        else if (others.Count > 0)
        {
            if (Math.Min(others.Count, Room(3)) < Math.Min(others.Count, Room(2))) laps = 2;
            for (var i = 0; i < Room(laps); i++) turns.Add(others[i % others.Count]);
        }

        var (gain, hint) = (0.0, 0.0);
        foreach (var who in turns.Distinct())
        {
            var tells = Judge.Foresee([false, .. turns.SelectMany(turn => new bool?[] { turn == who ? true : null, false })], laps, noise);
            // In four of five cases the chance to be better comes out above 70%.
            hint = Math.Max(hint, 1.37 / Math.Sqrt(tells));
            gain = Math.Max(gain, turns.Count(turn => turn == who) >= 2 ? Judge.Provable(tells, Expected, sure: 0.84) : double.PositiveInfinity);
        }
        return new Route(first, turns, laps, gain is 0 or double.PositiveInfinity ? float.NaN : (float)(gain * lap / 100), hint == 0 ? float.NaN : (float)(hint * lap / 100), MinutesFor(turns.Count, lap, laps));

        // The first run needs no garage time, and every turn costs two runs: its own and the way back.
        int Room(int each) => Math.Max(0, (int)((((minutes * 60) + Garage) / RunSeconds(lap, each)) - 1) / 2);
    }

    /// <summary>Minutes for the shortest fair comparison: there, over to the other setup, and back.</summary>
    public static int LeastMinutes(double lap) => MinutesFor(turns: 1, lap, laps: 2);

    private static int MinutesFor(int turns, double lap, int laps) => (int)Math.Ceiling((((1 + (2 * turns)) * RunSeconds(lap, laps)) - Garage) / 60);
}
