using Wsr.Core.Knowledge;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What the app asks the driver for before a race, and in which order.</summary>
public sealed class ReviewReadinessTests
{
    private static readonly Known Missing = new(Trust.Unknown), There = new(Trust.Measured);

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

    private static IEnumerable<NeedKind> Order(Dictionary<NeedKind, Known> known, int stops, float lap = 90) => Sort(known, stops, lap).Select(need => need.Kind);
}
