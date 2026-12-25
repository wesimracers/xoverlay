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

    /// <summary>
    /// The first minutes after the start: two cars inside the same piece of the lap, and nobody knows a pace yet. The one in front was here a moment ago, not a lap ago.
    /// LMU says at every moment where the driver himself is, and of the others where they were up to a fifth of a second ago: in a recorded race that made 88 s of 0.1.
    /// </summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_car_right_in_front_is_never_half_a_lap_away(Sim sim)
    {
        var (race, simulator, frame) = Start(DemoScript.Busy with { Player = 45, Sim = sim });
        var (seen, wrong) = (0, new List<string>());
        simulator.RunUntil(300, sim == Sim.IRacing ? 0.1 : 0.05, frame, f =>
        {
            if (sim != Sim.IRacing) IsWhereHeIsNow(ref f.Cars[45]);
            race.Update(f, simulator.Info);
            if (race.Curves.Knows(race.Me) || !race.Session.Racing) return;
            foreach (var row in race.Relative.Ahead) Compare(row, simulator.TrueGap(race.Me, row.Car));
            foreach (var row in race.Relative.Behind) Compare(row, simulator.TrueGap(row.Car, race.Me));
        });
        Assert.True(seen > 5000, $"{seen}");
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {seen}: {string.Join(", ", wrong.Take(5))}");

        void IsWhereHeIsNow(ref CarSample me)
        {
            var laps = Math.Floor(simulator.Distance(45));
            (me.LapsCompleted, me.Lap, me.LapFraction, me.SeenAt) = (Math.Max(-1, (int)laps), (int)laps + 1, (float)(simulator.Distance(45) - laps), simulator.Time);
        }

        void Compare(in RelativeRow row, float truth)
        {
            // Without a reference lap nobody knows anything in the first moment after the green flag.
            if (!(MathF.Abs(row.Metres) < 100) || !(truth < 10) || (sim != Sim.IRacing && float.IsNaN(row.Interval))) return;
            seen++;
            if (!(MathF.Abs(MathF.Abs(row.Interval) - truth) < 2)) wrong.Add($"{row.Metres:F0} m {row.Interval:F1} s, really {truth:F1} s");
        }
    }

    /// <summary>LMU and rFactor 2 do not say how long a normal lap takes, and nobody has driven a whole one before our eyes yet.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Who_joins_in_the_middle_of_a_race_sees_rough_gaps_at_once(Sim sim)
    {
        var (race, simulator, frame) = Start(DemoScript.Busy with { Sim = sim });
        simulator.RunUntil(1200, 0.25, frame, _ => { });
        var errors = new List<float>();
        simulator.RunUntil(1240, 0.1, frame, f =>
        {
            race.Update(f, simulator.Info);
            if (simulator.Time < 1200.5) return;
            foreach (var row in race.Relative.Ahead)
            {
                if (f.Cars[row.Car].OnPitRoad || row.Interval > 8) continue;
                Assert.Equal(Trust.Estimated, row.Trust);
                if (simulator.Time > 1210) errors.Add(MathF.Abs(row.Interval - simulator.TrueGap(race.Me, row.Car)));
            }
            foreach (var row in race.Relative.Behind)
                if (!f.Cars[row.Car].OnPitRoad && row.Interval > -8 && simulator.Time > 1210) errors.Add(MathF.Abs(-row.Interval - simulator.TrueGap(row.Car, race.Me)));
        });
        errors.Sort();
        var (typical, bad) = (errors[errors.Count / 2], errors[errors.Count * 9 / 10]);
        Assert.True(errors.Count > 500 && typical < 0.3f && bad < 1.2f, $"{errors.Count} gaps, typical error {typical:F2} s, 1 in 10 worse than {bad:F2} s");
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
