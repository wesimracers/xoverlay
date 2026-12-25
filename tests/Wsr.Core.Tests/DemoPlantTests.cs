using Wsr.Core.Demo;
using Wsr.Core.Model;

namespace Wsr.Core.Tests;

/// <summary>Other tests believe what the simulator says about planted things. Here it is measured.</summary>
public sealed class DemoPlantTests
{
    private static DemoScript Alone(DemoClass type, params Plant[] plants) => DemoScript.Dry with { Field = [(type, 1)], Player = 0, Noise = 0, Plants = plants };

    private static RaceSimulator Play(DemoScript script, double until, Action<RaceSimulator, Frame>? each = null, double step = 0.1)
    {
        var race = new RaceSimulator(script);
        race.RunUntil(until, step, new Frame(), frame => each?.Invoke(race, frame));
        return race;
    }

    /// <summary>Session time at which a car passed a point of the race, in laps.</summary>
    private static double At(DemoScript script, int car, double distance)
    {
        double before = 0, since = 0, at = double.NaN;
        var race = new RaceSimulator(script);
        var frame = new Frame();
        while (double.IsNaN(at))
        {
            race.Step(0.1, frame);
            if (race.Distance(car) >= distance) at = since + ((race.Time - since) * (distance - before) / (race.Distance(car) - before));
            (before, since) = (race.Distance(car), race.Time);
        }
        return at;
    }

    [Fact]
    public void Plants_that_never_come_true_leave_the_race_as_it_was()
    {
        var one = Play(DemoScript.Dry, 400);
        var two = Play(DemoScript.Dry with { Plants = [new(PlantKind.OffTrack, 0, 1000, -1, 0.4f, Strength: 0), new(PlantKind.SlowPlace, 2000, 3000, -1, 0.1f, 0.1f, 0.5f)] }, 400);
        Assert.All(Enumerable.Range(0, one.CarCount), car => Assert.Equal(one.Distance(car), two.Distance(car)));
        Assert.Empty(two.Happened);
    }

    [Fact]
    public void A_slow_stretch_takes_exactly_the_planted_share_longer()
    {
        var (dry, wet) = (Alone(DemoScript.Gt3), Alone(DemoScript.Gt3, new Plant(PlantKind.SlowPlace, 0, 9999, -1, 0.4f, 0.1f, 0.12f)));
        var normal = At(dry, 0, 3.5) - At(dry, 0, 3.4);
        Assert.Equal(1.12, (At(wet, 0, 3.5) - At(wet, 0, 3.4)) / normal, 0.003);
        Assert.Equal(1, (At(wet, 0, 3.7) - At(wet, 0, 3.6)) / (At(dry, 0, 3.7) - At(dry, 0, 3.6)), 0.003);
        Assert.Equal(normal * 0.12, Play(wet, 1).PerLap(0, wet.Plants[0]).Seconds, 0.03);
    }

    /// <summary>One habit in one corner: the pedals show it where it is planted, it costs what the truth says, and the rest of the lap stays as it was.</summary>
    [Theory]
    [InlineData(PlantKind.BrakesEarly, 20)]
    [InlineData(PlantKind.SlowInside, 0.1f)]
    [InlineData(PlantKind.Lifts, 150)]
    public void A_habit_in_one_corner_is_seen_there_and_nowhere_else(PlantKind kind, float strength)
    {
        // The corner at 34% of the lap, behind a long straight.
        const float before = 0.29f, behind = 0.42f;
        var plant = new Plant(kind, 0, 9999, 0, before, 0.02f, strength);
        var (normal, faulty) = (Alone(DemoScript.Gt3), Alone(DemoScript.Gt3, plant));
        var (truth, best) = (Drive(normal), Drive(faulty));
        var lost = At(faulty, 0, 1 + behind) - At(faulty, 0, 1.25) - (At(normal, 0, 1 + behind) - At(normal, 0, 1.25));
        Assert.InRange(lost, 0.1, 1.2);
        Assert.Equal(Play(faulty, 1).PerLap(0, plant).Seconds, At(faulty, 0, 2) - At(faulty, 0, 1) - (At(normal, 0, 2) - At(normal, 0, 1)), 0.05);
        Assert.Equal(At(normal, 0, 1.95) - At(normal, 0, 1.45), At(faulty, 0, 1.95) - At(faulty, 0, 1.45), 0.01);
        if (kind == PlantKind.BrakesEarly) Assert.Equal(strength, truth.Brakes - best.Brakes, 5f);
        if (kind == PlantKind.SlowInside) Assert.Equal(1 - strength, best.Slowest / truth.Slowest, 0.01f);
        if (kind == PlantKind.Lifts) Assert.True(best.Brakes > truth.Brakes && best.Rolls > 0.8f, $"{best} {truth}");

        // Metres where he brakes for it, m/s at the slowest place, and seconds with both feet up.
        static (float Brakes, float Slowest, float Rolls) Drive(DemoScript script)
        {
            var (brakes, slowest, rolls) = (float.NaN, float.MaxValue, 0f);
            Play(script, script.Formation + 220, (race, frame) =>
            {
                if (race.Distance(0) is < 1.25 or > 1 + behind) return;
                if (float.IsNaN(brakes) && frame.Player.Brake > 0.1f) brakes = frame.Cars[0].LapFraction * race.Track.Length;
                slowest = Math.Min(slowest, frame.Player.Speed);
                if (frame.Player is { Brake: 0, Throttle: 0 }) rolls += 0.02f;
            }, 0.02);
            return (brakes, slowest, rolls);
        }
    }

    [Theory]
    [InlineData(50)]
    [InlineData(150)]
    public void Lifting_costs_the_time_and_saves_the_fuel_that_the_truth_says(float metres)
    {
        var plant = new Plant(PlantKind.Lifts, 0, 9999, 0, Strength: metres);
        var (normal, saving) = (Alone(DemoScript.Gtp), Alone(DemoScript.Gtp, plant));
        var truth = Play(saving, 1).PerLap(0, plant);
        Assert.Equal(truth.Seconds, At(saving, 0, 2) - At(saving, 0, 1) - (At(normal, 0, 2) - At(normal, 0, 1)), 0.03);
        Assert.InRange(truth.Seconds, metres * 0.003, metres * 0.02);
        var (rolling, braking) = (0, 0);
        double Fuel(DemoScript script) => Play(script, At(script, 0, 1)).Fuel(0) - Play(script, At(script, 0, 2)).Fuel(0);
        Assert.Equal(truth.Litres, Fuel(normal) - Fuel(saving), 0.02);
        Play(saving, 300, (_, frame) =>
        {
            if (frame.Player is { Throttle: 0, Brake: 0, Speed: > 40 }) rolling++;
            if (frame.Player.Brake > 0.5f) braking++;
        });
        Assert.True(rolling > 50 && braking > 50, $"{rolling} readings rolling, {braking} braking");
    }

    [Fact]
    public void Damage_takes_the_planted_speed_at_the_fastest_place()
    {
        float Fastest(DemoScript script)
        {
            var top = 0f;
            Play(script, 300, (_, frame) => top = Math.Max(top, frame.Player.Speed));
            return top;
        }
        Assert.Equal(1, Fastest(Alone(DemoScript.Gt3)) - Fastest(Alone(DemoScript.Gt3, new Plant(PlantKind.LostTopSpeed, 0, 9999, 0, Strength: 1))), 0.05);
    }

    [Fact]
    public void A_pass_costs_both_cars_what_the_list_says_and_nothing_without_a_list()
    {
        var free = DemoScript.Dry with { Field = [(DemoScript.Gtp, 1), (DemoScript.Gt3, 1)], Player = 1, Noise = 0 };
        var dear = free with { PassCost = [.. Enumerable.Range(0, 20).Select(place => place * 0.05f)] };
        var race = Play(dear, 1500);
        Assert.Empty(Play(free, 1500).Passes);
        Assert.True(race.Passes.Count >= 2);
        Assert.All(race.Passes, pass => Assert.Equal((0, 1, (int)(pass.Place * 20) * 0.05f), (pass.Faster, pass.Slower, pass.CostSlower)));
        var laps = race.LapsCompleted(1);
        Assert.Equal(race.Passes.Sum(pass => pass.CostSlower), At(dear, 1, laps) - At(free, 1, laps), 0.05);
        laps = race.LapsCompleted(0);
        Assert.Equal(race.Passes.Sum(pass => pass.CostFaster), At(dear, 0, laps) - At(free, 0, laps), 0.05);
    }

    [Fact]
    public void Cars_leave_the_track_at_the_planted_place_and_the_frames_show_it()
    {
        var seen = new List<float>();
        var script = DemoScript.Dry with { Field = [(DemoScript.Gt3, 6)], Player = 0, Plants = [new(PlantKind.OffTrack, 200, 900, -1, 0.34f, Strength: 0.4f)] };
        var race = Play(script, 1000, (_, frame) => seen.AddRange(frame.Cars.Where(car => car.Spot == TrackSpot.OffTrack).Select(car => car.LapFraction)));
        Assert.InRange(race.Happened.Count, 5, 30);
        Assert.All(seen, place => Assert.InRange(place, 0.34f, 0.37f));
    }

    [Fact]
    public void After_a_late_launch_the_car_stands_in_its_box_without_work()
    {
        var script = Alone(DemoScript.Gtp, new Plant(PlantKind.LateLaunch, 0, 9999, 0, Strength: 8)) with { FuelAtStart = 0.3f };
        var (idle, filling) = (0.0, new List<float>());
        var race = Play(script, 1400, (truth, frame) =>
        {
            if (!frame.Player.InPitStall) return;
            Assert.Equal(TrackSpot.PitStall, frame.PlayerCar.Spot);
            if (frame.Player.PitServiceActive) filling.Add(frame.Player.FuelLitres);
            else idle += 0.1;
            if (!frame.Player.PitServiceActive) Assert.Equal(truth.Fuel(0), filling[^1], 0.25);
        });
        Assert.Equal(8, idle, 0.21);
        Assert.True(filling.Zip(filling.Skip(1)).All(pair => pair.Second >= pair.First && pair.Second - pair.First < 0.3f), "the tank does not fill evenly");
        Assert.Single(race.Happened);
    }

    [Fact]
    public void A_slow_approach_loses_the_planted_seconds_in_the_lane()
    {
        double Lane(params Plant[] plants)
        {
            var seconds = 0.0;
            Play(Alone(DemoScript.Gtp, plants) with { FuelAtStart = 0.3f }, 1200, (_, frame) => seconds += frame.PlayerCar.OnPitRoad && !frame.Player.InPitStall ? 0.1 : 0);
            return seconds;
        }
        Assert.Equal(8, Lane(new Plant(PlantKind.SlowApproach, 0, 9999, 0, Strength: 8)) - Lane(), 0.3);
    }

    [Fact]
    public void A_repair_flag_stays_until_the_repair_is_done_after_the_other_work()
    {
        var (flagged, repairing) = (0.0, 0.0);
        var race = Play(Alone(DemoScript.Gtp, new Plant(PlantKind.RepairFlag, 300, 500, 0, Strength: 25)), 1000, (_, frame) =>
        {
            Assert.Equal((frame.PlayerCar.Flags & CarFlags.Repair) != 0, frame.Player.RepairNeeded);
            if (frame.Player.RepairNeeded) flagged = frame.SessionTime;
            if (frame.Player.InPitStall && !frame.Player.PitServiceActive) repairing += 0.1;
        });
        var done = Assert.Single(race.Happened);
        Assert.InRange(done.At, 525, 700);
        Assert.Equal(done.At, flagged, 0.11);
        Assert.Equal(25, repairing, 0.21);
    }

    [Theory]
    [InlineData(Sim.IRacing, 0)]
    [InlineData(Sim.LeMansUltimate, 2)]
    public void A_drive_through_is_served_without_a_stop_and_only_lmu_says_why(Sim sim, int reports)
    {
        var told = new List<GameReport>();
        var (flag, stood) = (0, false);
        var script = Alone(DemoScript.Gt3, new Plant(PlantKind.Penalty, 300, 450, 0, (float)PenaltyReason.PitSpeeding)) with { Sim = sim };
        var race = Play(script, 900, (_, frame) =>
        {
            told.AddRange(frame.Reports[..frame.ReportCount]);
            if ((frame.PlayerCar.Flags & CarFlags.Black) != 0) flag++;
            stood |= frame.Player.InPitStall;
        });
        Assert.False(stood);
        Assert.Equal(0, race.Stops(0));
        Assert.True(Assert.Single(race.Happened).At is > 450 and < 700);
        Assert.InRange(flag, 1500, 4000);
        Assert.Equal(reports, told.Count);
        if (reports == 0) return;
        Assert.Equal((GameReportKind.PenaltyGiven, PenaltyKind.DriveThrough, PenaltyReason.PitSpeeding), (told[0].Kind, told[0].Penalty, told[0].Reason));
        Assert.Equal(GameReportKind.PenaltyServed, told[1].Kind);
    }

    [Fact]
    public void Two_cars_can_change_early_and_the_true_crossing_is_known()
    {
        var script = DemoScript.Drying with { Field = [(DemoScript.Gt3, 5)], Player = 0, Plants = [new(PlantKind.ChangesTyres, 1000, 3600, 2), new(PlantKind.ChangesTyres, 1000, 3600, 3)] };
        var race = Play(script, 1290);
        Assert.Equal([TyreKind.Wet, TyreKind.Wet, TyreKind.Dry, TyreKind.Dry, TyreKind.Wet], Enumerable.Range(0, 5).Select(race.Tyre));
        Assert.Equal(1300, race.FasterFrom(TyreKind.Dry));
        Assert.True(double.IsNaN(race.FasterFrom(TyreKind.Wet)));
        Assert.True(race.LapTime(2) > race.LapTime(1));             // still too wet for them
        race.RunUntil(1310, 0.1, new Frame(), _ => { });
        Assert.True(race.LapTime(2) < race.LapTime(1));
        Assert.Equal(1950, new RaceSimulator(DemoScript.RainBegins).FasterFrom(TyreKind.Wet));
    }

    [Fact]
    public void When_the_rain_begins_everybody_ends_on_wet_tyres()
    {
        var race = Play(DemoScript.RainBegins, 1500, step: 0.25);
        Assert.All(Enumerable.Range(0, race.CarCount), car => Assert.Equal(TyreKind.Dry, race.Tyre(car)));
        race.RunUntil(2600, 0.25, new Frame(), _ => { });
        Assert.All(Enumerable.Range(0, race.CarCount), car => Assert.Equal(TyreKind.Wet, race.Tyre(car)));
    }

    [Fact]
    public void A_car_that_shows_the_wrong_tyre_is_no_slower_for_it()
    {
        var script = Alone(DemoScript.Gt3, new Plant(PlantKind.ShowsWrongTyre, 200, 9999, 0));
        var shown = new HashSet<(bool Later, char Tyre)>();
        var race = Play(script, 400, (_, frame) => shown.Add((frame.SessionTime >= 200, frame.PlayerCar.Tyre)));
        Assert.Equal(TyreKind.Dry, race.Tyre(0));
        Assert.Equal([(false, 'D'), (true, 'W')], shown);
        Assert.Equal(Play(Alone(DemoScript.Gt3), 400).Distance(0), race.Distance(0));
    }

    [Fact]
    public void A_setting_stands_at_the_planted_value_and_goes_back()
    {
        var seen = new List<float>();
        Play(Alone(DemoScript.Gtp, new Plant(PlantKind.Control, 100, 200, 0, (float)InCarControl.TractionControl, Strength: 7)), 300, (_, frame) =>
        {
            if (seen.Count == 0 || seen[^1] != frame.Player.Control(InCarControl.TractionControl)) seen.Add(frame.Player.Control(InCarControl.TractionControl));
        });
        Assert.Equal([4, 7, 4], seen);
    }

    [Fact]
    public void A_replay_hides_the_own_car_while_the_race_goes_on()
    {
        var race = Play(DemoScript.Dry, 100);
        var frame = new Frame();
        race.ReplayTime = 42;
        race.Step(0.1, frame);
        Assert.Equal((42, 0, DemoScript.Dry.Player), (frame.ReplayTime, frame.ReplaySession, frame.WatchedCar));
        Assert.True(frame.Player.InReplay && !frame.Player.Driving && float.IsNaN(frame.Player.FuelLitres) && frame.SessionTime > 100);
        race.ReplayTime = double.NaN;
        race.Step(0.1, frame);
        Assert.True(frame.Player.Driving && double.IsNaN(frame.ReplayTime));
    }
}
