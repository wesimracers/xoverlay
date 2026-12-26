using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The real loop with real windows: the app comes back into a race, and shows what was at the moment of a replay.</summary>
[Collection(Alone.Name)]
public sealed class DayOneHostTests : WithFolder
{
    private static readonly DemoScript Small = new() { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 4)], Player = 1, Formation = 10 };

    [Fact]
    public void After_a_restart_the_race_goes_on_and_a_replay_shows_what_was_then()
    {
        var game = new Game();
        using (var before = new RaceMemory(_folder, RunAtOnce.Instance))
        {
            before.Apply(new AppSettings());
            var (race, frame) = (new RaceState(before.Recorder.Listen(before.Knowledge)), new Frame());
            // Since then the PC was restarted: its clock begins again, that of the race goes on.
            for (var clock = Clock + 5000; game.Time < 300; clock += 0.1)
            {
                game.Fill(frame, 0.1);
                frame.Clock = clock;
                before.Before(race, frame, game.Info);
                race.Update(frame, game.Info);
                before.After(race);
            }
        }
        game.Restart();     // the app has gone without a word, and the reader of its next run numbers the sessions anew

        using var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.Apply(new AppSettings());
        var overlay = new Watching();
        var overlays = new OverlayHost([overlay]);
        using var loop = new RaceLoop([game], memory.Recorder.Listen(memory.Knowledge), RunAtOnce.Instance, overlays, memory.Comeback, new ReplayRace(memory.Recorder, RunAtOnce.Instance));
        loop.WatchFirst(memory.Before);
        loop.Watch(memory.After);
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true } } }));
        loop.Start();
        Wait(() => loop.Status.Note.StartsWith("This session goes on: ", StringComparison.Ordinal) && overlay.Last is { IsPast: false, Time: > 300, Laps: >= 2 }, "the race is back");
        Assert.True(loop.Status.WorstStepMs < 1000, $"One step took {loop.Status.WorstStepMs} ms.");
        Assert.InRange(((IRaceAccess)loop).Clock - overlay.Last!.Clock, -0.1, 2);
        Assert.InRange(overlay.Last.Clock - Clock, 5290, 5400);

        void Say(string words) => loop.Post(() => overlays.Context.Card = EngineerCard.Empty with { Text = words, Clock = ((IRaceAccess)loop).Clock });
        Say("Three laps of fuel.");
        Wait(() => overlay.Last is { IsPast: false, Said: "Three laps of fuel." }, "he says something about the race");

        // He has crashed and looks at it, while the race goes on: that is like the garage.
        game.Replay = new ReplayMoment(game.Info.EventKey, 200, 5);
        Wait(() => !IsThere(overlay), "it goes as in the garage");
        double asked = 0;
        loop.Post(() => asked = overlays.Context.Race.OnScreen.Frame.SessionTime);
        Wait(() => { loop.Post(() => asked = overlays.Context.Race.OnScreen.Frame.SessionTime); return asked is > 199.8 and < 200.1; }, "the engineer knows the moment in the picture");
        Wait(() => loop.Status is { Problem: "", Note: "You look at a replay, so the overlays are as in the garage. Your engineer knows the moment in it: ask him." }, "Home says it");
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = true } } }));
        Wait(() => IsThere(overlay) && overlay.Last is { IsPast: false, Time: > 300 }, "what he wants in the garage stays, with the race that goes on");
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true } } }));
        Wait(() => !IsThere(overlay), "and goes when he does not want it");

        // The same race from a file: there is nothing beside it, and what he wants in the garage follows.
        game.PlaysFile = true;
        Wait(() => loop.Status.Note.StartsWith("The overlays with", StringComparison.Ordinal), "the file is found");
        Assert.False(IsThere(overlay));
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = true } } }));
        Wait(() => overlay.Last is { IsPast: true, Time: > 199.8 and < 200.1, Pointed: 5, Said: "" }, "the replay is followed");
        Say("There you braked too late.");
        Wait(() => overlay.Last is { IsPast: true, Said: "There you braked too late." }, "his answer stands beside the replay");
        // Wait(() => loop.Status is { Problem: "", Note: "The overlays show the moment in the replay, from your own recording." }, "Home says it");  // 261226-153942 CLA
        Wait(() => loop.Status is { Problem: "", Note: "The overlays with \"Show in the garage\" show the moment in the replay, from your own recording." }, "Home says it");  // 261226-153942 CLA
        game.Replay = new ReplayMoment(game.Info.EventKey, 60, 1);
        Wait(() => overlay.Last is { IsPast: true, Time: > 59.8 and < 60.1, Pointed: 1 }, "it goes back");
        game.Replay = new ReplayMoment("iracing-9-0", 60, 1);
        Wait(() => !IsThere(overlay), "nothing to show of another event");
        // game.Replay = ReplayMoment.None;  // 261226-112429 CLA
        (game.Replay, game.PlaysFile) = (ReplayMoment.None, false);  // 261226-112429 CLA
        Wait(() => IsThere(overlay) && overlay.Last is { IsPast: false, Time: > 300, Pointed: -1 }, "back in the car");
    }

    /// <summary>Downloads were not sorted and no summary was written after a race whose game had crashed: he seemed to sit in the car for ever.</summary>
    [Fact]
    public void Nobody_drives_any_more_when_the_game_has_gone_with_him_in_the_car()
    {
        var game = new Game();
        using var loop = new RaceLoop([game], Core.Knowledge.NoKnowledge.Instance, RunAtOnce.Instance, new OverlayHost([]));
        loop.Start();
        Wait(() => loop.Status is { Connected: true, Driving: true, Moving: true }, "he drives");
        game.HasGone = true;
        Wait(() => loop.Status is { Connected: false, Driving: false, Moving: false }, "nobody drives");
    }

    /// <summary>The whole way from the game to the screen. "Chat stays showing all the time even after I close the session or quit the game."</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_chat_goes_with_the_game_also_when_that_leaves_only_its_memory_behind(bool leavesItsMemory)
    {
        var (game, chat) = (new Game(), new ChatOverlay());
        var overlays = new OverlayHost([chat]);
        using var loop = new RaceLoop([game], Core.Knowledge.NoKnowledge.Instance, RunAtOnce.Instance, overlays);
        overlays.Context.Chat = SampleRace.Chat;
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [chat.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = true } } }));
        loop.Start();
        Wait(() => IsThere(chat), "the chat is there");
        if (leavesItsMemory) game.IsSilent = true;
        else game.HasGone = true;
        Wait(() => !IsThere(chat), "it has gone with the game");
        overlays.Context.Chat = SampleRace.Chat with { Note = "Somebody still writes." };
        Thread.Sleep(300);
        Assert.False(IsThere(chat));
    }

    /// <summary>The file stays open, because the game may come back. But whoever reads "Recording" without a game wonders what is being recorded.</summary>
    [Fact]
    public void Nothing_is_called_a_recording_any_more_when_the_game_has_gone()
    {
        var game = new Game();
        using var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        var overlays = new OverlayHost([]);
        using var loop = new RaceLoop([game], memory.Recorder.Listen(memory.Knowledge), RunAtOnce.Instance, overlays);
        using var recording = new RecordingService(memory, loop, overlays);
        recording.Apply(new AppSettings());
        loop.Start();
        Wait(() => recording.State is { Health: Health.Good } now && now.Text.StartsWith("Recording, ", StringComparison.Ordinal), "it records");
        game.HasGone = true;
        Wait(() => recording.State is { Health: Health.Waiting, Text: "Begins with the next session." }, "it waits for the next one");
    }

    [Fact]
    public void On_the_way_to_another_moment_the_old_numbers_stay_dimmed()
    {
        var overlay = new Watching();
        using var host = new OverlayHost([overlay]);
        var (race, then) = (Driven(300), Driven(100, isPast: true));
        race.Frame.Player.InReplay = true;
        host.Attach(race);
        // host.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true } } });  // 261226-153942 CLA
        host.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = true } } });  // 261226-153942 CLA
        var clock = 100.0;
        // Assert.Equal((0, false), Run());  // 261226-153942 CLA
        // removed  261226-153942 CLA
        host.Follow(then, late: false, watched: -1);
        var (painted, isThere) = Run();
        Assert.True(painted > 10 && isThere);
        host.Follow(then, late: true, watched: -1);
        then.GoSilent();        // it begins again and knows nothing for a moment
        Assert.Equal((painted, true), Run());
        then.Update(then.Frame, then.Info);
        host.Follow(then, late: false, watched: -1);
        Assert.True(Run().Painted > painted + 10);
        // host.Follow(race, late: false, watched: -1);  // 261226-153942 CLA
        // removed  261226-153942 CLA
        // Assert.False(Run().IsThere);  // 261226-153942 CLA
        // removed  261226-153942 CLA

        (int Painted, bool IsThere) Run()
        {
            for (var end = clock + 0.5; clock < end; clock += 1 / 30.0) host.Step(clock);
            return (overlay.Painted, IsThere(overlay));
        }
    }

    /// <summary>"Input, heart, all showing": he had opened one from a file. In our own recording of that moment he drives, and he still only looks at it.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void In_every_replay_only_what_he_wants_in_the_garage_is_on_the_screen(bool isFile, bool wasDriving)
    {
        var overlay = new Watching();
        using var host = new OverlayHost([overlay]);
        var (race, then) = (Driven(300), Driven(100, isPast: true));
        (then.Frame.Player.Driving, then.Frame.Player.InReplay) = (wasDriving, !wasDriving);
        host.Attach(race);
        var clock = 100.0;
        Assert.True(IsOnScreen(garage: false));
        race.Frame.Player.InReplay = true;
        host.Follow(isFile ? then : race, late: false, watched: -1);
        Assert.False(IsOnScreen(garage: false));
        Assert.True(IsOnScreen(garage: true));
        Assert.False(IsOnScreen(garage: false));

        bool IsOnScreen(bool garage)
        {
            host.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = garage } } });
            for (var end = clock + 0.5; clock < end; clock += 1 / 30.0) host.Step(clock);
            return IsThere(overlay);
        }
    }

    private static double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private static RaceState Driven(double until, bool isPast = false)
    {
        var (race, frame, simulator) = (new RaceState(Core.Knowledge.NoKnowledge.Instance) { IsPast = isPast }, new Frame(), new RaceSimulator(Small));
        simulator.RunUntil(until, 0.25, frame, _ => race.Update(frame, simulator.Info));
        return race;
    }

    private static bool IsThere(Overlay overlay) => User32.FindWindow("wesimracers.overlay", $"wesimracers {overlay.Spec.Title}") is not 0 and var window && User32.IsWindowVisible(window);

    private static void Wait(Func<bool> done, string what)
    {
        var started = Stopwatch.GetTimestamp();
        while (!done())
        {
            Assert.True(Stopwatch.GetElapsedTime(started).TotalSeconds < 20, $"Waited in vain until {what}.");
            Thread.Sleep(20);
        }
    }

    private sealed record Seen(bool IsPast, double Time, double Clock, int Laps, int Pointed, string Said);

    /// <summary>Remembers what it was given to show.</summary>
    private sealed class Watching : Overlay
    {
        private volatile Seen? _last;

        public Seen? Last => _last;
        public int Painted { get; private set; }

        public override OverlaySpec Spec { get; } = new() { Id = "watching", Title = $"Watching {Guid.NewGuid():N}", Purpose = "", Rate = 30, HoldsWhenBusy = false };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (60, 40);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            var race = context.Race;
            Painted++;
            _last = new Seen(race.IsPast, race.Frame.SessionTime, race.Now, race.Laps[race.Me].All.Length, context.Pointed.Car, context.Card.Text);
        }
    }

    /// <summary>A race that goes on in real time, and a driver who looks at its replay from time to time.</summary>
    private sealed class Game : IGameReader
    {
        private readonly RaceSimulator _race = new(Small);
        private readonly Lock _gate = new();
        private long _last = Stopwatch.GetTimestamp(), _session = 100;
        private ReplayMoment _replay = ReplayMoment.None;
        // private volatile bool _hasGone, _isSilent;  // 261226-112429 CLA
        private volatile bool _hasGone, _isSilent, _playsFile;  // 261226-112429 CLA

        public bool HasGone
        {
            set => _hasGone = value;
        }

        /// <summary>What Windows keeps for whoever still has it open: the last numbers, and never a new one.</summary>
        public bool IsSilent
        {
            set => _isSilent = value;
        }

        /// <summary>No session beside it, so no cars either.</summary>
        public bool PlaysFile
        {
            set => _playsFile = value;
        }

        public double Time => _race.Time;
        public Sim Sim => Sim.IRacing;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public string? Problem => null;
        public RaceInfo Info => field is { } known && known.SessionId == _session ? known : field = _race.Info with { SessionId = _session, EventKey = "iracing-5-0" };

        public ReplayMoment Replay
        {
            get
            {
                lock (_gate) return _replay;
            }
            set
            {
                lock (_gate) _replay = value;
            }
        }

        public void Restart() => _session++;

        public void Fill(Frame frame, double seconds)
        {
            _race.Step(seconds, frame);
            frame.SessionId = _session;
        }

        public ReadResult Read(Frame frame)
        {
            if (_hasGone) return ReadResult.NoGame;
            var passed = Stopwatch.GetElapsedTime(_last).TotalSeconds;
            if (_isSilent || passed < 1 / 60.0) return ReadResult.Nothing;
            _last = Stopwatch.GetTimestamp();
            Fill(frame, Math.Min(passed, 0.25));
            if (Replay.EventKey.Length > 0) (frame.Player.InReplay, frame.Player.Driving) = (true, false);
            if (!_playsFile) return ReadResult.Fresh;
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
}
