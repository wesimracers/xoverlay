using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The driver's own stop, second by second.</summary>
public sealed class CockpitStopTests
{
    // ---- invented races with a known truth ----

    /// <summary>Short laps and little fuel: everybody stops after about three minutes. Only what the driver sees on his way through the lane is kept.</summary>
    private static (List<(double At, OwnStop Stop)> Seen, RaceState Race, RaceSimulator Truth) Drive(params Plant[] plants)
    {
        var simulator = new RaceSimulator(new DemoScript { Track = SmallTracks.LittlePark(), Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 4)], Player = 2, FuelAtStart = 0.22f, Formation = 10, Plants = plants });
        var (race, frame, seen) = (new RaceState(NoKnowledge.Instance), new Frame(), new List<(double, OwnStop)>());
        simulator.RunUntil(600, 0.05, frame, _ =>
        {
            if (simulator.PitVisits(2).Count > 0 && race.Pits[2].Stops.Length > 0) return;
            race.Update(frame, simulator.Info);
            if (race.Pits.Mine.Step != StopStep.None) seen.Add((simulator.Time, race.Pits.Mine));
        });
        Assert.Single(race.Pits[2].Stops.ToArray());
        return (seen, race, simulator);
    }

    private static StopStep[] StepsOf(IEnumerable<(double At, OwnStop Stop)> seen)
    {
        var steps = new List<StopStep>();
        foreach (var (_, stop) in seen)
            if (steps.Count == 0 || steps[^1] != stop.Step) steps.Add(stop.Step);
        return [.. steps];
    }

    private static Plant All(PlantKind kind, float strength, float until = 9999) => new(kind, 0, until, 2, Strength: strength);

    [Fact]
    public void The_metres_run_down_and_end_where_the_car_stands()
    {
        var (seen, race, truth) = Drive();
        Assert.Equal([StopStep.In, StopStep.Work, StopStep.Out], StepsOf(seen));
        var way = seen.Where(moment => moment.Stop.Step == StopStep.In).ToList();
        // From the pit entry to the box: 4.5% of a lap of 1500 metres.
        Assert.InRange(way[0].Stop.ToBox, 60, 68);
        Assert.InRange(way[^1].Stop.ToBox, 0, 4);
        Assert.All(way.Zip(way.Skip(1)), pair => Assert.True(pair.Second.Stop.ToBox < pair.First.Stop.ToBox));
        // At 22 m/s and 6 m/s2 he has to brake 40 metres before it.
        Assert.Equal((way[0].Stop.ToBox - 40.3) / 22, way[0].Stop.ToBrake, 0.1);
        Assert.Equal(truth.PitVisits(2)[0].Reached, seen.First(moment => moment.Stop.Step == StopStep.Work).At, 0.2);
        Assert.InRange(race.Pits.Lost.Total, 0, 1);
    }

    [Fact]
    public void Go_comes_with_the_end_of_the_work_and_waiting_is_counted()
    {
        var (seen, race, truth) = Drive(All(PlantKind.LateLaunch, 8));
        Assert.Equal([StopStep.In, StopStep.Work, StopStep.Go, StopStep.Out], StepsOf(seen));
        var done = truth.Happened.First(happened => happened is { Kind: PlantKind.LateLaunch, Car: 2 }).At;
        Assert.InRange(seen.First(moment => moment.Stop.Step == StopStep.Go).At, done, done + 0.2);
        Assert.InRange(race.Pits.Lost.Wait, 7, 9);
        Assert.InRange(race.Pits.Lost.Approach + race.Pits.Lost.Exit, 0, 1);
    }

    [Fact]
    public void Creeping_to_the_box_is_not_mistaken_for_waiting()
    {
        var lost = Drive(All(PlantKind.SlowApproach, 8)).Race.Pits.Lost;
        // A second of it is what stopping costs everybody.
        Assert.InRange(lost.Approach, 6, 8.5);
        Assert.InRange(lost.Wait, 0, 1);
        Assert.InRange(lost.Exit, 0, 1.5);
    }

    [Fact]
    public void Nobody_is_sent_away_before_a_repair_that_must_be_done()
    {
        var (seen, race, truth) = Drive(All(PlantKind.RepairFlag, 20) with { From = 60 }, All(PlantKind.LateLaunch, 3));
        var repaired = truth.Happened.First(happened => happened.Kind == PlantKind.RepairFlag).At;
        Assert.All(seen, moment => Assert.True(moment.Stop.Step != StopStep.Go || moment.At >= repaired));
        Assert.Contains(seen, moment => moment.Stop is { Step: StopStep.Work, WorkLeft: > 5 and < 20 });
        Assert.True(float.IsNaN(race.Pits.Lost.Total));
    }

    [Fact]
    public void A_penalty_is_no_stop_to_learn_from()
    {
        var (seen, race, _) = Drive(All(PlantKind.Penalty, 10, until: 60) with { From = 40 });
        Assert.True(float.IsNaN(race.Pits.Lost.Total));
        Assert.DoesNotContain(seen, moment => moment.Stop.Step is StopStep.Work or StopStep.Go);
    }

    // ---- the crew of iRacing, step by step ----

    /// <summary>The player alone, with a hand on everything the game says about his stop. He sees the stop as it was one picture ago.</summary>
    private sealed class Crew
    {
        public readonly LapsStage Stage;
        public readonly List<OwnStop> Seen = [];
        public PitService Wishes = PitService.Fuel | PitService.AllTyres;
        public PitStallStatus Status;
        public float Fuel = 30, Optional = float.NaN, Lane = 1;

        public Crew(string series = "IMSA", SessionKind kind = SessionKind.Race, float box = 0.02f)
        {
            Stage = LapsStage.Started(1, kind: kind);
            Stage.Info = Stage.Info with { Rules = new EventRules { SeriesTag = series }, PlayerCar = new PlayerCarInfo { TankLitres = 100 }, Track = Stage.Info.Track with { PitStallFraction = box } };
            Stage.Known = KnownFacts.PitRequest;
            Stage.Cockpit = player =>
            {
                Seen.Add(Stage.Race.Pits.Mine);
                var car = Stage.Cars[0];
                player.Speed = car.Stands ? 0 : (float)(LapsStage.Length / car.LapTime / car.Slower) * (car.OnPitRoad ? Lane : 1);
                (player.PitRequest, player.PitFuelRequest, player.FuelLitres, player.OptionalRepairSeconds) = (Wishes, 40, Fuel, Optional);
                (player.PitServiceActive, player.InPitStall, player.StallStatus) = (car.Stands && Status < PitStallStatus.Complete, car.Stands, Status);
            };
        }

        public OwnStop Now => Stage.Race.Pits.Mine;

        /// <summary>What the panel says about it.</summary>
        public string Panel()
        {
            Stage.Run(0.3);
            var panel = new NowOverlay();
            return CockpitStage.TextsOf(CockpitStage.Draw(new OverlayContext(Stage.Race), panel, CockpitStage.Dress(panel, Stage.Info), new DisplayList()));
        }

        public void DriveIn()
        {
            Stage.RunTo(Math.Floor(Stage.Cars[0].Distance) + 0.95);
            (Stage.Cars[0].Spot, Stage.Cars[0].OnPitRoad, Stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
            Stage.RunTo(Math.Floor(Stage.Cars[0].Distance) + 1.02);
        }

        public void Stand(double seconds)
        {
            (Stage.Cars[0].Stands, Stage.Cars[0].Spot) = (true, TrackSpot.PitStall);
            Stage.Run(seconds);
        }

        public void DriveOut()
        {
            (Stage.Cars[0].Stands, Stage.Cars[0].Spot) = (false, TrackSpot.PitLane);
            Stage.RunTo(Math.Floor(Stage.Cars[0].Distance) + 0.05);
            (Stage.Cars[0].Spot, Stage.Cars[0].OnPitRoad, Stage.Cars[0].Slower) = (TrackSpot.OnTrack, false, 1);
            Stage.Run(3);
        }
    }

    [Theory]
    [InlineData("IMSA", 20)]    // four tyres need longer than 40 of 100 litres
    [InlineData("", 36)]        // one after the other
    [InlineData("NEC", 48)]     // both at once, but a full tank takes two minutes
    [InlineData("DTM", 16)]     // tyres in seven seconds
    public void What_is_left_to_do_follows_the_rules_of_the_series(string series, double seconds) => Assert.Equal(seconds, WorkBegun(new Crew(series)).WorkLeft, 0.1);

    /// <summary>No TCR car has the name of its class in that of its folder: the strategist knew its slow crew, and the countdown in the box did not.</summary>
    [Fact]
    public void A_touring_car_is_counted_down_with_the_crew_of_its_class()
    {
        var crew = new Crew("");
        crew.Stage.Info = crew.Stage.Info with { Drivers = [crew.Stage.Info.Drivers[0]! with { ClassName = "TCR", CarPath = "audirs3lms" }] };
        // 40 of 100 litres in 19 seconds, and then four tyres in 40.
        Assert.Equal(59.2, WorkBegun(crew).WorkLeft, 0.1);
    }

    /// <summary>40 litres take 16 of the 40 seconds for a whole tank, also where only half of it is allowed.</summary>
    [Fact]
    public void Where_half_a_tank_is_allowed_the_countdown_is_no_longer_than_elsewhere()
    {
        var crew = new Crew("") { Wishes = PitService.Fuel, Fuel = 5 };
        crew.Stage.Info = crew.Stage.Info with { PlayerCar = new PlayerCarInfo { TankLitres = 50, WholeTankLitres = 100 } };
        Assert.Equal(16, WorkBegun(crew).WorkLeft, 0.1);
    }

    /// <summary>He has come in and the crew has just begun.</summary>
    private static OwnStop WorkBegun(Crew crew)
    {
        crew.Stage.RunTo(1.5);
        crew.DriveIn();
        crew.Stand(0.3);
        Assert.Equal(StopStep.Work, crew.Now.Step);
        return crew.Now;
    }

    /// <summary>Some cars are filled more slowly than others, and a league can choose the time: what the tank shows is always right.</summary>
    [Fact]
    public void How_fast_the_fuel_runs_in_is_seen_on_the_tank()
    {
        var crew = new Crew { Wishes = PitService.Fuel };
        Assert.Equal(16, WorkBegun(crew).WorkLeft, 0.1);
        // 40 litres at 1.25 a second.
        for (var i = 0; i < 40; i++)
        {
            crew.Fuel += 0.125f;
            crew.Stand(0.1);
        }
        Assert.Equal(28, crew.Now.WorkLeft, 0.5);
        for (var i = 0; i < 280; i++)
        {
            crew.Fuel += 0.125f;
            crew.Stand(0.1);
        }
        (crew.Wishes, crew.Status) = (PitService.None, PitStallStatus.Complete);
        crew.Stand(1);
        crew.DriveOut();
        // The next time he knows it from the start.
        (crew.Wishes, crew.Status, crew.Fuel) = (PitService.Fuel, PitStallStatus.None, 30);
        crew.Stage.Run(20);
        crew.DriveIn();
        crew.Stand(0.3);
        Assert.Equal(32, crew.Now.WorkLeft, 0.5);
    }

    [Theory]
    [InlineData("IMSA", 12.1)]
    [InlineData("", 20.1)]
    public void What_is_done_is_not_counted_again(string series, double seconds)
    {
        var crew = new Crew(series);
        WorkBegun(crew);
        // Eight seconds later the fuel has run in all the time and the crew is at the first pair of tyres.
        crew.Wishes &= ~(PitService.LeftFront | PitService.RightFront);
        for (var i = 0; i < 80; i++)
        {
            crew.Fuel += 0.25f;
            crew.Stand(0.1);
        }
        Assert.Equal(seconds, crew.Now.WorkLeft, 0.2);
    }

    [Fact]
    public void A_repair_that_is_not_required_is_the_drivers_choice()
    {
        var crew = new Crew();
        crew.Stage.RunTo(1.5);
        crew.DriveIn();
        crew.Stand(5);
        (crew.Wishes, crew.Status, crew.Optional) = (PitService.None, PitStallStatus.Complete, 25);
        crew.Stand(1);
        Assert.Equal((StopStep.Optional, 25), (crew.Now.Step, crew.Now.WorkLeft));
        crew.Optional = 0;
        crew.Stand(1);
        Assert.Equal(StopStep.Go, crew.Now.Step);
        crew.DriveOut();
        Assert.Equal(OwnStop.None, crew.Now);
        // He stood for the repair, that is no lost time.
        Assert.True(float.IsNaN(crew.Stage.Race.Pits.Lost.Total));
    }

    /// <summary>
    /// A wheel leaves the list when the crew begins with it. The times are those of a real stop: the list was empty after 13.5 seconds, the crew was done after 22.
    /// In between two wheels were off, and "GO" was on the screen. A repair that he may leave goes on after that.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void He_is_not_sent_away_while_the_last_wheels_are_off(bool damaged)
    {
        var crew = new Crew { Status = PitStallStatus.InProgress, Optional = damaged ? 60 : 0 };
        WorkBegun(crew);
        foreach (var (done, seconds) in new[] { (PitService.RightFront, 1.7), (PitService.LeftFront, 1.9), (PitService.Fuel, 0.8), (PitService.RightRear, 7.5), (PitService.LeftRear, 1.3) })
        {
            crew.Stand(seconds);
            crew.Wishes &= ~done;
        }
        crew.Seen.Clear();
        crew.Stand(6);
        Assert.All(crew.Seen, stop => Assert.Equal(StopStep.Work, stop.Step));
        // Two pairs in 10.2 seconds each, begun after two.
        Assert.Equal(2.9, crew.Now.WorkLeft, 0.2);
        crew.Stand(2.5);
        if (!damaged) crew.Status = PitStallStatus.Complete;
        crew.Stand(1);
        Assert.Equal(damaged ? StopStep.Optional : StopStep.Go, crew.Now.Step);
        crew.DriveOut();
        // Who goes when he is sent has lost nothing in the box.
        if (!damaged) Assert.InRange(crew.Stage.Race.Pits.Lost.Wait, 0, 1.2f);
    }

    /// <summary>In both stops of a recorded race the game called the service active until the car was gone, long after the wheels were on, and nobody knows for what.</summary>
    [Fact]
    public void Nobody_waits_for_the_game_when_the_wheels_must_long_be_on()
    {
        var crew = new Crew { Status = PitStallStatus.InProgress };
        WorkBegun(crew);
        foreach (var (done, seconds) in new[] { (PitService.RightFront, 0.2), (PitService.LeftFront, 2.1), (PitService.RightRear, 7.4), (PitService.LeftRear, 1.5), (PitService.Fuel, 28.5) })
        {
            crew.Stand(seconds);
            Assert.Equal(StopStep.Work, crew.Now.Step);
            crew.Wishes &= ~done;
        }
        crew.Stand(0.3);
        Assert.Equal(StopStep.Go, crew.Now.Step);
    }

    /// <summary>Le Mans Ultimate says "the crew works" and "done" in turn for as long as a car stands in its box. "GO" was on the screen for as long as somebody had parked there.</summary>
    [Fact]
    public void Whoever_stays_in_his_box_after_the_work_has_parked_until_he_drives_or_gets_more_fuel()
    {
        var crew = new Crew { Wishes = PitService.Fuel };
        WorkBegun(crew);
        crew.Fuel += 40;
        (crew.Wishes, crew.Status) = (PitService.None, PitStallStatus.Complete);
        crew.Stand(1);
        Assert.Equal(StopStep.Go, crew.Now.Step);
        crew.Stand(18);
        Assert.Equal(StopStep.Go, crew.Now.Step);
        crew.Seen.Clear();
        crew.Stand(3);
        crew.Seen.Clear();
        for (var i = 0; i < 20; i++)
        {
            crew.Status = i % 2 == 0 ? PitStallStatus.InProgress : PitStallStatus.Complete;
            crew.Stand(4);
        }
        Assert.All(crew.Seen, stop => Assert.Equal(StopStep.None, stop.Step));
        // More fuel is work again, and then he is sent away again.
        crew.Fuel += 10;
        crew.Stand(1);
        Assert.Equal(StopStep.Go, crew.Now.Step);
        crew.DriveOut();
        Assert.Equal(OwnStop.None, crew.Now);
        Assert.Contains(crew.Seen, stop => stop.Step == StopStep.Out);
    }

    /// <summary>iRacing puts a towed car into its box at once.</summary>
    [Fact]
    public void After_a_tow_he_is_sent_away_when_the_crew_is_done()
    {
        var crew = new Crew();
        crew.Stage.RunTo(1.5);
        (crew.Stage.Cars[0].Distance, crew.Stage.Cars[0].OnPitRoad) = (1.02, true);
        crew.Stand(5);
        Assert.Equal(StopStep.Work, crew.Now.Step);
        (crew.Wishes, crew.Status) = (PitService.None, PitStallStatus.Complete);
        crew.Stand(1);
        Assert.Equal(StopStep.Go, crew.Now.Step);
        crew.DriveOut();
        Assert.Equal(StopLoss.Unknown, crew.Stage.Race.Pits.Lost);
    }

    /// <summary>Everything cleared and nothing chosen after it: he would stand there for nothing. The windscreen ticks itself.</summary>
    [Theory]
    [InlineData(SessionKind.Race, true, "no fuel, no tyres ordered")]
    [InlineData(SessionKind.Practice, true, "")]
    [InlineData(SessionKind.Race, false, "")]       // the game does not tell what is ordered
    public void Whoever_comes_in_with_nothing_ordered_reads_it_while_there_is_time(SessionKind kind, bool isTold, string expected)
    {
        var crew = new Crew(kind: kind, box: 0.04f) { Wishes = PitService.Windscreen };
        if (!isTold) crew.Stage.Known = KnownFacts.None;
        crew.Stage.RunTo(1.5);
        crew.DriveIn();
        Assert.Equal(expected, string.Join(" | ", crew.Panel().Split(" | ").Where(text => text.Contains("order", StringComparison.Ordinal))));
        crew.Wishes |= PitService.Fuel;
        Assert.StartsWith("BOX", crew.Panel());
        Assert.DoesNotContain("order", crew.Panel());
    }

    /// <summary>He stands where he should and nobody works: there are no metres left to drive.</summary>
    [Fact]
    public void In_the_box_there_are_no_metres_to_the_box()
    {
        var crew = new Crew(box: 0.03f) { Wishes = PitService.None };
        crew.Stage.RunTo(1.5);
        crew.DriveIn();
        Assert.Contains(" m", crew.Panel());
        crew.Stand(3);
        Assert.Equal("BOX | no fuel, no tyres ordered", crew.Panel());
        crew.Wishes = PitService.Fuel;
        crew.Stand(0.5);
        Assert.StartsWith("WORK | ", crew.Panel());
    }

    /// <summary>In recorded stops the crew needed a second longer than we thought. Whoever goes at "0 s" leaves litres behind.</summary>
    [Fact]
    public void When_our_time_is_over_and_the_crew_still_works_there_is_no_number()
    {
        var crew = new Crew { Wishes = PitService.Fuel };
        WorkBegun(crew);
        crew.Fuel += 39.9f;
        crew.Stand(0.5);
        Assert.Equal("WORK | ~ | 1 s", crew.Panel());
        crew.Fuel += 0.1f;
        crew.Stand(0.5);
        Assert.Equal("WORK", crew.Panel());
        (crew.Wishes, crew.Status) = (PitService.None, PitStallStatus.Complete);
        crew.Stand(0.5);
        Assert.Equal("GO", crew.Panel());
    }

    /// <summary>The tank takes less than was ordered and the fuel stays on the list until everything is done.</summary>
    [Theory]
    [InlineData(PitService.Fuel, false)]
    [InlineData(PitService.Fuel | PitService.AllTyres, true)]
    public void The_seconds_that_are_left_never_grow(PitService order, bool isKnown)
    {
        var crew = new Crew { Wishes = order };
        var before = WorkBegun(crew).WorkLeft;
        for (var i = 0; i < 100; i++)
        {
            if (i < 50) crew.Fuel += 0.2f;
            if (i == 5) crew.Wishes &= ~PitService.AllTyres;
            crew.Stand(0.1);
            // The first second shows how fast it runs in.
            if (i > 12) Assert.False(crew.Now.WorkLeft > before + 0.05f, $"{before} -> {crew.Now.WorkLeft} at {i}");
            before = crew.Now.WorkLeft;
        }
        Assert.Equal(isKnown, crew.Now.WorkLeft > 0);
    }

    [Fact]
    public void Standing_in_the_wrong_place_is_told()
    {
        var crew = new Crew { Status = PitStallStatus.TooFarLeft };
        crew.Stage.RunTo(1.5);
        crew.DriveIn();
        crew.Stand(1);
        Assert.Equal(StopStep.Misplaced, crew.Now.Step);
        crew.Status = PitStallStatus.InProgress;
        crew.Stand(1);
        Assert.Equal(StopStep.Work, crew.Now.Step);
    }

    [Fact]
    public void The_second_stop_knows_that_the_lane_is_shorter_than_the_track_beside_it()
    {
        var crew = new Crew { Lane = 0.8f };
        crew.Stage.RunTo(1.5);
        foreach (var expected in (float[])[280, 224])
        {
            (crew.Wishes, crew.Status) = (PitService.Fuel, PitStallStatus.None);
            crew.Seen.Clear();
            crew.DriveIn();
            Assert.InRange(crew.Seen.First(stop => stop.Step == StopStep.In).ToBox, expected - 8, expected + 1);
            Assert.InRange(crew.Seen[^1].ToBox, 0, 8);
            crew.Stand(5);
            (crew.Wishes, crew.Status) = (PitService.None, PitStallStatus.Complete);
            crew.Stand(1);
            crew.DriveOut();
            crew.Stage.Run(20);
        }
    }

    /// <summary>LMU stops the place of a car in the lane just before the line until it has counted the lap.</summary>
    [Fact]
    public void A_box_behind_the_line_is_found_while_the_game_holds_the_place()
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        stage.Info = stage.Info with { Track = stage.Info.Track with { PitStallFraction = 0.02f } };
        var seen = new List<OwnStop>();
        stage.Cockpit = player =>
        {
            seen.Add(stage.Race.Pits.Mine);
            player.Speed = stage.Cars[0].Stands ? 0 : (float)(LapsStage.Length / 60 / stage.Cars[0].Slower);
        };
        stage.Cars[0].Twist = sample => sample.OnPitRoad && sample.LapFraction < 0.5f ? sample with { LapFraction = 0.9999999f, LapsCompleted = sample.LapsCompleted - 1 } : sample;
        stage.RunTo(1.5);
        stage.Stop(0, 5);
        var way = seen.Where(stop => stop.Step == StopStep.In).ToList();
        Assert.Equal(280, way[0].ToBox, 8.0);
        Assert.Contains(way, stop => stop.ToBox is > 30 and < 70);
        Assert.InRange(way.Min(stop => stop.ToBox), 0, 6);
    }

    [Fact]
    public void Whoever_starts_from_the_pits_is_neither_sent_away_nor_shown_the_way_in()
    {
        var crew = new Crew { Status = PitStallStatus.Complete };
        var stage = new LapsStage(1, at: 0.02) { Cockpit = crew.Stage.Cockpit };
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Stands) = (TrackSpot.PitStall, true, true);
        var seen = new HashSet<StopStep>();
        stage.Cockpit = player => player.Speed = stage.Cars[0].Stands ? 0 : 33;
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        stage.Run(5, () => seen.Add(stage.Race.Pits.Mine.Step));
        Assert.Equal([StopStep.None], seen);
        (stage.Cars[0].Stands, stage.Cars[0].Spot, stage.Cars[0].Slower) = (false, TrackSpot.PitLane, 2);
        stage.Run(2, () => seen.Add(stage.Race.Pits.Mine.Step));
        Assert.Equal([StopStep.None, StopStep.Out], seen.Order());
    }

    /// <summary>The flag of the pit lane flickers at some places of a track. Nobody is in the lane at 240 km/h.</summary>
    [Fact]
    public void A_flicker_of_the_pit_flag_at_full_speed_shows_nothing()
    {
        var crew = new Crew();
        crew.Stage.RunTo(1.5);
        crew.Stage.Cars[0].OnPitRoad = true;
        crew.Stage.Run(1);
        Assert.Equal(OwnStop.None, crew.Now);
    }

    [Fact]
    public void Following_the_own_stop_costs_no_memory()
    {
        var crew = new Crew();
        crew.Stage.Cockpit = player => (player.Speed, player.InPitStall) = (30, false);
        crew.Stage.RunTo(1.5);
        crew.DriveIn();
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 100; i++) crew.Stage.Race.Pits.Update();
        }));
    }
}
