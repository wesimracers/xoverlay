using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Sound;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.App.Tests;

/// <summary>A bad evening for the parts that belong to Windows.</summary>
[Collection(Alone.Name)]
public sealed class RaceNightTests
{
    private static readonly DemoScript Small = new() { Field = [(DemoScript.Gtp, 3)], Player = 1, Formation = 1 };

    [Fact]
    public void When_the_game_can_no_longer_be_read_its_last_numbers_do_not_stay_on_the_screen()
    {
        var (game, overlay) = (new ShakyGame(), new Clock());
        var overlays = new OverlayHost([overlay]);
        using var loop = new RaceLoop([game], NoKnowledge.Instance, RunAtOnce.Instance, overlays);
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true } } }));
        loop.Start();
        Wait(() => IsThere(overlay), "the overlay is there");
        game.FallsOver = true;
        Wait(() => !IsThere(overlay), "it goes");
        game.FallsOver = false;
        Wait(() => IsThere(overlay), "it comes back");
    }

    /// <summary>Le Mans Ultimate often stays in the list of programs for hours after its end. Without this he drives iRacing without overlays, and starting the app again does not help.</summary>
    [Fact]
    public void A_game_that_hangs_in_the_background_does_not_hide_the_one_he_drives_in()
    {
        var (first, second) = (new ShakyGame(), new ShakyGame(game: Sim.LeMansUltimate) { IsShy = true });
        using var loop = new RaceLoop([first, second], NoKnowledge.Instance, RunAtOnce.Instance, new OverlayHost([]));
        loop.Start();
        Wait(() => loop.Status is { Connected: true, Sim: Sim.IRacing }, "the first game is there");
        first.StandsStill = true;
        Wait(() => loop.Status is { Connected: true, Sim: Sim.LeMansUltimate }, "the other one is seen");
    }

    /// <summary>The game only holds its breath, and one that ended badly has left its last numbers in the memory: they must not end the race.</summary>
    [Fact]
    public async Task A_dead_game_in_the_background_does_not_take_the_place_of_a_race_that_goes_on()
    {
        var (mine, dead) = (new ShakyGame(), new ShakyGame(game: Sim.LeMansUltimate) { IsDead = true });
        using var loop = new RaceLoop([mine, dead], NoKnowledge.Instance, RunAtOnce.Instance, new OverlayHost([]));
        loop.Start();
        Wait(() => loop.Status.Connected, "the game is there");
        mine.StandsStill = true;
        Wait(() => dead.Looks > 9, "the dead game was looked at ten times");
        mine.StandsStill = false;
        Wait(() => loop.Status.Connected, "the game goes on");
        Assert.Equal((Sim.IRacing, 1), await loop.AskAsync(race => (race.Info.Sim, race.Epoch), CancellationToken.None));
    }

    /// <summary>Old disks need a tenth of a second for a file that must be safe, and at the end of a race there are dozens.</summary>
    [Fact]
    public void A_slow_disk_costs_nothing_of_what_was_learned()
    {
        var saved = 0;
        using (var worker = new Worker())
            for (var i = 0; i < 40; i++)
                worker.Run(() =>
                {
                    Thread.Sleep(80);
                    saved++;
                });
        Assert.Equal(40, saved);
    }

    /// <summary>It fell over and was started again at once: Windows is still clearing the old one away, and holds its recording for a moment longer.</summary>
    [Fact]
    public void The_recording_goes_on_in_the_same_file_although_the_old_app_is_not_quite_gone()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");
        var (race, frame, simulator) = (new RaceState(NoKnowledge.Instance), new Frame(), new RaceSimulator(Small));
        try
        {
            using (var before = new Recorder(folder, RunAtOnce.Instance)) Drive(before, 30);
            var file = Assert.Single(Directory.GetFiles(folder));
            var old = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.Read | FileShare.Delete);
            _ = Task.Delay(3000).ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
            using (var after = new Recorder(folder, RunAtOnce.Instance))
            {
                after.GoOn(race, simulator.Info.SessionId, Path.GetFileName(file), new FileInfo(file).Length, 300);
                Drive(after, 60);
            }
            Assert.Equal(file, Assert.Single(Directory.GetFiles(folder)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        void Drive(Recorder recorder, double until)
        {
            recorder.Set(on: true, long.MaxValue);
            simulator.RunUntil(until, 0.1, frame, _ =>
            {
                recorder.Before(race, frame, simulator.Info);
                race.Update(frame, simulator.Info);
                recorder.After(race);
            });
            recorder.End();
        }
    }

    /// <summary>The app is started again in the middle of the race: its overlays wait for what the background thread finds.</summary>
    [Fact]
    public async Task On_a_busy_PC_the_start_waits_for_nobody() => await WhileTheGameTakesEveryCore(() =>
    {
        var began = Stopwatch.GetTimestamp();
        using var worker = new Worker();
        var started = Stopwatch.GetElapsedTime(began).TotalSeconds;
        worker.Hurry(true);
        using var found = new ManualResetEventSlim();
        worker.Run(found.Set);
        found.Wait();
        var done = Stopwatch.GetElapsedTime(began).TotalSeconds;
        Assert.True(started < 1 && done < 1, $"started after {started:F1} s, found after {done:F1} s");
        return Task.CompletedTask;
    });

    /// <summary>iRacing shows nothing before its text is read, and that is work for the background thread.</summary>
    [Fact]
    public async Task On_a_busy_PC_a_game_is_there_as_soon_as_its_text_is_read() => await WhileTheGameTakesEveryCore(() =>
    {
        using var worker = new Worker();
        var (overlay, began) = (new Clock(), Stopwatch.GetTimestamp());
        var overlays = new OverlayHost([overlay]);
        using var loop = new RaceLoop([new ShakyGame(worker)], NoKnowledge.Instance, worker, overlays);
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true } } }));
        loop.Start();
        Wait(() => IsThere(overlay), "the overlay is there");
        Assert.InRange(Stopwatch.GetElapsedTime(began).TotalSeconds, 0, 3);
        return Task.CompletedTask;
    });

    /// <summary>What he says about the corner ahead is worth nothing after it.</summary>
    [Fact]
    public async Task On_a_busy_PC_the_voice_of_Windows_does_not_come_too_late() => await WhileTheGameTakesEveryCore(async () =>
    {
        var voice = new LocalVoice(() => new WinRtVoices(), () => new SapiVoices());
        var took = new List<double>();
        foreach (var words in (string[])["Box this lap.", "Fuel for three laps.", "The car behind is a second faster."])
        {
            var began = Stopwatch.GetTimestamp();
            await foreach (var _ in voice.SpeakAsync(words, "", "", "en", CancellationToken.None)) break;
            took.Add(Stopwatch.GetElapsedTime(began).TotalSeconds);
        }
        // The machine of the tests has a hiccup of its own now and then: one of the three may be in it.
        Assert.True(took.Count(static seconds => seconds < 1) >= 2 && took.Max() < 4, $"The sentences came after {string.Join(", ", took.Select(seconds => $"{seconds:F1} s"))}.");
    });

    /// <summary>
    /// The finished program lets whoever cleans up memory keep his low priority, and so long all our threads stand still. Beside a game that takes every core
    /// overlays, buttons, and with a blocked key the keyboard of the whole PC, waited up to four seconds. Tests run on another .NET, which helps itself.
    /// </summary>
    [Fact]
    public async Task Nobody_in_the_background_waits_longer_for_the_processor_than_a_game()
    {
        using var worker = new Worker();
        using var slow = new SlowWorker();
        foreach (var one in (IWorker[])[worker, slow])
            Assert.Equal(ThreadPriority.Normal, await one.RunAsync(() => Thread.CurrentThread.Priority, CancellationToken.None));
    }

    /// <summary>LMU and rFactor 2 have no signal for new data, and whoever wakes by a clock gets his turn last: beside a game that takes every core the rev lights came sixty milliseconds late.</summary>
    [Fact]
    public async Task The_short_steps_of_the_race_thread_come_before_the_ordinary_threads_of_a_game()
    {
        using var loop = new RaceLoop([new ShakyGame()], NoKnowledge.Instance, RunAtOnce.Instance, new OverlayHost([]));
        loop.Start();
        Assert.Equal(ThreadPriority.AboveNormal, await loop.AskAsync(_ => Thread.CurrentThread.Priority, CancellationToken.None));
    }

    /// <summary>Whoever quits within two seconds after the start quits in the middle of the check before the race.</summary>
    [Fact]
    public async Task A_question_that_comes_while_the_app_ends_is_no_error()
    {
        var loop = new RaceLoop([], NoKnowledge.Instance, RunAtOnce.Instance, new OverlayHost([]));
        loop.Start();
        loop.Dispose();
        using var patience = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop.AskAsync(_ => 1, patience.Token));
    }

    private static async Task WhileTheGameTakesEveryCore(Func<Task> test)
    {
        using var over = new CancellationTokenSource();
        var game = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() =>
        {
            while (!over.IsCancellationRequested) Thread.SpinWait(1000);
        }) { IsBackground = true }).ToList();
        game.ForEach(thread => thread.Start());
        try
        {
            await test();
        }
        finally
        {
            over.Cancel();
            game.ForEach(thread => thread.Join());
        }
    }

    private static bool IsThere(Overlay overlay) => User32.FindWindow("wesimracers.overlay", $"wesimracers {overlay.Spec.Title}") is not 0 and var window && User32.IsWindowVisible(window);

    private static void Wait(Func<bool> done, string what)
    {
        for (var started = Stopwatch.GetTimestamp(); !done(); Thread.Sleep(20)) Assert.True(Stopwatch.GetElapsedTime(started).TotalSeconds < 10, $"Waited in vain until {what}.");
    }

    private sealed class Clock : Overlay
    {
        public override OverlaySpec Spec { get; } = new() { Id = "clock", Title = $"Clock {Guid.NewGuid():N}", Purpose = "", Rate = 10, HoldsWhenBusy = false };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (60, 40);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => list.Text(new Box(0, 0, 60, 40), $"{context.Race.Frame.SessionTime:F1}", style.Value, style.Theme.Key);
    }

    /// <param name="worker">Reads its text first, null = it has none.</param>
    private sealed class ShakyGame(IWorker? worker = null, Sim game = Sim.IRacing) : IGameReader
    {
        private readonly RaceSimulator _race = new(Small with { Sim = game, Seed = (int)game });
        private long _last = Stopwatch.GetTimestamp();
        private bool _asked;
        private volatile bool _isRead = worker is null;

        public volatile bool FallsOver, StandsStill;
        public volatile int Looks;
        /// <summary>Only its last numbers lie in the memory. / Like iRacing it shows nothing to somebody who only comes by now and then.</summary>
        public bool IsDead { get; init; }
        public bool IsShy { get; init; }
        public Sim Sim => game;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public string? Problem => null;
        public RaceInfo Info => _race.Info;

        public ReadResult Read(Frame frame)
        {
            if (FallsOver) throw new InvalidDataException("nonsense");
            if (!_asked) worker?.Run(() => _isRead = true);
            _asked = true;
            if (!_isRead || StandsStill || (Looks++ > 0 && IsDead)) return ReadResult.Nothing;
            var passed = Stopwatch.GetElapsedTime(_last).TotalSeconds;
            if (passed < 1 / 60.0) return ReadResult.Nothing;
            _last = Stopwatch.GetTimestamp();
            if (IsShy && passed > 0.5) return ReadResult.Nothing;
            _race.Step(Math.Min(passed, 0.25), frame);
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
