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
    private static LapsStage Timed(double seconds, int player = 0, int limit = -1, Sim sim = Sim.IRacing)
    {
        var stage = LapsStage.Started(3, sim);
        stage.Step = 0.2;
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
            Assert.InRange(stage.Race.Finish.LapsToGo, 0.85f, 0.95f);
            Assert.InRange(stage.Race.Finish.SecondsToGo, 50, 58);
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
        Assert.InRange(stage.Race.Finish.LeaderLapsToGo, laps - 4.1f, laps - 3.9f);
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
        // A lost connection is no reason to forget it, but after some minutes he has left.
        stage.Cars[0].Away = true;
        stage.Run(170);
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
}
