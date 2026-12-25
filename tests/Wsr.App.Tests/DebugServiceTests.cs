using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Chat;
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
using Wsr.Engineer.Ai.OpenAi;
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

    /// <summary>He looks into the talk in the middle of the race, with a program that keeps the file for itself, as Word does.</summary>
    [Fact]
    public void A_file_that_he_has_open_just_now_does_not_keep_the_others_from_being_written()
    {
        var book = new DebugBook(Root, RunAtOnce.Instance);
        book.Set(true, 5000);
        book.Say("HE", "One.");
        using (new FileStream(Path.Combine(Place, "talk.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            book.Say("HE", "Two.");
            book.Add("ai.txt", "What is the fuel?\n");
            Assert.Equal("What is the fuel?\n", Read("ai.txt"));
            Assert.StartsWith("Debug is on: ", book.Sign, StringComparison.Ordinal);
        }
        book.Say("HE", "Three.");
        Assert.Equal(["One.", "Two.", "Three."], Read("talk.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[30..]));
        book.Set(false, 5000);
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

    /// <summary>
    /// Keys and logins of all services, a chat that is on the screen and answered, services that repeat the key in their complaint: whatever of it lies in the folder
    /// afterwards would go to everybody who gets the folder.
    /// </summary>
    [Fact]
    public async Task Of_a_whole_evening_no_key_no_login_and_no_word_of_the_chat_is_in_the_folder()
    {
        const string secret = "Geheimnis", gossip = "Klatsch", first = "Is it worth it to push harder than now?", second = "Shall I save the tyres for the end?";
        var (web, secrets) = (new FakeWeb(), new MemorySecrets());
        foreach (var service in (string[])["openai", "anthropic", "google", "xai", "youtube-key", "discord", "obs"]) secrets.Write(service, $"{secret}-{service}");
        secrets.Write("openai-plan", $$"""{"Client":"app","Plan":true,"Access":"{{secret}}-a","Refresh":"{{secret}}-r","Identity":"{{secret}}-i","Expires":4000000000,"Earliest":0}""");
        secrets.Write("twitch", $$"""{"access":"{{secret}}-t","renew":"{{secret}}-n","client":"app","clientSecret":"{{secret}}-c","rights":"user:read:chat user:write:chat"}""");

        using var worker = new Worker();
        using var memory = new RaceMemory(_folder, worker);
        var overlays = new OverlayHost(AllOverlays.Create());
        using var loop = new RaceLoop([new LivingGame()], memory.Recorder.Listen(memory.Knowledge), worker, overlays);
        var book = new DebugBook(Root, worker) { Recording = () => Path.Combine(memory.Recordings, memory.Recorder.Status.File), Link = DebugService.Link };
        using var debug = new DebugService(book, loop, overlays);
        using var recording = new RecordingService(memory, loop, overlays);
        using var engineer = new EngineerService(new EngineerSurroundings
        {
            Race = loop, Screen = overlays.Context, Pits = new Games.IRacingPitCommands(loop), Worker = worker, Folder = _folder, Change = _ => { }, Send = _ => { }, Book = book,
            Lab = new SetupLab(Core.Knowledge.NoKnowledge.Instance, NoCars.Instance, worker), Cars = NoCars.Instance, Manual = _ => "", Races = memory, Drives = () => loop.Status.Driving,
        }, new CountedSound(), new QuickVoice(), new LocalEars(new EarsStore(web, _folder, EarsParts.All, TimeProvider.System), _ => throw new NotSupportedException(), () => "", TimeProvider.System), web,
            new EngineerLogins(secrets, new ChatGptSignIn(web, secrets, _ => { })), _folder);
        await using var chat = new ChatDesk(new ChatSurroundings { Web = web, Secrets = secrets, Folder = _folder, OpenLink = _ => { }, TwitchClient = "app", ShowPanel = panel => overlays.Context.Chat = panel });
        var settings = new AppSettings { Engineer = { WarningAccepted = Core.Ui.Pages.EngineerPage.WarningVersion, Voice = { Provider = "windows" }, Ears = { Provider = "xai" }, QuickBrain = { Provider = "xai" }, DeepBrain = { Provider = "xai" } }, Chat = { Twitch = true, Replies = true } };
        settings.Limits.Debug = true;
        foreach (var overlay in AllOverlays.Create()) settings.EditOverlay(overlay.Spec).On = true;

        // Twitch lets us in, and two people write.
        web.On("https://id.twitch.tv/oauth2/validate", 200, """{"login":"driver","user_id":"100"}""");
        for (var i = 0; i < 5; i++) web.On("https://api.twitch.tv/helix/eventsub/subscriptions", 202, "{}");
        web.On("https://api.twitch.tv/helix/chat/messages", 200, """{"data":[{"message_id":"9","is_sent":true}]}""");
        var line = web.Live("wss://eventsub");
        line.Arrive("""{"metadata":{"message_type":"session_welcome"},"payload":{"session":{"id":"s","keepalive_timeout_seconds":600}}}""");
        foreach (var number in (string[])["1", "2"])
            line.Arrive($$"""{"metadata":{"message_type":"notification","subscription_type":"channel.chat.message"},"payload":{"event":{"chatter_user_id":"{{number}}","chatter_user_name":"{{gossip}}{{number}}","message_id":"{{number}}","message":{"fragments":[{"type":"text","text":"{{gossip}} about you"}]} } } }""");

        // He is heard twice, and the third time his key is refused. The answers come once, and once with the key in a complaint.
        web.On("https://api.grok.com/v1/models/", 200, "{}");
        foreach (var said in (string[])[first, second])
        {
            var ears = web.Live("wss://api.grok.com/v1/stt");
            ears.Arrive("""{"type":"transcript.created"}""");
            ears.Arrive($$"""{"type":"transcript.done","text":"{{said}}","duration":0.5}""");
        }
        web.Live("wss://api.grok.com/v1/stt").Arrive($$"""{"type":"error","code":"invalid_api_key","message":"Incorrect API key provided: {{secret}}-xai"}""");
        web.On("https://api.grok.com/v1/responses", _ => FakeWeb.Reply(200, """
            data: {"type":"response.output_text.delta","delta":"Not now.","output_index":0}

            data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","id":"m","role":"assistant","content":[{"type":"output_text","text":"Not now."}]}],"usage":{"input_tokens":50,"output_tokens":9,"total_tokens":59}}}


            """));
        for (var i = 0; i < 3; i++) web.On("https://api.grok.com/v1/responses", 400, $$"""{"code":"invalid-argument","error":"Incorrect API key provided: {{secret}}-xai. Bearer {{secret}}-xai"}""");

        debug.Apply(settings);
        recording.Apply(settings);
        chat.Apply(settings);
        loop.Post(() => overlays.Apply(settings));
        loop.Start();
        Wait(() => loop.Status.Connected && overlays.Context.Chat.Lines.Count == 2, "the race runs and the chat is on the screen");
        var looks = Times("overlays.txt", "[relative]");
        engineer.Apply(settings);
        chat.Address(null);
        chat.Write($"{gossip} back to you");
        chat.Do(new AppCommand(CommandKind.SendReply));
        for (var question = 0; question < 3; question++)
        {
            var before = Times("talk.txt", "  HE ");
            debug.Handle(new AppCommand(CommandKind.Talk));
            engineer.Handle(new AppCommand(CommandKind.Talk));
            Thread.Sleep(500);
            engineer.Handle(new AppCommand(CommandKind.Talk, Released: true));
            Wait(() => Times("talk.txt", "  HE ") > before, $"an answer to question {question + 1}");
        }
        Wait(() => web.Calls.Any(call => call.Address.EndsWith("chat/messages", StringComparison.Ordinal)), "his answer is in the chat");
        Wait(() => Times("overlays.txt", "[relative]") > looks + 1 && Directory.GetFiles(Place, "*.wsr") is [var file] && new FileInfo(file).Length > 1000, "the overlays were looked at with the chat among them, and the race is recorded");
        settings.Limits.Debug = false;
        debug.Apply(settings);
        // One job behind the one that closes the files.
        await worker.RunAsync(() => true, CancellationToken.None);

        // Everything that was meant to be there is there, so there was something to be careless with.
        Assert.Contains(first, Read("talk.txt"), StringComparison.Ordinal);
        Assert.Contains(second, Read("ai.txt"), StringComparison.Ordinal);
        Assert.Contains("failed: ", Read("ai.txt"), StringComparison.Ordinal);
        Assert.Contains("[relative]", Read("overlays.txt"), StringComparison.Ordinal);
        Assert.Contains(web.Calls, call => call.Headers.Any(header => header.Value.Contains(secret, StringComparison.Ordinal)));
        // Seen from inside: what is packed shows nothing of its words to whoever only opens it.
        Assert.Contains("\"SessionId\"", System.Text.Encoding.Latin1.GetString(ContentOf(Assert.Single(Directory.GetFiles(Place, "*.wsr")))), StringComparison.Ordinal);
        foreach (var file in Directory.GetFiles(Place, "*", SearchOption.AllDirectories))
        {
            var text = System.Text.Encoding.Latin1.GetString(ContentOf(file));
            Assert.True(text.Length > 0, file);
            Assert.False(text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"a key or a login is in {Path.GetFileName(file)}");
            Assert.False(text.Contains(gossip, StringComparison.OrdinalIgnoreCase), $"the chat is in {Path.GetFileName(file)}");
        }

        int Times(string file, string word) => Read(file).Split('\n').Count(line => line.Contains(word, StringComparison.Ordinal));
    }

    /// <summary>What stands in a file, unpacked where it is packed. Our own recording is still being written.</summary>
    private static byte[] ContentOf(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var all = new MemoryStream();
        switch (Path.GetExtension(file))
        {
            case ".look":
                using (var zip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress)) zip.CopyTo(all);
                break;
            case ".wsr":
                foreach (var place in RecordingFile.Parts(stream)) all.Write(RecordingFile.TextOf(RecordingFile.Read(stream, place)));
                break;
            default:
                stream.CopyTo(all);
                break;
        }
        return all.ToArray();
    }

    /// <summary>"He hardly ever says a word": the first thing to know is how he is set, and who hears and thinks for him.</summary>
    [Fact]
    public void How_the_engineer_is_set_stands_in_one_line()
    {
        using var room = new EngineerRoom();
        room.Secrets.Write("xai", "xai-secret");
        room.Apply(settings => (settings.Engineer.TalkLevel, settings.Engineer.QuickBrain, settings.Engineer.DeepBrain) = (TalkLevel.Quiet, new() { Provider = "xai", Model = "grok-quick" }, new() { Provider = "none" }));
        Assert.Equal("Engineer: Quiet, AfterCorner, CalmPro, en. Speaks: Windows voice. Hears: Grok. Thinks while he drives: Grok grok-quick, with more time: nobody.", room.Service.InWords);
        room.Apply(settings => settings.Engineer.On = false);
        Assert.Equal("The engineer is off.", room.Service.InWords);
    }

    /// <summary>He is off, or not allowed to talk yet: then nobody listens, and "I have pressed and nothing happened" needs its line all the same.</summary>
    [Theory]
    [InlineData(false, "YOU        (pressed the talk button)  [Your engineer is off. Switch him on on his page.]")]
    [InlineData(true, "YOU        (pressed a button for him)  [Please read the note on the Engineer page of the settings first.]")]
    public void A_press_that_nobody_hears_is_there_too(bool isOn, string line)
    {
        using var room = new EngineerRoom { Book = new DebugBook(Root, RunAtOnce.Instance) };
        room.Book.Set(true, 5000);
        room.Apply(settings => (settings.Engineer.On, settings.Engineer.WarningAccepted) = (isOn, 0));
        room.Press();
        Assert.EndsWith(line, Assert.Single(Read("talk.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);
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
