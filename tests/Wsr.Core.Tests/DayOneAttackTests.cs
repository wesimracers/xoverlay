using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class DayOneAttackTests : IDisposable
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, FuelAtStart = 0.3f };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static RunningGame Game(Sim sim = Sim.IRacing, DemoScript? script = null) => new((script ?? Small) with { Sim = sim }, sim == Sim.IRacing ? "iracing-71-0" : "");

    private AppRun Start(RunningGame game, IWorker? worker = null) => new(_folder, game, worker, new WallClock(game));

    private FileInfo[] Recordings => [.. RecordingFolder.All(Path.Combine(_folder, "recordings"))];

    /// <summary>What the reader says while a replay file is open.</summary>
    private sealed class ReplayWindow : IGameReader
    {
        public Sim Sim => Sim.IRacing;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public string? Problem => null;
        public RaceInfo Info => RaceInfo.Empty;

        public ReadResult Read(Frame frame)
        {
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.Player.InReplay) = (Sim.IRacing, 1, true);
            return ReadResult.Fresh;
        }

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void After_a_replay_file_the_race_is_still_known()
    {
        var game = Game();
        using var app = Start(game);
        game.Run(500, 0.25, app);
        Assert.True(app.Race.Laps[1].All.Length > 3);
        app.Look(new ReplayWindow());
        game.Run(520, 0.25, app);
        app.Look(app.Reader);
        game.Run(540, 0.25, app);
        Assert.True(app.Race.Laps[1].All.Length > 3, $"{app.Race.Laps[1].All.Length} laps, {app.Comeback!.Note}");
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Who_only_watched_leaves_and_comes_back_and_nothing_is_lost(Sim sim)
    {
        var game = Game(sim);
        game.Twist = frame => frame.Player.Driving = false;
        var app = Start(game);
        game.Run(400, 0.25, app);
        app.Look(new GameWindow(game, 9000));
        game.Run(460, 0.25, app);
        Assert.StartsWith("This session goes on: 4 laps", app.Comeback!.Note, StringComparison.Ordinal);
        app.Crash();
        Assert.True(Recordings.Length == 1, $"{Recordings.Length} recordings");
        using var replay = new ReplayReader(Recordings[0].FullName);
        Assert.True(replay.NextSessionTime < 5, $"It begins at {replay.NextSessionTime}.");
    }

    /// <summary>He watches his team mate, tries something else in between and comes back to the race.</summary>
    [Fact]
    public void Who_only_watched_and_was_in_another_session_meanwhile_finds_the_race_again()
    {
        var game = Game();
        game.Twist = frame => frame.Player.Driving = false;
        using var app = Start(game);
        game.Run(400, 0.25, app);
        var elsewhere = new RunningGame(Small with { Seed = 50 }, "iracing-99-0");
        app.Look(new GameWindow(elsewhere, 7));
        while (game.Race.Time < 550)
        {
            game.Step(0.25);
            elsewhere.Step(0.25);
            app.Step();
        }
        app.Look(app.Reader);
        game.Run(600, 0.25, app);
        Assert.True(app.Race.Laps[1].All.Length > 3, $"{app.Race.Laps[1].All.Length} laps, {app.Comeback!.Note}");
    }

    /// <summary>A server where people come and go, and a disk that takes two seconds.</summary>
    [Fact]
    public void Somebody_who_joins_while_the_recording_is_looked_for_changes_nothing()
    {
        var (game, truth, frame) = (new FakeGame(Sim.LeMansUltimate), new RaceSimulator(new DemoScript { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 4)], Player = 1, FuelAtStart = 0.15f, RaceSeconds = 3600 }), new Frame());
        var wall = new WallClock(() => game.Now);
        var app = new AppRun(_folder, game.Reader, () => game.Now, time: wall);
        Play(420, app);
        var names = app.Race.Info.Drivers.Select(driver => driver!.CarNumber).ToList();
        app.Crash();
        Play(425, null);
        var worker = new Later();
        using var second = new AppRun(_folder, game.NewReader(), () => game.Now, worker, wall);
        Play(426, second);
        game.Cars.RemoveAll(car => car.Slot == 95);
        game.Cars.Insert(0, new FakeCar { Slot = 70, Driver = "Late guest", Vehicle = "Guests 2026 #99:LM", Class = "GT3", Control = 2, Laps = 1, Distance = 900, Place = 10 });
        Play(427, second);
        worker.Finish();
        Play(500, second);
        worker.Finish();
        Assert.StartsWith("This session goes on", second.Comeback!.Note, StringComparison.Ordinal);
        for (var i = 0; i < names.Count; i++)
        {
            Assert.Equal(names[i], second.Race.Info.Driver(i)!.CarNumber);
            if (i == 5) continue;
            var real = int.Parse(names[i]);
            Assert.Equal(1, second.Race.Laps[i].All[0].Number);
            Assert.Equal(truth.LapsCompleted(real), second.Race.Laps[i].All[^1].Number, 1.0);
        }

        void Play(double until, AppRun? app)
        {
            for (var step = 0; truth.Time < until; step++)
            {
                truth.Step(0.1, frame);
                game.Show(truth, frame);
                game.Now += 0.1;
                if (step % 2 == 0) game.WriteTiming();
                game.WriteInstruments();
                app?.Step();
            }
        }
    }

    /// <summary>Race control punishes somebody in the very second in which the app is started again.</summary>
    [Fact]
    public void What_the_game_reports_while_the_recording_is_looked_for_is_not_lost()
    {
        var game = Game(Sim.LeMansUltimate);
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        var worker = new Later();
        using var second = Start(game, worker);
        game.Run(401, 0.25, second);
        game.Twist = frame => frame.Report(new GameReport(GameReportKind.PenaltyGiven, 3, Penalty: PenaltyKind.DriveThrough));
        game.Step(0.25);
        second.Step();
        game.Twist = null;
        game.Run(402, 0.25, second);
        worker.Finish();
        game.Run(405, 0.25, second);
        Assert.Equal(PenaltyKind.DriveThrough, second.Race.Status.LastPenalty(3).Kind);
        second.Race.End();
        worker.Finish();
    }

    /// <summary>Two brothers, one PC, two accounts in the same race.</summary>
    [Fact]
    public void The_race_of_another_driver_at_this_pc_is_not_taken_for_ones_own()
    {
        var game = Game();
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        game.Twist = frame => frame.PlayerIndex = 2;
        using var second = Start(game);
        game.Run(420, 0.25, second);
        Assert.True(second.Race.Laps[2].All.Length < 3, second.Comeback!.Note);
    }

    /// <summary>His line breaks twice within a minute. In LMU every visit has another number.</summary>
    [Fact]
    public void Who_loses_the_connection_twice_within_a_minute_keeps_his_race()
    {
        var game = Game(Sim.LeMansUltimate);
        using var app = Start(game);
        game.Run(400, 0.25, app);
        for (var visit = 0; visit < 3; visit++)
        {
            game.Run(game.Race.Time + 10, 0.25);
            app.Look(new GameWindow(game, 9000 + visit));
            game.Run(game.Race.Time + 20, 0.25, app);
            Assert.StartsWith("This session goes on: ", app.Comeback!.Note, StringComparison.Ordinal);
        }
        Assert.True(app.Race.Session.SawStart && app.Race.Laps[1].All.Length >= 4);
        Assert.Single(Recordings);
    }

    /// <summary>The power went off: Windows had noted how long the file is, but not written the last thing that happened.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_text_at_the_end_that_was_not_written_costs_its_seconds_only(bool wholePage)
    {
        var game = Game();
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        var file = Recordings[0].FullName;
        var bytes = File.ReadAllBytes(file);
        List<PartPlace> parts;
        using (var stream = File.OpenRead(file)) parts = RecordingFile.Parts(stream);
        var last = parts.FindLast(part => part.Kind == PartKind.Events);
        var from = wholePage ? (int)last.At / 4096 * 4096 : (int)last.At;
        bytes.AsSpan(from).Clear();
        File.WriteAllBytes(file, bytes);
        using var second = Start(game);
        game.Run(500, 0.25, second);
        Assert.StartsWith("This session goes on: ", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.True(second.Race.Session.SawStart);
    }

    /// <summary>He had stopped the recording for a while: the second file has the newer part.</summary>
    [Fact]
    public void Of_two_recordings_of_one_session_the_newer_one_is_taken_up()
    {
        var game = Game();
        var app = Start(game);
        game.Run(200, 0.25, app);
        app.Memory.Record(false);
        game.Run(300, 0.25, app);
        app.Memory.Record(true);
        game.Run(500, 0.25, app);
        app.Crash();
        Assert.Equal(2, Recordings.Length);
        using var second = Start(game);
        game.Run(520, 0.25, second);
        Assert.StartsWith("This session goes on: ", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.Contains(second.Race.Laps[1].All.ToArray(), lap => lap.EndedAt is > 320 and < 480 && lap.Time > 0);

        var clock = 10.0;
        var replay = new ReplayRace(second.Memory.Recorder, RunAtOnce.Instance, new WallClock(() => clock));
        foreach (var time in (double[])[150, 420, 100, 450])
        {
            for (var until = clock + 1; clock < until || replay.HasWork; clock += 1 / 60.0) replay.Follow(new ReplayMoment("iracing-71-0", time, 1));
            Assert.True(replay.Race is { Live: true } && replay.Race.Frame.SessionTime == time, $"{time}: {replay.Race?.Frame.SessionTime} {replay.Race?.Live}");
        }
    }

    /// <summary>What he does not want to hear any more he does not say again after a restart.</summary>
    [Fact]
    public void What_the_driver_has_forbidden_stays_forbidden()
    {
        var game = Game();
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Race.Orders.Mute("traffic");
        game.Run(400.25, 0.25, first);
        first.Crash();
        using var second = Start(game);
        game.Run(420, 0.25, second);
        Assert.Equal(["traffic"], second.Race.Orders.Muted);
        second.Race.Forget();
        Assert.Empty(second.Race.Orders.Muted);
    }

    /// <summary>Nobody comes back to it after six hours: then it goes.</summary>
    [Fact]
    public void A_recording_that_was_worth_no_entry_does_not_stay_for_ever()
    {
        var game = Game();
        game.Twist = frame => frame.Player.Driving = false;
        using var app = Start(game);
        game.Run(300, 0.25, app);
        var left = Assert.Single(Recordings).Name;
        foreach (var (hours, stays) in (ReadOnlySpan<(double, bool)>)[(2, true), (2, true), (5, false)])
        {
            game.Pause(hours * 3600);
            var other = new RunningGame(Small with { Seed = 50 }, $"iracing-{game.Clock:F0}-0") { Twist = frame => frame.Player.Driving = false };
            app.Look(new GameWindow(other, (long)game.Clock));
            for (var i = 0; i < 100; i++)
            {
                other.Step(0.25);
                app.Step();
            }
            Assert.Equal(stays, Recordings.Any(file => file.Name == left));
        }
        Assert.Equal(3, Recordings.Length);
    }

    /// <summary>A race of a whole day: the end of the recording is taken, and nobody claims to know what was before.</summary>
    [Fact]
    public void Of_a_race_of_a_whole_day_the_last_six_hours_come_back()
    {
        var game = Game(script: Small with { Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 2)], RaceSeconds = 30_000 });
        var first = Start(game);
        game.Run(200, 1, first);
        Assert.True(first.Race.Orders.Add(new Order(OrderWhen.OnLap, 400, "fuel")));
        game.Run(27_000, 1, first);
        first.Crash();
        game.Run(27_060, 1);
        var second = Start(game);
        game.Run(27_400, 1, second);
        var race = second.Race;
        Assert.Equal("This session goes on: the last 6 hours are known again, 60 seconds are missing.", second.Comeback!.Note);
        Assert.False(race.Session.SawStart);
        Assert.InRange(race.Session.GreenAt, 19, 22);
        Assert.Equal(400, Assert.Single(race.Orders.Open).Value);
        for (var car = 0; car < 4; car++)
        {
            var (lines, laps) = (game.Race.LineCrossings(car), race.Laps[car].All.ToArray());
            Assert.True(laps.Length > 150 && laps[0].EndedAt > 5000, $"{laps.Length} from {laps[0].EndedAt}");
            foreach (var lap in laps)
                if ((lap.Marks & LapMarks.Incomplete) == 0 && lap.Time > 0) Assert.Equal(lines[lap.Number] - lines[lap.Number - 1], lap.Time, 0.05);
            Assert.False(race.Pits[car].Complete);
            Assert.Equal(-1, race.Pits[car].Count);
        }
        second.Dispose();
        var entry = Assert.Single(second.Memory.History.All);
        Assert.Equal((game.Race.LapsCompleted(1), 457), (entry.Laps, (int)Math.Round(entry.Minutes)));
        using var replay = new ReplayReader(Assert.Single(Recordings).FullName);
        Assert.InRange(replay.EndSessionTime, 27_398, 27_401);
    }

    /// <summary>He opens a replay file at the very moment in which the past is being played.</summary>
    [Fact]
    public void A_replay_file_that_is_opened_while_the_past_is_played_mixes_nothing()
    {
        var game = Game();
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        using var second = new AppRun(_folder, game, time: new WallClock(game));
        var frame = new Frame();
        second.Reader.Read(frame);
        frame.Clock = game.Clock;
        Assert.True(second.Comeback!.Holds(second.Race, second.Reader, frame));
        second.Comeback.Go(second.Race);
        Assert.True(second.Comeback.IsFeeding);
        var replay = new ReplayWindow();
        replay.Read(frame);
        Assert.False(second.Comeback.Holds(second.Race, replay, frame));
        Assert.False(second.Comeback.IsFeeding);
        game.Run(410, 0.25, second);
        Assert.True(second.Race.Session.SawStart && second.Race.Laps[1].All.Length >= 4, second.Comeback.Note);
    }

    /// <summary>The recording was switched on again after he had asked to be told something.</summary>
    [Fact]
    public void An_order_that_is_older_than_the_recording_is_in_it()
    {
        var game = Game();
        var app = Start(game);
        app.Memory.Record(false);
        game.Run(300, 0.25, app);
        Assert.True(app.Race.Orders.Add(new Order(OrderWhen.OnLap, 40, "fuel")));
        app.Race.Weather.Take([new RainPoint(900, 1200, 0.7f, float.NaN, FromDriver: true)]);
        game.Run(302, 0.25, app);
        app.Memory.Record(false);
        game.Run(500, 0.25, app);
        app.Memory.Record(true);
        game.Run(560, 0.25, app);
        app.Crash();
        Recordings.OrderBy(file => file.Name.Length).First().Delete();
        using var second = Start(game);
        game.Run(580, 0.25, second);
        Assert.StartsWith("This session goes on", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.Equal((40f, 0.7f), (Assert.Single(second.Race.Orders.Open).Value, Assert.Single(second.Race.Weather.Forecast).Chance));
    }

    /// <summary>The disk needs ten seconds for the answer: the race begins empty, and he can read why.</summary>
    [Fact]
    public void Who_waits_in_vain_for_the_recording_is_told_so()
    {
        var game = Game();
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        var worker = new Later();
        using var second = Start(game, worker);
        game.Run(415, 0.25, second);
        Assert.StartsWith("This session starts empty", second.Comeback!.Note, StringComparison.Ordinal);
        worker.Finish();
    }
}
