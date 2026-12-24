using System.Diagnostics;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class StrategySpeedTests(ITestOutputHelper output)
{
    [Fact]
    public void Speed()
    {
        var dice = new Random(3);
        StrategyCar[] cars = [.. Enumerable.Range(0, 60).Select(i => new StrategyCar(i, 1 + (i % 3), 40, dice.NextSingle(), 0.03f, 95 + (i % 3 * 6) + dice.NextSingle(), 0, 3 + (i % 25), 2, 60, i % 3 == 2 ? 60 - (i * 2) : float.NaN))];
        StrategyInput Of(int lap, int laps, float left) => new()
        {
            Lap = lap, Lengths = [new RaceLength(laps, 0.6f), new RaceLength(laps + 1, 0.3f), new RaceLength(laps + 2, 0.1f)], Pace = 107, Class = 3, ClassName = "GT3", Gone = 0.4f, Minutes = laps * 107 / 60f, Exit = 0.03f, GoalPossible = true,
            Fuel = new Supply((left * 3) + 0.5f, 3, 90, 0.5f, 0.05f, 100), TyreAge = 5, Fade = 0.06f, FadeKnown = true, Tyre = 'D', Crew = new PitTimes { LitresPerSecond = 2.25f, FourTyres = 20, TwoTyres = 10 }, Drive = 30, Late = 1.3f, LaneKnown = true, Cars = cars,
        };
        (string, StrategyInput)[] cases = [("1 hour", Of(5, 34, 25)), ("3 hours", Of(5, 100, 25)), ("3 hours, wet or dry", Of(5, 100, 25) with { Gain = 0.5f }), ("3 hours, rain ahead", Of(5, 100, 25) with { Rain = new RainAhead(0.5f, 10, 14) }), ("6 hours", Of(5, 200, 25)), ("24 hours", Of(5, 800, 25))];
        var brain = new StrategyBrain();
        foreach (var (name, input) in cases)
        {
            brain.Solve(input);
            var times = new List<double>();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 20; i++)
            {
                var watch = Stopwatch.StartNew();
                brain.Solve(input);
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            output.WriteLine($"TIME {name}: {times[10]:F1} ms in the middle, {times[^1]:F1} at most, {(GC.GetAllocatedBytesForCurrentThread() - before) / 20 / 1024} KB; {brain.Solve(input).Options.Count} options");
        }
    }
}
