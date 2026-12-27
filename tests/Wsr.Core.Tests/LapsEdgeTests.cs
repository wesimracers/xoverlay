using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What goes wrong with laps on a real evening: seen in recorded races, told by the research, or done by a game reader.</summary>
public sealed class LapsEdgeTests
{
    /// <summary>Why laps do not count, without the cars ahead: they are always there on this stage.</summary>
    private static LapMarks[] Marks(LapsStage stage, int car) => [.. stage.Laps(car).All.ToArray().Select(lap => lap.Marks & ~LapMarks.Traffic)];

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

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public void A_car_that_blinks_on_the_line_loses_no_lap(double seconds, bool incomplete)
    {
        var stage = LapsStage.Started(2);
        for (var lap = 0; lap < 5; lap++)
        {
            stage.Cars[1].LapTime = 60 + lap;
            stage.RunTo(lap + 0.99, 1);
            if (lap == 2) stage.Cars[1].Twist = _ => CarSample.Unknown;
            stage.Run(seconds);
            stage.Cars[1].Twist = null;
            stage.RunTo(lap + 1.001, 1);
        }
        stage.Run(5);
        Assert.Equal([LapMarks.First, 0, incomplete ? LapMarks.Incomplete : 0, 0, 0], Marks(stage, 1));
        Assert.Equal([60, 61, 62, 63, 64], stage.Laps(1).All.ToArray().Select(lap => (int)Math.Round(lap.Time)));
        Assert.Equal(63, stage.Laps(1).All[3].EndedAt - stage.Laps(1).All[2].EndedAt, incomplete ? 4 : 0.1);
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

    /// <summary>His words: "I prefer also the invalid laps to consider for best-lap", as his old overlay had it. What the game itself calls the best lap stays what it is.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_best_of_all_laps_takes_one_that_the_game_does_not_count(Sim sim)
    {
        var stage = LapsStage.Started(1, sim);
        var (car, best) = (stage.Cars[0], float.NaN);
        // iRacing keeps its own best lap, and a lap that it does not take stays below it.
        if (sim == Sim.IRacing) car.Twist = sample => sample with { BestLap = best = float.MinNumber(best, sample.LastLap) };
        stage.RunTo(3);
        (car.LapTime, car.Flags, car.Silent) = (55, CarFlags.LapInvalid, true);
        stage.RunTo(4);
        (car.LapTime, car.Flags, car.Silent) = (59, CarFlags.None, false);
        stage.RunTo(5.1);
        Assert.Equal(55, stage.Race.Laps.BestOfAll(0), 0.05);
        Assert.Equal(59, stage.Race.Laps.ClassBest(1), 0.01);
        if (sim == Sim.IRacing) Assert.Equal(59, stage.Race.Laps.BestOf(0), 0.01);
        // A lap on which he came into the pits or was towed there is nobody's best lap, however short it was.
        car.LapTime = 40;
        // The game has its own best lap, and for that an in-lap is a lap like any other. Here it stays what it was.
        car.Twist = static sample => sample with { BestLap = 59 };
        stage.Stop(0, 2);
        stage.RunTo(7.05);
        Assert.True(stage.Laps(0).All[^1].Time < 55);
        Assert.Equal(55, stage.Race.Laps.BestOfAll(0), 0.05);
    }

    /// <summary>On half a mile a lap takes fifteen seconds. Nobody ever had a best lap there, and nobody the fastest one.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_lap_of_a_small_oval_can_be_the_best_one(Sim sim)
    {
        var stage = LapsStage.Started(1, sim);
        var car = stage.Cars[0];
        if (sim == Sim.IRacing) car.Twist = sample => sample with { BestLap = sample.LastLap };
        car.LapTime = 15;
        stage.RunTo(3);
        car.LapTime = 14.6;
        stage.RunTo(4.5);
        Assert.Equal((14.6, 14.6), (Math.Round(stage.Laps(0).Best, 2), Math.Round(stage.Race.Laps.ClassBest(1), 2)));
        Assert.Equal(1, stage.Count(RaceEventKind.ClassBest));
    }

    /// <summary>
    /// In Monza the green flag falls behind the line, and iRacing counts the first lap from there: in two of three recorded races it was three seconds shorter than any other. Nobody ever
    /// had the fastest lap of the class then. The game takes neither that one nor a lap with points for a best lap.
    /// </summary>
    [Fact]
    public void The_first_lap_of_a_race_and_one_with_points_are_nobodys_best_lap()
    {
        var stage = LapsStage.Started(1);
        var car = stage.Cars[0];
        car.Twist = sample => sample with { LastLap = sample.LapsCompleted == 1 && sample.LastLap > 0 ? 57.2f : sample.LastLap };
        stage.RunTo(1.9);
        Assert.Equal(57.2, stage.Laps(0).All[0].Time, 0.01);
        Assert.True(float.IsNaN(stage.Laps(0).Best) && float.IsNaN(stage.Race.Laps.ClassBest(1)), $"{stage.Laps(0).Best}, {stage.Race.Laps.ClassBest(1)}");
        // He has points on the second lap: it has a time, and the game has no best lap for him yet.
        stage.RunTo(2.9);
        Assert.Equal((60, float.NaN), (Math.Round(stage.Laps(0).Best, 2), stage.Race.Laps.ClassBest(1)));
        // The third one counts, and the fourth is faster.
        car.BestLap = 60;
        stage.RunTo(3.0);
        car.LapTime = 59;
        stage.RunTo(3.9);
        Assert.Equal((60, 60), (Math.Round(stage.Laps(0).Best, 2), Math.Round(stage.Race.Laps.ClassBest(1), 2)));
        stage.RunTo(4.0);
        car.BestLap = 59;
        stage.RunTo(4.2);
        Assert.Equal(59, stage.Race.Laps.ClassBest(1), 0.01);
        Assert.Equal([59], stage.Events.Where(happened => happened.Kind == RaceEventKind.ClassBest).Select(happened => (int)Math.Round(happened.Value)));      // the first one is no news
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
    public void A_full_field_costs_no_memory_while_it_drives()
    {
        var stage = LapsStage.Started(Frame.MaxCars);
        stage.Step = 0.25;
        stage.RunTo(5.4);
        Garbage.AssertNone(() => Garbage.Of(() => stage.Run(8)));
    }

    [Fact]
    public void A_finish_told_a_moment_before_the_line_does_not_swallow_the_last_lap()
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.RunTo(5.001);
        (stage.Phase, stage.Cars[0].Outcome) = (SessionPhase.Checkered, CarOutcome.Finished);
        // The server knows it a second before the car is there on our screen.
        stage.Cars[1].LapTime = 100;
        stage.Run(0.5);
        Assert.InRange(stage.Cars[1].Distance, 4.985, 4.998);
        stage.Cars[1].Outcome = CarOutcome.Finished;
        stage.Run(20);
        Assert.Equal((5, 5), (stage.Laps(0).All.Length, stage.Laps(1).All.Length));
        Assert.True(stage.Laps(0).Finished && stage.Laps(1).Finished);
    }

    [Theory]
    [InlineData(0)]         // the flag and the winner come in the same picture
    [InlineData(3)]         // or he is some seconds on his way when it comes
    public void Who_has_just_begun_a_lap_when_the_flag_appears_has_won(double later)
    {
        var stage = LapsStage.Started(3);
        stage.RunTo(4.9999);
        stage.Run(later);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(5.06);
        Assert.Equal((true, true, true), (stage.Laps(0).Finished, stage.Laps(1).Finished, stage.Laps(2).Finished));
        Assert.Equal(stage.Laps(0).RunningSince, stage.Race.Session.WonAt);
        stage.Run(120, () => { foreach (var car in stage.Cars) car.Laps = 5; });
        Assert.Equal((5, 5, 5), (stage.Laps(0).All.Length, stage.Laps(1).All.Length, stage.Laps(2).All.Length));
    }

    [Fact]
    public void The_last_lap_is_told_once_and_only_when_it_begins()
    {
        // A race over seven laps.
        var stage = LapsStage.Started(2);
        stage.LapLimit = 7;
        stage.RunTo(5.9);
        Assert.Equal(0, stage.Count(RaceEventKind.LastLap));
        stage.RunTo(6.01);
        Assert.Equal(1, stage.Count(RaceEventKind.LastLap));
        stage.RunTo(7.5);
        Assert.Equal(1, stage.Count(RaceEventKind.LastLap));

        // A race over time: the clock has run out and we come round long before the leader.
        stage = LapsStage.Started(2);
        (stage.Cars[0].LapTime, stage.Left) = (66, 4000);
        stage.RunTo(5.5);
        stage.Left = 0;
        foreach (var car in stage.Cars) car.Place = car.ClassPlace = car == stage.Cars[0] ? 2 : 1;
        stage.RunTo(5.98);
        Assert.Equal(0, stage.Count(RaceEventKind.LastLap));
        stage.RunTo(6.02);
        Assert.Equal(1, stage.Count(RaceEventKind.LastLap));

        // The same moment is the finish when we lead.
        stage = LapsStage.Started(2);
        stage.RunTo(5.5);
        stage.Left = 0;
        foreach (var car in stage.Cars) car.Place = car == stage.Cars[0] ? 1 : 2;
        stage.RunTo(5.98);
        var told = stage.Count(RaceEventKind.LastLap);
        stage.RunTo(6.02);
        Assert.Equal(told, stage.Count(RaceEventKind.LastLap));
    }

    /// <summary>LMU: every class has its own green flag. For a GT3 driver the race is still on the formation lap while the prototypes are racing.</summary>
    [Fact]
    public void The_faster_class_is_on_its_first_lap_before_our_green_flag()
    {
        var stage = new LapsStage(3, sim: Sim.LeMansUltimate, at: -0.2);
        stage.Cars[2].Distance = -0.9;      // our class, a minute behind
        stage.Run(12);
        stage.RunTo(0.6);                   // the prototypes have crossed the line, our reader still says formation lap
        stage.Phase = SessionPhase.Racing;
        stage.RunTo(3.2, 2);
        Assert.True(stage.Race.Session.SawStart);
        Assert.Equal([1, 2, 3], stage.Laps(0).All[..3].ToArray().Select(lap => lap.Number));
        Assert.Equal([LapMarks.First, 0, 0], Marks(stage, 0)[..3]);
        Assert.Equal([LapMarks.First, 0, 0], Marks(stage, 2));
        Assert.All(stage.Cars.Select((_, car) => stage.Pits(car)), pits => Assert.Equal((true, 0), (pits.Complete, pits.Count)));
    }

    [Fact]
    public void Another_session_at_any_moment_leaves_nothing_behind()
    {
        for (var moment = 0; moment < 6; moment++)
        {
            var stage = LapsStage.Started(3, Sim.LeMansUltimate);
            stage.Cars[1].Penalties = 0;
            stage.RunTo(1.3);
            if (moment == 1) stage.RunTo(2.001);                                      // a lap waits for its time
            if (moment == 2) stage.Stop(1, 0);                                        // just out of the pits
            if (moment == 3) (stage.Cars[1].Stands, stage.Flags) = (true, TrackFlags.Caution);
            if (moment == 3) stage.Run(10);
            if (moment == 4) { stage.Cars[1].Penalties = 1; stage.Run(1); }
            if (moment == 5) { stage.Cars[2].Away = true; stage.Run(130); }           // retired
            var before = stage.Events.Count;
            stage.NextSession(SessionKind.Race, SessionPhase.Formation);
            stage.Flags = TrackFlags.None;
            foreach (var car in stage.Cars) (car.Stands, car.Away, car.Penalties, car.LastLap, car.Distance) = (false, false, 0, float.NaN, car.Distance - Math.Floor(car.Distance) - 1);
            stage.Run(3);
            Assert.Equal(before, stage.Events.Count);
            stage.Run(9);
            Assert.Equal([RaceEventKind.SessionStarted], stage.Events[before..].Select(happened => happened.Kind));
            stage.Phase = SessionPhase.Racing;
            while (stage.Cars.Any(car => car.Distance < 1.1)) stage.Run(0.1);
            Assert.True(stage.Race.Session.SawStart);
            for (var car = 0; car < 3; car++)
            {
                Assert.Equal((1, 1, true, 0), (stage.Laps(car).All[0].Number, (int)stage.Laps(car).All[0].StintLap, stage.Pits(car).Complete, stage.Pits(car).Stops.Length));
                Assert.Equal((CarStatus.None, 0), (stage.Race.Status[car], stage.Race.Status.OpenPenalties(car)));
            }
            Assert.DoesNotContain(stage.Events[before..], happened => happened.Kind is RaceEventKind.CautionStarted or RaceEventKind.CautionEnded or RaceEventKind.PitEntered or RaceEventKind.PitExited or RaceEventKind.PenaltyGiven
                or RaceEventKind.PenaltyServed or RaceEventKind.Retired or RaceEventKind.CarStopped or RaceEventKind.BackUnderway or RaceEventKind.PersonalBest or RaceEventKind.DriverChanged or RaceEventKind.WetnessChanged);
        }
    }

    [Theory]
    [InlineData(0.3)]
    [InlineData(1.0)]
    public void A_counter_that_wavers_at_the_line_loses_no_lap(double seconds)
    {
        var stage = LapsStage.Started(1);
        var car = stage.Cars[0];
        car.Twist = sample =>
        {
            var into = (car.Distance - Math.Floor(car.Distance)) * 60;
            return car.Distance > 1 && into > 0.2 && into < 0.2 + seconds ? sample with { LapsCompleted = sample.LapsCompleted - 1, Lap = sample.Lap - 1 } : sample;
        };
        stage.RunTo(4.2);
        Assert.Equal([1, 2, 3, 4], stage.Laps(0).All.ToArray().Select(lap => lap.Number));
        Assert.Equal([LapMarks.First, 0, 0, 0], Marks(stage, 0));
        Assert.All(stage.Laps(0).All.ToArray(), lap => Assert.Equal(60, lap.Time, 0.01));
    }

    [Fact]
    public void A_lap_counted_a_hair_before_the_line_ends_on_the_line()
    {
        // iRacing, one crossing in twenty: the counter is up, the place is still -0.00003, which its reader holds just below 1.
        var stage = LapsStage.Started(1);
        var car = stage.Cars[0];
        car.Twist = sample => car.Distance > 1 && sample.LapFraction < 0.0017f ? sample with { LapFraction = MathF.BitDecrement(1) } : sample;
        stage.RunTo(4.1);
        Assert.Equal([LapMarks.First, 0, 0, 0], Marks(stage, 0));
        for (var lap = 1; lap < 4; lap++) Assert.Equal(60, stage.Laps(0).All[lap].EndedAt - stage.Laps(0).All[lap - 1].EndedAt, 0.001);
        Assert.Equal(stage.Laps(0).All[3].EndedAt, stage.Laps(0).RunningSince);
    }

    /// <summary>LMU: behind the line the distance runs on in the pit lane and is held just under one lap, while the counter goes up.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(1000)]      // not before the car comes out
    public void In_the_pit_lane_the_counter_ends_the_lap(double late)
    {
        var stage = LapsStage.Started(2, Sim.LeMansUltimate);
        stage.PublishAfter = 0;
        var car = stage.Cars[1];
        double line = double.NaN;
        var (lap, last) = (0, float.NaN);
        car.Twist = sample =>
        {
            var whole = (int)Math.Floor(car.Distance);
            if (whole != lap) (lap, line) = (whole, stage.Time);
            var behind = car.OnPitRoad && car.Distance > 0.5 && car.Distance - whole < 0.5;
            var counted = behind && stage.Time - line < late ? whole - 1 : whole;
            // The game shows the time together with the lap, the counter arrives here up to two seconds later.
            if (!behind || counted == whole || late <= 2) last = sample.LastLap;
            return behind ? sample with { LapFraction = MathF.BitDecrement(1), LapsCompleted = counted, Lap = counted + 1, LastLap = last } : sample;
        };
        stage.RunTo(3.5, 1);
        stage.Stop(1, 30);
        stage.RunTo(7.2, 1);
        var laps = stage.Laps(1).All.ToArray();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], laps.Select(one => one.Number));
        Assert.All(laps, one => Assert.True(one.Time > 0, $"{one}"));
        Assert.Equal([LapMarks.First, 0, 0, LapMarks.In, LapMarks.Out, LapMarks.FreshTyres, 0], laps.Select((one, i) => one.Marks & ~LapMarks.Traffic & ~LapMarks.Slow & ~(i == 3 && late > 2 ? LapMarks.Out : 0)));
        for (var i = 1; i < laps.Length; i++) Assert.Equal(laps[i].Time, laps[i].EndedAt - laps[i - 1].EndedAt, Math.Min(late, 37) + 0.2);
        Assert.Equal([1, 2, 3, 4, 1, 2, 3], laps.Select(one => (int)one.StintLap));
        Assert.Equal(1, stage.Pits(1).Stops.Length);
    }

    [Fact]
    public void A_time_shown_just_before_the_line_belongs_to_the_lap_and_is_news()
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        stage.PublishAfter = 0;
        var car = stage.Cars[0];
        // The timing line lies 20 metres before the start line: lap time and best lap are there first. Every lap is a little faster.
        car.Twist = sample => Math.Floor(car.Distance + 0.005) is >= 1 and var done ? sample with { LastLap = 60.1f - ((float)done / 100), BestLap = 60.1f - ((float)done / 100) } : sample;
        stage.RunTo(4.01);
        Assert.Equal([60.09, 60.08, 60.07, 60.06], stage.Laps(0).All.ToArray().Select(lap => Math.Round(lap.Time, 2)));
        Assert.Equal(2, stage.Count(RaceEventKind.PersonalBest));
    }

    [Fact]
    public void An_invalid_lap_stays_invalid_when_the_sign_goes_out_at_the_line()
    {
        var stage = LapsStage.Started(1, Sim.LeMansUltimate);
        var car = stage.Cars[0];
        car.Twist = sample => sample with { Flags = car.Distance is (> 1.5 and < 1.996) or (> 2.5 and < 3.006) or (> 4.001 and < 4.999) ? CarFlags.LapInvalid : CarFlags.None };
        stage.RunTo(6.1);
        Assert.Equal([LapMarks.First, LapMarks.Invalid, LapMarks.Invalid, 0, LapMarks.Invalid, 0], Marks(stage, 0));
    }

    [Fact]
    public void Alone_on_the_track()
    {
        var stage = LapsStage.Started(1);
        stage.RunTo(6.96);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(7.1);
        Assert.Equal((7, true, CarStatus.Finished), (stage.Laps(0).All.Length, stage.Laps(0).Finished, stage.Race.Status[0]));
        Assert.Equal(stage.Laps(0).All[6].EndedAt, stage.Race.Session.WonAt);
        Assert.Equal(60, stage.Laps(0).AverageOf(5), 0.01);
    }

    [Fact]
    public void Nonsense_from_the_game_breaks_nothing()
    {
        var problems = new List<string>();
        void Listen(string text) { lock (problems) problems.Add(text); }
        Util.Log.Written += Listen;
        var dice = new Random(5);
        float Odd(float value) => dice.Next(12) switch { 0 => 0, 1 => -1, 2 => float.NaN, 3 => float.PositiveInfinity, 4 => 1e9f, _ => value };
        int OddCount(int value) => dice.Next(12) switch { 0 => 0, 1 => -1, 2 => 32767, 3 => int.MinValue, _ => value };
        foreach (var sim in new[] { Sim.IRacing, Sim.LeMansUltimate, Sim.RFactor2 })
        {
            var stage = LapsStage.Started(12, sim);
            foreach (var car in stage.Cars)
                car.Twist = sample => dice.Next(3) > 0 ? sample : sample with
                {
                    LapFraction = Odd(sample.LapFraction), LapsCompleted = OddCount(sample.LapsCompleted), LastLap = Odd(sample.LastLap), BestLap = Odd(sample.BestLap), Speed = Odd(sample.Speed), SeenAt = Odd((float)sample.SeenAt),
                    PenaltyCount = dice.Next(40) == 0 ? OddCount(1) : 0, PitStops = OddCount(sample.PitStops), EnergyFraction = Odd(0.5f), OnPitRoad = dice.Next(20) == 0, Spot = (TrackSpot)dice.Next(-1, 4), Tyre = (char)dice.Next(100),
                };
            stage.Cockpit = player => (player.FuelLitres, player.Incidents, player.RepairSeconds) = (Odd(50), OddCount(3), Odd(10));
            stage.Run(100, () =>
            {
                stage.Weather = stage.Weather with { Wetness = (byte)dice.Next(256), Rain = Odd(0.2f) };
                if (dice.Next(200) == 0) stage.Time += dice.Next(-4, 60);
                stage.Left = dice.Next(5) == 0 ? double.NaN : dice.Next(-10, 4000);
            });
            for (var car = 0; car < 12; car++)
            {
                stage.Laps(car).AverageOf(5);
                stage.Race.Status.Incidents(car);
                var numbers = stage.Laps(car).All.ToArray().Select(lap => lap.Number).ToArray();
                Assert.Equal(numbers.Distinct().Order(), numbers);
            }
            stage.Race.Pits.BestDriven(1);
            Assert.InRange(stage.Events.Count, 2, 200);
        }
        Util.Log.Written -= Listen;
        string[] ours = [nameof(SessionTracker), nameof(LapBook), nameof(PitBook), nameof(CarStatusBoard), nameof(RaceEventLog)];
        lock (problems) Assert.DoesNotContain(problems, text => ours.Any(name => text.Contains(name + ":", StringComparison.Ordinal)));
    }
}
