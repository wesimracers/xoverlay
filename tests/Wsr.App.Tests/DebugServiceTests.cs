using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The switch "Debug" in the app itself: the real loop beside iRacing's memory, real files, and somebody who deletes them meanwhile.</summary>
[Collection(Alone.Name)]
public sealed class DebugServiceTests : WithFolder
{
    private string Root => Path.Combine(_folder, "debug");

    private string Place => Assert.Single(Directory.GetDirectories(Root));

    private string Read(string file)
    {
        var path = Directory.Exists(Root) && Directory.GetDirectories(Root) is [var only] ? Path.Combine(only, file) : "";
        if (!File.Exists(path)) return "";
        using var text = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return text.ReadToEnd();
    }

    private void Wait(Func<bool> done, string what)
    {
        for (var started = Stopwatch.GetTimestamp(); !done(); Thread.Sleep(20))
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 20) Assert.Fail($"Waited in vain until {what}. {string.Join(", ", Directory.GetFiles(_folder, "*", SearchOption.AllDirectories))}\n{Read("overlays.txt")}");
    }

    [Fact]
    public void Switched_on_in_the_middle_of_a_race_it_keeps_the_game_the_screen_and_the_recording()
    {
        var worker = new Worker();
        var memory = new RaceMemory(_folder, worker);
        Overlay[] all = [new RelativeOverlay(), new EngineerOverlay(), new ChatOverlay()];
        var overlays = new OverlayHost(all);
        var loop = new RaceLoop([new LivingGame()], memory.Recorder.Listen(memory.Knowledge), worker, overlays);
        var book = new DebugBook(Root, worker) { Recording = () => Path.Combine(memory.Recordings, memory.Recorder.Status.File), Link = DebugService.Link };
        IAppService service = new DebugService(book, loop, overlays);
        var recording = new RecordingService(memory, loop, overlays);
        var settings = new AppSettings();
        foreach (var overlay in all) settings.EditOverlay(overlay.Spec).On = true;
        service.Apply(settings);
        recording.Apply(settings);
        loop.Post(() =>
        {
            overlays.Apply(settings);
            overlays.Context.Chat = ChatPanel.Empty with { Lines = [new("Twitch", "home", "Somebody", "Nice pass!", false, false)] };
        });
        loop.Start();
        Wait(() => loop.Status.Connected && memory.Recorder.Status.File.Length > 0, "the race is recorded");
        Assert.False(Directory.Exists(Root) || service.NeedsEveryFrame);

        settings.Limits.Debug = true;
        service.Apply(settings);
        loop.Post(() => overlays.Context.Card = EngineerCard.Empty with { Text = "Three laps of fuel.", Clock = ((IRaceAccess)loop).Clock });
        Assert.True(service.NeedsEveryFrame);
        Wait(() => Read("read-me.txt").Length > 0, "the session has its folder");
        // Whoever has to do the work gets the command all the same.
        Assert.False(service.Handle(new AppCommand(CommandKind.QuickAsk, "fuel")));
        Wait(() => Read("overlays.txt").Contains("Three laps of fuel.", StringComparison.Ordinal) && Directory.GetFiles(Place, "*.wsr").Length > 0 && Read("talk.txt").Length > 0, "everything is there");
        Assert.Contains("YOU        (button: quick-ask:fuel)", Read("talk.txt"), StringComparison.Ordinal);
        Assert.Contains("[relative]", Read("overlays.txt"), StringComparison.Ordinal);
        Assert.DoesNotContain("Nice pass!", Read("overlays.txt"), StringComparison.Ordinal);
        Assert.Contains("Demo", File.ReadAllText(Path.Combine(Place, "read-me.txt")), StringComparison.Ordinal);

        // In the Explorer, with the game's own data still being written.
        Wait(() => new FileInfo(Directory.GetFiles(Place, "*.look").FirstOrDefault() ?? "none") is { Exists: true, Length: > 0 }, "the game's own data are there");
        var (before, name) = (Place, Path.GetFileName(Assert.Single(Directory.GetFiles(Place, "*.wsr"))));
        Directory.Delete(Root, recursive: true);
        book.Say("HE", "Go on.");
        Wait(() => Read("talk.txt").Contains("Go on.", StringComparison.Ordinal) && File.Exists(Path.Combine(before, name)), "the folder and the recording are there again");

        settings.Limits.Debug = false;
        service.Apply(settings);
        loop.Dispose();
        service.Dispose();
        recording.Dispose();
        memory.Dispose();
        worker.Dispose();
        // Of a session that was so short the app itself keeps nothing.
        Assert.True(new FileInfo(Path.Combine(before, name)).Length > 1000);
        Assert.False(service.NeedsEveryFrame);
    }

    /// <summary>The recordings have a limit of their own, and he may delete what "Debug" has kept while the race goes on.</summary>
    [Fact]
    public void A_file_with_two_names_is_whole_under_each_of_them_and_stays_when_the_other_one_goes()
    {
        var (one, two) = (Path.Combine(_folder, "one.wsr"), Path.Combine(_folder, "two.wsr"));
        using (var file = new FileStream(one, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete))
        {
            file.Write([1, 2, 3]);
            file.Flush();
            Assert.True(DebugService.Link(one, two));
            file.Write([4, 5]);
        }
        File.Delete(one);
        Assert.Equal([1, 2, 3, 4, 5], File.ReadAllBytes(two));
        Assert.False(DebugService.Link(one, two));
    }

    /// <summary>The app says that nothing comes from the game. What lies in its memory is the only thing that tells why.</summary>
    [Fact]
    public void Whoever_writes_down_the_memory_of_a_game_sees_one_that_gives_nothing_too()
    {
        var (game, seen) = (new LivingGame { IsStrange = true }, new ConcurrentQueue<(IGameReader?, bool)>());
        using var loop = new RaceLoop([game], Core.Knowledge.NoKnowledge.Instance, RunAtOnce.Instance, new OverlayHost([]));
        loop.WatchGame((shown, hasNews) => seen.Enqueue((shown, hasNews)));
        loop.Start();
        Wait(() => !seen.IsEmpty, "the game is shown");
        Assert.Equal((game, false), seen.First());
    }

    /// <summary>The whole way through the app: button, microphone, somebody who hears him, the race thread, a brain, a voice.</summary>
    [Fact]
    public void A_question_an_answer_and_what_the_AI_was_asked_are_in_the_folder()
    {
        const string said = "Is it worth it to push harder than now?", key = "xai-secret";
        using var room = new EngineerRoom(isLive: true) { Book = new DebugBook(Root, RunAtOnce.Instance) };
        room.Book.Set(true, 5000);
        room.Secrets.Write("xai", key);
        room.Web.On("https://api.grok.com/v1/models/", 200, "{}");
        var ears = room.Web.Live("wss://api.grok.com/v1/stt");
        ears.Arrive("""{"type":"transcript.created"}""");
        ears.Arrive($$"""{"type":"transcript.done","text":"{{said}}","duration":0.5}""");
        room.Web.On("https://api.grok.com/v1/responses", _ => FakeWeb.Reply(200, """
            data: {"type":"response.output_text.delta","delta":"Not now.","output_index":0}

            data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","id":"m","role":"assistant","content":[{"type":"output_text","text":"Not now."}]}],"usage":{"input_tokens":50,"output_tokens":9,"total_tokens":59}}}


            """));
        room.Apply(settings => settings.Engineer.Voice.Provider = "windows");
        room.Press(held: 500);
        room.Until(() => Read("talk.txt").Contains("Not now.", StringComparison.Ordinal), "his answer in the file");
        Assert.Matches($"YOU        {said.Replace("?", "\\?", StringComparison.Ordinal)}  \\[.*voice/001_\\d{{6}}.wav, 0\\.\\d s\\]", Read("talk.txt"));
        Assert.True(Wav.Read(File.ReadAllBytes(Assert.Single(Directory.GetFiles(Path.Combine(Place, "voice"))))).Pcm.Length > 1000);
        Assert.Contains($"DRIVER: {said}", Read("ai.txt"), StringComparison.Ordinal);
        Assert.Contains("Not now.", Read("ai.txt"), StringComparison.Ordinal);
        Assert.All(Directory.GetFiles(Place, "*.txt"), file => Assert.DoesNotContain(key, File.ReadAllText(file), StringComparison.Ordinal));
    }

    [Fact]
    public async Task His_free_ears_write_down_what_they_heard()
    {
        var clock = new FakeTime();
        var book = new DebugBook(Root, RunAtOnce.Instance, clock);
        book.Set(true, 5000);
        using var service = new EarsService(new EarsSurroundings { GameRuns = () => true, HasSession = () => true, InUse = () => true, FreeMemory = () => 8UL << 30, Book = book }, new EarsStore(new FakeWeb(), _folder, [], clock), _ => throw new NotSupportedException("nobody has to listen to silence"), clock);
        service.Apply(new AppSettings());
        await using var session = await service.Local.OpenAsync("", "en", [], CancellationToken.None);
        session.Send(new byte[32_000]);
        Assert.Equal("", await session.FinishAsync(CancellationToken.None));
        Assert.Contains("EARS       (no voice)", Read("talk.txt"), StringComparison.Ordinal);
    }

    /// <summary>iRacing's memory, filled by an invented race in real time, and our reader before it.</summary>
    private sealed class LivingGame : IGameReader
    {
        private readonly RaceSimulator _race = new(new DemoScript { Field = [(DemoScript.Gtp, 6)], Player = 1, Formation = 1 });
        private readonly FakeIRacing _memory = new();
        private readonly IRacingReader _reader;
        private readonly Frame _truth = new();
        private long _last = Stopwatch.GetTimestamp();

        public LivingGame() => _reader = new IRacingReader(_memory, NoCars.Instance, RunAtOnce.Instance);

        /// <summary>The numbers are there, and our reader cannot do anything with them.</summary>
        public bool IsStrange { get; init; }

        public Sim Sim => Sim.IRacing;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public RaceInfo Info => _reader.Info;
        public IReadOnlyList<(string Name, IGameMemory Memory)> Blocks => _reader.Blocks;
        public string? Problem => IsStrange ? "This version of the game is not known." : null;

        public ReadResult Read(Frame frame)
        {
            var passed = Stopwatch.GetElapsedTime(_last).TotalSeconds;
            if (passed < 1 / 60.0) return ReadResult.Nothing;
            _last = Stopwatch.GetTimestamp();
            _race.Step(Math.Min(passed, 0.25), _truth);
            _memory.Take(_truth);
            if (_memory.TextNumber == 0) _memory.WriteText(FakeIRacing.Describe(_race.Info, _truth, _truth.PlayerIndex));
            _memory.Publish();
            var result = _reader.Read(frame);
            return IsStrange ? ReadResult.NoGame : result;
        }

        public void Close()
        {
        }

        public void Dispose() => _reader.Dispose();
    }
}
