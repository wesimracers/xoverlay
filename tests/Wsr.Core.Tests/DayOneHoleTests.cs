using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>Cars come into the pits and leave them while nobody watches: the app was being started again.</summary>
public sealed class DayOneHoleTests
{
    private const int Rival = 1;

    /// <summary>The game goes on without us.</summary>
    private static void Miss(LapsStage stage, double seconds)
    {
        for (var steps = (int)Math.Round(seconds / stage.Step); steps > 0; steps--)
        {
            stage.Time += stage.Step;
            stage.Clock += stage.Step;
            foreach (var car in stage.Cars) car.Move(stage.Time, stage.Step, stage.PublishAfter);
        }
    }

    /// <summary>A race in its fourth lap; the cars of LMU count their stops.</summary>
    private static LapsStage Race(Sim sim)
    {
        var stage = LapsStage.Started(3, sim);
        foreach (var car in stage.Cars) car.PitStops = sim == Sim.LeMansUltimate ? 0 : -1;
        stage.RunTo(3.5);
        return stage;
    }

    private static void DriveIn(LapsStage stage, int car, double lap)
    {
        stage.RunTo(lap + 0.95, car);
        (stage.Cars[car].Spot, stage.Cars[car].OnPitRoad, stage.Cars[car].Slower) = (TrackSpot.PitLane, true, 2);
    }

    private static void Stand(LapsStage stage, int car) => (stage.Cars[car].Stands, stage.Cars[car].Spot) = (true, TrackSpot.PitStall);

    private static void DriveOff(LapsStage stage, int car)
    {
        (stage.Cars[car].Stands, stage.Cars[car].Spot) = (false, TrackSpot.PitLane);
        if (stage.Cars[car].PitStops >= 0) stage.Cars[car].PitStops++;
    }

    private static void DriveOut(LapsStage stage, int car) => (stage.Cars[car].Spot, stage.Cars[car].OnPitRoad, stage.Cars[car].Slower) = (TrackSpot.OnTrack, false, 1);

    [Theory]
    [InlineData(Sim.IRacing, 5)]
    [InlineData(Sim.IRacing, 30)]
    [InlineData(Sim.LeMansUltimate, 5)]
    [InlineData(Sim.LeMansUltimate, 30)]
    public void A_stop_whose_end_nobody_saw_counts_but_nobody_says_how_long_it_was(Sim sim, double unseen)
    {
        var stage = Race(sim);
        DriveIn(stage, Rival, 3);
        stage.RunTo(4.02, Rival);
        Stand(stage, Rival);
        stage.Run(6);
        Miss(stage, unseen);
        DriveOff(stage, Rival);
        Miss(stage, 4);
        DriveOut(stage, Rival);
        stage.Run(3);
        var stop = Assert.Single(stage.Pits(Rival).Stops.ToArray());
        Assert.Equal((4, false, false), (stop.Lap, stop.DriveThrough, stop.NewTyres));
        Assert.True(float.IsNaN(stop.StandSeconds) && float.IsNaN(stop.LaneSeconds) && float.IsNaN(stage.Pits(Rival).LaneSeconds));
        Assert.InRange(stage.Events.Single(happened => happened.Kind == RaceEventKind.PitExited).Before, 2, 7);
        Assert.False(stage.Race.Pits.BestDriven(1).IsKnown);
        stage.RunTo(6.1, Rival);
        Assert.Equal((1, true, 2, 4), (stage.Pits(Rival).Count, stage.Pits(Rival).Complete, stage.Pits(Rival).StintLaps, stage.Pits(Rival).LastStopLap));
        Assert.Equal(-1, stage.Race.Tyres.LapsOf(Rival));
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Who_drove_in_before_and_is_out_again_has_perhaps_stopped_unless_the_game_counts(Sim sim)
    {
        foreach (var stopped in (bool[])[true, false])
        {
            var stage = Race(sim);
            DriveIn(stage, Rival, 3);
            stage.Run(2);
            Miss(stage, 12);
            if (stopped) DriveOff(stage, Rival);
            Miss(stage, 2);
            DriveOut(stage, Rival);
            stage.RunTo(6.1, Rival);
            var pits = stage.Pits(Rival);
            Assert.Equal(sim == Sim.IRacing ? (-1, -1, 0) : stopped ? (1, 2, 1) : (0, 6, 0), (pits.Count, pits.StintLaps, pits.Stops.Length));
            Assert.Equal(sim != Sim.IRacing, pits.Complete);
        }
    }

    /// <summary>A minute without us: who has come as far as always had no time for a stop, who is half a minute late may have made one.</summary>
    [Fact]
    public void Who_has_come_as_far_as_always_has_not_stopped()
    {
        var stage = Race(Sim.IRacing);
        Miss(stage, 20);
        stage.Cars[2].Stands = true;
        Miss(stage, 25);
        stage.Cars[2].Stands = false;
        Miss(stage, 45);
        stage.RunTo(6.1, 2);
        Assert.Equal((0, true, stage.Cars[Rival].Sample(0).LapsCompleted), (stage.Pits(Rival).Count, stage.Pits(Rival).Complete, stage.Pits(Rival).StintLaps));
        Assert.Equal((-1, false, -1), (stage.Pits(2).Count, stage.Pits(2).Complete, stage.Pits(2).StintLaps));
        Assert.True(stage.Laps(Rival).All.ToArray().Count(lap => (lap.Marks & LapMarks.Incomplete) != 0) is 1 or 2);
    }

    /// <summary>
    /// The app was away for 46 seconds of a race at Le Mans while everybody drove along the long straight, a quarter of the road in a fifth of the lap. 17 of 18
    /// rivals seemed to have been somewhere else, and until they stopped again nobody knew anything about their stops. In the first lap it was always so.
    /// </summary>
    [Fact]
    public void Who_drives_on_a_long_straight_has_not_stopped_either()
    {
        var road = new DemoTrack("Long straight", 9000, [.. Enumerable.Range(0, 12).Select(i => new Bend(0.02f + (i * 0.035f), 130, i % 2 == 0 ? 35 : -35))]);
        var (race, frame, lost) = (new RaceState(NoKnowledge.Instance), new Frame(), new List<string>());
        var game = new RaceSimulator(new DemoScript { Track = road, Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Player = 1, Formation = 10 });
        for (var hole = 60; hole < 2000; hole += 340)
        {
            game.RunUntil(hole, 0.1, frame, _ => race.Update(frame, game.Info));
            game.RunUntil(hole + 46, 0.1, frame, _ => { });
            game.RunUntil(hole + 47, 0.1, frame, _ => race.Update(frame, game.Info));
            lost.AddRange(Enumerable.Range(0, game.CarCount).Where(car => !race.Pits[car].Complete).Select(car => $"car {car} at {hole} s"));
        }
        Assert.True(lost.Count == 0, string.Join(", ", lost));
    }

    /// <summary>iRacing: he presses Esc in the middle of a lap and sits in his box just when he could have driven there. That is no stop.</summary>
    [Fact]
    public void Who_was_put_into_his_box_has_not_driven_there()
    {
        var stage = new LapsStage(1, SessionKind.Practice, at: 0.9, phase: SessionPhase.Racing);
        stage.RunTo(3.6);
        var car = stage.Cars[0];
        car.Away = true;
        stage.Run(25);
        (car.Away, car.Distance, car.Spot, car.OnPitRoad, car.Stands) = (false, 3.02, TrackSpot.PitStall, true, true);
        stage.Run(10);
        DriveOff(stage, 0);
        stage.RunTo(3.05);
        DriveOut(stage, 0);
        stage.RunTo(3.3);
        Assert.Empty(stage.Pits(0).Stops.ToArray());
    }

    /// <summary>For some seconds the game counts nonsense. Whoever fills a list up to such a lap takes all the memory of the PC.</summary>
    [Fact]
    public void A_number_of_laps_that_makes_no_sense_fills_no_memory()
    {
        var stage = Race(Sim.IRacing);
        stage.Cars[0].Laps = 20_000_000;
        var before = GC.GetAllocatedBytesForCurrentThread();
        stage.Run(12);
        stage.Cars[0].Laps = null;
        stage.RunTo(5.2);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20_000_000);
    }

    /// <summary>
    /// LMU holds a car in its place at the line for a moment. Seen again just there it looks as if the lap before had ended only now, and
    /// the time of that one still stands there when the next line comes.
    /// </summary>
    [Fact]
    public void A_lap_whose_start_nobody_saw_does_not_get_the_time_of_the_one_before()
    {
        var stage = Race(Sim.LeMansUltimate);
        var rival = stage.Cars[Rival];
        rival.LapTime = 59;
        Miss(stage, 31);
        rival.LapTime = 57;                 // of his fifth lap, which has just begun
        Miss(stage, 54.5);
        var back = stage.Time;
        rival.Twist = seen => stage.Time < back + 0.15 ? seen with { LapFraction = 0.999995f } : seen;
        stage.Run(8);
        var lap = stage.Laps(Rival).All.ToArray().Single(lap => lap.Number == 5);
        Assert.True((lap.Marks & LapMarks.Incomplete) != 0 && !(lap.Time > 58), $"{lap.Time} s, {lap.Marks}");
    }

    /// <summary>All that was seen of them is the slow lap after the start. Faster laps while nobody looked, with a stop between them, take just as long as laps like that one.</summary>
    [Fact]
    public void A_slow_first_lap_does_not_hide_a_stop()
    {
        var stage = LapsStage.Started(3);
        foreach (var car in stage.Cars) car.LapTime = 68;
        stage.RunTo(1.3);
        foreach (var car in stage.Cars) (car.LapTime, car.BestLap) = (60, 60);
        Miss(stage, 100);
        stage.Cars[Rival].Stands = true;
        Miss(stage, 24);
        stage.Cars[Rival].Stands = false;
        Miss(stage, 56);
        stage.Run(3);
        Assert.Equal((-1, false, -1), (stage.Pits(Rival).Count, stage.Pits(Rival).Complete, stage.Pits(Rival).StintLaps));
        Assert.Equal((0, true, 4), (stage.Pits(2).Count, stage.Pits(2).Complete, stage.Pits(2).StintLaps));
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Who_is_found_in_his_box_begins_a_new_stint_on_unknown_tyres(Sim sim)
    {
        var stage = Race(sim);
        Miss(stage, 28);
        DriveIn(stage, Rival, 3);
        Miss(stage, 9);
        Stand(stage, Rival);
        Miss(stage, 12);
        stage.Run(3);
        // Where the game counts he has not stopped before: he is just doing it.
        Assert.Equal(sim == Sim.IRacing ? -1 : 4, stage.Pits(Rival).StintLaps);
        DriveOff(stage, Rival);
        stage.Run(3);
        DriveOut(stage, Rival);
        stage.RunTo(7.1, Rival);
        Assert.Equal((sim == Sim.IRacing ? -1 : 1, 0), (stage.Pits(Rival).Count, stage.Pits(Rival).Stops.Length));
        Assert.Equal((stage.Cars[Rival].Sample(0).LapsCompleted - 4, -1), (stage.Pits(Rival).StintLaps, stage.Race.Tyres.LapsOf(Rival)));
    }

    /// <summary>The app comes to a race that is under way, or its recording begins there, and a car is just in the pit lane: nobody knows what it did before, and a drive-through begins no new stint.</summary>
    [Theory]
    [InlineData(Sim.IRacing, true)]
    [InlineData(Sim.IRacing, false)]
    [InlineData(Sim.LeMansUltimate, true)]
    [InlineData(Sim.LeMansUltimate, false)]
    public void Who_is_in_the_lane_at_first_sight_has_perhaps_not_changed_his_tyres(Sim sim, bool stands)
    {
        var stage = LapsStage.Started(3, sim);
        foreach (var car in stage.Cars) car.PitStops = sim == Sim.LeMansUltimate ? 1 : -1;
        Miss(stage, 330);
        stage.Cars[Rival].OnPitRoad = true;
        (stage.Cars[Rival].Spot, stage.Cars[Rival].Slower) = (TrackSpot.PitLane, 2);
        stage.Race.Forget();
        stage.Run(8);
        if (stands)
        {
            Stand(stage, Rival);
            stage.Run(25);
            DriveOff(stage, Rival);
            stage.Run(3);
        }
        DriveOut(stage, Rival);
        stage.Run(3);
        var pits = stage.Pits(Rival);
        Assert.Equal((stands, -1, false), (pits.StintLaps >= 0, stage.Race.Tyres.LapsOf(Rival), pits.Complete));
        Assert.Equal(sim == Sim.IRacing ? -1 : stands ? 2 : 1, pits.Count);
    }

    /// <summary>While the app was away a rival has stopped, and then he has lost the connection: until he is seen again nobody says that he has not stopped.</summary>
    [Fact]
    public void Who_has_gone_while_nobody_looked_may_have_stopped_before()
    {
        var stage = Race(Sim.IRacing);
        Miss(stage, 60);
        stage.Cars[Rival].Away = true;
        stage.Run(3);
        Assert.Equal((-1, false, -1), (stage.Pits(Rival).Count, stage.Pits(Rival).Complete, stage.Pits(Rival).StintLaps));
        Assert.Equal((0, true, 4), (stage.Pits(2).Count, stage.Pits(2).Complete, stage.Pits(2).StintLaps));
    }

    /// <summary>He has left the server after his last lap. The game's list of results still counts that lap, some seconds later.</summary>
    [Fact]
    public void Who_has_gone_home_has_driven_his_last_lap_too()
    {
        var stage = Race(Sim.IRacing);
        (stage.Cars[Rival].Away, stage.Cars[Rival].Reported) = (true, true);
        stage.Run(2);
        Assert.Equal(3, stage.Pits(Rival).StintLaps);
        stage.RunTo(4.1, Rival);
        Assert.Equal((0, 4), (stage.Pits(Rival).Count, stage.Pits(Rival).StintLaps));
        stage.Cars[Rival].Laps = 3;
        stage.Run(2);
        Assert.Equal(4, stage.Pits(Rival).StintLaps);
    }

    /// <summary>A long repair: the app was away for five minutes, and the car has not moved.</summary>
    [Fact]
    public void Who_stands_in_the_same_place_has_stood_there_all_the_time()
    {
        var stage = Race(Sim.IRacing);
        DriveIn(stage, Rival, 3);
        stage.RunTo(4.02, Rival);
        Stand(stage, Rival);
        stage.Run(6);
        Miss(stage, 300);
        stage.Run(6);
        DriveOff(stage, Rival);
        stage.Run(3);
        DriveOut(stage, Rival);
        stage.RunTo(5.1, Rival);
        var stop = Assert.Single(stage.Pits(Rival).Stops.ToArray());
        Assert.Equal(312, stop.StandSeconds, 0.5);
        Assert.True(stop.NewTyres);
        Assert.Equal((1, 1), (stage.Pits(Rival).Count, stage.Pits(Rival).StintLaps));
    }

    [Fact]
    public void In_the_lane_before_and_a_lap_later_again_is_not_one_long_visit()
    {
        var stage = Race(Sim.IRacing);
        DriveIn(stage, Rival, 3);
        stage.RunTo(4.02, Rival);
        Stand(stage, Rival);
        stage.Run(6);
        DriveOff(stage, Rival);
        stage.Run(0.5);
        Miss(stage, 4);
        DriveOut(stage, Rival);
        Miss(stage, 55);
        (stage.Cars[Rival].Spot, stage.Cars[Rival].OnPitRoad, stage.Cars[Rival].Slower) = (TrackSpot.PitLane, true, 2);
        Miss(stage, 8);
        stage.Run(3);
        Assert.True(float.IsNaN(stage.Pits(Rival).LaneSeconds));
        stage.Run(3);
        Assert.Equal(6, stage.Pits(Rival).LaneSeconds, 0.2);
        Stand(stage, Rival);
        stage.Run(3);
        DriveOff(stage, Rival);
        stage.Run(1);
        DriveOut(stage, Rival);
        stage.RunTo(7.1, Rival);
        Assert.Equal((-1, 2), (stage.Pits(Rival).Count, stage.Pits(Rival).StintLaps));
    }

    /// <summary>The app is back just in time to see him in the lane for a moment, then his line breaks. LMU counts on: he has stopped, but nobody knows on which lap.</summary>
    [Theory]
    [InlineData(12)]
    [InlineData(60)]
    public void A_stop_that_only_the_game_has_counted_ends_the_stint(double unseen)
    {
        var stage = Race(Sim.LeMansUltimate);
        Miss(stage, 28);
        DriveIn(stage, Rival, 3);
        Miss(stage, 9);
        stage.Run(0.3);
        stage.Cars[Rival].Twist = seen => CarSample.Unknown with { LapsCompleted = seen.LapsCompleted, PitStops = seen.PitStops };
        stage.Run(2);
        DriveOff(stage, Rival);
        stage.Run(unseen);
        DriveOut(stage, Rival);
        stage.Cars[Rival].Twist = null;
        stage.RunTo(7.1, Rival);
        Assert.Equal((1, -1), (stage.Pits(Rival).Count, stage.Pits(Rival).StintLaps));
    }

    /// <summary>He was in the lane already when the app came. That was before the green flag, so it is no stop.</summary>
    [Fact]
    public void Who_starts_from_the_pit_lane_has_not_stopped_yet()
    {
        var stage = new LapsStage(3, at: -0.3);
        Stand(stage, Rival);
        stage.Cars[Rival].OnPitRoad = true;
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        stage.Run(8);
        DriveOff(stage, Rival);
        stage.Run(8);
        DriveOut(stage, Rival);
        stage.RunTo(2.2, Rival);
        Assert.Equal((0, true, 2, 0), (stage.Pits(Rival).Count, stage.Pits(Rival).Complete, stage.Pits(Rival).StintLaps, stage.Pits(Rival).TyresFrom));
    }

    /// <summary>Nobody saw the own car stand, but there is more in the tank than before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_is_in_the_tank_tells_that_he_has_stopped(bool filled)
    {
        var stage = Race(Sim.IRacing);
        var fuel = 12f;
        stage.Cockpit = player => player.FuelLitres = fuel;
        DriveIn(stage, 0, 3);
        stage.Run(2);
        Miss(stage, 25);
        if (filled) fuel = 60;
        DriveOut(stage, 0);
        stage.RunTo(6.1);
        Assert.Equal(filled ? (1, 2, 1) : (-1, -1, 0), (stage.Pits(0).Count, stage.Pits(0).StintLaps, stage.Pits(0).Stops.Length));
        if (filled) Assert.True(float.IsNaN(stage.Pits(0).Stops[0].FuelAdded));
    }

    /// <summary>Flag and winner came while nobody looked, and he has left the server at once. Who is a lap down has still to come round.</summary>
    [Fact]
    public void Who_is_a_lap_down_has_not_finished_only_because_the_winner_has_gone()
    {
        var stage = Race(Sim.IRacing);
        (stage.Cars[1].Distance, stage.Cars[2].Distance) = (stage.Cars[0].Distance - 1.4, stage.Cars[0].Distance - 1.45);
        stage.RunTo(8.9);
        Miss(stage, 40);
        stage.Phase = SessionPhase.Checkered;
        (stage.Cars[0].Away, stage.Cars[0].Reported) = (true, true);
        stage.Run(10);
        Assert.Equal((9, 8), (stage.Frame.Cars[0].LapsCompleted, stage.Frame.Cars[1].LapsCompleted));
        Assert.Equal((true, false, false), (stage.Laps(0).Finished, stage.Laps(1).Finished, stage.Laps(2).Finished));
        stage.RunTo(9.2, 2);
        Assert.Equal((true, true), (stage.Laps(1).Finished, stage.Laps(2).Finished));
        Assert.Equal((9, 9), (stage.Laps(1).All[^1].Number, stage.Laps(2).All[^1].Number));
    }

    /// <summary>In LMU the game itself says who is home. A car that was lapped often can be the first of them, and one that crossed the line right before the winner has a lap to go. How long ago that was is only worked out.</summary>
    [Fact]
    public void Who_is_home_says_only_the_game_when_nobody_has_seen_the_line()
    {
        var stage = Race(Sim.LeMansUltimate);
        (stage.Cars[0].Distance, stage.Cars[2].Distance) = (stage.Cars[1].Distance - 2.9, stage.Cars[1].Distance - 0.99);
        stage.RunTo(8.9, 1);
        stage.Cars[2].Slower = 1.1;
        Miss(stage, 20);
        stage.Phase = SessionPhase.Checkered;
        (stage.Cars[0].Outcome, stage.Cars[1].Outcome) = (CarOutcome.Finished, CarOutcome.Finished);
        stage.Run(10);
        Assert.Equal((6, 9, 8), (stage.Frame.Cars[0].LapsCompleted, stage.Frame.Cars[1].LapsCompleted, stage.Frame.Cars[2].LapsCompleted));
        Assert.Equal((true, true, false), (stage.Laps(0).Finished, stage.Laps(1).Finished, stage.Laps(2).Finished));
        stage.RunTo(9.01, 2);
        stage.Cars[2].Outcome = CarOutcome.Finished;
        stage.Run(1);
        Assert.True(stage.Laps(2).Finished);
    }

    /// <summary>The app falls over on the last lap and is back when most have gone home. How they stood before says nothing: the places the game has given them since are the result.</summary>
    [Theory]
    [InlineData(-1)]
    // Some seconds later the list of results tells the laps too.
    [InlineData(9)]
    public void Whoever_went_home_while_nobody_looked_has_the_place_that_the_game_gives_him(int laps)
    {
        var stage = LapsStage.Started(5);
        stage.RunTo(8.6);
        Assert.Equal([1, 2, 3, 4, 5], Enumerable.Range(0, 5).Select(stage.Race.Standings.PlaceOf));
        Miss(stage, 40);
        stage.Phase = SessionPhase.Checkered;
        int[] result = [1, 3, 4, 2, 5];
        for (var car = 0; car < 5; car++) (stage.Cars[car].Place, stage.Cars[car].ClassPlace) = (result[car], result[car]);
        foreach (var car in stage.Cars[1..4]) (car.Away, car.Reported, car.Laps) = (true, true, laps);
        stage.Run(20);
        Assert.Equal(result, Enumerable.Range(0, 5).Select(stage.Race.Standings.PlaceOf));
        // Whether he has come home or dropped out on his last lap only the list of results says.
        Assert.Equal(laps < 0 ? CarStatus.None : CarStatus.Finished, stage.Race.Status[1]);
    }

    /// <summary>He starts the app when the race is over: some have left already, and the others roll home and leave then.</summary>
    [Fact]
    public void Whoever_leaves_after_a_flag_that_nobody_saw_is_not_out()
    {
        var stage = new LapsStage(3, at: 9.6, phase: SessionPhase.Checkered);
        (stage.Cars[1].Away, stage.Cars[1].Reported, stage.Cars[1].Laps, stage.Cars[1].ClassPlace) = (true, true, -1, 2);
        stage.Run(20);
        stage.Cars[2].Away = true;
        stage.Run(20);
        Assert.Equal((CarStatus.None, CarStatus.None), (stage.Race.Status[1], stage.Race.Status[2]));
    }

    /// <summary>iRacing shows the flag some seconds before the winner is there. The app falls over just then, and he has left when it is back.</summary>
    [Fact]
    public void A_race_whose_winner_has_gone_unseen_ends_for_the_others_too()
    {
        var stage = Race(Sim.IRacing);
        (stage.Cars[0].Distance, stage.Cars[1].Distance) = (stage.Cars[1].Distance - 0.4, stage.Cars[0].Distance);
        stage.RunTo(8.95, 1);
        stage.Phase = SessionPhase.Checkered;
        stage.Run(1);
        Miss(stage, 15);
        (stage.Cars[1].Away, stage.Cars[1].Reported, stage.Cars[1].Laps) = (true, true, -1);
        stage.RunTo(9.1);
        Assert.Equal((true, true), (stage.Laps(0).Finished, stage.Laps(2).Finished));
        Assert.Equal(1, stage.Count(RaceEventKind.PlayerFinished));
    }

    // ---- gaps and fuel ----

    private static float GapOf(LapsStage stage, int car) => stage.Race.Standings.TryRow(car, out var row) ? row.GapToLeader : throw new InvalidOperationException($"Car {car} is not there.");

    /// <summary>iRacing measures gaps at the line and shows them some seconds later. When the line was long ago nobody has to wait, and when he has been in the pits since, that gap says nothing.</summary>
    [Fact]
    public void A_gap_from_the_line_counts_at_once_but_only_for_who_has_kept_going()
    {
        var stage = Race(Sim.IRacing);
        for (var car = 0; car < 3; car++) (stage.Cars[car].Place, stage.Cars[car].ClassPlace, stage.Cars[car].Behind) = (car + 1, car + 1, 0.7f * car);
        stage.RunTo(4.8);
        Assert.Equal((0.7f, 1.4f), (GapOf(stage, 1), GapOf(stage, 2)));
        stage.Cars[2].Stands = true;
        Miss(stage, 25);
        stage.Cars[2].Stands = false;
        (stage.Cars[1].Behind, stage.Cars[2].Behind) = (0.8f, 1.5f);
        stage.Run(0.5);
        Assert.Equal(0.8f, GapOf(stage, 1));
        Assert.Equal(26, GapOf(stage, 2), 1.5f);
    }

    /// <summary>He starts the app when the race is over: how far apart the cars roll home is no gap.</summary>
    [Fact]
    public void Who_had_finished_before_anybody_looked_has_no_gap()
    {
        var stage = new LapsStage(3, sim: Sim.LeMansUltimate, at: 9.6, phase: SessionPhase.Checkered);
        stage.Cars[2].Distance = 9.1;
        foreach (var car in stage.Cars) (car.Outcome, car.LastLap, car.BestLap) = (CarOutcome.Finished, 60, 60);
        stage.Run(12);
        Assert.True(float.IsNaN(GapOf(stage, 1)) && float.IsNaN(GapOf(stage, 2)), $"{GapOf(stage, 1)} {GapOf(stage, 2)}");
    }

    /// <summary>The app is back while the crew still fills the tank: there is less in it than before, but more than was left.</summary>
    [Fact]
    public void What_was_burnt_is_unknown_when_the_tank_is_being_filled_at_first_sight()
    {
        var (stage, fuel) = (LapsStage.Started(3, Sim.LeMansUltimate), 20f);
        foreach (var car in stage.Cars) car.PitStops = 0;
        stage.Cockpit = player => player.FuelLitres = fuel;
        stage.RunTo(1.5);
        fuel = 17;
        DriveIn(stage, 0, 1);
        Assert.Equal(3, stage.Race.Fuel.Used, 0.01f);
        Miss(stage, 5);
        Stand(stage, 0);
        Miss(stage, 8);
        fuel = 16.5f;
        stage.Run(1);
        Assert.True(float.IsNaN(stage.Race.Fuel.Used), $"{stage.Race.Fuel.Used}");
    }

    /// <summary>The other way round: the app falls over while the crew fills the tank.</summary>
    [Fact]
    public void What_was_burnt_is_unknown_when_the_tank_was_being_filled_at_last_sight()
    {
        var (stage, fuel) = (LapsStage.Started(3), 20f);
        stage.Cockpit = player => player.FuelLitres = fuel;
        stage.RunTo(1.5);
        DriveIn(stage, 0, 1);
        stage.Run(2);
        Stand(stage, 0);
        stage.Run(3);
        fuel = 60;
        stage.Run(1);
        Assert.Equal(0, stage.Race.Fuel.Used, 0.01f);
        // Another thirty litres go in, and two are burnt.
        Miss(stage, 25);
        DriveOut(stage, 0);
        stage.Cars[0].Stands = false;
        Miss(stage, 20);
        fuel = 58;
        stage.Run(1);
        Assert.True(float.IsNaN(stage.Race.Fuel.Used), $"{stage.Race.Fuel.Used}");
    }
}
