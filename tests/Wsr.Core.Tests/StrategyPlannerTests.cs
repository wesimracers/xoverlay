using System.Diagnostics;
using Wsr.Core.Race;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class StrategyPlannerTests(ITestOutputHelper output)
{
    /// <summary>A GT3 stint: 30 laps per tank, 28 s of lane, 40 s for a full tank, 20 s for tyres.</summary>
    private static readonly StintProblem Race = new() { Laps = 80, Range = 29, Full = 30, Age = 1, Lane = 30, FillLap = 1.33f, FourTyres = 20, Fade = 0.08f, Weight = 0.05f, Warming = 0.6f };

    [Fact]
    public void Speed()
    {
        var planner = new StrategyPlanner();
        foreach (var (name, problem, counts) in new[] { ("80 laps counted 3", Race, 3), ("120 laps counted 5", Race with { Laps = 120 }, 5), ("400 laps free", Race with { Laps = 400 }, 0), ("80 laps wet or dry", Race with { OnMine = [0], OnOther = [5, 4, 3, 2, 1, 0, -1] }, 3) })
        {
            planner.Solve(problem, counts);
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 20; i++) planner.Solve(problem, counts, 3);
            output.WriteLine($"{name}: {clock.Elapsed.TotalMilliseconds / 20:F2} ms");
        }
    }
}
