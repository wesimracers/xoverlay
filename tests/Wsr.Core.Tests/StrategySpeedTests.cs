using System.Diagnostics;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>He thinks once a lap on a thread of low priority. It takes 1 to 25 ms on a free machine; here only thinking that runs away is caught.</summary>
public sealed class StrategySpeedTests
{
    [Theory]
    [InlineData(34, 0, 90)]
    [InlineData(100, 0, 90)]
    [InlineData(100, 0.5f, 90)]     // three ways the race can go
    [InlineData(800, 0, 90)]
    [InlineData(800, 0, 20000)]     // a tank that never gets empty
    public void A_whole_race_with_sixty_cars_is_thought_through_in_a_moment(int laps, float rain, float tank)
    {
        var dice = new Random(3);
        var input = new StrategyInput
        {
            Lap = 5, Lengths = [new RaceLength(laps, 0.6f), new RaceLength(laps + 1, 0.3f), new RaceLength(laps + 2, 0.1f)], Pace = 107, Class = 3, ClassName = "GT3", Gone = 0.4f, Minutes = laps * 107 / 60f, Exit = 0.03f, GoalPossible = true,
            Fuel = new Supply(tank - 15, 3, tank, 0.5f, 0.05f, 100), TyreAge = 5, Fade = 0.06f, FadeKnown = true, Tyre = 'D', Rain = new RainAhead(rain, 10, 14),
            Crew = new PitTimes { LitresPerSecond = 2.25f, FourTyres = 20, TwoTyres = 10 }, Drive = 30, Late = 1.3f, LaneKnown = true,
            Cars = [.. Enumerable.Range(0, 60).Select(i => new StrategyCar(i, 1 + (i % 3), 40, dice.NextSingle(), 0.03f, 95 + (i % 3 * 6) + dice.NextSingle(), 0, 3 + (i % 25), 2, 6 + (i % 25), 60, i % 3 == 2 ? 60 - (i * 2) : float.NaN))],
        };
        var brain = new StrategyBrain();
        // Other tests run beside this one: one quick try is enough.
        var least = double.PositiveInfinity;
        for (var i = 0; i < 20 && least > 1000; i++)
        {
            var watch = Stopwatch.StartNew();
            Assert.NotNull(brain.Solve(input).Plan);
            least = Math.Min(least, watch.Elapsed.TotalMilliseconds);
        }
        Assert.InRange(least, 0, 1000);
    }
}
