using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What goes wrong on a real evening: seen in recorded races or told by the research.</summary>
public sealed class LapsEdgeTests
{
    private const LapMarks Quiet = LapMarks.Traffic;

    [Fact]
    public void The_start_of_a_later_class_is_not_a_lap()
    {
        // iRacing, recorded: the second class starts 20 s later, its counter goes up before the line and again at it, and is put right after 5 s.
        var stage = LapsStage.Started(1);
        var car = stage.Cars[0];
        stage.Run(200, () => car.Laps = car.Distance < -0.034 ? -1 : car.Distance < 0 ? 0 : car.Distance < 0.08 ? 1 : null);
        Assert.Equal([1, 2, 3], stage.Laps(0).All.ToArray().Select(lap => lap.Number));
        Assert.All(stage.Laps(0).All.ToArray(), lap => Assert.Equal(60, lap.Time, 0.01));
        Assert.Equal([LapMarks.First, LapMarks.None, LapMarks.None], stage.Laps(0).All.ToArray().Select(lap => lap.Marks));
        Assert.Equal(3, stage.Pits(0).StintLaps);
    }

    [Fact]
    public void Only_who_crosses_the_line_after_the_winner_has_finished()
    {
        var stage = LapsStage.Started(2);
        // When the leader finishes, car 1 is a lap down and has crossed the line three seconds before him.
        stage.Cars[1].LapTime = (5 - stage.Cars[0].Distance) * 60 / (4.05 - stage.Cars[1].Distance);
        stage.RunTo(4.92);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(5.02);
        Assert.True(stage.Laps(0).Finished);
        Assert.False(stage.Laps(1).Finished);
        Assert.Equal(CarStatus.Finished, stage.Race.Status[0]);
        // The game counts the lap after the flag and takes it back five seconds later.
        stage.Run(120, () => stage.Cars[0].Laps = stage.Cars[0].Distance is > 6 and < 6.08 ? 6 : 5);
        Assert.True(stage.Laps(1).Finished);
        Assert.Equal(5, stage.Laps(0).All.Length);
        Assert.Equal(5, stage.Laps(1).All.Length);
        Assert.Equal(1, stage.Count(RaceEventKind.Checkered));
    }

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
        Assert.Equal(LapMarks.In | LapMarks.Incomplete, towed.Marks & ~Quiet);
        Assert.Equal(LapMarks.Out, stage.Laps(0).All[5].Marks & LapMarks.Out);
        Assert.Equal(0, stage.Pits(0).Stops.Length);
        Assert.Equal(0, stage.Pits(0).Count);
        Assert.Equal(-1, stage.Pits(0).LastStopLap);
        Assert.Equal(2, stage.Pits(0).StintLaps);       // fresh fuel and tyres all the same
        Assert.Equal((0, 1, 1), (stage.Count(RaceEventKind.PitEntered), stage.Count(RaceEventKind.PitExited), stage.Count(RaceEventKind.CarStopped)));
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
    public void Coming_in_the_middle_of_a_race_we_say_what_we_do_not_know()
    {
        var stage = new LapsStage(3, at: 20.4, phase: SessionPhase.Racing) { Left = 2000, Time = 2000 };
        stage.Cars[1].BestLap = 58.5f;
        stage.Run(10);
        Assert.Equal(400, stage.Race.Session.GreenAt, 10.0);
        Assert.False(stage.Race.Session.SawStart);
        Assert.Equal((false, -1, -1), (stage.Pits(1).Complete, stage.Pits(1).StintLaps, stage.Pits(1).Count));
        Assert.Equal(58.5f, stage.Laps(1).Best);
        stage.RunTo(22.5, 1);
        Assert.Equal([true, false], stage.Laps(1).All.ToArray().Select(lap => (lap.Marks & LapMarks.Incomplete) != 0));
        Assert.Equal(-1, stage.Laps(1).All[1].TyreLaps);
        stage.Stop(1, 30);
        stage.RunTo(25.2, 1);
        Assert.Equal((false, 23, 2, -1), (stage.Pits(1).Complete, stage.Pits(1).LastStopLap, stage.Pits(1).StintLaps, stage.Pits(1).Count));
        Assert.Equal((1, 0, 0), (stage.Count(RaceEventKind.SessionStarted), stage.Count(RaceEventKind.GreenFlag), stage.Count(RaceEventKind.PersonalBest)));
    }

    [Fact]
    public void A_race_under_way_is_not_taken_for_its_start()
    {
        // While iRacing loads into a running race it can show the state before the start for a moment.
        var stage = new LapsStage(2, at: 20.4, phase: SessionPhase.Garage) { Left = 2000, Time = 2000 };
        stage.Run(1);
        stage.Phase = SessionPhase.Racing;
        stage.Run(20);
        Assert.False(stage.Race.Session.SawStart);
        Assert.Equal(400, stage.Race.Session.GreenAt, 10.0);
        Assert.Equal((false, -1), (stage.Pits(1).Complete, stage.Pits(1).StintLaps));
        Assert.Equal(0, stage.Count(RaceEventKind.GreenFlag));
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
    public void Our_own_time_counts_when_the_game_gives_none()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(1.5);
        (stage.Cars[0].Silent, stage.Cars[0].LapTime) = (true, 57);
        stage.RunTo(2.03);
        Assert.Equal(1, stage.Laps(0).All.Length);
        stage.RunTo(2.08);
        Assert.Equal(58.5, stage.Laps(0).All[1].Time, 0.01);
        Assert.Equal(58.5, stage.Laps(0).Last, 0.01);
        Assert.True(stage.Laps(0).All[1].IsClean);
    }

    [Fact]
    public void The_same_time_twice_is_two_laps()
    {
        var stage = LapsStage.Started(1);
        stage.Cars[0].Silent = true;
        stage.Run(1);
        stage.RunTo(1.05);
        stage.Cars[0].LastLap = 60.004f;
        stage.RunTo(4.1);
        Assert.Equal([60.004f, 60.004f, 60.004f], stage.Laps(0).All[1..].ToArray().Select(lap => lap.Time));
    }

    [Fact]
    public void A_late_time_belongs_to_the_lap_that_has_ended()
    {
        var stage = LapsStage.Started(1);
        stage.PublishAfter = 3.7;
        for (var lap = 0; lap < 6; lap++)
        {
            stage.Cars[0].LapTime = 60 + lap;
            stage.RunTo(lap + 1);
        }
        stage.Run(5);
        Assert.Equal([60, 61, 62, 63, 64, 65], stage.Laps(0).All.ToArray().Select(lap => (int)Math.Round(lap.Time)));
        Assert.All(stage.Events.Where(happened => happened.Kind == RaceEventKind.LapCompleted), happened => Assert.Equal(59 + happened.Lap, happened.Value, 0.05));
    }

    [Fact]
    public void A_clock_that_stalls_or_jumps_and_a_frozen_game_make_no_false_news()
    {
        var stage = LapsStage.Started(3);
        stage.RunTo(2.5);
        foreach (var car in stage.Cars) car.Stands = true;
        stage.Run(3, () => stage.Time -= stage.Step);
        foreach (var car in stage.Cars) car.Stands = false;
        stage.RunTo(3.95);
        // Nine seconds without a picture, over the line, as recorded in a real race: here an eighth of each of the two laps.
        stage.Time += 9;
        foreach (var car in stage.Cars) car.Distance += 0.15;
        stage.RunTo(6.2);
        Assert.Equal([1, 2, 3, 4, 5, 6], stage.Laps(1).All.ToArray().Select(lap => lap.Number));
        Assert.Equal([true, true, false, false, true], stage.Laps(1).All[1..].ToArray().Select(lap => (lap.Marks & LapMarks.Incomplete) == 0));
        Assert.Equal((true, 6), (stage.Pits(1).Complete, stage.Pits(1).StintLaps));
        Assert.All(stage.Events, happened => Assert.True(happened.Kind is RaceEventKind.SessionStarted or RaceEventKind.GreenFlag or RaceEventKind.LapCompleted or RaceEventKind.LapAnalysed or RaceEventKind.PersonalBest or RaceEventKind.ClassBest, happened.Kind.ToString()));
    }

    [Fact]
    public void A_clock_that_misses_one_step_at_the_line_loses_no_lap()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(1.999);
        // The car crosses the line while the clock does not move, then the clock catches up.
        stage.Run(stage.Step, () => stage.Time -= stage.Step);
        stage.Time += stage.Step;
        stage.RunTo(3.1);
        Assert.Equal([LapMarks.First, 0, 0], stage.Laps(0).All.ToArray().Select(lap => lap.Marks));
        Assert.Equal(60, stage.Laps(0).All[2].EndedAt - stage.Laps(0).All[1].EndedAt, 0.02);
    }

    [Fact]
    public void After_a_long_silence_no_lap_gets_the_time_of_another()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(2.005);         // the time of lap 2 is not known yet
        var car = stage.Cars[0];
        car.LapTime = 50;
        for (var i = 0; i < 1300; i++) car.Move(stage.Time += 0.1, 0.1, stage.PublishAfter);
        stage.Clock += 130;
        car.LapTime = 60;
        stage.RunTo(6.1);
        Assert.Equal([1, 2, 4, 5, 6], stage.Laps(0).All.ToArray().Select(lap => lap.Number));
        Assert.Equal(60, stage.Laps(0).All[1].Time, 0.01);
        Assert.Equal(50, stage.Laps(0).All[2].Time, 0.01);
        Assert.Equal([false, true, true, false], stage.Laps(0).All[1..].ToArray().Select(lap => (lap.Marks & LapMarks.Incomplete) != 0));
        Assert.False(stage.Pits(0).Complete);
    }

    [Fact]
    public void A_car_out_of_sight_is_counted_from_the_results_text()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(2.5, 1);
        (stage.Cars[1].Away, stage.Cars[1].Reported, stage.Cars[1].Laps) = (true, true, 1);        // the text is a lap behind for a moment
        stage.Run(10);
        (stage.Cars[1].Laps, stage.Cars[1].LapTime) = (null, 61);
        stage.RunTo(4.2, 1);
        Assert.Equal([1, 2, 3, 4], stage.Laps(1).All.ToArray().Select(lap => lap.Number));
        Assert.Equal(61, stage.Laps(1).All[3].Time, 0.01);
        Assert.Equal([false, true, true], stage.Laps(1).All[1..].ToArray().Select(lap => (lap.Marks & LapMarks.Incomplete) != 0));
    }

    [Fact]
    public void Yellow_laps_and_the_restart_do_not_count_for_pace()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(3.5);
        stage.Flags = TrackFlags.Caution;
        stage.Run(30);
        stage.Flags = TrackFlags.None;      // a hole in the data
        stage.Run(0.3);
        stage.Flags = TrackFlags.Caution;
        stage.RunTo(5.6);
        stage.Flags = TrackFlags.Green;
        stage.RunTo(8.1);
        Assert.Equal([LapMarks.First, 0, 0, LapMarks.Neutralised, LapMarks.Neutralised, LapMarks.Neutralised, LapMarks.First, 0], stage.Laps(0).All.ToArray().Select(lap => lap.Marks));
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.CautionStarted), stage.Count(RaceEventKind.CautionEnded)));
        Assert.True(stage.Laps(0).All[6].CountsForFuel);
    }

    [Fact]
    public void A_car_that_left_does_not_pass_its_stops_to_the_next_one()
    {
        var stage = LapsStage.Started(2);
        stage.Cars[1].Penalties = 1;
        stage.RunTo(3.5, 1);
        stage.Stop(1, 30);
        stage.RunTo(5.2, 1);
        Assert.Equal((5, 1, CarStatus.Penalty), (stage.Laps(1).All.Length, stage.Pits(1).Stops.Length, stage.Race.Status[1]));
        stage.Info = stage.Info with { Version = 2, Drivers = [stage.Info.Drivers[0], stage.Info.Drivers[1]! with { EntryId = 99 }] };
        stage.Cars[1].Away = true;
        stage.Run(1);
        Assert.Equal((0, 0, -1), (stage.Laps(1).All.Length, stage.Pits(1).Stops.Length, stage.Pits(1).LastStopLap));
        Assert.True(float.IsNaN(stage.Laps(1).Best) && float.IsNaN(stage.Laps(1).Last));
        Assert.Equal((CarStatus.None, -1), (stage.Race.Status[1], stage.Race.Status.OpenPenalties(1)));
        Assert.True(stage.Laps(0).All.Length >= 5);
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
        // The list is empty half way through, but iRacing calls the service active until the car leaves.
        stage.Stop(0, 26, () => wishes = PitService.None);
        works = false;
        stage.RunTo(7.5);
        Assert.Equal([false, true], stage.Pits(0).Stops.ToArray().Select(stop => stop.NewTyres));
        Assert.Equal([0, 13], stage.Pits(0).Stops.ToArray().Select(stop => (int)Math.Round(stop.WaitSeconds)));
        Assert.Equal((2, 2), (stage.Count(RaceEventKind.ServiceStarted), stage.Count(RaceEventKind.ServiceFinished)));
        Assert.Equal(40, stage.Pits(0).Stops[0].FuelAdded, 0.1);
        Assert.Equal([1, 2, 3, 4, 5, 6, 1], stage.Laps(0).All.ToArray().Select(lap => (int)lap.TyreLaps));
        Assert.Equal([1, 2, 3, 4, 1, 2, 1], stage.Laps(0).All.ToArray().Select(lap => (int)lap.StintLap));
        Assert.Equal(LapMarks.Refuelled, stage.Laps(0).All[4].Marks & LapMarks.Refuelled);
        Assert.Equal(3, stage.Laps(0).All[1].FuelUsed, 0.02);
        Assert.Equal(LapMarks.None, stage.Laps(0).All[5].Marks & LapMarks.FreshTyres);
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
    public void Off_the_track_counts_from_a_second_and_a_half_and_an_invalid_lap_stays_invalid()
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        var car = stage.Cars[0];
        stage.RunTo(1.5);
        car.Spot = TrackSpot.OffTrack;
        stage.Run(1);
        car.Spot = TrackSpot.OnTrack;
        stage.RunTo(2.5);
        car.Spot = TrackSpot.OffTrack;
        stage.Run(2);
        car.Spot = TrackSpot.OnTrack;
        stage.RunTo(3.5);
        (car.Flags, car.Silent) = (CarFlags.LapInvalid, true);
        stage.RunTo(4);
        (car.Flags, car.Silent) = (CarFlags.None, false);
        stage.RunTo(5.1);
        Assert.Equal([0, LapMarks.OffTrack, LapMarks.Invalid, 0], stage.Laps(0).All[1..].ToArray().Select(lap => lap.Marks));
        Assert.Equal(60, stage.Laps(0).All[3].Time, 0.01);
    }

    [Fact]
    public void A_cut_lap_is_nobodys_best_lap()
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        var car = stage.Cars[0];
        stage.RunTo(3);
        (car.LapTime, car.Flags, car.Silent) = (55, CarFlags.LapInvalid, true);
        stage.RunTo(4);
        (car.LapTime, car.Flags, car.Silent) = (59, CarFlags.None, false);
        stage.RunTo(5.1);
        Assert.Equal(55, stage.Laps(0).Best, 0.01);
        Assert.Equal(59, stage.Race.Laps.ClassBest(1), 0.01);
        Assert.Equal([59], stage.Events.Where(happened => happened.Kind == RaceEventKind.ClassBest).Select(happened => (int)Math.Round(happened.Value)));
    }

    [Fact]
    public void Rain_makes_everybody_slower_and_nobody_slow()
    {
        var stage = LapsStage.Started(6);
        stage.RunTo(8.5);
        stage.Weather = stage.Weather with { Wetness = 4, Rain = 0.3f };
        foreach (var car in stage.Cars) car.LapTime = 68;
        stage.RunTo(13.5);
        for (var car = 0; car < 6; car++)
        {
            Assert.All(stage.Laps(car).All[8..].ToArray(), lap => Assert.Equal((LapMarks)0, lap.Marks & LapMarks.Slow));
            Assert.Equal(68, stage.Laps(car).AverageOf(5), 0.6);
        }
        stage.Cars[2].LapTime = 80;
        stage.RunTo(15.2);
        Assert.Equal(LapMarks.Slow, stage.Laps(2).All[^1].Marks & LapMarks.Slow);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.WetnessChanged), stage.Count(RaceEventKind.RainStarted)));
    }

    [Fact]
    public void Weather_that_wavers_is_told_once()
    {
        var stage = LapsStage.Started(1);
        stage.Run(20, () => stage.Weather = stage.Weather with { Wetness = (byte)(1 + ((int)stage.Time / 2 % 2)), Rain = (int)stage.Time % 2 * 0.1f });
        Assert.Equal(0, stage.Count(RaceEventKind.WetnessChanged) + stage.Count(RaceEventKind.RainStarted));
        stage.Weather = stage.Weather with { Wetness = 2, Rain = 0.1f, DeclaredWet = true };
        stage.Run(40);
        stage.Weather = stage.Weather with { Rain = 0 };
        stage.Run(30);
        stage.Weather = stage.Weather with { Rain = 0.05f };
        stage.Run(30);
        stage.Weather = stage.Weather with { Rain = 0, DeclaredWet = false };
        stage.Run(70);
        Assert.Equal((1, 1, 1, 1, 1), (stage.Count(RaceEventKind.WetnessChanged), stage.Count(RaceEventKind.RainStarted), stage.Count(RaceEventKind.RainStopped), stage.Count(RaceEventKind.DeclaredWet), stage.Count(RaceEventKind.DeclaredDry)));
        var change = stage.Events.Single(happened => happened.Kind == RaceEventKind.WetnessChanged);
        Assert.Equal((2, 1), (change.Value, change.Before));
    }

    [Fact]
    public void The_cockpit_tells_every_change_once()
    {
        var stage = LapsStage.Started(1);
        var (traction, mark) = (4f, false);
        stage.Cockpit = player => (player.Controls[(int)InCarControl.TractionControl], player.DriverMark) = (traction, mark);
        stage.Run(40);
        for (; traction < 8; traction++) stage.Run(0.4);
        stage.Run(3);
        mark = true;
        stage.Run(0.5);
        mark = false;
        stage.Run(40, () => stage.Flags = (int)(stage.Time * 2) % 3 > 0 ? TrackFlags.Blue : TrackFlags.None);
        stage.Flags = TrackFlags.None;
        stage.Run(20);
        stage.Flags = TrackFlags.Blue;
        stage.Run(3);
        var change = stage.Events.Single(happened => happened.Kind == RaceEventKind.ControlChanged);
        Assert.Equal(((int)InCarControl.TractionControl, 8, 4), (change.Other, change.Value, change.Before));
        Assert.Equal((1, 2), (stage.Count(RaceEventKind.DriverMark), stage.Count(RaceEventKind.BlueFlag)));
    }

    [Fact]
    public void A_penalty_told_by_text_and_counter_is_one_penalty()
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.Cars[1].Penalties = 0;
        stage.RunTo(2.5);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.PenaltyGiven, 1, -1, 10, Penalty: PenaltyKind.StopAndGo, Reason: PenaltyReason.PitSpeeding));
        stage.Run(0.1);
        stage.Cockpit = null;
        stage.Run(0.2);
        stage.Cars[1].Penalties = 1;
        stage.Run(30);
        Assert.Equal((1, CarStatus.Penalty, 1), (stage.Count(RaceEventKind.PenaltyGiven), stage.Race.Status[1], stage.Race.Status.OpenPenalties(1)));
        Assert.Equal(new PenaltyNote(PenaltyKind.StopAndGo, PenaltyReason.PitSpeeding, stage.Race.Status.LastPenalty(1).At, false), stage.Race.Status.LastPenalty(1));
        Assert.Equal(10, stage.Events.Single(happened => happened.Kind == RaceEventKind.PenaltyGiven).Value);
        Assert.True(double.IsNaN(stage.Race.Status.LastPenalty(0).At));
        stage.Cars[1].Penalties = 0;
        stage.Run(0.2);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.PenaltyServed, 1));
        stage.Run(0.1);
        stage.Cockpit = null;
        stage.Run(5);
        Assert.Equal((1, true, CarStatus.None), (stage.Count(RaceEventKind.PenaltyServed), stage.Race.Status.LastPenalty(1).Served, stage.Race.Status[1]));
    }

    [Fact]
    public void Contacts_that_LMU_reports_are_counted_not_guessed()
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.Contact, 1, 0, 800));
        stage.Run(1);       // rubbing along: the game reports it ten times
        stage.Cockpit = null;
        stage.Run(20);
        stage.Cockpit = _ => stage.Frame.Report(new GameReport(GameReportKind.Contact, 1, -1, 300));
        stage.Run(0.1);
        Assert.Equal((2f, Trust.Measured), (stage.Race.Status.Incidents(1).Value, stage.Race.Status.Incidents(1).Trust));
        Assert.Equal((0f, Trust.Measured), (stage.Race.Status.Incidents(0).Value, stage.Race.Status.Incidents(0).Trust));
    }

    [Fact]
    public void Leaving_with_a_black_flag_is_not_serving_it()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(2.5);
        stage.Cars[1].Flags = CarFlags.Black;
        stage.Run(20);
        stage.Cars[1].Away = true;
        stage.Run(30);
        (stage.Cars[1].Away, stage.Cars[1].Flags) = (false, CarFlags.None);
        stage.Run(20);
        Assert.Equal((1, 0), (stage.Count(RaceEventKind.PenaltyGiven), stage.Count(RaceEventKind.PenaltyServed)));
        // Neither does the end of the race.
        stage.Cars[0].Flags = CarFlags.Black;
        stage.RunTo(4.95);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(5.1);
        stage.Cars[0].Flags = CarFlags.None;
        stage.Run(10);
        Assert.Equal((2, 0), (stage.Count(RaceEventKind.PenaltyGiven), stage.Count(RaceEventKind.PenaltyServed)));
    }

    [Fact]
    public void The_most_important_state_wins()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(1.5);
        var car = stage.Cars[1];
        CarStatus With(CarFlags flags)
        {
            car.Flags = flags;
            stage.Run(0.2);
            return stage.Race.Status[1];
        }
        car.Spot = TrackSpot.OffTrack;
        stage.Run(1);
        Assert.Equal(CarStatus.OffTrack, stage.Race.Status[1]);
        Assert.Equal(CarStatus.CutWarning, With(CarFlags.Warning));
        Assert.Equal(CarStatus.MustRepair, With(CarFlags.Warning | CarFlags.Repair));
        Assert.Equal(CarStatus.Penalty, With(CarFlags.Warning | CarFlags.Repair | CarFlags.Black));
        Assert.Equal(CarStatus.Disqualified, With(CarFlags.Warning | CarFlags.Repair | CarFlags.Black | CarFlags.Disqualified));
        stage.Run(5);
        Assert.Equal(5.2, stage.Race.Status.Since(1), 0.25);
        car.Away = true;
        stage.Run(200);
        Assert.Equal(CarStatus.Disqualified, stage.Race.Status[1]);
    }

    [Fact]
    public void Who_leaves_has_retired_after_two_minutes_and_may_come_back()
    {
        var stage = LapsStage.Started(3);
        stage.Cars[2].Away = true;      // never started
        stage.RunTo(1.5);
        stage.Cars[1].Away = true;
        stage.Run(5);
        Assert.Equal(CarStatus.None, stage.Race.Status[1]);         // it blinks
        stage.Run(20);
        Assert.Equal((CarStatus.Gone, 0), (stage.Race.Status[1], stage.Count(RaceEventKind.Retired)));
        stage.Run(300);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.Retired, 1), stage.Count(RaceEventKind.Retired)));
        stage.Cars[1].Away = false;
        stage.Run(3);
        Assert.Equal((1, CarStatus.None), (stage.Count(RaceEventKind.BackUnderway, 1), stage.Race.Status[1]));
        Assert.False(stage.Pits(1).Complete);       // five minutes unseen: a stop is possible
        Assert.Equal(-1, stage.Pits(1).StintLaps);
        stage.RunTo(8.95);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(9.1);
        stage.Cars[0].Away = true;
        stage.Run(200);
        Assert.Equal((CarStatus.Finished, 0), (stage.Race.Status[0], stage.Count(RaceEventKind.Retired, 0)));
    }

    [Fact]
    public void A_car_that_stands_on_the_track_is_told_once_but_not_the_grid()
    {
        var stage = new LapsStage(20, at: -0.001);
        foreach (var car in stage.Cars) car.Stands = true;
        stage.Run(30);
        stage.Phase = SessionPhase.Racing;
        stage.Run(3);
        foreach (var car in stage.Cars) car.Stands = false;
        stage.RunTo(1.5);
        Assert.Equal(0, stage.Count(RaceEventKind.CarStopped));
        stage.Cars[7].Stands = true;
        stage.Run(12);
        Assert.Equal((CarStatus.Stopped, 1, 1), (stage.Race.Status[7], stage.Count(RaceEventKind.CarStopped, 7), stage.Count(RaceEventKind.CarStopped)));
        Assert.Equal((2f, Trust.Estimated), (stage.Race.Status.Incidents(7).Value, stage.Race.Status.Incidents(7).Trust));
        stage.Cars[7].Stands = false;
        stage.Run(5);
        Assert.Equal((1, 1), (stage.Count(RaceEventKind.BackUnderway, 7), stage.Count(RaceEventKind.CarStopped)));
    }

    [Fact]
    public void A_full_field_costs_no_memory_while_it_drives()
    {
        var stage = LapsStage.Started(Frame.MaxCars);
        stage.Step = 0.25;
        stage.RunTo(5.4);
        var before = GC.GetAllocatedBytesForCurrentThread();
        stage.Run(10);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
