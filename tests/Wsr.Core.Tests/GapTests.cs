using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class GapTests
{
    [Theory]
    [InlineData(1 / 60.0)]
    [InlineData(0.5)]
    public void Gaps_to_every_class_match_the_truth(double step)
    {
        var (errors, unknown) = Measure(DemoScript.Busy, from: 700, until: 1100, step);
        Assert.Equal(0, unknown);
        foreach (var (kind, values) in errors)
        {
            values.Sort();
            var typical = values[values.Count / 2];
            var bad = values[values.Count * 9 / 10];
            Assert.True(typical < 0.08f, $"{kind}: typical error {typical:F3} s");
            Assert.True(bad < 0.30f, $"{kind}: 1 in 10 is worse than {bad:F3} s");
        }
    }

    [Fact]
    public void Before_anybody_has_a_clean_lap_gaps_are_estimates_but_already_usable()
    {
        var (errors, _) = Measure(DemoScript.Busy, from: 170, until: 230, 0.1, onlyEstimates: true);
        foreach (var (kind, values) in errors)
        {
            values.Sort();
            Assert.True(values[values.Count / 2] < 0.6f, $"{kind}: typical error {values[values.Count / 2]:F3} s");
        }
    }

    [Fact]
    public void Cars_a_lap_away_are_marked_as_such()
    {
        var (race, simulator, frame) = Start(DemoScript.Busy);
        simulator.RunUntil(1500, 0.25, frame, f => race.Update(f, simulator.Info));
        var seen = false;
        foreach (var rows in new[] { race.Relative.Ahead.ToArray(), race.Relative.Behind.ToArray() })
            foreach (var row in rows)
            {
                var road = simulator.Distance(row.Car) - simulator.Distance(race.Me);
                Assert.Equal((int)Math.Round(road - (row.Metres / race.Track.Length)), row.LapsApart);
                seen |= row.LapsApart != 0;
            }
        Assert.True(seen);
    }

    private static (RaceState Race, RaceSimulator Simulator, Frame Frame) Start(DemoScript script) => (new RaceState(NoKnowledge.Instance), new RaceSimulator(script), new Frame());

    private static (Dictionary<string, List<float>> Errors, int Unknown) Measure(DemoScript script, double from, double until, double step, bool onlyEstimates = false)
    {
        var (race, simulator, frame) = Start(script);
        simulator.RunUntil(from, Math.Min(step, 0.25), frame, f => race.Update(f, simulator.Info));
        var errors = new Dictionary<string, List<float>> { ["same class"] = [], ["other class"] = [] };
        var unknown = 0;
        var next = from;
        simulator.RunUntil(until, step, frame, f =>
        {
            race.Update(f, simulator.Info);
            if (simulator.Time < next) return;
            next += 2;
            foreach (var row in race.Relative.Ahead)
            {
                if (f.Cars[row.Car].OnPitRoad || f.PlayerCar.OnPitRoad || row.Interval > 20) continue;
                if (row.Trust == Trust.Unknown) unknown++;
                if (onlyEstimates && row.Trust != Trust.Estimated) continue;
                errors[race.SameClass(race.Me, row.Car) ? "same class" : "other class"].Add(MathF.Abs(row.Interval - simulator.TrueGap(race.Me, row.Car)));
            }
            foreach (var row in race.Relative.Behind)
            {
                if (f.Cars[row.Car].OnPitRoad || f.PlayerCar.OnPitRoad || row.Interval < -20) continue;
                if (onlyEstimates && row.Trust != Trust.Estimated) continue;
                errors[race.SameClass(race.Me, row.Car) ? "same class" : "other class"].Add(MathF.Abs(-row.Interval - simulator.TrueGap(row.Car, race.Me)));
            }
        });
        return (errors, unknown);
    }
}
