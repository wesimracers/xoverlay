using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>What the app asks the driver for before a race, and in which order.</summary>
public sealed class ReviewReadinessTests : IDisposable
{
    private static readonly Known Missing = new(Trust.Unknown), There = new(Trust.Measured);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void An_evening_of_practice_ticks_one_line_after_the_other()
    {
        var evening = new Practice(_folder, "2026.12.16.02");
        evening.DriveLaps(0.3f);
        // What a stop costs is known roughly for every track: the pace is worth more.
        Assert.Equal([NeedKind.Fuel, NeedKind.Pace, NeedKind.PitLane, NeedKind.Map, NeedKind.Steering], evening.Open);
        evening.DriveLaps(3.5f);
        Assert.Equal((Trust.Estimated, 2), (evening[NeedKind.Fuel].Known.Trust, evening[NeedKind.Fuel].Known.Laps));
        evening.DriveLaps(7.5f);
        Assert.Equal([NeedKind.PitLane, NeedKind.Steering], evening.Open);
        Assert.All([NeedKind.Fuel, NeedKind.Pace, NeedKind.Map], kind => Assert.Equal((Trust.Measured, null), (evening[kind].Known.Trust, evening[kind].Known.Learned)));
        evening.DriveLaps(11.5f);           // the stop came in between
        Assert.Equal([NeedKind.Steering], evening.Open);        // an invented car does not turn into its box
    }

    [Fact]
    public void Next_week_nobody_has_to_do_it_again_until_the_game_has_changed()
    {
        var evening = new Practice(_folder, "2026.12.16.02");
        evening.DriveLaps(7.5f);
        evening.Race.End();

        var later = new Practice(_folder, "2027.01.09.01");             // the same season
        later.DriveLaps(0.3f);
        Assert.All([NeedKind.Fuel, NeedKind.Pace, NeedKind.Map], kind => Assert.Equal((Trust.Measured, true), (later[kind].Known.Trust, later[kind].Known.Learned is not null)));

        var newer = new Practice(_folder, "2027.03.10.01");
        newer.DriveLaps(0.3f);
        Assert.All([NeedKind.Fuel, NeedKind.Pace], kind => Assert.Equal((Trust.Estimated, true), (newer[kind].Known.Trust, newer[kind].Known.Learned is not null)));
        newer.DriveLaps(3.5f);                                          // the laps of today count from the first one on
        Assert.Equal((Trust.Estimated, 2, null), (newer[NeedKind.Fuel].Known.Trust, newer[NeedKind.Fuel].Known.Laps, newer[NeedKind.Fuel].Known.Learned));
    }

    [Fact]
    public void Without_a_stop_in_the_race_nobody_needs_the_pit_lane()
    {
        var evening = new Practice(_folder, "2026.12.16.02", raceSeconds: 1200);
        evening.DriveLaps(0.3f);
        Assert.DoesNotContain(NeedKind.PitLane, evening.Open);
        Assert.Equal(NeedKind.Fuel, evening.Open.First());
    }

    [Fact]
    public void With_nothing_known_the_pit_lane_comes_first_in_a_race_with_many_stops_and_fuel_in_a_short_one()
    {
        Assert.Equal([NeedKind.PitLane, NeedKind.Fuel, NeedKind.Pace, NeedKind.Map, NeedKind.Steering], Order(All(Missing), stops: 3));
        Assert.Equal([NeedKind.Fuel, NeedKind.PitLane, NeedKind.Pace, NeedKind.Map, NeedKind.Steering], Order(All(Missing), stops: 1));
    }

    [Fact]
    public void What_is_known_goes_to_the_end_and_an_estimate_is_less_urgent_than_nothing()
    {
        var known = All(Missing);
        known[NeedKind.PitLane] = There;
        known[NeedKind.Fuel] = new(Trust.Estimated, 0, DateTimeOffset.Now.AddMonths(-9));
        Assert.Equal([NeedKind.Fuel, NeedKind.Pace, NeedKind.Map, NeedKind.Steering, NeedKind.PitLane], Order(known, stops: 2));
        known[NeedKind.Map] = known[NeedKind.Pace] = There;
        known[NeedKind.PitLane] = Missing;
        Assert.Equal([NeedKind.PitLane, NeedKind.Fuel, NeedKind.Steering, NeedKind.Pace, NeedKind.Map], Order(known, stops: 2));
    }

    [Fact]
    public void Laps_that_serve_several_things_count_once()
    {
        // Five laps give fuel, pace and corners; the way back is the drive through the lane.
        Assert.Equal(7 * 90 / 60f, Readiness.MinutesFor(Sort(All(Missing), 2, 90), 90), 3);
        var half = All(There);
        half[NeedKind.Fuel] = new(Trust.Estimated, 3);
        Assert.Equal(4 * 90 / 60f, Readiness.MinutesFor(Sort(half, 2, 90), 90), 3);
        Assert.Equal(0, Readiness.MinutesFor(Sort(All(There), 2, 90), 90));
    }

    [Fact]
    public void Nobody_is_asked_for_more_than_a_quarter_of_an_hour()
    {
        foreach (var lap in (float[])[40, 62, 95, 130, 215])
        {
            var needs = Sort(All(Missing), 3, lap);
            Assert.Equal(5, needs.Count);
            Assert.InRange(Readiness.MinutesFor(needs, lap), 1, 15);
        }
        // On a lap of eight minutes the way through the pits is enough for the beginning, and two laps say as much as five short ones.
        Assert.Equal([NeedKind.PitLane, NeedKind.Steering], Order(All(Missing), stops: 3, lap: 490));
        var later = All(Missing);
        later[NeedKind.PitLane] = There;
        Assert.Equal([NeedKind.Fuel, NeedKind.Pace, NeedKind.Map, NeedKind.Steering, NeedKind.PitLane], Order(later, stops: 3, lap: 490));
        Assert.Equal(2, Sort(later, 3, 490)[0].Wanted);
    }

    [Fact]
    public void Every_need_has_a_word_for_the_engineer()
    {
        Assert.Equal(["pit_lane", "fuel", "pace", "map", "stall"], Enum.GetValues<NeedKind>().Select(kind => new Need(kind, Missing, 1, 1).Word));
    }

    private static Dictionary<NeedKind, Known> All(Known known) => Enum.GetValues<NeedKind>().ToDictionary(kind => kind, _ => known);

    private static IReadOnlyList<Need> Sort(Dictionary<NeedKind, Known> known, int stops, float lap) =>
        Readiness.Sort(known.Select(one => Readiness.New(one.Key, one.Value, one.Key switch { NeedKind.Fuel or NeedKind.Pace => Readiness.SomeLaps(lap), NeedKind.Map => 2, _ => 1 }, stops)), lap);

    /// <summary>Three cars in practice before a race. The driver leaves with fuel for eight laps and stops then.</summary>
    private sealed class Practice
    {
        private readonly Frame _frame = new();
        private readonly RaceSimulator _simulator = new(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 1, FuelAtStart = 0.36f, Formation = 5 });
        private readonly RaceInfo _info;

        public Practice(string folder, string build, float raceSeconds = 7200)
        {
            Race = new RaceState(new KnowledgeStore(folder, RunAtOnce.Instance));
            _info = _simulator.Info with { GameBuild = build, Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 7200, -1), new SessionItem(1, SessionKind.Race, "RACE", raceSeconds, -1)] };
        }

        public RaceState Race { get; }
        public Need this[NeedKind kind] => Readiness.Of(Race).Single(need => need.Kind == kind);
        public IEnumerable<NeedKind> Open => Readiness.Of(Race).Where(need => need.IsOpen).Select(need => need.Kind);

        /// <param name="until">Laps since the start of the session.</param>
        public void DriveLaps(float until)
        {
            while (!(_frame.CarCount > 0 && _frame.Cars[1].RaceDistance >= until)) _simulator.RunUntil(_simulator.Time + 0.2, 0.2, _frame, frame => Race.Update(frame, _info));
        }
    }

    private static IEnumerable<NeedKind> Order(Dictionary<NeedKind, Known> known, int stops, float lap = 90) => Sort(known, stops, lap).Select(need => need.Kind);
}
