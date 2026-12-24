using System.Runtime.CompilerServices;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What the panel chooses. The player drives the lap of 4000 metres in 60 seconds, the faster class in 50, the fastest in 45, the slower one in 75.</summary>
public sealed class CockpitNowTests
{
    private const int Mine = 1, Faster = 2, Fastest = 3, Slower = 4;

    private static double LapOf(int classId) => classId switch { Faster => 50, Fastest => 45, Slower => 75, _ => 60 };

    /// <summary>A race with some clean laps behind it, and the cars so many laps in front of the player as the test wants. He is car 0.</summary>
    private static LapsStage Running(params (int Class, double Ahead)[] cars)
    {
        const double formation = 12, laps = 162;
        var stage = new LapsStage(cars.Length + 1, at: -0.3);
        for (var i = 0; i < cars.Length; i++)
            (stage.Cars[i + 1].Distance, stage.Cars[i + 1].LapTime) = (stage.Cars[0].Distance + cars[i].Ahead - ((formation + laps) * ((1 / LapOf(cars[i].Class)) - (1 / LapOf(Mine)))), LapOf(cars[i].Class));
        stage.Info = stage.Info with
        {
            Drivers = [.. Enumerable.Range(0, cars.Length + 1).Select(i => (Index: i, Class: i == 0 ? Mine : cars[i - 1].Class)).Select(car => new DriverEntry
            {
                CarIndex = car.Index, EntryId = car.Index + 1, ClassId = car.Class, ClassSpeed = (int)(6000 / LapOf(car.Class)), ReferenceLap = (float)LapOf(car.Class),
            })],
            PlayerCar = new PlayerCarInfo { Path = "car", TankLitres = 100 },
        };
        stage.Cockpit = player => player.Speed = SpeedOf(stage);
        stage.Run(formation);
        stage.Phase = SessionPhase.Racing;
        stage.Run(laps);
        return stage;
    }

    private static float SpeedOf(LapsStage stage) => stage.Cars[0].Stands ? 0 : (float)(LapsStage.Length / stage.Cars[0].LapTime / stage.Cars[0].Slower);

    private static NowTopic Now(LapsStage stage) => stage.Race.Moment.Topic;

    [Fact]
    public void Of_two_topics_the_more_important_one_is_shown()
    {
        var stage = Running((Faster, -0.03));
        stage.Run(1);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
        stage.Cars[0].Flags = CarFlags.Repair;
        stage.Run(0.3);
        Assert.Equal(NowKind.Penalty, Now(stage).Kind);
        // An order that does not hold any more goes at once.
        stage.Cars[0].Flags = CarFlags.None;
        stage.Run(0.3);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
    }

    [Fact]
    public void A_faster_car_comes_with_seconds_that_run_down_once_a_second()
    {
        var stage = Running((Faster, -0.08));       // side by side in 24 seconds
        var (shown, changes) = (new List<NowTopic>(), new List<double>());
        while (stage.Cars[1].Distance < stage.Cars[0].Distance + 0.02) stage.Run(0.1, () =>
        {
            if (shown.Count > 0 && Now(stage) == shown[^1]) return;
            shown.Add(Now(stage));
            changes.Add(stage.Time);
        });
        Assert.Equal([NowKind.None, NowKind.FasterBehind, NowKind.None], shown.Select(topic => topic.Kind).Aggregate(new List<NowKind>(), (kinds, kind) => kinds.Count > 0 && kinds[^1] == kind ? kinds : [.. kinds, kind]));
        var seconds = shown.Where(topic => topic.Kind == NowKind.FasterBehind).Select(topic => topic.Seconds).ToList();
        Assert.Equal(12, seconds[0]);
        Assert.InRange(seconds[^1], 0, 1);
        Assert.Equal(seconds.OrderDescending(), seconds);
        Assert.All(changes.Zip(changes.Skip(1)).Skip(1), pair => Assert.True(pair.Second - pair.First > 0.95));
    }

    [Fact]
    public void Cars_of_two_classes_are_one_group_but_have_no_common_name()
    {
        // The fastest car is farther behind and arrives together with the faster one.
        var stage = Running((Faster, -0.03), (Fastest, -0.05));
        stage.Run(1);
        Assert.Equal((NowKind.FasterBehind, 2, 2f), (Now(stage).Kind, Now(stage).Count, Now(stage).Value));
    }

    [Fact]
    public void A_duel_is_told_once_it_has_lasted_and_with_the_same_car_only_much_later()
    {
        var stage = Running((Mine, 0.012));         // 0.7 seconds in front, at the same pace
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace) = (3, 4);
        var seen = new List<(double At, NowTopic Topic)>();
        var began = stage.Time;
        stage.Run(600, () =>
        {
            if (Now(stage).Kind == NowKind.Fight && (seen.Count == 0 || stage.Time - seen[^1].At > 1)) seen.Add((stage.Time, Now(stage)));
        });
        // For the whole of ten minutes he was there. The gap itself is in the Relative.
        var starts = seen.Where((moment, i) => i == 0 || moment.At - seen[i - 1].At > 5).Select(moment => moment.At).ToList();
        Assert.InRange(starts.Count, 3, 4);
        Assert.All(starts.Zip(starts.Skip(1)), pair => Assert.True(pair.Second - pair.First > 180));
        Assert.InRange(seen[0].Topic.Seconds, 0.65f, 0.8f);
        Assert.Equal((1, 3f), (seen[0].Topic.Car, seen[0].Topic.Value));
        Assert.True(seen.Count(moment => moment.At < starts[1]) is >= 18 and <= 21);
    }

    [Fact]
    public void A_neighbour_on_the_road_who_is_nobody_for_the_place_is_not_called_a_fight()
    {
        var stage = Running((Mine, 0.012));
        // There are cars between the two in the race: he has a stop less.
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace) = (3, 9);
        stage.Run(30, () => Assert.Equal(NowKind.None, Now(stage).Kind));
    }

    [Fact]
    public void A_tank_that_does_not_last_another_lap_calls_him_in_while_there_is_time()
    {
        var stage = Running();
        var fuel = 20f;
        stage.Cockpit = player => (player.Speed, player.FuelLitres) = (SpeedOf(stage), fuel -= 3f / 600);   // three litres a lap
        var calls = new List<(double Lap, float Seconds)>();
        stage.Run(60 * 6.5, () =>
        {
            if (Now(stage).Kind == NowKind.BoxThisLap) calls.Add((stage.Cars[0].Distance, Now(stage).Seconds));
        });
        // With 6.6 laps in the tank at the start he has to come in at the end of the sixth lap from there, not one earlier.
        var last = fuel / 3;
        Assert.NotEmpty(calls);
        Assert.Equal(40, calls[0].Seconds, 1.0);
        Assert.InRange(calls[0].Lap % 1, 0.3, 0.36);
        Assert.True(last > -0.1 && last < 1.2, $"{last} laps left at the end");
        Assert.True(calls.Select(call => Math.Floor(call.Lap)).Distinct().Count() <= 2);
    }

    [Fact]
    public void The_plan_calls_him_in_with_its_litres_and_not_when_it_is_too_late()
    {
        var stage = Running();
        var lap = stage.Frame.PlayerCar.Lap;
        // The plan changes when he is two seconds from the pits.
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.96);
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(stage.Frame.PlayerCar.Lap, 62, float.NaN, 'D')] });
        stage.Run(2, () => Assert.Equal(NowKind.None, Now(stage).Kind));
        Plan(stage.Race.Strategy, new StopOption { Stops = [new PlannedStop(lap + 1, 62, float.NaN, 'D')] });
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.5);
        Assert.Equal((NowKind.BoxThisLap, 62f), (Now(stage).Kind, Now(stage).Value));
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.01);
        Assert.Equal(NowKind.None, Now(stage).Kind);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Plan")]
    private static extern void Plan(StrategyDesk desk, StopOption? plan);

    [Fact]
    public void After_a_stop_he_sees_what_it_has_cost_and_who_has_stopped_too()
    {
        var stage = Running((Mine, 0.2), (Mine, -0.1));
        (stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace, stage.Cars[2].ClassPlace) = (1, 2, 3);
        stage.Run(1);
        // The leader comes in half a minute after the player.
        stage.Cars[1].Distance = stage.Cars[0].Distance - 0.03;
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.95);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
        stage.RunTo(Math.Floor(stage.Cars[1].Distance) + 0.95, 1);
        (stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Slower) = (TrackSpot.PitLane, true, 4);
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.02);
        stage.Cars[0].Stands = true;
        stage.Run(20);
        Assert.Equal(NowKind.PitLane, Now(stage).Kind);
        (stage.Cars[2].ClassPlace, stage.Cars[1].ClassPlace, stage.Cars[0].ClassPlace) = (1, 2, 3);
        stage.Cars[0].Stands = false;
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.05);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.OnTrack, false, 1);
        stage.Run(0.5);
        Assert.Equal((NowKind.Changed, 2f, 3f, 1), (Now(stage).Kind, Now(stage).Before, Now(stage).Value, Now(stage).Car));
        stage.Run(9);
        Assert.NotEqual(NowKind.Changed, Now(stage).Kind);
    }

    [Fact]
    public void In_the_lane_a_repair_flag_does_not_hide_the_way_to_the_box()
    {
        var stage = Running();
        stage.Info = stage.Info with { Version = 2, Track = stage.Info.Track with { PitStallFraction = 0.02f } };
        stage.Cars[0].Flags = CarFlags.Repair;
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.95);
        Assert.Equal(NowKind.Penalty, Now(stage).Kind);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
        stage.Run(1);
        Assert.Equal(NowKind.PitLane, Now(stage).Kind);
        // In steps of five metres.
        Assert.Equal(0, Now(stage).Value % 5);
        Assert.InRange(Now(stage).Value, 230, 260);
    }

    [Theory]
    [InlineData(SessionKind.Race, NowKind.PitLane)]
    [InlineData(SessionKind.Practice, NowKind.None)]
    public void Only_where_time_counts_he_is_sent_out_of_his_box(SessionKind kind, NowKind expected)
    {
        var stage = new LapsStage(1, kind, at: 0.1, phase: SessionPhase.Racing);
        stage.Cockpit = player => (player.Speed, player.InPitStall, player.StallStatus) = (SpeedOf(stage), stage.Cars[0].Stands, stage.Cars[0].Stands ? PitStallStatus.Complete : PitStallStatus.None);
        stage.RunTo(1.95);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Slower) = (TrackSpot.PitLane, true, 2);
        stage.RunTo(2.02);
        Assert.Equal(NowKind.PitLane, Now(stage).Kind);
        (stage.Cars[0].Stands, stage.Cars[0].Spot) = (true, TrackSpot.PitStall);
        stage.Run(10);
        Assert.Equal((StopStep.Go, expected), (stage.Race.Pits.Mine.Step, Now(stage).Kind));
    }

    [Fact]
    public void After_his_flag_nothing_matters_any_more()
    {
        var stage = Running((Faster, -0.03));
        stage.Run(1);
        Assert.Equal(NowKind.FasterBehind, Now(stage).Kind);
        (stage.Phase, stage.Cars[1].Outcome) = (SessionPhase.Checkered, CarOutcome.Finished);
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1.1);
        stage.Run(6);
        Assert.Equal(NowKind.None, Now(stage).Kind);
    }

    /// <summary>Ten minutes of a GT3 car among twenty prototypes, eighteen LMP2 cars and 25 others of its class.</summary>
    [Fact]
    public void The_panel_is_calm_in_a_busy_race()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy with { Player = 45, Incidents = [] });
        var frame = new Frame();
        simulator.RunUntil(300, 0.2, frame, _ => race.Update(frame, simulator.Info));
        var (last, since, shortest, changes, busyChanges, kinds) = (race.Moment.Topic, race.Moment.Since, double.PositiveInfinity, 0, 0, new HashSet<NowKind>());
        simulator.RunUntil(900, 0.1, frame, _ =>
        {
            race.Update(frame, simulator.Info);
            var topic = race.Moment.Topic;
            kinds.Add(topic.Kind);
            if (topic == last) return;
            changes++;
            if (race.Track.Busy && topic.Kind is not (NowKind.Penalty or NowKind.PitLane or NowKind.BoxThisLap)) busyChanges++;
            if (race.Moment.Since != since && last.Kind != NowKind.None && topic.Kind is NowKind.None or > NowKind.FasterBehind) shortest = Math.Min(shortest, race.Moment.Since - since);
            (last, since) = (topic, race.Moment.Since);
        });
        Assert.Contains(NowKind.FasterBehind, kinds);
        Assert.Equal(0, busyChanges);
        Assert.True(shortest >= 4.99, $"a topic was gone after {shortest:F1} s");
        Assert.InRange(changes / 10.0, 1, 30);
    }

    [Fact]
    public void Choosing_costs_no_memory()
    {
        var stage = Running((Faster, -0.03), (Mine, 0.012), (Slower, 0.05));
        stage.Run(10);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            stage.Frame.Clock += 0.3;
            stage.Race.Moment.Update();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
