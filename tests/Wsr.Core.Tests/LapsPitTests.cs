using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What is a stop and what only looks like one, for cars that tow, blink, swap drivers or stop in odd places.</summary>
public sealed class LapsPitTests
{
    /// <summary>Why laps do not count, without the cars ahead: they are always there on this stage.</summary>
    private static LapMarks[] Marks(LapsStage stage, int car) => [.. stage.Laps(car).All.ToArray().Select(lap => lap.Marks & ~LapMarks.Traffic)];

    [Fact]
    public void A_tow_is_a_lap_for_the_game_but_not_a_stop()
    {
        var stage = LapsStage.Started(1);
        var car = stage.Cars[0];
        stage.RunTo(4.4);
        car.Stands = true;
        stage.Run(10);
        car.Away = true;
        stage.Run(1.6);
        (car.Away, car.Distance, car.Laps, car.Spot, car.OnPitRoad, car.LastLap) = (false, 5.02, 4, TrackSpot.PitStall, true, float.NaN);
        stage.Run(100);
        Assert.Equal(CarStatus.InPitBox, stage.Race.Status[0]);
        car.Laps = null;
        stage.Run(40);
        (car.Stands, car.Spot, car.Slower) = (false, TrackSpot.PitLane, 2);
        stage.RunTo(5.05);
        (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.OnTrack, false, 1);
        stage.RunTo(7.1);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], stage.Laps(0).All.ToArray().Select(lap => lap.Number));
        var towed = stage.Laps(0).All[4];
        Assert.True(float.IsNaN(towed.Time));
        Assert.Equal(LapMarks.In | LapMarks.Incomplete, Marks(stage, 0)[4]);
        Assert.Equal(LapMarks.Out, stage.Laps(0).All[5].Marks & LapMarks.Out);
        Assert.Equal(0, stage.Pits(0).Stops.Length);
        Assert.Equal(0, stage.Pits(0).Count);
        Assert.Equal(-1, stage.Pits(0).LastStopLap);
        Assert.Equal(2, stage.Pits(0).StintLaps);       // fresh fuel and tyres all the same
        Assert.Equal((0, 1, 1), (stage.Count(RaceEventKind.PitEntered), stage.Count(RaceEventKind.PitExited), stage.Count(RaceEventKind.CarStopped)));
    }

    /// <summary>Behind the line iRacing goes on showing the lap before for a second and a half, for a car that is seen again in its box. He came in at the end of the lap on which he was lost, whether that is counted already or not.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(null)]
    public void Who_is_seen_again_in_his_box_has_done_as_many_laps_since_as_anybody_else(int? counted)
    {
        var stage = LapsStage.Started(2);
        var car = stage.Cars[1];
        stage.RunTo(4.6, 1);
        car.Away = true;
        stage.Run(100);
        (car.Away, car.Distance, car.Laps, car.Stands, car.Spot, car.OnPitRoad) = (false, 5.02, counted, true, TrackSpot.PitStall, true);
        stage.Run(1.5);
        car.Laps = null;
        stage.Run(6);
        (car.Stands, car.Spot, car.Slower) = (false, TrackSpot.PitLane, 2);
        stage.RunTo(5.05, 1);
        (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.OnTrack, false, 1);
        stage.RunTo(5.5, 1);
        Assert.Equal(0, stage.Pits(1).StintLaps);
        stage.RunTo(7.1, 1);
        Assert.Equal(2, stage.Pits(1).StintLaps);
    }

    [Fact]
    public void A_driver_swap_and_a_lost_connection_in_the_box_are_one_stop()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(3.5);
        stage.Stop(0, 40, () =>
        {
            stage.Cars[0].Away = true;
            stage.Info = stage.Info with { Version = 2, Drivers = [stage.Info.Drivers[0]! with { Name = "The other driver of the team" }] };
            stage.Run(3);
            stage.Cars[0].Away = false;
        });
        stage.RunTo(6.2);
        var stop = Assert.Single(stage.Pits(0).Stops.ToArray());
        Assert.Equal((4, false, true), (stop.Lap, stop.DriveThrough, stop.NewTyres));
        Assert.Equal(43, stop.StandSeconds, 0.2);
        Assert.Equal((4, 2, 1), (stage.Pits(0).LastStopLap, stage.Pits(0).StintLaps, stage.Pits(0).Count));
        Assert.Equal(6, stage.Laps(0).All.Length);
        Assert.Equal((1, 1, 1), (stage.Count(RaceEventKind.DriverChanged), stage.Count(RaceEventKind.PitEntered), stage.Count(RaceEventKind.PitExited)));
        Assert.Equal([1, 2, 3, 4, 1, 2], stage.Laps(0).All.ToArray().Select(lap => (int)lap.StintLap));
        Assert.Equal([LapMarks.First, LapMarks.None, LapMarks.None, LapMarks.In, LapMarks.Out, LapMarks.FreshTyres], stage.Laps(0).All.ToArray().Select(lap => lap.Marks & ~LapMarks.Slow));
    }

    [Theory]
    [InlineData(2.5)]
    [InlineData(2.99)]      // over the line
    public void A_flicker_of_the_pit_flag_is_no_visit(double at)
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(at);
        stage.Cars[0].OnPitRoad = true;
        stage.Run(4);
        stage.Cars[0].OnPitRoad = false;
        stage.RunTo(5.1);
        Assert.Equal(0, stage.Pits(0).Stops.Length);
        Assert.True(double.IsNaN(stage.Pits(0).EnteredAt) && float.IsNaN(stage.Pits(0).LaneSeconds));
        Assert.Equal(5, stage.Pits(0).StintLaps);
        Assert.Equal([true, true, true, true], stage.Laps(0).All[1..].ToArray().Select(lap => lap.CountsForPace));
        Assert.Equal(0, stage.Count(RaceEventKind.PitEntered) + stage.Count(RaceEventKind.PitExited));
    }

    [Fact]
    public void A_drive_through_does_not_end_the_stint()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(3.5);
        stage.Stop(0, 0);
        stage.RunTo(6.2);
        Assert.True(Assert.Single(stage.Pits(0).Stops.ToArray()).DriveThrough);
        Assert.Equal((-1, 6, 0), (stage.Pits(0).LastStopLap, stage.Pits(0).StintLaps, stage.Pits(0).Count));
        Assert.Equal([1, 2, 3, 4, 5, 6], stage.Laps(0).All.ToArray().Select(lap => (int)lap.StintLap));
        Assert.Equal((LapMarks.In, LapMarks.Out), (stage.Laps(0).All[3].Marks & LapMarks.In, stage.Laps(0).All[4].Marks & LapMarks.Out));
    }

    [Fact]
    public void A_game_that_counts_the_stops_itself_is_believed()
    {
        var stage = new LapsStage(1, sim: Sim.LeMansUltimate, at: 20.4, phase: SessionPhase.Racing) { Left = 2000, Time = 2000 };
        stage.Cars[0].PitStops = 2;
        stage.Run(10);
        Assert.Equal(2, stage.Pits(0).Count);
    }

    [Fact]
    public void Hours_in_the_garage_are_no_stop()
    {
        var stage = new LapsStage(2, SessionKind.Practice, at: 3.2, phase: SessionPhase.Racing);
        stage.RunTo(3.95);
        var car = stage.Cars[0];
        (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.PitLane, true, 2);
        stage.RunTo(4.02);
        (car.Spot, car.Stands) = (TrackSpot.PitStall, true);
        stage.Run(20);
        car.Away = true;
        stage.Step = 0.5;
        stage.Run(7200);
        Assert.False(stage.Pits(0).InLane);
        Assert.Equal(CarStatus.None, stage.Race.Status[0]);
        car.Away = false;
        stage.Run(3600);
        Assert.Equal(CarStatus.InPitBox, stage.Race.Status[0]);
        stage.Step = 0.1;
        (car.Spot, car.Stands) = (TrackSpot.PitLane, false);
        stage.RunTo(4.05);
        (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.OnTrack, false, 1);
        stage.RunTo(6.1);
        Assert.Equal(0, stage.Pits(0).Stops.Length);
        Assert.Equal(2, stage.Pits(0).StintLaps);
        Assert.Equal((1, 1, 0), (stage.Count(RaceEventKind.PitEntered), stage.Count(RaceEventKind.PitExited), stage.Count(RaceEventKind.Retired)));
    }

    [Fact]
    public void Fuel_only_keeps_the_tyres()
    {
        var stage = LapsStage.Started(3);
        var (wishes, works, fuel) = (PitService.Fuel, false, 50f);
        stage.Known = KnownFacts.PitRequest;
        stage.Cockpit = player => (player.PitRequest, player.PitServiceActive, player.FuelLitres) = (wishes, works, fuel -= 0.005f);
        stage.RunTo(3.5);
        works = true;
        stage.Stop(0, 27, () => fuel += 40);        // long enough for tyres, but nobody touched them
        works = false;
        stage.RunTo(5.5);
        wishes = PitService.Fuel | PitService.AllTyres;
        works = true;
        // The list is empty when the crew begins with the last two wheels. They take nine seconds, and then he sleeps for 13.
        stage.Stop(0, 26, () =>
        {
            wishes = PitService.None;
            stage.Run(9);
            works = false;
        });
        stage.RunTo(7.5);
        Assert.Equal([false, true], stage.Pits(0).Stops.ToArray().Select(stop => stop.NewTyres));
        Assert.Equal([0, 13], stage.Pits(0).Stops.ToArray().Select(stop => (int)Math.Round(stop.WaitSeconds)));
        Assert.Equal((2, 2), (stage.Count(RaceEventKind.ServiceStarted), stage.Count(RaceEventKind.ServiceFinished)));
        Assert.Equal(40, stage.Pits(0).Stops[0].FuelAdded, 0.1);
        Assert.Equal([1, 2, 3, 4, 5, 6, 1], stage.Laps(0).All.ToArray().Select(lap => (int)lap.TyreLaps));
        Assert.Equal([1, 2, 3, 4, 1, 2, 1], stage.Laps(0).All.ToArray().Select(lap => (int)lap.StintLap));
        Assert.Equal(LapMarks.Refuelled, stage.Laps(0).All[4].Marks & LapMarks.Refuelled);
        Assert.All(stage.Laps(0).All[..3].ToArray(), lap => Assert.Equal(3, lap.FuelUsed, 0.001));      // also when a picture is taken exactly on the line
        Assert.Equal(LapMarks.None, stage.Laps(0).All[5].Marks & LapMarks.FreshTyres);
    }

    /// <summary>A teammate has stopped, or an old recording is played: nobody sees the list of wishes. 50 of 100 litres take 20 seconds.</summary>
    [Theory]
    [InlineData("", 24, 50, false)]
    [InlineData("", 43, 50, true)]
    [InlineData("", 24, 5, true)]
    [InlineData("IMSA", 24, 50, true)]              // both at once: then new ones cost him next to nothing
    public void Without_the_list_the_fuel_tells_whether_the_player_got_tyres(string series, double standing, float litres, bool changed)
    {
        var stage = LapsStage.Started(1);
        stage.Info = stage.Info with { Rules = new EventRules { SeriesTag = series }, PlayerCar = new PlayerCarInfo { Path = "car", TankLitres = 50, WholeTankLitres = 100 } };
        var fuel = 30f;
        stage.Cockpit = player => player.FuelLitres = fuel;
        stage.RunTo(2.5);
        stage.Stop(0, standing, () => fuel += litres);
        stage.Run(3);
        var stop = Assert.Single(stage.Pits(0).Stops.ToArray());
        Assert.Equal((changed, litres), (stop.NewTyres, stop.FuelAdded));
    }

    [Theory]
    [InlineData(Sim.IRacing, 8, 0, false)]          // a splash
    [InlineData(Sim.IRacing, 24, 0, true)]
    [InlineData(Sim.LeMansUltimate, 22, 50, false)] // half the energy takes 20 seconds
    [InlineData(Sim.LeMansUltimate, 34, 50, true)]
    public void Tyres_of_others_are_judged_by_how_long_they_stood(Sim sim, double standing, float energy, bool changed)
    {
        var stage = LapsStage.Started(2, sim);
        if (energy > 0) stage.Cars[1].Energy = 0.4f;
        stage.RunTo(2.5, 1);
        stage.Stop(1, standing, () => stage.Cars[1].Energy += energy / 100);
        stage.Run(3);
        var stop = Assert.Single(stage.Pits(1).Stops.ToArray());
        Assert.Equal(changed, stop.NewTyres);
        if (energy > 0) Assert.Equal(energy, stop.EnergyAdded, 0.1);
        else Assert.True(float.IsNaN(stop.EnergyAdded));
    }

    [Fact]
    public void Starting_from_the_pits_is_no_stop()
    {
        var stage = new LapsStage(2, at: 0.02);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Stands, stage.Cars[0].Laps) = (TrackSpot.PitStall, true, true, -1);
        stage.Run(15);
        stage.Phase = SessionPhase.Racing;
        stage.Run(30);
        (stage.Cars[0].Spot, stage.Cars[0].Stands, stage.Cars[0].Laps) = (TrackSpot.PitLane, false, null);
        stage.RunTo(0.05);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad) = (TrackSpot.OnTrack, false);
        stage.RunTo(2.1);
        Assert.Equal((0, true, 2, 0), (stage.Pits(0).Stops.Length, stage.Pits(0).Complete, stage.Pits(0).StintLaps, stage.Pits(0).Count));
        Assert.Equal([1, 2], stage.Laps(0).All.ToArray().Select(lap => lap.Number));
    }

    [Fact]
    public void Who_was_never_seen_since_the_start_may_have_stopped()
    {
        var stage = new LapsStage(2, at: -0.3);
        stage.Cars[1].Away = true;
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        stage.RunTo(6.3);
        (stage.Cars[1].Away, stage.Cars[1].Distance) = (false, 5.2);
        stage.Run(100);
        Assert.Equal((false, -1, -1), (stage.Pits(1).Complete, stage.Pits(1).Count, stage.Pits(1).StintLaps));
        Assert.True(stage.Pits(0).Complete);
    }

    [Theory]
    [InlineData(Sim.IRacing, 24, true)]
    [InlineData(Sim.LeMansUltimate, 5, true)]
    public void Coming_while_a_car_is_in_its_box_its_stop_is_unknown_but_not_its_stint(Sim sim, double standing, bool stood)
    {
        var stage = new LapsStage(2, sim: sim, at: 9.016, phase: SessionPhase.Racing) { Left = 2000, Time = 2000 };
        var car = stage.Cars[0];
        (car.OnPitRoad, car.Spot, car.Stands) = (true, TrackSpot.PitStall, true);
        stage.Run(8 + standing);
        (car.Spot, car.Stands, car.Slower) = (TrackSpot.PitLane, false, 2);
        stage.RunTo(9.05);
        (car.OnPitRoad, car.Spot, car.Slower) = (false, TrackSpot.OnTrack, 1);
        stage.RunTo(12.2);
        Assert.Equal((0, false, stood ? 3 : -1), (stage.Pits(0).Stops.Length, stage.Pits(0).Complete, stage.Pits(0).StintLaps));
        Assert.Equal([1, 2, 3], stage.Laps(0).All.ToArray().Select(lap => (int)lap.StintLap));
        Assert.Equal(1, stage.Count(RaceEventKind.PitExited));
        Assert.Equal(0, stage.Count(RaceEventKind.PitEntered));
    }

    [Fact]
    public void A_stop_on_the_last_lap_counts_although_the_winner_is_home()
    {
        var stage = LapsStage.Started(2);
        stage.Cars[1].LapTime = 66;
        stage.RunTo(6.01);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(6.02);
        Assert.False(stage.Laps(1).Finished);
        stage.Run(1);
        // He still has half a lap to go and must take fuel for it.
        stage.Stop(1, 10);
        stage.Run(10);
        Assert.Equal(1, stage.Pits(1).Stops.Length);
    }

    [Fact]
    public void A_stop_begun_under_yellow_stays_one_when_the_track_turns_green()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(3.5, 1);
        stage.Flags = TrackFlags.Caution;
        stage.Stop(1, 20, () => stage.Flags = TrackFlags.Green);
        stage.RunTo(5.5, 1);
        stage.Stop(1, 20);
        stage.Run(3);
        Assert.Equal([true, false], stage.Pits(1).Stops.ToArray().Select(stop => stop.Neutralised));
    }

    [Theory]
    [InlineData(0.97, 0.985, 0.995)]    // all of it before the line
    [InlineData(1.005, 1.02, 1.06)]     // all of it behind the line
    [InlineData(0.95, 0.98, 1.03)]      // box before the line, exit behind it
    public void A_pit_lane_may_lie_anywhere(double entry, double box, double exit)
    {
        var stage = LapsStage.Started(2);
        var car = stage.Cars[1];
        stage.RunTo(3 + entry, 1);
        (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.PitLane, true, 4);
        stage.RunTo(3 + box, 1);
        (car.Stands, car.Spot) = (true, TrackSpot.PitStall);
        stage.Run(30);
        (car.Stands, car.Spot) = (false, TrackSpot.PitLane);
        stage.RunTo(3 + exit, 1);
        (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.OnTrack, false, 1);
        stage.RunTo(7.2, 1);
        var stop = Assert.Single(stage.Pits(1).Stops.ToArray());
        var lap = entry < 1 ? 4 : 5;
        Assert.Equal((lap, lap), (stop.Lap, stage.Pits(1).LastStopLap));
        Assert.Equal(30, stop.StandSeconds, 0.2);
        Assert.Equal(7, stage.Laps(1).All.Length);
        var marks = Marks(stage, 1);
        Assert.Equal(LapMarks.In, marks[lap - 1] & LapMarks.In);
        // The lap in which the car comes out, or the next one when it comes out just before the line, is no normal lap.
        Assert.Contains(marks, mark => (mark & LapMarks.Out) != 0);
        Assert.Equal(2, marks.Count(mark => (mark & (LapMarks.In | LapMarks.Out)) != 0) + (exit is > 1.05 ? 1 : 0));
        Assert.True(stage.Laps(1).All[6].CountsForPace);
        Assert.Equal(1, stage.Laps(1).All.ToArray().Count(one => (one.Marks & LapMarks.FreshTyres) != 0));
        Assert.All(stage.Laps(1).All[lap..].ToArray(), one => Assert.True(one.StintLap >= 1 && one.StintLap == one.TyreLaps));
    }

    [Fact]
    public void A_flicker_of_the_pit_flag_on_a_standing_car_is_no_visit()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(3.9);
        stage.Cars[0].Stands = true;
        stage.Run(10);
        stage.Cars[0].OnPitRoad = true;
        stage.Run(1);
        stage.Cars[0].OnPitRoad = false;
        stage.Run(5);
        stage.Cars[0].Stands = false;
        stage.RunTo(5.2);
        Assert.Equal(0, stage.Pits(0).Stops.Length);
        Assert.Equal(0, stage.Count(RaceEventKind.PitEntered) + stage.Count(RaceEventKind.PitExited));
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(4)]
    public void A_flag_that_drops_out_in_the_box_does_not_make_two_stops(double gap)
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        stage.RunTo(3.5);
        stage.Stop(0, 40, () =>
        {
            (stage.Cars[0].OnPitRoad, stage.Cars[0].Spot) = (false, TrackSpot.OnTrack);
            stage.Run(gap);
            (stage.Cars[0].OnPitRoad, stage.Cars[0].Spot) = (true, TrackSpot.PitLane);
        });
        stage.RunTo(5.2);
        Assert.Equal(1, stage.Pits(0).Stops.Length);
        Assert.Equal(40 + gap, stage.Pits(0).Stops[0].StandSeconds, 0.3);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.PitEntered), stage.Count(RaceEventKind.PitExited)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fuel_that_came_in_while_nobody_could_read_it_is_not_lost(bool away)
    {
        var stage = LapsStage.Started(1);
        var (fuel, blind) = (30f, false);
        stage.Cockpit = player => player.FuelLitres = blind ? float.NaN : fuel -= 0.001f;
        stage.RunTo(3.5);
        stage.Stop(0, 40, () =>
        {
            (blind, stage.Cars[0].Away) = (true, away);
            stage.Run(6);
            (blind, stage.Cars[0].Away) = (false, false);
            fuel += 50;
        });
        stage.RunTo(5.2);
        Assert.Equal(50, stage.Pits(0).Stops[0].FuelAdded, 0.5);
        Assert.Equal(LapMarks.Refuelled, stage.Laps(0).All[4].Marks & LapMarks.Refuelled);
    }

    /// <summary>The other driver is in the car, so nobody here sees what the crew does.</summary>
    [Fact]
    public void What_we_did_not_see_the_crew_do_is_judged_like_for_a_rival()
    {
        var stage = LapsStage.Started(1);
        var (mine, active, wishes) = (true, false, PitService.AllTyres | PitService.Fuel);
        stage.Cockpit = player =>
        {
            stage.Frame.Known = mine ? KnownFacts.PitRequest : KnownFacts.None;
            if (mine) (player.PitRequest, player.PitServiceActive) = (wishes, active);
        };
        stage.RunTo(3.5);
        stage.Stop(0, 40, () => mine = false);
        stage.Run(5);
        Assert.True(stage.Pits(0).Stops[0].NewTyres);
    }

    [Fact]
    public void The_crew_is_done_when_the_game_says_so_although_a_wish_is_left()
    {
        // A quick repair was on the list, but there is nothing to repair.
        var stage = LapsStage.Started(1);
        var (wishes, status) = (PitService.Fuel | PitService.FastRepair, PitStallStatus.InProgress);
        stage.Known = KnownFacts.PitRequest;
        stage.Cockpit = player => (player.PitRequest, player.PitServiceActive, player.InPitStall, player.StallStatus) = (wishes, stage.Cars[0].Stands, stage.Cars[0].Stands, status);
        stage.RunTo(2.5);
        stage.Stop(0, 30, () => (wishes, status) = (PitService.FastRepair, PitStallStatus.Complete));
        stage.Run(3);
        Assert.Equal(15, stage.Pits(0).Stops[0].WaitSeconds, 0.2);
        Assert.Equal(15, stage.Events.Single(happened => happened.Kind == RaceEventKind.ServiceFinished).Value, 0.2);
    }

    [Fact]
    public void The_crew_begins_when_the_tow_is_over()
    {
        var stage = LapsStage.Started(1);
        var (tow, repair) = (0f, 0f);
        stage.Known = KnownFacts.PitRequest;
        stage.Cockpit = player => (player.TowSeconds, player.RepairSeconds, player.InPitStall) = (tow, repair, stage.Cars[0].Stands);
        stage.RunTo(3.3);
        // At once in the box, a lap position further back, and a minute to wait.
        (stage.Cars[0].Distance, stage.Cars[0].Stands, stage.Cars[0].Spot, tow, repair) = (3.02, true, TrackSpot.PitStall, 60, 20);
        stage.Run(59, () => tow -= 0.1f);
        Assert.Equal(0, stage.Count(RaceEventKind.ServiceStarted));
        tow = 0;
        while (repair > 0) stage.Run(0.1, () => repair = Math.Max(0, repair - 0.1f));
        Assert.Equal(20, stage.Events.Single(happened => happened.Kind == RaceEventKind.ServiceFinished).Value, 0.3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_crew_is_not_done_because_the_driver_gets_out(bool comesBack)
    {
        var stage = LapsStage.Started(1);
        var (inside, wishes) = (true, PitService.AllTyres | PitService.Fuel);
        stage.Cockpit = player =>
        {
            stage.Frame.Known = inside ? KnownFacts.PitRequest : KnownFacts.None;
            player.Driving = inside;
            if (inside) (player.PitRequest, player.PitServiceActive, player.InPitStall) = (wishes, stage.Cars[0].Stands && wishes != PitService.None, stage.Cars[0].Stands);
        };
        stage.RunTo(3.5);
        stage.Stop(0, 20, () =>
        {
            inside = false;
            stage.Run(10);
            Assert.True(stage.Race.Pits.CrewAtWork);
            inside = comesBack;
            stage.Run(5);
            wishes = PitService.None;
        });
        stage.Run(3);
        Assert.False(stage.Race.Pits.CrewAtWork);
        Assert.Equal((1, comesBack ? 1 : 0), (stage.Count(RaceEventKind.ServiceStarted), stage.Count(RaceEventKind.ServiceFinished)));
        if (comesBack) Assert.Equal(25, stage.Events.Single(happened => happened.Kind == RaceEventKind.ServiceFinished).Value, 0.3);
    }

    [Fact]
    public void A_repair_known_before_the_box_is_not_work_yet()
    {
        var stage = LapsStage.Started(1);
        var repair = 20f;
        var box = false;
        stage.Known = KnownFacts.PitRequest;
        stage.Cockpit = player =>
        {
            box = stage.Cars[0].Stands;
            if (box) repair = Math.Max(0, repair - 0.1f);
            (player.RepairSeconds, player.InPitStall, player.PitServiceActive) = (repair, box, box);
        };
        stage.RunTo(3.5);
        stage.Stop(0, 30);
        stage.RunTo(4.5);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.ServiceStarted), stage.Count(RaceEventKind.ServiceFinished)));
        var started = stage.Events.First(happened => happened.Kind == RaceEventKind.ServiceStarted);
        Assert.InRange(started.Fraction, 0.015f, 0.03f);
        Assert.Equal(10, stage.Pits(0).Stops[0].WaitSeconds, 0.2);
    }
}
