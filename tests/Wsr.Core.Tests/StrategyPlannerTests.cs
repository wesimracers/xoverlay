using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>The search for the best stops against the slow but sure way: trying everything.</summary>
public sealed class StrategyPlannerTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void It_finds_what_trying_every_plan_finds(int seed)
    {
        var dice = new Random(seed);
        var problem = new StintProblem
        {
            Laps = 8, Range = dice.Next(0, 5), Full = dice.Next(4, 7), Age = dice.Next(2, 12), Life = 10, NewLife = 5,
            Lane = 15 + dice.Next(20), FillLap = 0.5f + dice.NextSingle(), FourTyres = 5 + dice.Next(20), Together = seed % 2 == 0,
            Fade = 0.2f * dice.NextSingle(), Weight = 0.1f * dice.NextSingle(), Warming = 1, OnOther = seed % 3 == 0 ? null : [.. Enumerable.Range(0, 8).Select(lap => 3f - lap)],
        };
        var planner = new StrategyPlanner();
        planner.Solve(problem, 3, shorter: 1);
        var found = new Stop[8];
        // One lap less can be asked for, too. What a kind of tyre costs lap by lap is then a lap off, so only without that question it is exact.
        foreach (var laps in (int[])[8, problem.OnOther is null ? 7 : 8])
            for (var count = 0; count <= 2; count++)
            {
                var stops = planner.Best(count, -1, laps, found);
                var best = Everything(problem, laps, count, []).DefaultIfEmpty(float.PositiveInfinity).Min();
                Assert.Equal(float.IsFinite(best), stops == count);
                if (stops == count) Assert.Equal(best, problem.CostOf(found.AsSpan(0, stops), laps), 0.01f);
            }
    }

    /// <summary>The costs of all plans with so many stops: every lap, every amount of fuel, every choice of tyres. A stop at which nothing is done is none.</summary>
    private static IEnumerable<float> Everything(StintProblem problem, int laps, int count, Stop[] stops)
    {
        if (count == 0)
        {
            if (problem.CostOf(stops, laps) is var cost && float.IsFinite(cost)) yield return cost;
            yield break;
        }
        for (var lap = stops.Length == 0 ? 0 : stops[^1].After + 1; lap < laps; lap++)
        {
            var left = stops.Length == 0 ? problem.Range - lap : stops[^1].Range - (lap - stops[^1].After);
            if (left < 0) yield break;
            for (var range = Math.Max(1, left); range <= problem.Full; range++)
                for (var tyres = range > left ? -1 : 0; tyres <= (problem.OnOther is null ? 0 : 1); tyres++)
                    foreach (var cost in Everything(problem, laps, count - 1, [.. stops, new Stop(lap, range, tyres)])) yield return cost;
        }
    }

    [Fact]
    public void In_a_race_of_a_whole_day_it_plans_as_far_as_anybody_can_see()
    {
        var problem = new StintProblem { Laps = 800, Range = 20, Full = 32, Age = 5, Lane = 30, FillLap = 1.3f, FourTyres = 20, Fade = 0.06f, Weight = 0.07f, Warming = 0.6f };
        var planner = new StrategyPlanner();
        planner.Solve(problem, 0);
        var stops = new Stop[64];
        var count = planner.Best(0, -1, problem.Laps, stops);
        Assert.InRange(count, 9, 12);
        Assert.All(stops[..(count - 1)], stop => Assert.InRange(stop.Range, 25, 32));
        Assert.True(float.IsFinite(problem.CostOf(stops.AsSpan(0, count), 300)));
    }
}
