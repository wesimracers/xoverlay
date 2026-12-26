using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>A lap of 5000 metres, so 0.02 are 100 metres.</summary>
public sealed class TurnZonesTests
{
    private const float Length = 5000;

    private static Corner Turn(int number, float brakes, float apex, float exit, bool slows = true) =>
        new() { Number = number, Official = number, BrakingStart = brakes / Length, Entry = ((brakes + apex) / 2) / Length, Apex = apex / Length, Exit = LapPlace.Within(exit / Length), Slows = slows };

    private static int At(float metres, params Corner[] corners) => TurnZones.TurnAt(TurnZones.Of(corners, Length, corner => corner.Official), LapPlace.Within(metres / Length));

    [Theory]
    [InlineData(1915, 0)]
    [InlineData(1925, 1)]
    [InlineData(2100, 1)]
    [InlineData(2295, 1)]
    [InlineData(2305, 0)]
    public void Just_before_and_just_after_a_turn_count_for_it(float metres, int turn) => Assert.Equal(turn, At(metres, Turn(1, 2000, 2100, 2200), Turn(2, 4000, 4100, 4200)));

    /// <summary>90 metres between two turns: half of them each, in the proportion of what counts before and after.</summary>
    [Theory]
    [InlineData(2245, 1)]
    [InlineData(2255, 2)]
    public void A_short_straight_is_shared(float metres, int turn) => Assert.Equal(turn, At(metres, Turn(1, 2000, 2100, 2200), Turn(2, 2290, 2350, 2450)));

    /// <summary>Corner after corner: he brakes for the second one while he is still leaving the first. From there on it is the second one's.</summary>
    [Theory]
    [InlineData(2140, 1)]
    [InlineData(2160, 2)]
    [InlineData(2245, 2)]
    public void In_an_s_the_border_is_where_he_brakes_for_the_next_one(float metres, int turn) => Assert.Equal(turn, At(metres, Turn(1, 2000, 2100, 2300), Turn(2, 2150, 2240, 2400)));

    [Theory]
    [InlineData(2165, 1)]
    [InlineData(2175, 2)]
    public void Where_he_neither_brakes_nor_lifts_the_border_lies_half_way(float metres, int turn) => Assert.Equal(turn, At(metres, Turn(1, 2000, 2100, 2300), Turn(2, 2150, 2240, 2400, slows: false)));

    /// <summary>His braking point for the second turn can lie before the slowest point of the first.</summary>
    [Fact]
    public void Whoever_brakes_once_for_two_turns_has_both()
    {
        var corners = new[] { Turn(1, 2000, 2100, 2300), Turn(2, 2050, 2240, 2400) };
        Assert.Equal((1, 1, 2, 2), (At(2100, corners), At(2165, corners), At(2175, corners), At(2400, corners)));
    }

    [Fact]
    public void A_turn_at_the_line_goes_over_it()
    {
        var corners = new[] { Turn(1, 1000, 1100, 1200), Turn(2, 4900, 4980, 5060) };
        Assert.Equal((2, 2, 2, 0), (At(4850, corners), At(4999, corners), At(100, corners), At(300, corners)));
    }

    [Fact]
    public void Two_halves_of_one_turn_are_one_piece()
    {
        var zones = TurnZones.Of([Turn(1, 1000, 1100, 1150), Turn(2, 2000, 2050, 2100), Turn(2, 2150, 2200, 2300) with { Number = 3 }, Turn(3, 4000, 4100, 4200)], Length, corner => corner.Official);
        Assert.Equal([1, 2, 3], zones.Select(zone => zone.Turn));
        Assert.Equal(2, TurnZones.TurnAt(zones, 2125 / Length));
    }

    [Fact]
    public void No_metre_counts_for_two_turns_and_every_slowest_point_for_its_own()
    {
        var random = new Random(4);
        for (var track = 0; track < 300; track++)
        {
            var corners = new List<Corner>();
            var (count, at) = (random.Next(1, 25), random.Next(0, 200) + 100f);
            for (var i = 0; i < count && at < Length - 60; i++)
            {
                corners.Add(Turn(i + 1, at - random.Next(5, 160), at, at + random.Next(5, 220), random.Next(4) > 0) with { BrakingStart = LapPlace.Within((at - random.Next(5, 160)) / Length) });
                at += random.Next(30, 700);
            }
            var zones = TurnZones.Of(corners, Length, corner => corner.Official);
            Assert.All(corners, corner => Assert.Equal(corner.Official, TurnZones.TurnAt(zones, corner.Apex)));
            for (var metres = 0; metres < Length; metres += 7) Assert.True(zones.Count(zone => zone.Holds(metres / Length)) <= 1, $"track {track}, {metres} m");
        }
    }

    [Fact]
    public void Without_corners_everything_is_a_straight() => Assert.Equal((0, 0), (At(100), TurnZones.TurnBefore([], 0.5f)));

    [Fact]
    public void A_straight_has_the_name_of_the_turn_before_it()
    {
        var zones = TurnZones.Of([Turn(1, 1000, 1100, 1200), Turn(2, 3000, 3100, 3200)], Length, corner => corner.Official);
        Assert.Equal((1, 2, 2), (TurnZones.TurnBefore(zones, 0.4f), TurnZones.TurnBefore(zones, 0.8f), TurnZones.TurnBefore(zones, 0.05f)));
    }
}
