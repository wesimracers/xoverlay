using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The app falls over in the middle of a race and is started again.</summary>
public sealed class DayOneComebackTests : IDisposable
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

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_race_cut_at_minute_30_goes_on_as_if_nothing_had_happened(Sim sim)
    {
        var game = Game(sim);
        using var whole = new AppRun(_folder + "-whole", game, time: new WallClock(game));
        var first = Start(game);
        game.Run(1800, 0.25, whole, first);
        first.Dispose();        // Windows shuts down and lets the app finish
        using var second = Start(game);
        game.Run(2300, 0.25, whole, second);
        Assert.Equal(whole.Race.Frame.SessionTime, second.Race.Frame.SessionTime);
        AssertSame(whole.Race, second.Race);
        Assert.StartsWith("This session goes on: ", second.Comeback!.Note, StringComparison.Ordinal);
        Directory.Delete(_folder + "-whole", recursive: true);
    }

    /// <summary>The PC was off for a while. Every lap and stop that was seen is there, what happened meanwhile is unknown, and nothing is made up.</summary>
    [Theory]
    [InlineData(Sim.IRacing, 400, 60)]
    [InlineData(Sim.IRacing, 645, 700)]
    [InlineData(Sim.LeMansUltimate, 400, 60)]
    [InlineData(Sim.LeMansUltimate, 645, 700)]
    public void What_nobody_saw_stays_a_hole(Sim sim, double crash, double away)
    {
        var game = Game(sim);
        var first = Start(game);
        game.Run(crash, 0.25, first);
        first.Crash();
        game.Run(crash + (away / 2), 0.25);
        game.Reboot();
        game.Run(crash + away, 0.25);
        using var second = Start(game);
        game.Run(crash + away + 250, 0.25, second);
        AssertHonest(game.Race, second.Race);
        Assert.True(second.Race.Laps[1].All[0].Time > 0, "The first lap is gone.");
        Assert.InRange(second.Race.Session.GreenAt, 19.9, 20.3);
        Assert.True(second.Race.Session.SawStart);
    }

    /// <summary>Falls over on the grid and is back when the race runs: how long it runs says the clock, and nobody claims to have seen the start.</summary>
    [Theory]
    [InlineData(Sim.IRacing, 50)]
    [InlineData(Sim.IRacing, 230)]
    [InlineData(Sim.LeMansUltimate, 50)]
    [InlineData(Sim.LeMansUltimate, 230)]
    public void The_green_flag_that_nobody_saw_is_worked_out_from_the_clock(Sim sim, double back)
    {
        var game = Game(sim);
        var first = Start(game);
        game.Run(16, 0.25, first);
        first.Crash();
        game.Run(back, 0.25);
        using var second = Start(game);
        game.Run(500, 0.25, second);
        Assert.StartsWith("This session goes on", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.InRange(second.Race.Session.GreenAt, 19.5, 20.5);
        Assert.False(second.Race.Session.SawStart);
        AssertHonest(game.Race, second.Race);
    }

    /// <summary>Too short for an entry in the history, but whoever opens the app again at once has seen the start.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Closed_in_the_first_minute_of_a_race_and_opened_again_it_has_seen_the_start(Sim sim)
    {
        var game = Game(sim);
        var first = Start(game);
        game.Run(50, 0.25, first);
        first.Dispose();
        game.Run(65, 0.25);
        using var second = Start(game);
        game.Run(300, 0.25, second);
        Assert.True(second.Race.Session.SawStart);
        Assert.All(Enumerable.Range(0, game.Race.CarCount), car => Assert.True(second.Race.Pits[car].Complete, $"car {car}"));
        AssertHonest(game.Race, second.Race);
    }

    /// <summary>His teammate drives first. Windows closes the game before it closes the app, and nothing of it is worth an entry.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_only_watched_so_far_gets_his_race_back_too(bool goesOn)
    {
        var game = Game();
        game.Twist = frame => frame.Player.Driving = false;
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Race.GoSilent();
        first.Dispose();
        Assert.Empty(first.Memory.History.All);
        var left = Assert.Single(Recordings).Name;
        game.Run(425, 0.25);
        if (!goesOn) game = new RunningGame(Small with { Seed = 99 }, "iracing-72-0") { Clock = game.Clock };
        var second = Start(game);
        game.Run(game.Race.Time + 60, 0.25, second);
        Assert.Equal(goesOn, second.Comeback!.Note.StartsWith("This session goes on: 4 laps", StringComparison.Ordinal));
        second.Dispose();
        // Perhaps he only looks into another session and comes back.
        Assert.Contains(Recordings, file => file.Name == left);
        Assert.Equal(goesOn ? 1 : 2, Recordings.Length);
        Assert.Equal(Recordings.Length, File.ReadAllLines(Path.Combine(_folder, "recordings", "left-over.txt")).Length);
    }

    /// <summary>In the own car and in another one, while the app was away.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void After_a_driver_change_that_nobody_saw_the_cars_keep_their_laps(Sim sim)
    {
        var (game, first) = (Game(sim), default(AppRun));
        first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        var laps = first.Race.Laps[1].All.Length;
        game.Facts = game.Facts with { Version = 2, Drivers = [.. game.Facts.Drivers.Select((driver, car) => car is 1 or 6 ? driver! with { Name = $"The other one {car}", EntryId = 9000 + car } : driver)] };
        game.Twist = frame => frame.Player.Driving = false;
        game.Run(425, 0.25);
        using var second = Start(game);
        game.Run(426, 0.25, second);
        Assert.StartsWith($"This session goes on: {laps} laps are known again", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.Equal("The other one 1", second.Race.Info.Driver(1)!.Name);
        game.Run(800, 0.25, second);
        AssertHonest(game.Race, second.Race);
    }

    /// <summary>He is trying setups when the app falls over. Every lap is proof only once, and what he drives afterwards still belongs to the same session.</summary>
    [Fact]
    public void In_practice_the_setup_lab_counts_no_lap_twice()
    {
        var game = Game();
        game.Facts = game.Facts with { Setup = SetupStage.Prototype("baseline") with { CarPath = game.Facts.PlayerCar.Path }, Sessions = [new(0, SessionKind.Practice, "PRACTICE", 7200, -1)] };
        AppRun Open()
        {
            var app = Start(game);
            app.Watcher = new SetupLab(app.Memory.Knowledge, NoCars.Instance, RunAtOnce.Instance, new WallClock(game)).Follow;
            return app;
        }

        var first = Open();
        game.Run(520, 0.25, first);
        first.Race.Keep();      // he was out of the car for a moment
        first.Crash();
        game.Run(530, 0.25);
        using var second = Open();
        game.Run(900, 0.25, second);
        Assert.StartsWith("This session goes on", second.Comeback!.Note, StringComparison.Ordinal);
        second.Race.Keep();
        var runs = new RunBook(second.Memory.Knowledge, Sim.IRacing, game.Facts.Track.Key, game.Facts.PlayerCar.Path).Runs;
        var laps = runs.SelectMany(run => run.Laps).Select(lap => lap.Number).ToList();
        Assert.Equal(laps.Distinct(), laps);
        Assert.True(laps.Count >= second.Race.Laps[1].All.Length - 1 && laps[0] <= 2, string.Join(" ", laps));
        Assert.Single(runs.Select(run => run.Session).Distinct());
    }

    /// <summary>In the pit stop, on the grid, in the last lap, behind the flag, again and again.</summary>
    [Theory]
    [InlineData(157)]
    [InlineData(187)]
    [InlineData(212)]
    [InlineData(440)]
    [InlineData(2411)]
    public void Wherever_the_app_falls_over_the_race_state_stays_honest(int evening)
    {
        var random = new Random(evening);
        var script = Small with { Seed = evening, RaceSeconds = 900, FuelAtStart = 0.12f + (0.1f * random.NextSingle()), Noise = 0.004f };
        var game = Game(evening % 2 == 0 ? Sim.IRacing : evening % 4 == 1 ? Sim.LeMansUltimate : Sim.RFactor2, script);
        double Steady() => game.Clock + game.Wall;
        using var whole = new AppRun(_folder + "-whole", new GameWindow(game, 1), Steady, time: new WallClock(Steady));
        var app = Start(game);
        for (var crashes = 0; crashes < 5; crashes++)
        {
            game.Run(Math.Min(1150, game.Race.Time + random.Next(crashes == 0 ? 8 : 62, 260)), 0.25, whole, app);
            if (random.Next(2) == 0) app.Crash();
            else app.Dispose();
            if (random.Next(2) == 0) game.Reboot();
            game.Run(game.Race.Time + random.Next(1, 90), 0.25, whole);
            app = Start(game);
            game.Run(game.Race.Time + 5, 0.25, whole, app);
            AssertNothingInvented(whole.Race, app.Race);
        }
        game.Run(1300, 0.25, whole, app);
        AssertHonest(game.Race, app.Race);
        AssertNothingInvented(whole.Race, app.Race);
        app.Dispose();
        Assert.Single(Recordings);
        Assert.Single(app.Memory.History.All);
        Directory.Delete(_folder + "-whole", recursive: true);
    }

    // ---- is it the same session? ----

    [Fact]
    public void The_race_after_the_practice_of_an_event_starts_empty()
    {
        var game = Game();
        game.Facts = game.Facts with { Sessions = [new(0, SessionKind.Practice, "PRACTICE", 7200, -1), new(1, SessionKind.Race, "RACE", 3600, -1)] };
        var first = Start(game);
        game.Run(300, 0.25, first);
        first.Crash();
        (game.Key, game.Twist) = ("iracing-71-1", frame => frame.SessionIndex = 1);
        using var second = Start(game);
        game.Run(400, 0.25, second);
        AssertEmpty(second, from: 300);
        Assert.Equal("", second.Comeback!.Note);
    }

    /// <summary>A league drives twice on the same track: the same people, the same cars, and the second race is already longer under way than the first one was when the app fell over.</summary>
    [Fact]
    public void The_second_race_of_the_evening_does_not_get_the_laps_of_the_first()
    {
        var game = Game(Sim.LeMansUltimate);
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        var clock = game.Clock + 1500;
        game = new RunningGame(Small with { Sim = Sim.LeMansUltimate, Seed = 24 }, "") { Clock = clock };
        game.Run(500, 0.25);
        using var second = Start(game);
        game.Run(620, 0.25, second);
        AssertEmpty(second, from: 500);
        Assert.Equal("", second.Comeback!.Note);
    }

    /// <summary>Offline the clock of the game stands still in a pause. The best laps prove that it is the same race.</summary>
    [Fact]
    public void A_race_that_was_paused_while_the_app_was_away_is_found_again()
    {
        var game = Game(Sim.LeMansUltimate);
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        game.Pause(600);
        using var second = Start(game);
        game.Run(420, 0.25, second);
        Assert.InRange(second.Race.Session.TimeGone, 399, 401);
        Assert.True(second.Race.Session.SawStart);
    }

    /// <summary>In the first lap nobody has a best lap yet: then nobody can tell, and the driver is told so.</summary>
    [Fact]
    public void When_nobody_can_tell_whether_it_is_the_same_race_it_starts_empty_and_says_so()
    {
        var game = Game(Sim.LeMansUltimate);
        var first = Start(game);
        game.Run(90, 0.25, first);
        first.Crash();
        game.Pause(600);
        using var second = Start(game);
        game.Run(110, 0.25, second);
        AssertEmpty(second, from: 90);
        Assert.Equal("This session starts empty: an earlier recording looks like it, but that is not certain.", second.Comeback!.Note);
    }

    [Fact]
    public void Other_people_on_the_same_track_are_another_session()
    {
        var game = Game(Sim.LeMansUltimate);
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        var strangers = game.Facts.Drivers.Select((driver, car) => car is > 1 and < 6 ? driver! with { EntryId = 900 + car, TeamName = $"Others {car}" } : driver);
        game.Facts = game.Facts with { Drivers = [.. strangers] };
        using var second = Start(game);
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
    }

    [Fact]
    public void A_recording_from_before_dinner_is_too_old()
    {
        var game = Game();
        var first = Start(game);
        game.Run(400, 0.25, first);
        first.Crash();
        game.Pause(6.2 * 3600);
        using var second = Start(game);
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
    }

    private static void AssertEmpty(AppRun app, double from)
    {
        Assert.False(app.Race.Session.SawStart);
        Assert.True(app.Race.Laps[1].All.Length <= 2);
        Assert.All(app.Race.Laps[1].All.ToArray(), lap => Assert.True(lap.EndedAt > from, $"lap {lap.Number} ended at {lap.EndedAt}"));
        Assert.Equal(0, app.Comeback!.Ahead);
    }

    // ---- what can go wrong with the file ----

    [Fact]
    public void A_recording_that_is_damaged_in_the_middle_starts_empty_and_says_so()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        Damage(bytes => bytes.Length / 2);
        using var second = Start(game);
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
        Assert.Equal("This session starts empty: the recording of its first part is damaged.", second.Comeback!.Note);
        Assert.Equal(2, Recordings.Length);         // the old one stays as it is
    }

    [Fact]
    public void A_recording_cut_off_before_its_first_picture_starts_empty()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        File.WriteAllBytes(Recordings[0].FullName, File.ReadAllBytes(Recordings[0].FullName)[..900]);
        using var second = Start(game);
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
    }

    /// <summary>The power went off while Windows was writing: the last piece is cut, or full of zeros. Only its seconds are lost.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_last_piece_that_was_not_written_to_the_end_costs_its_seconds_only(bool cut)
    {
        var (game, first) = Crashed(400);
        first.Crash();
        var file = Recordings[0].FullName;
        var bytes = File.ReadAllBytes(file);
        if (cut) bytes = bytes[..^300];
        else bytes.AsSpan(bytes.Length - 700).Clear();
        File.WriteAllBytes(file, bytes);
        using var second = Start(game);
        game.Run(600, 0.25, second);
        AssertHonest(game.Race, second.Race);
        Assert.True(second.Race.Session.SawStart);
        second.Dispose();
        using var replay = new ReplayReader(Assert.Single(Recordings).FullName);
        replay.Feed(new RaceState(replay.Knowledge), new Frame());
        Assert.Equal((0, 600), (replay.Damaged, Math.Round(replay.EndSessionTime)));
    }

    [Fact]
    public void A_recording_that_the_app_fell_over_is_not_tried_again()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        var second = Start(game);
        game.Run(401, 0.25, second);
        Assert.True(second.Race.Session.SawStart);
        second.Crash();                             // right after it: perhaps because of it
        using var third = Start(game);
        game.Run(500, 0.25, third);
        AssertEmpty(third, from: 401);
        Assert.Equal("This session starts empty: reading its first part failed last time.", third.Comeback!.Note);
    }

    /// <summary>What cannot be noted is not tried: nobody would know that this start fell over it.</summary>
    [Fact]
    public void A_disk_that_takes_no_note_means_an_empty_start()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        Directory.CreateDirectory(Path.Combine(_folder, "recordings", "taken-up.txt"));
        using var second = Start(game);
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
        Assert.Equal("This session starts empty: the recording of its first part could not be read.", second.Comeback!.Note);
    }

    [Fact]
    public void A_marked_moment_is_not_taken_for_the_race()
    {
        var (game, first) = Crashed(400);
        first.Race.Events.Add(RaceEventKind.DriverMark, 1);
        game.Run(405, 0.25, first);
        first.Crash();
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "recordings"), "*.wsr"), file => RecordingFolder.IsClip(Path.GetFileName(file)));
        using var second = Start(game);
        game.Run(420, 0.25, second);
        Assert.StartsWith("This session goes on: 4 laps", second.Comeback!.Note, StringComparison.Ordinal);
    }

    /// <summary>In the app laps are studied and plans are made by another thread. The past runs a hundred times faster: an answer that comes when it is ready would belong to a lap of long ago.</summary>
    [Fact]
    public void What_is_worked_out_in_the_background_comes_at_its_moment_also_when_the_past_is_played()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        using var elsewhere = new Elsewhere();
        using var second = new AppRun(_folder, game, time: new WallClock(game), thinker: elsewhere);
        var (note, asked, late) = (second.Comeback!.Each!, 0.0, new List<double>());
        second.Comeback.Each = race =>
        {
            note(race);
            var now = race.Frame.SessionTime;
            if (now < asked + 50) return;
            race.InBackground(() => now, then => late.Add(race.Frame.SessionTime - then));
            asked = now;
        };
        while (second.Frames == 0) second.Step();
        Assert.Equal(7, late.Count);
        Assert.True(late.Max() < 0.6, $"{late.Max()} seconds late");
    }

    /// <summary>Another thread, which is not in a hurry.</summary>
    private sealed class Elsewhere : IWorker, IDisposable
    {
        private Task _last = Task.CompletedTask;

        public int Jobs { get; private set; }

        public void Run(Action job)
        {
            Jobs++;
            _last = _last.ContinueWith(_ =>
            {
                Thread.Sleep(10);
                job();
            }, TaskScheduler.Default);
        }

        public void Dispose() => _last.Wait();
    }

    [Fact]
    public void Frames_that_only_pass_through_leave_no_garbage()
    {
        var game = Game();
        using var app = Start(game);
        game.Run(30, 0.25, app);
        var frame = new Frame();
        app.Reader.Read(frame);
        var replay = new ReplayRace(app.Memory.Recorder, RunAtOnce.Instance, new WallClock(game));
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                Assert.False(app.Comeback!.Holds(app.Race, app.Reader, frame));
                replay.Follow(ReplayMoment.None);
            }
        }));
    }

    [Fact]
    public void A_driver_who_closes_and_opens_the_app_three_times_in_a_row_loses_nothing()
    {
        var (game, app) = Crashed(400);
        for (var i = 0; i < 3; i++)
        {
            app.Dispose();
            app = Start(game);
            game.Run(game.Race.Time + 2, 0.25, app);
            Assert.True(app.Race.Session.SawStart);
        }
        app.Dispose();
    }

    [Fact]
    public void A_recording_of_another_version_is_left_alone()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        var (file, parts) = (Recordings[0].FullName, new List<Part>());
        using (var stream = File.OpenRead(file)) parts.AddRange(RecordingFile.Parts(stream).Select(place => RecordingFile.Read(stream, place)));
        var about = RecordingFile.ValueOf(parts[0], RecordingJson.Default.RecordingAbout);
        parts[0] = RecordingFile.Text(PartKind.About, 0, about with { App = "0.9.0" }, RecordingJson.Default.RecordingAbout);
        using (var stream = File.Create(file))
        {
            RecordingFile.Begin(stream);
            foreach (var part in parts) RecordingFile.Write(stream, part);
        }
        using var second = Start(game);
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
        Assert.Contains("another version", second.Comeback!.Note, StringComparison.Ordinal);
    }

    /// <summary>The PC is far too busy: after twenty seconds nobody waits any longer.</summary>
    [Fact]
    public void What_takes_too_long_ends_in_an_empty_start()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        using var second = new AppRun(_folder, game, time: new WallClock(game) { Slow = 0.4 });
        var each = second.Comeback!.Each;
        second.Comeback.Each = race =>
        {
            each!(race);
            if (race.Session.TimeGone > 60) Thread.Sleep(5);        // every frame fills a slice
        };
        game.Run(500, 0.25, second);
        AssertEmpty(second, from: 400);
        Assert.Equal("This session starts empty: reading its first part took too long.", second.Comeback!.Note);
        Assert.Equal(2, Recordings.Length);
    }

    // ---- the rest of the app ----

    [Fact]
    public void Two_restarts_leave_one_entry_and_one_recording_with_the_whole_race()
    {
        var (game, app) = Crashed(350);
        app.Race.Events.Add(RaceEventKind.DriverMark, app.Race.Me);
        game.Run(360, 0.25, app);
        app.Crash();
        game.Run(380, 0.25);
        app = Start(game);
        game.Run(500, 0.25, app);
        app.Dispose();
        game.Run(520, 0.25);
        app = Start(game);
        game.Run(640, 0.25, app);
        app.Dispose();
        var entry = Assert.Single(app.Memory.History.All);
        Assert.Equal((game.Race.LapsCompleted(1), 2, 10.7), (entry.Laps, entry.StartedFrom, Math.Round(entry.Minutes, 1)));
        Assert.Single(entry.Marks);
        Assert.Equal(2, Recordings.Length);         // the race and the marked moment
        using var replay = new ReplayReader(Path.Combine(_folder, "recordings", Assert.Single(entry.Recordings)));
        var race = new RaceState(replay.Knowledge);
        replay.Feed(race, new Frame());
        Assert.Equal((0, app.Race.Laps[1].All.Length), (replay.Damaged, race.Laps[1].All.Length));
        AssertHonest(game.Race, race);
    }

    /// <summary>What the first part has taught is in the store already when the app was closed properly.</summary>
    [Fact]
    public void What_was_learned_before_the_restart_does_not_count_twice()
    {
        var game = Game(script: Small with { Incidents = [new(200, 4, IncidentCause.CarContact), new(330, 2, IncidentCause.WallContact)] });
        var app = Start(game);
        game.Run(400, 0.25, app);
        app.Dispose();
        app = Start(game);
        game.Run(500, 0.25, app);
        app.Dispose();
        var known = new KnowledgeStore(Path.Combine(_folder, "knowledge"), RunAtOnce.Instance).Load(new KnowledgeKey("incidents", Sim.IRacing, "demo-park", "GTP"), IncidentJson.Default.IncidentDocument)!;
        Assert.Equal((2, 1), (known.Records.Length, known.Visits));
    }

    [Fact]
    public void After_a_restart_of_the_pc_our_clock_goes_on_where_it_was()
    {
        var (game, app) = Crashed(400);
        var before = app.Race.Now;
        app.Crash();
        game.Run(490, 0.25);
        game.Reboot();
        game.Run(500, 0.25);
        using var second = Start(game);
        game.Run(520, 0.25, second);
        Assert.InRange(second.Race.Now - before, 119, 121);
        Assert.Equal(second.Race.Now, game.Clock + second.Comeback!.Ahead, 0.3);
        Assert.InRange(second.Race.Frame.Tick, 1800 + (100 * 60), 1800 + (110 * 60) + 200);
    }

    /// <summary>He has changed something meanwhile, perhaps because it was wrong.</summary>
    [Fact]
    public void The_settings_of_the_driver_stay_those_of_now()
    {
        var (game, app) = Crashed(400);
        app.Crash();
        using var second = Start(game);
        var now = second.Race.Settings = new RaceSettings { MostFuelPerLap = 7 };
        game.Run(420, 0.25, second);
        Assert.True(second.Race.Session.SawStart);
        Assert.Same(now, second.Race.Settings);
    }

    /// <summary>The app is closed after half a second, when only a part of the race is in again.</summary>
    [Fact]
    public void Who_closes_the_app_while_the_past_is_played_loses_nothing()
    {
        var game = Game(script: Small with { Incidents = [new(330, 4, IncidentCause.CarContact)] });
        var app = Start(game);
        game.Run(500, 0.25, app);
        app.Dispose();
        var before = Assert.Single(app.Memory.History.All);
        app = new AppRun(_folder, game, time: new WallClock(game));
        var frame = new Frame();
        app.Reader.Read(frame);
        frame.Clock = game.Clock;
        Assert.True(app.Comeback!.Holds(app.Race, app.Reader, frame));
        app.Comeback.Go(app.Race);
        Assert.True(app.Comeback.IsFeeding);
        app.Dispose();
        app = Start(game);
        var after = Assert.Single(app.Memory.History.All);
        Assert.Equal((before.Laps, before.Minutes), (after.Laps, after.Minutes), (one, other) => one.Laps == other.Laps && MathF.Abs(one.Minutes - other.Minutes) < 0.01f);
        game.Run(520, 0.25, app);
        Assert.True(app.Race.Session.SawStart);         // it is tried again: nothing had gone wrong
        app.Dispose();
        Assert.Single(Recordings);
        Assert.Equal(1, new KnowledgeStore(Path.Combine(_folder, "knowledge"), RunAtOnce.Instance).Load(new KnowledgeKey("incidents", Sim.IRacing, "demo-park", "GTP"), IncidentJson.Default.IncidentDocument)!.Visits);
    }

    /// <summary>A forecast read aloud, or an order: the driver will not say it again.</summary>
    [Fact]
    public void A_promise_is_on_the_disk_at_once()
    {
        var (game, app) = Crashed(400);
        app.Race.Weather.Take([new RainPoint(900, 1200, 0.7f, float.NaN, FromDriver: true)]);
        game.Run(400.25, 0.25, app);
        app.Crash();
        using var second = Start(game);
        game.Run(420, 0.25, second);
        Assert.Equal(0.7f, Assert.Single(second.Race.Weather.Forecast).Chance);
    }

    /// <summary>The disk is slow: until the answer comes nobody sees anything of the new session, and after some seconds nobody waits any longer.</summary>
    [Theory]
    [InlineData(5, true)]
    [InlineData(12, false)]
    public void As_long_as_the_recording_is_looked_for_the_game_waits(double seconds, bool found)
    {
        var (game, first) = Crashed(400);
        first.Crash();
        var worker = new Later();
        using var second = new AppRun(_folder, game, worker, new WallClock(game));
        game.Run(400 + seconds, 0.25, second);
        Assert.Equal(found ? 0 : (seconds - 8) * 4, second.Frames, 1.1);
        worker.Finish();
        game.Run(430, 0.25, second);
        Assert.Equal(found, second.Race.Session.SawStart);
        worker.Finish();
        game.Run(460, 0.25, second);
        Assert.Equal(found, second.Race.Session.SawStart);
        second.Race.End();
        worker.Finish();
    }

    [Fact]
    public void A_game_that_closes_while_the_past_is_played_changes_nothing()
    {
        var (game, first) = Crashed(400);
        first.Crash();
        using var second = Start(game);
        var (frame, reader, back) = (new Frame(), second.Reader, second.Comeback!);
        reader.Read(frame);
        frame.Clock = game.Clock;
        Assert.True(back.Holds(second.Race, reader, frame));
        while (back.IsFeeding) back.Go(second.Race);        // no picture comes any more
        second.Race.GoSilent();
        second.Race.Keep();
        game.Run(520, 0.25);
        game.Run(600, 0.25, second);
        AssertHonest(game.Race, second.Race);
        Assert.True(second.Race.Session.SawStart);
    }

    /// <summary>The driver looks into another session and comes back: the app has not been restarted at all.</summary>
    [Fact]
    public void Who_was_in_another_session_meanwhile_finds_his_race_again()
    {
        var (game, app) = Crashed(400);
        var elsewhere = new RunningGame(Small with { Seed = 50 }, "iracing-99-0");
        elsewhere.Facts = elsewhere.Facts with { Track = elsewhere.Facts.Track with { Key = "elsewhere" } };
        app.Look(new GameWindow(elsewhere, 7));
        while (game.Race.Time < 550)
        {
            game.Step(0.25);
            elsewhere.Step(0.25);
            app.Step();
        }
        Assert.Equal("elsewhere", app.Race.Info.Track.Key);
        app.Look(app.Reader);
        game.Run(700, 0.25, app);
        AssertHonest(game.Race, app.Race);
        Assert.True(app.Race.Session.SawStart);
        app.Dispose();
        Assert.Equal(["demo-park", "elsewhere"], app.Memory.History.All.Select(entry => entry.TrackKey).Order());
    }

    private (RunningGame Game, AppRun First) Crashed(double at)
    {
        var game = Game();
        var first = Start(game);
        game.Run(at, 0.25, first);
        return (game, first);
    }

    private void Damage(Func<byte[], int> where)
    {
        var bytes = File.ReadAllBytes(Recordings[0].FullName);
        var at = where(bytes);
        for (var i = 0; i < 20; i++) bytes[at + i] ^= 0x5A;
        File.WriteAllBytes(Recordings[0].FullName, bytes);
    }

    internal static void AssertHonest(RaceSimulator truth, RaceState race)
    {
        var missed = 0;
        for (var car = 0; car < truth.CarCount; car++)
        {
            var (lines, stops, before) = (truth.LineCrossings(car), truth.PitVisits(car), 0);
            foreach (var lap in race.Laps[car].All)
            {
                Assert.True(lap.Number > before, $"car {car}: lap {lap.Number} after lap {before}");
                before = lap.Number;
                if ((lap.Marks & LapMarks.Incomplete) != 0 || float.IsNaN(lap.Time)) missed++;
                else Assert.Equal(lines[lap.Number] - lines[lap.Number - 1], lap.Time, 0.02);
            }
            Assert.InRange(before, Math.Min(truth.LapsCompleted(car), race.Laps[car].Finished ? 0 : 999) - 1, truth.LapsCompleted(car));
            var pits = race.Pits[car];
            if (pits.InLane || pits.Unsure || truth.Stops(car) != stops.Count) continue;
            if (pits.Count >= 0) Assert.Equal(stops.Count, pits.Count);
            if (pits.StintLaps >= 0 && !race.Laps[car].Finished) Assert.Equal(truth.LapsCompleted(car) - (stops.Count == 0 ? 0 : stops[^1].Lap), pits.StintLaps);
            foreach (var stop in pits.Stops)
            {
                var real = Assert.Single(stops, real => real.Lap == stop.Lap);
                if (!float.IsNaN(stop.StandSeconds)) Assert.Equal(real.Stood, (double)stop.StandSeconds, 1.0);
                if (!float.IsNaN(stop.LaneSeconds)) Assert.Equal(real.Out - real.In, (double)stop.LaneSeconds, 1.0);
            }
        }
        Assert.True(missed > 0 || race.Laps[1].All.Length == 0, "The hole is not marked.");
    }

    /// <summary>Whatever it claims to know is what somebody knows who has seen everything.</summary>
    internal static void AssertNothingInvented(RaceState whole, RaceState again)
    {
        for (var car = 0; car < whole.Frame.CarCount; car++)
        {
            var (laps, seen, known) = (whole.Laps[car].All.ToArray(), whole.Pits[car], again.Pits[car]);
            foreach (var lap in again.Laps[car].All)
                if ((lap.Marks & LapMarks.Incomplete) == 0 && lap.Time > 0 && laps.FirstOrDefault(other => other.Number == lap.Number) is { Time: > 0 } real) Assert.Equal(real.Time, lap.Time, 0.02f);
            // Of a car that has just gone nobody knows it any more.
            if (whole.Frame.Cars[car].InWorld) Assert.True(seen.InLane == known.InLane, $"car {car} is in the lane: {seen.InLane} became {known.InLane}");
            Assert.True(whole.Laps[car].Finished || !again.Laps[car].Finished, $"car {car} has not finished");
            if (seen.Unsure || seen.Visiting || known.Unsure || known.Visiting) continue;
            Same("stops", seen.Count, known.Count);
            Same("last stop", seen.LastStopLap, known.LastStopLap);
            Same("stint", seen.StintFrom, known.StintFrom);
            Same("tyres", seen.TyresFrom, known.TyresFrom);
            foreach (var stop in known.Stops)
            {
                var real = seen.Stops.ToArray().SingleOrDefault(real => real.Lap == stop.Lap);
                if (real.Lap != stop.Lap && !seen.Complete) continue;
                Assert.True(real.Lap == stop.Lap, $"car {car} did not stop on lap {stop.Lap}");
                Assert.True(real.NewTyres || !stop.NewTyres, $"car {car} got no tyres on lap {stop.Lap}");
                foreach (var (was, @is) in (ReadOnlySpan<(float, float)>)[(real.LaneSeconds, stop.LaneSeconds), (real.StandSeconds, stop.StandSeconds), (real.FuelAdded, stop.FuelAdded), (real.EnergyAdded, stop.EnergyAdded),
                    (real.ApproachSeconds, stop.ApproachSeconds), (real.WaitSeconds, stop.WaitSeconds)])
                    if (!float.IsNaN(@is)) Assert.Equal(was, @is, 1f);
            }

            // Of a car that has vanished for a while the one who was away himself can know more.
            void Same(string what, int was, int @is) => Assert.True(@is == -1 || was == -1 || @is == was, $"at {whole.Frame.SessionTime} car {car}: {what} {was} became {@is}");
        }
        // The first lap alone, from the start line on, says little.
        if (again.Fuel.LapsKnown > 2) Near("fuel per lap", whole.Fuel.PerLap, again.Fuel.PerLap, whole.Fuel.PerLap * 0.06f);
        Near("fuel", whole.Fuel.Level, again.Fuel.Level, 0.01f);
        Near($"fuel used [{Tank(whole)}] [{Tank(again)}]", whole.Fuel.Used, again.Fuel.Used, 0.5f);
        static string Tank(RaceState race) => $"level {race.Fuel.Level:F1} per lap {race.Fuel.PerLap:F2} count {race.Pits[race.Me].Count} complete {race.Pits[race.Me].Complete} laps {string.Join(" ", race.Laps[race.Me].All.ToArray().Select(lap => $"{lap.Number}@{lap.EndedAt:F1}{((lap.Marks & LapMarks.Incomplete) != 0 ? "?" : "")}:{lap.FuelUsed:F1}/{lap.FuelLeft:F1}"))} stops {string.Join(" ", race.Pits[race.Me].Stops.ToArray().Select(stop => $"(lap {stop.Lap} in {stop.EnteredAt:F1} lane {stop.LaneSeconds:F1} fuel {stop.FuelAdded:F1})"))} drives {race.Frame.Player.Driving}";

        Near("green flag", whole.Session.GreenAt, again.Session.GreenAt, 1);
        // Who has not seen a whole lap yet can only guess how long the way to the leader is, but not that a car is right behind him.
        foreach (var table in whole.Standings.Classes)
            foreach (var row in table.Rows)
                if (again.Standings.TryRow(row.Car, out var known)) Near($"gap of car {row.Car} [{Table(whole, table.ClassId, row.Car)}] [{Table(again, table.ClassId, row.Car)}]", row.GapToLeader, known.GapToLeader, 2 + (row.GapToLeader * 0.45f));
        static string Table(RaceState race, int id, int car) => race.Standings.Classes.ToArray().Where(one => one.ClassId == id).Select(one => one.Leader).Select(leader => (Leader: leader, From: race.Frame.Cars[car].LapFraction, To: race.Frame.Cars[leader].LapFraction)).Select(x => $"leader {x.Leader} at {race.Frame.Cars[x.Leader].RaceDistance:F3} {Last(race, x.Leader)} he {race.Frame.Cars[car].RaceDistance:F3} {Last(race, car)} needs {race.Curves.Seconds(car, x.From, x.To).Value:F1} {race.Curves.Seconds(car, x.From, x.To).Trust} game {race.Frame.Cars[car].TimeBehindLeader:F1} minus {race.Frame.Cars[x.Leader].TimeBehindLeader:F1} left {race.Pits[car].LeftAt:F0} count {race.Pits[car].Count} won {race.Session.WonAt:F1} wonlaps {race.Session.WonLaps} counted {race.Frame.Cars[car].LapsCompleted} phase {race.Session.Phase} settling {race.Session.Settling} race {race.Session.IsRace} now {race.Now:F1} time {race.Frame.SessionTime:F1} known {race.Laps[car].RunningSince:F1}").First();
        static string Last(RaceState race, int car) => $"{(race.Frame.Cars[car].InWorld ? "" : "gone ")}{(race.Laps[car].Finished ? "home " : "")}{(race.Laps[car].All is [.., var last] ? $"{last.Number}@{last.EndedAt:F1}{((last.Marks & LapMarks.Incomplete) != 0 ? "?" : "")}" : "")}";

        void Near(string what, double was, double @is, double about) => Assert.True(!(Math.Abs(was - @is) > about), $"at {whole.Frame.SessionTime} {what}: {was:F1} became {@is:F1}");
    }

    private static void AssertSame(RaceState whole, RaceState again)
    {
        var stops = 0;
        for (var car = 0; car < whole.Frame.CarCount; car++)
        {
            // One picture is lost while the recording is looked for: what traffic has cost comes out a hundredth different.
            Assert.Equal(Without(whole.Laps[car].All), Without(again.Laps[car].All));
            Assert.Equal(whole.Pits[car].Stops, again.Pits[car].Stops);
            Assert.Equal((whole.Pits[car].Count, whole.Pits[car].Complete, whole.Pits[car].StintLaps, whole.Status[car]), (again.Pits[car].Count, again.Pits[car].Complete, again.Pits[car].StintLaps, again.Status[car]));
            Assert.Equal((whole.Laps[car].Best, whole.Pace[car].Now, whole.Pace[car].Noise), (again.Laps[car].Best, again.Pace[car].Now, again.Pace[car].Noise));
            stops += again.Pits[car].Stops.Length;
        }
        Assert.True(stops > 5, $"only {stops} stops");
        Assert.Equal((whole.Fuel.PerLap, whole.Fuel.LapsKnown, whole.Fuel.ToAdd, whole.Fuel.Used), (again.Fuel.PerLap, again.Fuel.LapsKnown, again.Fuel.ToAdd, again.Fuel.Used));
        Assert.Equal((whole.Finish.LapsTotal, whole.Session.GreenAt, whole.Session.SawStart), (again.Finish.LapsTotal, again.Session.GreenAt, again.Session.SawStart));
        Assert.Equal(Rows(whole), Rows(again));

        static LapRecord[] Without(ReadOnlySpan<LapRecord> laps) => Array.ConvertAll(laps.ToArray(), lap => lap with { TrafficCost = 0 });

        static string Rows(RaceState race)
        {
            var text = new StringBuilder();
            foreach (var table in race.Standings.Classes)
                foreach (var row in table.Rows) text.Append($"{table.Name} {row.ClassPosition} {row.Car} {row.GapToLeader:R} {row.Interval:R} {row.LapsDown} {row.PlacesGained}\n");
            return text.ToString();
        }
    }
}
