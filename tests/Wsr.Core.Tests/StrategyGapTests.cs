using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>Will he catch him? Honest about how fast such forecasts lose their value.</summary>
public sealed class StrategyGapTests
{
    private static CatchForecast Of(float gap, float faster, float until = 30, bool changing = false) =>
        StrategyGap.Of(StrategyClass.Of("GT3"), gap, faster, 100, 10, until, changing, new StrategyRanges(new RaceState(NoKnowledge.Instance)), 10);

    [Fact]
    public void A_much_faster_car_is_there_when_the_gap_is_used_up_and_not_before()
    {
        // In a recorded race: 12 seconds, 3.4 seconds a lap. He was there after four laps.
        var forecast = Of(12.2f, 3.4f);
        Assert.InRange(forecast.Laps, 4, 5);
        Assert.InRange(forecast.Earliest, 3, forecast.Laps);
        Assert.InRange(forecast.Latest, forecast.Laps, 7);
        Assert.True(forecast.Chance > 0.95f && forecast.Expected < 0);
    }

    [Theory]
    [InlineData(10, 0.1f)]      // far too slow for that gap
    [InlineData(10, -0.5f)]     // he falls back
    [InlineData(4, 0.3f)]       // perhaps in three laps, perhaps never
    public void No_lap_is_named_that_nobody_can_know(float gap, float faster)
    {
        var forecast = Of(gap, faster);
        Assert.True(float.IsNaN(forecast.Laps));
        Assert.True(forecast.Low < forecast.Expected && forecast.Expected < forecast.High);
        Assert.InRange(forecast.Chance, 0, 0.5f);
    }

    [Fact]
    public void Contact_after_the_next_stop_is_none() => Assert.True(float.IsNaN(Of(12.2f, 3.4f, until: 3).Laps));

    [Fact]
    public void The_farther_ahead_and_the_more_the_track_changes_the_wider_the_range()
    {
        var (dry, changing) = (Of(5, 0.2f), Of(5, 0.2f, changing: true));
        Assert.True(changing.High - changing.Low > 1.5f * (dry.High - dry.Low));
        Assert.Equal(dry.Expected, changing.Expected);
    }

    [Fact]
    public void Ranges_get_wider_where_gaps_swing_more_and_are_remembered()
    {
        Assert.True(After(0.02f) > After(0.002f) + 0.2f);

        static float After(float noise)
        {
            var notes = new Notebook();
            var (race, simulator) = (new RaceState(notes), new RaceSimulator(DemoScript.Dry with { Noise = noise }));
            simulator.RunUntil(1700, 1, new Frame(), frame => race.Update(frame, simulator.Info));
            race.Keep();
            return JsonSerializer.Deserialize(notes.Pages[new KnowledgeKey("gap-ranges", Sim.IRacing)], StrategyJson.Default.RangeNote)!.Five;
        }
    }
}
