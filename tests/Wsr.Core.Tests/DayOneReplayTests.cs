using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The driver sits in the garage, winds back the replay, and the overlays know what was then.</summary>
public sealed class DayOneReplayTests : IDisposable
{
    private const string Race = "iracing-71-0";
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 4)], Player = 1, Formation = 20, FuelAtStart = 0.3f, Incidents = [new(300, 4, IncidentCause.CarContact)] };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");
    private double _clock = 10;

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private ReplayRace Follower(AppRun app, IWorker? worker = null) => new(app.Memory.Recorder, worker ?? RunAtOnce.Instance, new WallClock(() => _clock));

    /// <summary>The picture stands still, and the loop goes round.</summary>
    private void Wait(ReplayRace replay, ReplayMoment moment, double seconds = 1)
    {
        for (var until = _clock + seconds; _clock < until || replay.HasWork; _clock += 1 / 60.0) replay.Follow(moment);
    }

    private static ReplayMoment At(double time, string session = Race, int car = 1) => new(session, time, car);

    [Fact]
    public void After_every_jump_everything_is_as_it_was_then_and_the_running_race_does_not_notice()
    {
        var game = new RunningGame(Small, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        using var other = new AppRun(_folder + "-other", game, time: new WallClock(game));      // the same race without anybody who looks at replays
        var told = new Dictionary<double, string>();
        while (game.Race.Time < 700)
        {
            game.Step(0.25);
            app.Step();
            other.Step();
            told[app.Race.Frame.SessionTime] = Told.By(app.Race);
        }
        var replay = Follower(app);
        Assert.Null(replay.Race);
        foreach (var time in (ReadOnlySpan<double>)[400, 402.5, 401.75, 120, 600.25, 30, 310, 309.75, 309.5, 309, 308, 685])
        {
            Wait(replay, At(time));
            Assert.False(replay.IsBehind);
            Assert.NotNull(replay.Race);
            // Half a second back is not worth a new start.
            var at = time is 309.75 or 309.5 ? 310 : time;
            Assert.Equal("", Told.Difference(told[at], Told.By(replay.Race)));
            game.Run(game.Race.Time + 0.25, 0.25, app, other);
        }
        Assert.Equal(Told.By(other.Race), Told.By(app.Race));
        Assert.True(replay.Race is { IsPast: true, Live: true } && !app.Race.IsPast);
        replay.Follow(ReplayMoment.None);
        Assert.Null(replay.Race);
        Directory.Delete(_folder + "-other", recursive: true);
    }

    /// <summary>At the full rate of the game: what was long before comes from a few pictures per second, and nobody can see that.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void What_the_overlays_show_does_not_depend_on_how_the_replay_got_there(int seed)
    {
        var game = new RunningGame(Small with { Seed = seed, RaceSeconds = 600 }, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        var told = new Dictionary<double, string>();
        game.Run(520, 1 / 60.0, app);
        var shown = Shown(app.Race);
        var time = app.Race.Frame.SessionTime;
        game.Run(560, 1 / 60.0, app);
        var replay = Follower(app);
        Wait(replay, At(100));
        Wait(replay, At(time));
        Assert.Equal("", Told.Difference(shown, Shown(replay.Race!)));

        // As the overlays write it.
        static string Shown(RaceState race) => string.Join('\n', Lines(race));

        static IEnumerable<string> Lines(RaceState race)
        {
            foreach (var row in race.Relative.Ahead.ToArray()) yield return $"ahead {row.Car} {row.Interval:F1} {row.LapsApart}";
            foreach (var row in race.Relative.Behind.ToArray()) yield return $"behind {row.Car} {row.Interval:F1} {row.LapsApart}";
            foreach (var table in race.Standings.Classes.ToArray())
                foreach (var row in table.Rows.ToArray()) yield return $"{table.Name} {row.ClassPosition} {row.Car} {row.GapToLeader:F1} {row.Interval:F1} {row.LapsDown}";
            for (var car = 0; car < race.Frame.CarCount; car++)
                yield return $"car {car} {race.Laps[car].Last:F2} {race.Laps[car].Best:F2} {race.Pits[car].Count} {race.Pits[car].StintLaps} {race.Status[car]} {race.Pace[car].Now:F1}";
            yield return $"fuel {race.Fuel.Level:F1} {race.Fuel.PerLap:F2} {race.Fuel.LapsLeft:F1} {race.Fuel.ToAdd:F1} delta {race.Delta.Against(DeltaAgainst.SessionBest):F1} points {race.Incidents.Points} laps {race.Finish.LapsTotal}";
        }
    }

    [Fact]
    public void Another_event_shows_nothing()
    {
        var game = new RunningGame(Small, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(200, 0.25, app);
        var replay = Follower(app);
        foreach (var session in (ReadOnlySpan<string>)["iracing-72-0", "iracing-71-1", ""])
        {
            Wait(replay, At(100, session), 40);
            Assert.True(replay is { Race: null, IsBehind: false, HasWork: false });
        }
        Wait(replay, At(100));
        Assert.NotNull(replay.Race);
        Wait(replay, At(100, "iracing-72-0"));
        Assert.Null(replay.Race);
    }

    /// <summary>He keeps the button pressed: following every picture would cost a whole processor for nothing.</summary>
    [Fact]
    public void While_the_replay_is_wound_back_the_numbers_wait_until_it_rests()
    {
        var game = new RunningGame(Small, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(500, 0.25, app);
        var replay = Follower(app);
        Wait(replay, At(480));
        var (then, epoch) = (replay.Race!, replay.Race!.Epoch);
        for (var time = 480.0; time > 200; time -= 16 / 60.0, _clock += 1 / 60.0)
        {
            replay.Follow(At(time));
            Assert.False(replay.HasWork);
        }
        Assert.True(replay.IsBehind);
        Assert.Equal((epoch, 480), (then.Epoch, then.Frame.SessionTime));
        Wait(replay, At(200));
        Assert.Equal((false, true, 200), (replay.IsBehind, then.Epoch > epoch, then.Frame.SessionTime));
    }

    /// <summary>Sixteen times as fast, in slow motion, standing still: it is always there.</summary>
    [Fact]
    public void A_replay_that_runs_is_never_behind()
    {
        var game = new RunningGame(Small, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(500, 0.25, app);
        var replay = Follower(app);
        Wait(replay, At(100));
        var time = 100.0;
        foreach (var speed in (ReadOnlySpan<double>)[16, 1, 0.1, 0, 4])
        {
            for (var until = _clock + 4; _clock < until; _clock += 1 / 60.0)
            {
                replay.Follow(At(time += speed / 60));
                Assert.True(replay is { IsBehind: false, Race.Live: true });
                Assert.Equal(time, replay.Race!.Frame.SessionTime, 0.26);
            }
        }
    }

    /// <summary>The app was not running for two minutes: a picture from that time must not show the numbers from before it.</summary>
    [Fact]
    public void Of_a_time_that_nobody_saw_there_is_nothing_to_show()
    {
        var game = new RunningGame(Small, Race);
        var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(300, 0.25, app);
        app.Crash();
        game.Run(420, 0.25);
        using var second = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(600, 0.25, second);
        Assert.StartsWith("Back after a restart", second.Comeback!.Note, StringComparison.Ordinal);
        var replay = Follower(second);
        foreach (var (time, isSeen) in (ReadOnlySpan<(double, bool)>)[(200, true), (350, false), (430, true), (418, false), (290, true), (640, false), (10, true), (-5, false)])
        {
            Wait(replay, At(time));
            Assert.Equal((time, isSeen), (time, replay.Race is { Live: true }));
        }
    }

    /// <summary>In the garage he looks at what happened half a minute ago, while the race goes on and is still being written down.</summary>
    [Fact]
    public void The_recording_that_is_being_written_is_followed_up_to_its_end()
    {
        var game = new RunningGame(Small, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(200, 0.25, app);
        var replay = Follower(app);
        for (var time = 190.0; time < 290; time += 0.25)
        {
            game.Run(time + 12, 0.25, app);
            Wait(replay, At(time), 0.25);
            if (time > 190) Assert.True(replay.Race is { Live: true } && replay.Race.Frame.SessionTime > time - 2.5, $"{time}: {replay.Race?.Frame.SessionTime}");
        }
    }

    /// <summary>The driver had stopped the recording for a while: one session in two files.</summary>
    [Fact]
    public void Of_several_recordings_of_a_session_the_one_with_this_moment_is_taken()
    {
        var game = new RunningGame(Small, Race);
        var app = new AppRun(_folder, game, time: new WallClock(game), comesBack: false);
        game.Run(250, 0.25, app);
        app.Crash();
        game.Run(300, 0.25);
        using var second = new AppRun(_folder, game, time: new WallClock(game), comesBack: false);
        game.Run(500, 0.25, second);
        Assert.Equal(2, RecordingFolder.All(second.Memory.Recordings).Count());
        var replay = Follower(second);
        foreach (var (time, sawStart) in (ReadOnlySpan<(double, bool)>)[(450, false), (240, true), (330, false), (100, true)])
        {
            Wait(replay, At(time), 3);
            Assert.True(replay.Race is { Live: true }, $"{time}");
            Assert.Equal((time, sawStart), (replay.Race!.Frame.SessionTime, replay.Race.Session.SawStart));
        }
    }

    /// <summary>The file is deleted, or half of it is rubbish.</summary>
    [Fact]
    public void A_recording_that_cannot_be_read_shows_nothing_and_breaks_nothing()
    {
        var game = new RunningGame(Small, Race);
        var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(300, 0.25, app);
        app.Dispose();
        var file = Assert.Single(RecordingFolder.All(app.Memory.Recordings)).FullName;
        var bytes = File.ReadAllBytes(file);
        var random = new Random(1);
        for (var at = bytes.Length / 2; at < bytes.Length * 3 / 4; at++) bytes[at] = (byte)random.Next(256);
        File.WriteAllBytes(file, bytes);
        var replay = Follower(app);
        Wait(replay, At(60));
        Assert.True(replay.Race is { Live: true });
        Wait(replay, At(200), 40);
        Assert.False(replay.Race is { Live: true });
        File.WriteAllBytes(file, bytes[..40]);
        replay = Follower(app);
        Wait(replay, At(60), 40);
        Assert.Null(replay.Race);
        File.Delete(file);
        replay = Follower(app);
        Wait(replay, At(60), 40);
        Assert.Null(replay.Race);
    }

    [Fact]
    public unsafe void A_dimmed_picture_keeps_what_is_transparent()
    {
        using var surface = new Surface(3, 1);
        (surface.Pixels[0], surface.Pixels[1], surface.Pixels[2]) = (0xFFFFFFFF, 0, 0x80402010);
        surface.Dim();
        Assert.Equal((0x65656565u, 0u, 0x33190C06u), (surface.Pixels[0], surface.Pixels[1], surface.Pixels[2]));
    }

    /// <summary>The search takes its time, and the driver has already gone on to something else.</summary>
    [Fact]
    public void Nobody_waits_for_a_slow_disk()
    {
        var game = new RunningGame(Small, Race);
        using var app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(300, 0.25, app);
        var worker = new Later();
        var replay = Follower(app, worker);
        Wait(replay, At(100), 5);
        Assert.Null(replay.Race);
        replay.Follow(ReplayMoment.None);
        worker.Finish();
        Wait(replay, At(100, "iracing-9-0"));
        worker.Finish();
        Assert.Null(replay.Race);
        Wait(replay, At(100));
        worker.Finish();
        Wait(replay, At(100));
        Assert.Equal(100, replay.Race!.Frame.SessionTime);
    }
}
