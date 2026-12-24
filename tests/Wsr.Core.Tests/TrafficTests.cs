using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>
/// A few cars on a lap of 4000 metres, each at a steady pace. The player drives it in 60 seconds, 66.7 m/s; the faster class
/// in 50, the fastest in 45, the slower one in 75. Classes: 1 is his own.
/// </summary>
public sealed class TrafficTests
{
    private const int Mine = 1, Faster = 2, Fastest = 3, Slower = 4;

    /// <param name="cars">Class, and laps in front of the player. He is car 0.</param>
    private static LapsStage Race(params (int Class, double Ahead)[] cars) => On(new LapsStage(cars.Length + 1, at: -0.3), cars);

    private static LapsStage On(LapsStage stage, (int Class, double Ahead)[] cars)
    {
        for (var i = 0; i < cars.Length; i++) (stage.Cars[i + 1].Distance, stage.Cars[i + 1].LapTime) = (stage.Cars[0].Distance + cars[i].Ahead, LapOf(cars[i].Class));
        stage.Info = stage.Info with
        {
            Drivers = [.. Enumerable.Range(0, cars.Length + 1).Select(i => (Index: i, Class: i == 0 ? Mine : cars[i - 1].Class)).Select(car => new DriverEntry
            {
                CarIndex = car.Index, EntryId = car.Index + 1, ClassId = car.Class, ClassSpeed = (int)(6000 / LapOf(car.Class)), ReferenceLap = (float)LapOf(car.Class),
            })],
        };
        stage.Cockpit = player => player.Speed = stage.Cars[0].Stands ? 0 : (float)(LapsStage.Length / stage.Cars[0].LapTime / stage.Cars[0].Slower);
        return stage;
    }

    private static double LapOf(int classId) => classId switch { Faster => 50, Fastest => 45, Slower => 75, _ => 60 };

    /// <summary>Everybody has driven clean laps, the start is long over, and the cars are where the test wants them.</summary>
    private static LapsStage Running(params (int Class, double Ahead)[] cars) => Running(new LapsStage(cars.Length + 1, at: -0.3), cars);

    private static LapsStage Running(LapsStage stage, (int Class, double Ahead)[] cars)
    {
        const double formation = 12, laps = 162;
        On(stage, [.. cars.Select(car => (car.Class, car.Ahead - ((formation + laps) * ((1 / LapOf(car.Class)) - (1 / LapOf(Mine))))))]);
        stage.Run(formation);
        stage.Phase = SessionPhase.Racing;
        stage.Run(laps);
        stage.Events.Clear();
        return stage;
    }

    private static TrafficItem[] Hazards(LapsStage stage) => stage.Race.Traffic.Hazards.ToArray();
    private static TrafficItem[] Behind(LapsStage stage) => stage.Race.Traffic.FasterBehind.ToArray();
    private static TrafficItem[] Ahead(LapsStage stage) => stage.Race.Traffic.SlowerAhead.ToArray();

    // ---- meetings ----

    [Fact]
    public void A_faster_car_is_told_with_the_seconds_and_the_place_where_it_will_be_beside()
    {
        var stage = Running((Faster, -0.06));
        var item = Assert.Single(Behind(stage));
        // It comes 13.3 metres closer every second.
        var metres = (stage.Cars[0].Distance - stage.Cars[1].Distance) * LapsStage.Length;
        Assert.Equal(metres / 13.33, item.MeetsIn, 0.4);
        Assert.Equal(metres / 80, item.Seconds, 0.1);
        Assert.Equal(1, item.GroupSize);
        var (place, moment) = (item.MeetsAt, stage.Time + item.MeetsIn);
        while (stage.Cars[1].Distance < stage.Cars[0].Distance) stage.Run(0.1);
        Assert.Equal(moment, stage.Time, 0.5);
        Assert.Equal(stage.Cars[0].Distance % 1, place, 0.01);
    }

    [Fact]
    public void A_faster_car_that_has_spun_does_not_arrive()
    {
        var stage = Running((Faster, -0.09));
        Assert.Single(Behind(stage));
        stage.Cars[1].Stands = true;
        stage.Run(1.5);
        Assert.Empty(Behind(stage));
    }

    [Theory]
    [InlineData(2.2)]
    [InlineData(double.PositiveInfinity)]
    public void While_the_player_limps_or_stands_the_others_arrive_sooner(double slower)
    {
        var stage = Running((Faster, -0.08), (Slower, 0.05));
        Assert.Single(Ahead(stage));
        stage.Cars[0].Slower = slower;
        stage.Run(2.6);
        Assert.Empty(Ahead(stage));
        Assert.Equal((stage.Cars[0].Distance - stage.Cars[1].Distance) / ((1 / 50.0) - (1 / 60.0 / slower)), Assert.Single(Behind(stage)).MeetsIn, 0.3);
    }

    [Fact]
    public void Who_has_been_limping_for_a_lap_is_not_counted_slow_twice()
    {
        var stage = Running((Mine, 0.75));
        stage.Cars[1].Slower = 2;
        while (Hazards(stage).Length == 0) stage.Run(0.1);
        Assert.Equal((stage.Cars[1].Distance - stage.Cars[0].Distance) % 1 * 120, Hazards(stage)[0].MeetsIn, 0.5);
    }

    [Fact]
    public void Slower_cars_ahead_are_told_the_same_way()
    {
        var item = Assert.Single(Ahead(Running((Slower, 0.05))));
        Assert.Equal(3, item.Seconds, 0.1);
        Assert.Equal(200 / 13.33, item.MeetsIn, 0.4);
    }

    [Fact]
    public void Cars_that_arrive_together_are_one_group_and_the_next_one_is_another()
    {
        var items = Behind(Running((Faster, -0.05), (Faster, -0.054), (Faster, -0.058), (Faster, -0.09)));
        Assert.Equal([3, 1], items.Select(group => group.GroupSize));
        Assert.All(items, group => Assert.False(group.Mixed));
    }

    [Fact]
    public void Who_arrives_together_is_one_group_also_with_a_faster_car_between_them()
    {
        // The fastest car is in the middle of the train, but it is there six seconds before the others.
        var items = Behind(Running((Faster, -0.05), (Fastest, -0.052), (Faster, -0.054)));
        Assert.Equal([(2, 1), (1, 2)], items.Select(group => (group.Car, group.GroupSize)));
        Assert.True(items[0].MeetsIn < items[1].MeetsIn - 4);
    }

    [Fact]
    public void A_group_of_two_classes_says_so()
    {
        // The fastest car starts further back and arrives in the same moment.
        var item = Assert.Single(Behind(Running((Faster, -0.05), (Fastest, -0.0835))));
        Assert.Equal((2, true), (item.GroupSize, item.Mixed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    public void A_game_that_gives_no_lap_time_does_not_stop_the_app(float lap)
    {
        var stage = Race((Slower, 0.05), (Faster, -0.03));
        stage.Info = stage.Info with { Drivers = [.. stage.Info.Drivers.Select(driver => driver!.ClassId == Slower ? driver with { ReferenceLap = lap } : driver)] };
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        // Nobody has finished a lap yet: how long the slower car needs is not known at all.
        stage.Run(40, () => Assert.All(Ahead(stage), item => Assert.True(float.IsNaN(item.MeetsIn))));
    }

    [Fact]
    public void Rivals_of_the_own_class_are_no_traffic()
    {
        var stage = Running((Mine, -0.01), (Mine, 0.02));
        Assert.Empty(Behind(stage));
        Assert.Empty(Ahead(stage));
        Assert.False(stage.Race.Traffic.LetPass);
    }

    [Fact]
    public void A_car_that_goes_to_the_pits_disappears()
    {
        var stage = Running((Faster, -0.06), (Slower, 0.05));
        foreach (var car in stage.Cars[1..]) (car.Spot, car.OnPitRoad, car.Slower) = (TrackSpot.PitLane, true, 3);
        stage.Run(0.5);
        Assert.Empty(Behind(stage));
        Assert.Empty(Ahead(stage));
        Assert.Empty(Hazards(stage));
    }

    [Fact]
    public void A_place_is_named_only_while_the_forecasts_come_true()
    {
        Assert.True(NamedPlaces(stuck: false) > 20);
        // Here everybody is held up behind the slower car for a while, as nobody can foresee.
        Assert.Equal(0, NamedPlaces(stuck: true));

        static int NamedPlaces(bool stuck)
        {
            var stage = Race((Fastest, -0.05), (Fastest, -0.3), (Fastest, -0.55), (Fastest, -0.8), (Mine, 0.2), (Mine, 0.45), (Mine, 0.7));
            stage.Step = 0.2;
            stage.Run(12);
            stage.Phase = SessionPhase.Racing;
            var (named, held) = (0, new double[5]);
            stage.Run(stuck ? 500 : 700, () =>
            {
                foreach (var item in stage.Race.Traffic.FasterBehind)
                {
                    named += item.PlaceSure ? 1 : 0;
                    Assert.True(!item.PlaceSure || item.MeetsIn <= 8);
                }
                for (var car = 1; stuck && car < 5; car++)
                {
                    var next = double.MaxValue;
                    foreach (var other in new[] { 0, 5, 6, 7 }) next = Math.Min(next, (((stage.Cars[other].Distance - stage.Cars[car].Distance) % 1) + 1) % 1);
                    if (next > 0.05) held[car] = 0;
                    stage.Cars[car].Slower = next < 0.012 && held[car] < 14 ? 60 / 45.0 : 1;
                    if (stage.Cars[car].Slower > 1) held[car] += stage.Step;
                }
            });
            return named;
        }
    }

    [Fact]
    public void Let_pass_is_for_faster_classes_and_for_whoever_is_a_lap_ahead()
    {
        Assert.True(Running((Faster, -0.012)).Race.Traffic.LetPass);
        Assert.False(Running((Faster, -0.05)).Race.Traffic.LetPass);
        Assert.False(Running((Slower, -0.012)).Race.Traffic.LetPass);
        var stage = Running((Mine, 0.99));
        Assert.True(stage.Race.Traffic.LetPass);
        stage.Cars[1].Slower = 0.8;
        stage.Run(8);
        Assert.False(stage.Race.Traffic.LetPass);
    }

    // ---- hazards ----

    [Fact]
    public void A_car_that_stops_is_a_hazard_after_a_second_and_a_half()
    {
        var stage = Running((Slower, 0.12));
        Assert.Empty(Hazards(stage));
        stage.Cars[1].Stands = true;
        stage.Run(1.5);
        var item = Assert.Single(Hazards(stage));
        Assert.Equal(HazardKind.StoppedCar, item.Hazard);
        var seconds = (stage.Cars[1].Distance - stage.Cars[0].Distance) * 60;
        Assert.Equal(seconds, item.Seconds, 0.1);
        Assert.Equal(seconds, item.MeetsIn, 0.1);
        Assert.Empty(Ahead(stage));
    }

    [Fact]
    public void The_place_of_a_standing_car_is_known()
    {
        // Two of the same class: they never meet on a normal lap, so there is no forecast that could have been right.
        var stage = Running((Mine, 0.2));
        stage.Cars[1].Stands = true;
        stage.Run(6);
        var item = Assert.Single(Hazards(stage));
        Assert.True(item.PlaceSure);
        Assert.Equal(stage.Cars[1].Distance % 1, item.MeetsAt, 0.001);
    }

    [Fact]
    public void A_slow_car_is_a_hazard_until_it_is_on_pace_again()
    {
        var stage = Running((Mine, 0.08));
        stage.Cars[1].Slower = 2.5;
        stage.Run(3);
        var item = Assert.Single(Hazards(stage));
        Assert.Equal(HazardKind.SlowCar, item.Hazard);
        Assert.True(item.PlaceSure == item.MeetsIn <= 8);
        // It goes on slowly: the player reaches it later than the place where it is now.
        Assert.True(item.MeetsIn > item.Seconds * 1.3f);
        stage.Cars[1].Slower = 1;
        stage.Run(1.5);
        Assert.Empty(Hazards(stage));
    }

    [Fact]
    public void Who_only_brakes_early_or_uses_the_run_off_is_no_hazard()
    {
        var stage = Running((Mine, 0.05), (Mine, 0.09));
        // Half a second lost, as in front of a hairpin.
        stage.Cars[1].Slower = 1.8;
        stage.Cars[2].Spot = TrackSpot.OffTrack;
        stage.Run(1.1, () => Assert.Empty(Hazards(stage)));
        stage.Cars[1].Slower = 1;
        stage.Run(3, () => Assert.Empty(Hazards(stage)));
    }

    [Fact]
    public void A_car_that_comes_back_slowly_stays_a_hazard()
    {
        var stage = Running((Mine, 0.08));
        (stage.Cars[1].Spot, stage.Cars[1].Slower) = (TrackSpot.OffTrack, 2.2);
        stage.Run(1.5);
        Assert.Equal(HazardKind.OffTrackCar, Assert.Single(Hazards(stage)).Hazard);
        (stage.Cars[1].Spot, stage.Cars[1].Slower) = (TrackSpot.OnTrack, 1.5);
        stage.Run(1.5);
        Assert.Equal(HazardKind.OffTrackCar, Assert.Single(Hazards(stage)).Hazard);
        stage.Cars[1].Slower = 1;
        stage.Run(1.5);
        Assert.Empty(Hazards(stage));
    }

    [Fact]
    public void A_car_parked_beside_the_track_is_no_news_after_a_minute()
    {
        var stage = Running((Mine, 0.1));
        (stage.Cars[1].Spot, stage.Cars[1].Stands) = (TrackSpot.OffTrack, true);
        stage.Run(2);
        Assert.Equal(HazardKind.OffTrackCar, Assert.Single(Hazards(stage)).Hazard);
        stage.Run(58.5);
        stage.Run(6, () => Assert.Empty(Hazards(stage)));
        // On the track it stays a danger.
        stage.Cars[1].Spot = TrackSpot.OnTrack;
        stage.RunTo(Math.Ceiling(stage.Cars[0].Distance - stage.Cars[1].Distance) + stage.Cars[1].Distance - 0.05);
        Assert.Equal(HazardKind.StoppedCar, Assert.Single(Hazards(stage)).Hazard);
    }

    [Fact]
    public void Nor_is_it_a_slower_car_ahead_or_an_alarm_on_every_lap()
    {
        var stage = Running((Slower, 0.1));
        (stage.Cars[1].Spot, stage.Cars[1].Stands) = (TrackSpot.OffTrack, true);
        stage.Run(65);
        stage.Events.Clear();
        stage.Run(65, () => Assert.Empty(Ahead(stage)));
        Assert.Equal(0, stage.Count(RaceEventKind.ClosingFast));
    }

    [Fact]
    public void Before_anybody_has_driven_a_lap_only_a_standing_car_is_called()
    {
        var stage = Race((Mine, 0.08), (Mine, 0.05));
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        stage.Run(25);
        stage.Cars[2].Slower = 3;
        stage.Cars[1].Stands = true;
        stage.Run(1.5);
        Assert.Equal((1, HazardKind.StoppedCar), (Assert.Single(Hazards(stage)).Car, Hazards(stage)[0].Hazard));
    }

    [Fact]
    public void Three_cars_in_one_accident_are_one_hazard_with_the_worst_of_them()
    {
        var stage = Running((Mine, 0.1), (Mine, 0.104), (Mine, 0.108));
        (stage.Cars[1].Spot, stage.Cars[1].Slower) = (TrackSpot.OffTrack, 4);
        (stage.Cars[2].Stands, stage.Cars[3].Stands) = (true, true);
        stage.Run(1.5);
        var item = Assert.Single(Hazards(stage));
        Assert.Equal((3, HazardKind.StoppedCar), (item.GroupSize, item.Hazard));
    }

    [Fact]
    public void A_car_that_comes_out_of_the_pits_in_front_is_a_hazard_while_it_is_slow()
    {
        var stage = Running((Mine, 0.2));
        (stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Slower) = (TrackSpot.PitLane, true, 3);
        stage.Run(8);
        (stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Slower) = (TrackSpot.OnTrack, false, 1.7);
        stage.Run(2);
        Assert.Equal((HazardKind.PitExit, false), (Assert.Single(Hazards(stage)).Hazard, Hazards(stage)[0].PlaceSure));
        stage.Cars[1].Slower = 1;
        stage.Run(1.5);
        Assert.Empty(Hazards(stage));
    }

    // ---- false alarms ----

    private static void Quiet(LapsStage stage)
    {
        Assert.Empty(Hazards(stage));
        Assert.False(stage.Race.Traffic.ClosingFast);
        Assert.False(stage.Race.Traffic.LetPass);
        Assert.True(float.IsNaN(stage.Race.Traffic.RejoinGap));
    }

    [Fact]
    public void Nothing_is_said_in_the_formation_lap_and_at_a_standing_start()
    {
        var stage = Race((Mine, 0.004), (Mine, 0.008), (Faster, -0.004), (Slower, 0.012));
        // A concertina behind the leader, then everybody stands on the grid.
        stage.Run(20, () =>
        {
            foreach (var car in stage.Cars) car.Slower = 2 + Math.Sin(stage.Time + (car.Distance * 90));
            Quiet(stage);
        });
        foreach (var car in stage.Cars) (car.Slower, car.Stands) = (1, true);
        stage.Run(10, () => Quiet(stage));
        stage.Phase = SessionPhase.Racing;
        stage.Run(3, () => Quiet(stage));
        for (var i = 0; i < stage.Cars.Length; i++)
        {
            stage.Cars[i].Stands = false;
            stage.Run(0.5, () => Quiet(stage));
        }
        // The first corner: everybody brakes hard, one after the other.
        foreach (var car in stage.Cars) car.Slower = 4;
        stage.Run(3, () => Quiet(stage));
        foreach (var car in stage.Cars) car.Slower = 1;
        stage.Run(8, () => Quiet(stage));
    }

    [Fact]
    public void After_a_yellow_the_field_may_bunch_up_again()
    {
        var stage = Running((Mine, 0.03), (Faster, -0.012));
        Assert.True(stage.Race.Traffic.LetPass);
        stage.Flags = TrackFlags.Caution;
        stage.Run(0.1);
        stage.Run(5, () => Quiet(stage));
        stage.Flags = TrackFlags.None;
        stage.Cars[1].Slower = 3;
        stage.Run(4, () => Quiet(stage));
        stage.Cars[1].Slower = 1;
        stage.Run(14, () => Quiet(stage));
    }

    [Fact]
    public void A_car_that_jumps_is_no_crash()
    {
        var stage = Running((Mine, 0.06));
        foreach (var jump in new[] { -0.03, 0.05, -0.05, 0.02 })
        {
            stage.Cars[1].Distance += jump;
            stage.Run(3, () => Quiet(stage));
        }
    }

    [Fact]
    public void A_car_that_blinks_is_no_crash()
    {
        var stage = Running((Mine, 0.06));
        for (var i = 0; i < 4; i++)
        {
            stage.Cars[1].Away = true;
            stage.Run(1);
            (stage.Cars[1].Away, stage.Cars[1].Distance) = (false, stage.Cars[1].Distance + (1 / 60.0));
            stage.Run(2.5, () => Quiet(stage));
        }
    }

    [Fact]
    public void A_car_whose_connection_hangs_raises_no_alarm()
    {
        var stage = Running(new LapsStage(3, sim: Sim.LeMansUltimate, at: -0.3), [(Mine, 0.05), (Faster, -0.012)]);
        Assert.True(stage.Race.Traffic.LetPass);
        // The game goes on showing the last thing it knows of both.
        var (last, cockpit) = (stage.Frame.Cars[..3], stage.Cockpit);
        stage.Cockpit = player =>
        {
            cockpit!(player);
            last.AsSpan(1).CopyTo(stage.Frame.Cars.AsSpan(1));
        };
        stage.Run(1.2);
        stage.Run(4, () =>
        {
            Quiet(stage);
            Assert.Empty(Behind(stage));
        });
        stage.Cockpit = cockpit;
        stage.Run(1.5, () => Quiet(stage));
    }

    [Fact]
    public void A_car_that_waits_for_the_counter_at_the_line_does_not_stand_there()
    {
        // LMU counts the lap late, or not at all: until then its reader leaves the car just before the line.
        var stage = Running(new LapsStage(2, sim: Sim.LeMansUltimate, at: -0.3), [(Mine, 0.08)]);
        stage.RunTo(Math.Ceiling(stage.Cars[1].Distance) - 0.01, car: 1);
        var cockpit = stage.Cockpit;
        stage.Cockpit = player =>
        {
            cockpit!(player);
            stage.Frame.Cars[1].LapFraction = Math.Max(stage.Frame.Cars[1].LapFraction, stage.Frame.Cars[1].LapFraction < 0.5f ? MathF.BitDecrement(1) : 0);
        };
        stage.Run(6, () => Quiet(stage));
        stage.Cockpit = cockpit;
        stage.Run(3, () => Quiet(stage));
    }

    [Fact]
    public void Cars_measured_five_times_a_second_are_seen_as_well()
    {
        var stage = Running(new LapsStage(4, sim: Sim.LeMansUltimate, at: -0.3), [(Mine, 0.16), (Mine, 0.02), (Faster, -0.06)]);
        // Sixty frames a second. The player is where he is; about the others there is nothing new in most of them.
        var (table, next, cockpit) = (stage.Frame.Cars[..4], 0.0, stage.Cockpit);
        stage.Step = 1 / 60.0;
        stage.Cockpit = player =>
        {
            cockpit!(player);
            if (stage.Time >= next) (table, next) = (stage.Frame.Cars[..4], stage.Time + 0.2);
            table.AsSpan(1).CopyTo(stage.Frame.Cars.AsSpan(1));
        };
        stage.Run(3, () => Quiet(stage));
        Assert.Single(Behind(stage));
        stage.Cars[1].Stands = true;
        stage.Run(2.2);
        Assert.Equal((1, HazardKind.StoppedCar), (Hazards(stage)[0].Car, Hazards(stage)[0].Hazard));
        while (!stage.Race.Traffic.ClosingFast) stage.Run(0.1);
        Assert.Equal(5, stage.Race.Traffic.ClosingGap, 0.4);
    }

    [Fact]
    public void Lmu_measures_the_driver_more_often_than_the_others_and_no_gap_swings()
    {
        var stage = Running(new LapsStage(6, sim: Sim.LeMansUltimate, at: -0.3), [(Mine, 0.01), (Mine, -0.01), (Mine, 0.0015), (Faster, -0.06), (Slower, 0.05)]);
        var (table, next, cockpit) = (stage.Frame.Cars[..6], 0.0, stage.Cockpit);
        stage.Step = 1 / 60.0;
        stage.Cockpit = player =>
        {
            cockpit!(player);
            for (var car = 0; car < table.Length; car++) stage.Frame.Cars[car].Speed = (float)(LapsStage.Length / stage.Cars[car].LapTime);
            if (stage.Time >= next) (table, next) = (stage.Frame.Cars[..6], stage.Time + 0.2);
            table.AsSpan(1).CopyTo(stage.Frame.Cars.AsSpan(1));
        };
        stage.Run(0.5);
        stage.Run(5, () =>
        {
            var relative = stage.Race.Relative;
            Assert.Equal(0.6, Of(relative.Ahead, 1).Interval, 0.02);
            Assert.Equal(-0.6, Of(relative.Behind, 2).Interval, 0.02);
            Assert.Equal(6, Of(relative.Ahead, 3).Metres, 0.3);
            // A look is at most a fifth of a second old.
            Assert.Equal((stage.Cars[0].Distance - stage.Cars[4].Distance) * 300, Assert.Single(Behind(stage)).MeetsIn, 0.3);
            Assert.Equal((stage.Cars[5].Distance - stage.Cars[0].Distance) * 300, Assert.Single(Ahead(stage)).MeetsIn, 0.3);
        });

        static RelativeRow Of(ReadOnlySpan<RelativeRow> rows, int car)
        {
            foreach (var row in rows)
                if (row.Car == car) return row;
            return default;
        }
    }

    [Fact]
    public void In_the_private_qualifying_of_lmu_nobody_else_is_on_the_track()
    {
        var stage = Running(new LapsStage(4, SessionKind.Qualifying, Sim.LeMansUltimate, at: -0.3), [(Faster, -0.05), (Slower, 0.05), (Mine, 0.1)]);
        stage.Cars[3].Stands = true;
        stage.Run(8, () =>
        {
            Quiet(stage);
            Assert.Empty(Behind(stage));
            Assert.Empty(Ahead(stage));
        });
    }

    // ---- closing fast ----

    private static LapsStage Closing(Action<LapsStage> change, SessionKind kind = SessionKind.Race)
    {
        var stage = Running(new LapsStage(2, kind, at: -0.3), [(Slower, 0.15)]);
        change(stage);
        stage.Cars[1].Stands = true;
        return stage;
    }

    [Fact]
    public void Closing_fast_begins_at_five_seconds_and_is_one_event()
    {
        var stage = Closing(static _ => { });
        while (!stage.Race.Traffic.ClosingFast) stage.Run(0.1);
        Assert.Equal(5, stage.Race.Traffic.ClosingGap, 0.3);
        Assert.Equal(1, stage.Race.Traffic.ClosingCar);
        stage.Run(3, () => Assert.True(stage.Race.Traffic.ClosingFast));
        Assert.Equal(1, stage.Count(RaceEventKind.ClosingFast, 0));
        while (stage.Cars[0].Distance < stage.Cars[1].Distance) stage.Run(0.1);
        stage.Run(1.5);
        Assert.False(stage.Race.Traffic.ClosingFast);
    }

    [Fact]
    public void Two_slow_cars_side_by_side_are_one_alarm()
    {
        var stage = Running((Mine, 0.12), (Mine, 0.1201));
        (stage.Cars[1].Slower, stage.Cars[2].Slower) = (5, 5);
        stage.Run(8, () =>
        {
            // Now the one is in front, now the other.
            var (middle, sway) = ((stage.Cars[1].Distance + stage.Cars[2].Distance) / 2, Math.Sin(stage.Time * 3) * 0.6 / LapsStage.Length);
            (stage.Cars[1].Distance, stage.Cars[2].Distance) = (middle + sway, middle - sway);
        });
        Assert.True(stage.Race.Traffic.ClosingFast);
        Assert.Equal(1, stage.Count(RaceEventKind.ClosingFast));
    }

    [Fact]
    public void Closing_fast_needs_its_two_seconds()
    {
        var stage = Running((Slower, 0.05));
        stage.Cars[1].Stands = true;
        stage.Run(1.4, () => Assert.False(stage.Race.Traffic.ClosingFast));
        stage.Run(0.8);
        Assert.True(stage.Race.Traffic.ClosingFast);
    }

    [Fact]
    public void The_driver_decides_what_closing_fast_means()
    {
        foreach (var (settings, expected) in new[] { (new RaceSettings(), false), (new RaceSettings { ClosingRate = 0.3f }, true), (new RaceSettings { ClosingRate = 0.3f, ClosingGap = 1 }, false) })
        {
            var stage = Running((Mine, 0.05));
            stage.Race.Settings = settings;
            // At 60% of the speed the gap shrinks by 0.4 seconds every second.
            stage.Cars[1].Slower = 1 / 0.6;
            stage.Run(2.6);
            Assert.Equal(expected, stage.Race.Traffic.ClosingFast);
        }
    }

    [Theory]
    [InlineData("yellow")]
    [InlineData("pits")]
    [InlineData("slow")]
    [InlineData("flag")]
    [InlineData("qualifying")]
    public void Closing_fast_is_quiet(string when)
    {
        var stage = Closing(stage =>
        {
            if (when == "yellow") stage.Flags = TrackFlags.Caution;
            if (when == "pits") (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad) = (TrackSpot.PitLane, true);
            if (when == "slow") stage.Cars[0].Slower = 3;
            if (when == "flag") stage.Cars[0].Outcome = CarOutcome.Finished;
        }, when == "qualifying" ? SessionKind.Qualifying : SessionKind.Race);
        stage.Run(8, () => Assert.False(stage.Race.Traffic.ClosingFast));
        Assert.Equal(0, stage.Count(RaceEventKind.ClosingFast));
    }

    // ---- after a spin ----

    [Fact]
    public void After_a_spin_the_next_car_is_counted_down()
    {
        var stage = Running((Mine, -0.1), (Mine, -0.2));
        Assert.True(float.IsNaN(stage.Race.Traffic.RejoinGap));
        stage.Cars[0].Stands = true;
        stage.Run(1.5);
        var seconds = (stage.Cars[0].Distance - stage.Cars[1].Distance) * 60;
        Assert.Equal(seconds, stage.Race.Traffic.RejoinGap, 0.3);
        while (stage.Cars[1].Distance < stage.Cars[0].Distance) stage.Run(0.1);
        stage.Run(0.3);
        Assert.Equal((stage.Cars[0].Distance - stage.Cars[2].Distance) * 60, stage.Race.Traffic.RejoinGap, 0.3);
        stage.Cars[0].Stands = false;
        stage.Run(1.5);
        Assert.True(float.IsNaN(stage.Race.Traffic.RejoinGap));
    }

    [Fact]
    public void Who_slows_down_for_the_driver_still_comes_past()
    {
        var stage = Running((Mine, -0.06), (Mine, -0.065), (Mine, -0.5));
        stage.Cars[0].Stands = true;
        stage.Run(1.5);
        while (stage.Cars[1].Distance < stage.Cars[0].Distance)
        {
            // They see him and go on at a third of their speed.
            var metres = (stage.Cars[0].Distance - stage.Cars[1].Distance) * LapsStage.Length;
            if (metres < 130) stage.Cars[1].Slower = stage.Cars[2].Slower = 3;
            stage.Run(0.1);
            Assert.InRange(stage.Race.Traffic.RejoinGap, 0, metres > 100 ? 4.8 : (metres / 22.2) + 0.5);
        }
    }

    [Fact]
    public void A_car_that_limps_past_is_counted_down_at_its_own_pace()
    {
        var stage = Running((Mine, 0.3));
        stage.Cars[1].Slower = 2;
        // It has been so slow for a lap and is a tenth of a lap behind him when he spins.
        stage.RunTo(stage.Cars[1].Distance + 0.1);
        while ((stage.Cars[0].Distance - stage.Cars[1].Distance) % 1 is < 0.1 or > 0.12) stage.Run(0.1);
        stage.Cars[0].Stands = true;
        stage.Run(2);
        Assert.Equal((stage.Cars[0].Distance - stage.Cars[1].Distance) % 1 * 120, stage.Race.Traffic.RejoinGap, 0.4);
    }

    [Fact]
    public void A_car_nobody_knows_does_not_hide_the_next_one()
    {
        var stage = Running((Mine, -0.1), (Mine, -0.2), (Mine, -0.4));
        // Somebody has just joined: the car is on the track, the list of drivers comes later.
        stage.Info = stage.Info with { Drivers = [.. stage.Info.Drivers.Select((driver, car) => car == 2 ? null : driver)] };
        stage.Cars[0].Stands = true;
        stage.Run(1.5);
        Assert.Equal((stage.Cars[0].Distance - stage.Cars[1].Distance) * 60, stage.Race.Traffic.RejoinGap, 0.3);
        while (stage.Cars[1].Distance < stage.Cars[0].Distance) stage.Run(0.1);
        stage.Run(0.3);
        Assert.Equal((stage.Cars[0].Distance - stage.Cars[2].Distance) * 60, stage.Race.Traffic.RejoinGap, 0.3);
    }

    [Fact]
    public void Ordinary_frames_allocate_nothing()
    {
        var stage = Running((Faster, -0.05), (Faster, -0.054), (Slower, 0.05), (Mine, 0.02), (Mine, -0.03), (Mine, 0.2), (Mine, 0.21));
        (stage.Cars[6].Stands, stage.Cars[7].Slower) = (true, 3);
        long traffic = 0, incidents = 0;
        stage.Run(20, () =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            stage.Race.Traffic.Update();
            traffic += GC.GetAllocatedBytesForCurrentThread() - before;
            before = GC.GetAllocatedBytesForCurrentThread();
            stage.Race.Incidents.Update();
            incidents += GC.GetAllocatedBytesForCurrentThread() - before;
        });
        Assert.Equal((0, 0), (traffic, incidents));
    }
}
