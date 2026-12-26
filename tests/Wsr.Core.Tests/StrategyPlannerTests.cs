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

    /// <summary>Why one stop is dearer than two: the parts have to add up to the whole, or he explains it with a number that is not there.</summary>
    [Fact]
    public void What_a_plan_costs_is_the_sum_of_stops_old_tyres_and_weight()
    {
        var problem = new StintProblem { Laps = 60, Range = 18, Full = 25, Age = 7, Life = 14, NewLife = 30, Lane = 31, FillLap = 0.6f, FourTyres = 19, Fade = 0.03f, Weight = 0.035f, Warming = 1.5f };
        foreach (var stops in new Stop[][] { [new(18, 25, 0), new(43, 17, 0)], [new(12, 25, -1), new(30, 25, 0), new(50, 10, 0)], [new(0, 25, 0), new(20, 25, 0), new(40, 20, -1)] })
        {
            var (tyres, weight) = problem.OldTyresAndWeight(stops, problem.Laps);
            var (range, pits, lap) = (problem.Range, 0f, 0);
            foreach (var stop in stops)
            {
                (range, lap) = (range - (stop.After - lap), stop.After);
                (pits, range) = (pits + problem.StopCost(Math.Max(0, stop.Range - range), stop.Tyres >= 0), Math.Max(range, stop.Range));
            }
            Assert.Equal(problem.CostOf(stops, problem.Laps), pits + tyres + weight, 0.02f);
            Assert.True(tyres > 0 && weight > 0);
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
    public void In_a_race_of_a_whole_day_one_good_stint_follows_the_other_up_to_the_flag()
    {
        var problem = new StintProblem { Laps = 800, Range = 20, Full = 32, Age = 5, Lane = 30, FillLap = 1.3f, FourTyres = 20, Fade = 0.06f, Weight = 0.07f, Warming = 0.6f };
        var planner = new StrategyPlanner();
        planner.Solve(problem, 0);
        var stops = new Stop[64];
        var count = planner.Best(0, -1, problem.Laps, stops);
        // The best stint is a little shorter than the tank allows.
        var (laps, _) = problem.BestStint();
        Assert.InRange(laps, 24, 30);
        Assert.InRange(count, 780 / 32, 780 / 24);
        for (var i = 1; i < count; i++) Assert.InRange(stops[i].After - stops[i - 1].After, laps - 2, laps + 2);
        Assert.InRange(stops[count - 1].After + stops[count - 1].Range, 800, 802);
        // Three laps too early cost a share of a stop, not a whole one: how it fits at the end nobody knows today.
        var (cost, early) = (problem.CostOf(stops.AsSpan(0, count), 800), stops[0].After - 3);
        count = planner.Best(0, early, problem.Laps, stops);
        Assert.Equal(early, stops[0].After);
        Assert.InRange(problem.CostOf(stops.AsSpan(0, count), 800) - cost, 1, 20);
    }
}
