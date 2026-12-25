using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class TimingFinishTests
{
    private sealed record Said(double Left, int Total, int Other, int Safe, float Certainty);

    /// <summary>Plays a race to the player's flag and writes down what was said about its length every ten seconds.</summary>
    private static (List<Said> Said, int Truth, RaceState Race) Play(DemoScript script, double seconds = 750)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        var (said, events, next, seen) = (new List<(double At, Said Said)>(), new List<RaceEvent>(), 0.0, 0L);
        simulator.RunUntil(script.Formation + seconds, 0.5, new Frame(), now =>
        {
            race.Update(now, simulator.Info);
            while (race.Events.TryNext(ref seen, out var happened)) events.Add(happened);
            if (simulator.Time < next || simulator.Finished(script.Player)) return;
            next = simulator.Time + 10;
            said.Add((simulator.Time, new Said(0, race.Finish.LapsTotal, race.Finish.LapsTotalOther, race.Finish.LapsTotalSafe, race.Finish.Certainty)));
        });
        var truth = simulator.LapsCompleted(script.Player);
        var end = simulator.LineCrossings(script.Player)[truth];
        Assert.True(race.Finish.Finished);
        Assert.Equal((truth, truth, truth, 1f, 0f), (race.Finish.LapsTotal, race.Finish.LapsTotalOther, race.Finish.LapsTotalSafe, race.Finish.Certainty, race.Finish.LapsToGo));
        var flag = Assert.Single(events, happened => happened.Kind == RaceEventKind.PlayerFinished);
        Assert.Equal(truth, flag.Lap);
        var last = Assert.Single(events, happened => happened.Kind == RaceEventKind.LastLap);
        Assert.InRange(last.SessionTime, simulator.LineCrossings(script.Player)[truth - 1] - 0.5, end);
        return ([.. said.Where(line => line.At > script.Formation + 5).Select(line => line.Said with { Left = end - line.At })], truth, race);
    }

    /// <summary>Cars that never have to stop.</summary>
    private static readonly DemoClass Fast = DemoScript.Gtp with { Tank = 400 }, Slow = DemoScript.Gt3 with { Tank = 400 };
    private static readonly DemoTrack Small = new("Small Park", 2600, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45));

    /// <summary>Two classes, seen from three cars: the number has to be right long before the end, and where it is not, the second number is.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    public void The_total_of_a_timed_race_is_right_early(int seed, int player)
    {
        var (said, truth, _) = Play(new DemoScript { Track = Small, Field = [(Fast, 3), (Slow, 2)], Player = player, Seed = seed, RaceSeconds = 600, Formation = 30 });
        Assert.All(said, line => Assert.True(line.Total > 0));
        Assert.All(said, line => Assert.InRange(line.Total, truth - 2, truth + 2));
        Assert.All(said, line => Assert.True(line.Safe >= truth, $"{line}"));
        Assert.All(said.Where(line => line.Left < 450), line => Assert.True(line.Total == truth || line.Other == truth, $"{line}, truth {truth}"));
        Assert.All(said.Where(line => line.Certainty > 0.97 && line.Left < 450), line => Assert.Equal(truth, line.Total));
        Assert.InRange(said.Zip(said.Skip(1)).Count(pair => pair.First.Total != pair.Second.Total), 0, 5);
    }

    /// <summary>
    /// Ninety minutes, laps of a minute, a tank for 32 of them: everybody stops twice, the second time for a short fill. Once
    /// the first stops have shown it, the second ones are a part of the total long before they happen.
    /// </summary>
    [Fact]
    public void Stops_to_come_are_part_of_the_total()
    {
        var stage = Timed(5400);
        stage.Step = 1.9;
        stage.Cars[2].LapTime = 60;
        for (var car = 0; car < 3; car++)
        {
            stage.RunTo(31 + car, car);
            stage.Stop(car, 40);
        }
        stage.RunTo(36);
        // Ninety laps less 46 and 28 seconds in the pits. Without the stop to come it would be one more.
        Assert.Equal(89, stage.Race.Finish.LapsTotal);
        var said = new HashSet<int>();
        stage.RunTo(63);
        for (var car = 0; car < 3; car++)
        {
            stage.RunTo(63 + car, car);
            stage.Stop(car, 22, () => said.Add(stage.Race.Finish.LapsTotal));
            said.Add(stage.Race.Finish.LapsTotal);
        }
        stage.RunTo(88.9);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(89.1);
        Assert.Equal((89, true), (stage.Race.Finish.LapsTotal, stage.Race.Finish.Finished));
        Assert.Equal([89], said);
    }

    [Fact]
    public void A_lapped_car_does_not_drive_all_laps_of_a_lap_race()
    {
        var script = new DemoScript { Track = Small, Field = [(Fast, 3), (Slow, 3)], Player = 5, RaceSeconds = 0, RaceLaps = 24, Formation = 30 };
        var (said, truth, _) = Play(script, 1200);
        Assert.InRange(truth, 19, 22);
        Assert.All(said.Where(line => line.Left < 700), line => Assert.True(line.Total == truth || line.Other == truth, $"{line}, truth {truth}"));
        var (leading, all, _) = Play(script with { Player = 0 }, 1200);
        Assert.Equal(24, all);
        Assert.All(leading, line => Assert.Equal((24, 24, 24), (line.Total, line.Other, line.Safe)));
    }

    /// <summary>Car 0 leads with laps of 60 seconds, car 1 follows 0.6 seconds behind, car 2 needs 70 seconds.</summary>
    private static LapsStage Timed(double seconds, int player = 0, int limit = -1, Sim sim = Sim.IRacing, byte wetness = 1)
    {
        var stage = new LapsStage(3, sim: sim, at: -0.3);
        stage.Weather.Wetness = wetness;
        foreach (var car in stage.Cars) car.Tyre = wetness > 1 ? 'W' : 'D';
        stage.Run(12);
        (stage.Phase, stage.Step) = (SessionPhase.Racing, 0.2);
        stage.Cars[2].LapTime = 70;
        var zero = stage.Time + seconds;
        stage.Info = stage.Info with { Version = 2, Sessions = [new SessionItem(0, SessionKind.Race, "RACE", seconds, limit)] };
        stage.Cockpit = _ =>
        {
            stage.Left = Math.Max(0, zero - stage.Time - 0.1);
            (stage.Frame.PlayerIndex, stage.Frame.LapLimit, stage.Frame.TimeRemaining) = (player, limit, stage.Left);
        };
        return stage;
    }

    /// <summary>His teammate has taken over, and nobody else drives in his class. The number of laps still holds, but how long they take nobody knows: the last answer must not stand still.</summary>
    [Fact]
    public void Without_a_pace_nobody_says_how_long_it_takes()
    {
        var stage = Timed(575);
        Drives("Anna");
        stage.RunTo(5.2);
        Assert.Equal((10, 290), (stage.Race.Finish.LapsTotal, stage.Race.Finish.SecondsToGo), (one, other) => one.Item1 == other.Item1 && Math.Abs(one.Item2 - other.Item2) < 6);
        Drives("Ben");
        stage.RunTo(5.8);
        Assert.Equal(10, stage.Race.Finish.LapsTotal);
        Assert.True(double.IsNaN(stage.Race.Finish.SecondsToGo), $"{stage.Race.Finish.SecondsToGo}");

        void Drives(string name) => stage.Info = stage.Info with { Version = stage.Info.Version + 1, Drivers = [stage.Info.Drivers[0]! with { Name = name, ClassId = 2 }, .. stage.Info.Drivers.Skip(1)] };
    }

    /// <summary>The leader comes round at 6, 66, 126 ... seconds after the green flag.</summary>
    [Fact]
    public void A_leader_who_is_just_in_time_drives_one_more_lap()
    {
        foreach (var (seconds, laps) in new[] { (604.0, 10), (608.0, 11) })
        {
            var stage = Timed(seconds);
            stage.RunTo(6);
            Assert.Equal(laps, stage.Race.Finish.LapsTotal);
            stage.RunTo(laps - 1.1);
            Assert.False(stage.Race.Finish.LastLap);
            stage.RunTo(laps - 0.9);
            Assert.True(stage.Race.Finish.LastLap);
            Assert.InRange(stage.Race.Finish.SecondsToGo, 50, 58);
            // The forecast is made once per second, but the laps to go are those of this frame.
            for (var frame = 0; frame < 6; frame++)
            {
                stage.Run(0.2);
                Assert.Equal(laps - stage.Cars[0].Distance, stage.Race.Finish.LapsToGo, 0.0001);
            }
        }
    }

    [Fact]
    public void When_it_is_close_both_numbers_are_said()
    {
        var stage = Timed(606.5);
        stage.RunTo(5);
        var finish = stage.Race.Finish;
        Assert.Equal([10, 11], new[] { finish.LapsTotal, finish.LapsTotalOther }.Order());
        Assert.Equal(11, finish.LapsTotalSafe);
        Assert.InRange(finish.Certainty, 0.4f, 0.85f);
        var clear = Timed(636);
        clear.RunTo(5);
        Assert.Equal((11, 11, 11), (clear.Race.Finish.LapsTotal, clear.Race.Finish.LapsTotalOther, clear.Race.Finish.LapsTotalSafe));
        // Nothing is close here, but six laps are long enough for an accident and its repair.
        Assert.InRange(clear.Race.Finish.Certainty, 0.95f, 0.97f);
        clear.RunTo(9.5);
        Assert.InRange(clear.Race.Finish.Certainty, 0.985f, 1);
    }

    /// <summary>iRacing shows the chequered flag seconds before the leader is there. Who crosses the line in that time has another lap to go.</summary>
    [Fact]
    public void A_car_that_crosses_between_the_flag_and_the_winner_has_not_finished()
    {
        var stage = Timed(575, player: 1);
        // Car 0 wins with lap 10 at 606 s. Car 1 ends its ninth lap three seconds before.
        stage.Cars[1].LapTime = 603 / 9.11;
        stage.RunTo(9.9);
        stage.Phase = SessionPhase.Checkered;
        stage.RunTo(9.02, 1);
        Assert.True(double.IsNaN(stage.Race.Session.WonAt));
        Assert.Equal((10, false), (stage.Race.Finish.LapsTotal, stage.Race.Finish.Finished));
        stage.RunTo(10.001, 1);
        Assert.Equal((10, true), (stage.Race.Finish.LapsTotal, stage.Race.Finish.Finished));
        // The lap after the flag changes nothing.
        stage.RunTo(11.2, 1);
        Assert.Equal((10, 0f), (stage.Race.Finish.LapsTotal, stage.Race.Finish.LapsToGo));
        Assert.Equal(1, stage.Count(RaceEventKind.PlayerFinished));
    }

    /// <summary>At the start of a race over a day nobody knows the number, and none is claimed with much confidence.</summary>
    [Fact]
    public void A_very_long_race_starts_with_an_honest_guess()
    {
        var stage = Timed(24 * 3600);
        stage.Info = stage.Info with { Version = 3, Drivers = [.. stage.Info.Drivers.Select(driver => driver! with { ReferenceLap = 57.7f })] };
        stage.RunTo(0.5);
        // 1440 laps without stops, about thirty stops of a minute.
        Assert.InRange(stage.Race.Finish.LapsTotal, 1390, 1430);
        Assert.InRange(stage.Race.Finish.LapsTotalSafe, stage.Race.Finish.LapsTotal + 30, 1520);
        Assert.InRange(stage.Race.Finish.Certainty, 0, 0.1f);
        Assert.NotEqual(stage.Race.Finish.LapsTotal, stage.Race.Finish.LapsTotalOther);
    }

    [Theory]
    [InlineData(1000, 8, 8)]
    [InlineData(400, 30, 7)]
    public void Of_two_limits_the_earlier_one_counts(double seconds, int limit, int laps)
    {
        var stage = Timed(seconds, limit: limit);
        stage.RunTo(4);
        Assert.Equal((laps, laps), (stage.Race.Finish.LapsTotal, stage.Race.Finish.LapsTotalSafe));
        Assert.Equal(0, stage.Race.Finish.Leader);
    }

    [Fact]
    public void The_total_is_there_in_the_formation_lap_and_does_not_need_the_clock_after_zero()
    {
        var stage = new LapsStage(2, at: -0.5, limit: 636);
        stage.Info = stage.Info with { Drivers = [.. stage.Info.Drivers.Select(driver => driver! with { ReferenceLap = 57.7f })] };
        stage.Run(10);
        Assert.Equal(11, stage.Race.Finish.LapsTotal);
        Assert.False(stage.Race.Finish.LastLap);
        stage.RunTo(-0.1);
        stage.Phase = SessionPhase.Racing;
        stage.RunTo(9.5);
        Assert.Equal(11, stage.Race.Finish.LapsTotal);
        stage.RunTo(10.5);
        Assert.Equal(11, stage.Race.Finish.LapsTotal);
        Assert.True(stage.Race.Finish.LastLap);
    }

    [Fact]
    public void Without_a_clock_or_outside_of_a_race_nothing_is_claimed()
    {
        var endless = LapsStage.Started(2);
        endless.Info = endless.Info with { Version = 2, Sessions = [new SessionItem(0, SessionKind.Race, "RACE", double.NaN, -1)] };
        var practice = new LapsStage(2, SessionKind.Practice, at: 0.3, phase: SessionPhase.Racing);
        foreach (var stage in new[] { endless, practice })
        {
            stage.Run(400);
            var finish = stage.Race.Finish;
            Assert.Equal((-1, -1, -1, false, -1), (finish.LapsTotal, finish.LapsTotalOther, finish.LapsTotalSafe, finish.LastLap, finish.Leader));
            Assert.True(float.IsNaN(finish.LapsToGo) && float.IsNaN(finish.Certainty) && float.IsNaN(finish.SecondsToGo));
        }
    }

    /// <summary>iRacing sends only the nearest cars: of the others it only counts the laps.</summary>
    [Fact]
    public void A_leader_out_of_sight_still_ends_the_race_in_time()
    {
        var stage = Timed(636, player: 2);
        stage.RunTo(5.3);
        var before = stage.Race.Finish.LapsTotal;
        Assert.Equal(10, before);
        (stage.Cars[0].Away, stage.Cars[0].Reported, stage.Cars[1].Away, stage.Cars[1].Reported) = (true, true, true, true);
        for (var i = 0; i < 280; i++)
        {
            stage.Run(1);
            Assert.Equal(before, stage.Race.Finish.LapsTotal);
            Assert.Equal(0, stage.Race.Finish.Leader);
        }
    }

    /// <summary>He has filled for the race and a third of a lap more, as everybody does. That is no reason to count one more stop until the flag.</summary>
    [Fact]
    public void A_tank_that_just_lasts_costs_no_stop()
    {
        var stage = Timed(576);
        stage.Info = stage.Info with { Version = 4, PlayerCar = stage.Info.PlayerCar with { Path = "car", TankLitres = 60 } };
        stage.Cockpit += player => player.FuelLitres = (float)(10.3 - stage.Cars[0].Distance) * 3;
        stage.RunTo(6.2);
        Assert.InRange(stage.Race.Fuel.PerLap, 2.9f, 3.3f);
        for (var look = 0; look < 20; look++)
        {
            stage.Run(10.3);
            Assert.Equal((10 - stage.Cars[0].Distance) * 60, stage.Race.Finish.SecondsToGo, 3.0);
        }
    }

    /// <summary>
    /// A part of a lap of fuel is missing for eleven laps. With a stop he would drive ten, and for ten he needs none: so he does not stop, and drives eleven. In invented
    /// races of twenty minutes the shorter number was shown, "save" went away with it, and half of the cars ran dry on the last lap.
    /// </summary>
    [Theory]
    [InlineData(10.2)]
    [InlineData(10.7)]
    public void A_stop_that_he_needs_only_for_the_lap_it_would_cost_is_not_counted(double lasts)
    {
        var stage = Timed(610);
        // The race ends when he has been on his eleventh lap for half a minute.
        stage.Cars[1].LapTime = 57;
        stage.Info = stage.Info with { Version = 4, PlayerCar = stage.Info.PlayerCar with { Path = "car", TankLitres = 60 } };
        stage.Cockpit += player => player.FuelLitres = (float)(lasts - stage.Cars[0].Distance) * 3;
        stage.RunTo(6.2);
        for (var look = 0; look < 20; look++)
        {
            stage.Run(10.3);
            Assert.Equal(11, stage.Race.Finish.LapsTotal);
        }
    }

    /// <summary>The app knows nothing of his tank, only that he has been out for longer than the others of his class usually are.</summary>
    [Fact]
    public void On_the_last_lap_nobody_is_expected_in_the_pits()
    {
        var stage = Timed(636);
        for (var car = 0; car < 3; car++)
        {
            stage.RunTo(2 + car, car);
            stage.Stop(car, 20);
        }
        while (!stage.Race.Finish.LastLap) stage.Run(1);
        for (var look = 0; look < 4; look++)
        {
            stage.Run(10.3);
            Assert.Equal((stage.Race.Finish.LapsTotal - stage.Cars[0].Distance) * 60, stage.Race.Finish.SecondsToGo, 3.0);
        }
    }

    /// <summary>A place a hair before the line is 1 as a float, and must not be taken for the beginning of the lap.</summary>
    [Fact]
    public void A_car_right_before_the_line_has_not_lost_a_lap()
    {
        var stage = Timed(636);
        stage.RunTo(3.995);
        Assert.Equal(11, stage.Race.Finish.LapsTotal);
        (stage.Cars[0].Distance, stage.Cars[0].Stands) = (4 - 1e-9, true);
        for (var look = 0; look < 6; look++)
        {
            stage.Run(0.2);
            Assert.Equal(1, stage.Frame.Cars[0].LapFraction);
            Assert.Equal(11, stage.Race.Finish.LapsTotal);
            Assert.InRange(stage.Race.Finish.SecondsToGo, 400, 440);
        }
    }

    /// <summary>LMU says one timing table after the winner has crossed the line that he has finished, perhaps the flag comes late too.</summary>
    [Theory]
    [InlineData(280, -1, 0)]
    [InlineData(280, -1, 1)]
    [InlineData(4000, 5, 0)]
    [InlineData(4000, 5, 1)]
    public void The_moment_between_the_line_and_the_result_changes_nothing(double seconds, int limit, int flagLate)
    {
        // The race is looked at once per second: in one of these five a look falls into that moment.
        for (var shift = 0; shift < 5; shift++)
        {
            var stage = Timed(seconds, player: 2, limit, Sim.LeMansUltimate);
            foreach (var car in stage.Cars) car.Distance -= shift * 0.2 / car.LapTime;
            stage.RunTo(4);
            var tables = 0;
            stage.Run(120, () =>
            {
                Assert.Equal(5, stage.Race.Finish.LapsTotal);
                if (stage.Cars[0].Distance >= 5) tables++;
                if (tables > flagLate) stage.Phase = SessionPhase.Checkered;
                if (tables > flagLate + 1) stage.Cars[0].Outcome = CarOutcome.Finished;
            });
            Assert.True(stage.Race.Finish.Finished);
        }
    }

    [Fact]
    public void A_player_who_is_not_there_has_no_total()
    {
        var stage = new LapsStage(3);
        stage.Cars[0].Away = true;
        stage.Run(8);
        stage.Phase = SessionPhase.Racing;
        stage.Run(200);
        var finish = stage.Race.Finish;
        Assert.Equal((-1, -1, -1, 1), (finish.LapsTotal, finish.LapsTotalOther, finish.LapsTotalSafe, finish.Leader));
        Assert.True(float.IsNaN(finish.Certainty) && float.IsNaN(finish.LapsToGo));
        // He starts from the pits, three minutes late.
        (stage.Cars[0].Away, stage.Cars[0].Distance) = (false, 0.05);
        stage.Run(10);
        Assert.InRange(finish.LapsTotal, 55, 57);
        Assert.InRange(finish.Certainty, 0.1f, 1);
        // A lost connection is no reason to forget it, but after a lap and a half he has left.
        stage.Cars[0].Away = true;
        stage.Run(80);
        Assert.InRange(finish.LapsTotal, 52, 57);
        stage.Run(20);
        Assert.Equal((-1, 1), (finish.LapsTotal, finish.Leader));
        stage.Cars[0].Away = false;
        stage.Run(2);
        Assert.InRange(finish.LapsTotal, 50, 55);
    }

    /// <summary>A car that begins in the pit lane has never been seen to turn in: its time in the lane is unknown.</summary>
    [Fact]
    public void A_start_from_the_pit_lane_has_a_total_too()
    {
        var stage = Timed(636);
        stage.Info = stage.Info with { Version = 3, Drivers = [.. stage.Info.Drivers.Select(driver => driver! with { ReferenceLap = 57.7f })] };
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Stands) = (TrackSpot.PitStall, true, true);
        stage.Run(10);
        Assert.InRange(stage.Race.Finish.LapsTotal, 9, 11);
        Assert.InRange(stage.Race.Finish.Certainty, 0.1f, 1);
        Assert.True(stage.Race.Finish.SecondsToGo > 500);
    }

    [Fact]
    public void Coming_after_the_winner_the_running_lap_is_the_last_one()
    {
        var stage = new LapsStage(2, at: 9.4, phase: SessionPhase.Checkered);
        stage.Run(12);
        Assert.Equal(10, stage.Race.Finish.LapsTotal);
        stage.RunTo(10.1);
        Assert.Equal((10, true), (stage.Race.Finish.LapsTotal, stage.Race.Finish.Finished));
    }

    /// <summary>The order of the classes in the game's list means nothing. All cars still stand at the line, so only their pace tells who will win.</summary>
    [Fact]
    public void The_fastest_class_ends_a_race_over_laps_wherever_it_stands_in_the_list()
    {
        var script = new DemoScript { Track = Small, Field = [(Slow, 2), (Fast, 2)], Player = 1, RaceSeconds = 0, RaceLaps = 24, Formation = 30 };
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        simulator.RunUntil(28, 0.5, new Frame(), now => race.Update(now, simulator.Info));
        Assert.InRange(race.Finish.Leader, 2, 3);
        Assert.InRange(race.Finish.LapsTotal, 19, 22);
        Assert.InRange(race.Finish.LapsTotalSafe, 22, 23);
    }

    /// <summary>These games have no reference lap: before the first laps are driven only the limit is known.</summary>
    [Fact]
    public void A_race_over_laps_has_a_total_before_anybody_has_driven_one()
    {
        var alone = new LapsStage(2, sim: Sim.LeMansUltimate, at: -0.3, limit: double.NaN) { LapLimit = 12 };
        alone.Run(10);
        Assert.Equal((12, 12, 12), (alone.Race.Finish.LapsTotal, alone.Race.Finish.LapsTotalOther, alone.Race.Finish.LapsTotalSafe));
        Assert.InRange(alone.Race.Finish.LapsToGo, 12.1f, 12.2f);
        // The slower one of two classes will be lapped, nobody knows how often. Its fuel is planned for all laps.
        var lapped = new LapsStage(2, sim: Sim.LeMansUltimate, limit: double.NaN) { LapLimit = 12 };
        lapped.Info = lapped.Info with { Drivers = [lapped.Info.Drivers[0]! with { ClassSpeed = 50 }, lapped.Info.Drivers[1]! with { ClassId = 2, ClassSpeed = 100 }] };
        lapped.Run(10);
        Assert.Equal((-1, 12), (lapped.Race.Finish.LapsTotal, lapped.Race.Finish.LapsTotalSafe));
        Assert.True(float.IsNaN(lapped.Race.Finish.Certainty));
    }

    /// <summary>He leads by more than a lap and disconnects five minutes before the end: the second car will win.</summary>
    [Fact]
    public void A_leader_who_has_left_for_good_does_not_end_the_race()
    {
        var stage = Timed(1500, player: 2);
        (stage.Cars[0].LapTime, stage.Cars[2].LapTime) = (55, 70);
        stage.Run(1200);
        Assert.Equal((0, 22), (stage.Race.Finish.Leader, stage.Race.Finish.LapsTotal));
        stage.Cars[0].Away = true;
        stage.Run(95);
        stage.Run(200, () => Assert.Equal((1, 22), (stage.Race.Finish.Leader, stage.Race.Finish.LapsTotal)));
    }

    /// <summary>A number that has become unlikely must not stay on show only because no other one stands out: far from the end none does.</summary>
    [Fact]
    public void The_number_follows_the_pace_also_far_from_the_end()
    {
        var stage = Timed(6 * 3600);
        stage.Step = 1;
        foreach (var car in stage.Cars) car.LapTime = 60;
        stage.RunTo(20);
        var before = stage.Race.Finish.LapsTotal;
        foreach (var car in stage.Cars) car.LapTime = 59.2;
        stage.RunTo(60);
        // 340 minutes were left. An hour without a stop shows that the tanks last a little longer too.
        Assert.Equal(6, stage.Race.Finish.LapsTotal - before);
        Assert.InRange(stage.Race.Finish.LapsTotalOther - stage.Race.Finish.LapsTotal, -1, 1);
    }

    [Fact]
    public void Two_numbers_that_are_equally_likely_do_not_take_turns()
    {
        // The leader comes round within a second of the end of the clock, and his laps waver by half a second.
        var stage = Timed(1806);
        var shown = new List<int>();
        for (var lap = 1; lap < 28; lap++)
        {
            stage.Cars[0].LapTime = 60 + (lap % 2 == 0 ? 0.25 : -0.25);
            stage.RunTo(lap);
            if (lap > 5) shown.Add(stage.Race.Finish.LapsTotal);
        }
        Assert.InRange(shown.Zip(shown.Skip(1)).Count(pair => pair.First != pair.Second), 0, 3);
        Assert.Equal(31, stage.Race.Finish.LapsTotalSafe);
    }

    /// <summary>In a recorded race "21-22" and "20-21" stood there by turns, nineteen times within a minute, while 21 was the likely number all the time.</summary>
    [Theory]
    [InlineData(2421)]
    [InlineData(2427)]
    public void One_lap_more_and_one_lap_less_do_not_take_turns_as_the_second_number(double seconds)
    {
        // The clock runs out in the middle of a lap, and his laps waver by some seconds.
        var stage = Timed(seconds);
        stage.Step = 1;
        var shown = new List<(int Total, int Other)>();
        for (var quarter = 4; quarter < 140; quarter++)
        {
            stage.Cars[0].LapTime = 60 + ((quarter / 4 * 7 % 11) - 5);
            stage.RunTo(quarter / 4.0);
            if (quarter > 20) shown.Add((stage.Race.Finish.LapsTotal, stage.Race.Finish.LapsTotalOther));
        }
        Assert.All(shown, said => Assert.True(said is { Total: 41, Other: >= 40 and <= 42 }, $"{said}"));
        Assert.InRange(shown.Zip(shown.Skip(1)).Count(pair => pair.First != pair.Second), 1, 6);
    }

    /// <summary>On wet tyres a lap takes a tenth longer. Fuel for the laps of a wet race would not last when the track dries.</summary>
    [Fact]
    public void On_a_wet_track_the_safe_number_counts_with_one_that_dries()
    {
        var stage = Timed(3600, wetness: 4);
        foreach (var car in stage.Cars) car.LapTime = 66;
        stage.RunTo(8);
        // 51 minutes of 66 seconds, or after ten more minutes of 60 seconds.
        Assert.InRange(stage.Race.Finish.LapsTotal, 53, 55);
        Assert.InRange(stage.Race.Finish.LapsTotalSafe, 57, 60);
        Assert.InRange(stage.Race.Finish.Certainty, 0.05f, 0.6f);
        // Wet tyres on a track that is nearly dry come off soon.
        stage.Weather.Wetness = 2;
        stage.RunTo(12);
        Assert.InRange(stage.Race.Finish.LapsTotal, 57, 59);
    }

    /// <summary>Three laps pass before a lap on the new tyres counts for the pace. Until then the old pace, a tenth too slow, must not cost five laps.</summary>
    [Fact]
    public void Changing_to_dry_tyres_does_not_shake_the_total()
    {
        var stage = Timed(3600, wetness: 2);
        foreach (var car in stage.Cars) car.LapTime = 66;
        stage.RunTo(8);
        var before = stage.Race.Finish.LapsTotal;
        foreach (var car in stage.Cars)
        {
            stage.Stop(Array.IndexOf(stage.Cars, car), 25, () => (car.Tyre, car.LapTime) = ('D', 60));
            Assert.InRange(stage.Race.Finish.LapsTotal, before - 1, before + 1);
        }
        stage.Run(300, () => Assert.InRange(stage.Race.Finish.LapsTotal, before - 1, before + 1));
    }

    /// <summary>Two laps before the end the player comes in although his tank would last: a penalty, or a puncture.</summary>
    [Fact]
    public void Who_turns_into_the_pit_lane_loses_time_whether_he_needs_a_stop_or_not()
    {
        var stage = Timed(636, player: 1);
        stage.Cars[1].LapTime = 61;
        stage.RunTo(8.94, 1);
        Assert.Equal(11, stage.Race.Finish.LapsTotal);
        var said = stage.Race.Finish.SecondsToGo;
        stage.RunTo(8.96, 1);
        (stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Slower) = (TrackSpot.PitLane, true, 2);
        stage.Run(8);
        Assert.InRange(stage.Race.Finish.SecondsToGo - (said - 9), 20, 60);
    }

    /// <summary>Tanks for ten minutes: once half of the class has stopped the next stops are counted, long before the first of them.</summary>
    [Fact]
    public void The_length_of_a_tank_is_learned_from_the_class()
    {
        var stage = Timed(3600);
        stage.Step = 0.5;
        stage.Cars[2].LapTime = 60;
        for (var car = 0; car < 3; car++)
        {
            stage.RunTo(10 + car, car);
            stage.Stop(car, 40);
        }
        stage.RunTo(16);
        // Sixty laps of a minute less six stops of 46 seconds, one of them behind us. Without the others it would be 59.
        Assert.InRange(stage.Race.Finish.LapsTotal, 55, 57);
    }

    /// <summary>The app is started in the middle of a race in LMU: nobody has seen a lap, but the game shows the last one of every car.</summary>
    [Fact]
    public void Whoever_joins_a_running_race_has_a_total_at_once()
    {
        var stage = new LapsStage(3, sim: Sim.LeMansUltimate, at: 20.4, phase: SessionPhase.Racing) { Left = 1200 };
        foreach (var car in stage.Cars) (car.LastLap, car.BestLap) = (60.2f, 59.5f);
        // This one has just come out of the pits.
        stage.Cars[1].LastLap = 131;
        stage.Run(8, () => stage.Left -= stage.Step);
        // 20.5 laps, 1192 seconds left. Where the tanks are in their stint nobody knows, a stop would cost a lap.
        Assert.InRange(stage.Race.Finish.LapsTotal, 40, 41);
        Assert.Equal(41, stage.Race.Finish.LapsTotalSafe);
        Assert.InRange(stage.Race.Finish.Certainty, 0.3f, 0.95f);
    }
}
