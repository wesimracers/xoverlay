using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Wsr.App.Host;
using Wsr.App.Sound;
using Wsr.Core.Demo;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The engineer as a part of the app: what lives when, what he shows, and what the settings page gets to know.</summary>
public sealed class EngineerServiceTests
{
    private const string Key = "sk-only-for-tests-0123456789";

    [Fact]
    public void Switched_off_he_owns_nothing()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.On = false);
        for (var second = 0; second < 3; second++) room.Service.Check();
        Assert.False(room.Service.Handle(new AppCommand(CommandKind.Talk)));
        Assert.False(room.Service.Handle(new AppCommand(CommandKind.QuickAsk, "fuel")));
        room.Service.SayHello();
        Assert.Equal((ServiceState.Off, false), (room.Service.State, room.Service.IsBusy));
        Assert.Equal((0, 0, 0, 0, 0), (room.Race.Asked, room.Race.Follows, room.Voice.Asked, room.Sound.Opened, room.Web.Calls.Count));
    }

    [Fact]
    public void Until_the_note_is_read_he_is_there_but_silent()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.WarningAccepted = 0);
        Assert.Equal(ServiceHealth.Attention, room.Service.State.Health);
        Assert.True(room.Press());
        room.Until(() => room.Screen.Card.Text.Contains("read the note", StringComparison.Ordinal), "the card says what to do");
        Assert.Equal((0, 0, 0), (room.Race.Follows, room.Sound.Opened, room.Voice.Spoken.Count));

        // On the settings page he may be heard all the same: the driver asks for it.
        room.Service.SayHello();
        room.Until(() => room.Voice.Spoken.Count == 1, "hello");

        room.Until(() => !room.Service.IsBusy, "the end of it");
        room.Press();
        room.Until(() => room.Screen.Card.Text.Contains("read the note", StringComparison.Ordinal), "the hint again");
        room.Apply(settings => settings.Engineer.WarningAccepted = EngineerPage.WarningVersion);
        Assert.Equal((1, ServiceHealth.Good), (room.Race.Follows, room.Service.State.Health));
        room.Until(() => !room.Screen.Card.Text.Contains("read the note", StringComparison.Ordinal), "the hint has done its work");
    }

    [Fact]
    public void Nobody_can_hear_the_driver_so_he_says_that_and_the_card_tells_what_is_missing()
    {
        using var room = new EngineerRoom();
        room.Apply();
        Assert.True(room.Press(held: 400));
        room.Until(() => room.Voice.Spoken.Count == 1 && !room.Service.IsBusy, "one sentence");
        Assert.Contains("listen", room.Voice.Spoken.Single(), StringComparison.Ordinal);
        room.Until(() => room.Screen.Card.Text.Contains("needs a key", StringComparison.Ordinal), "the reason on the card");
        Assert.Equal((0, 0), (room.Sound.Microphones, room.Web.Calls.Count));
    }

    [Fact]
    public void A_race_is_asked_with_a_button_and_answered_in_the_voice_of_Windows()
    {
        using var room = new EngineerRoom(isLive: true);
        room.Apply();
        room.Until(() => room.Race.State is { Live: true, Me: >= 0 } && room.Race.Frames > 30, "the race runs");
        Assert.True(room.Service.Handle(new AppCommand(CommandKind.QuickAsk, "position")));
        room.Until(() => room.Voice.Spoken.Any(text => text.Contains("P ", StringComparison.Ordinal) || text.Contains("lead", StringComparison.OrdinalIgnoreCase)), "his place");
        room.Until(() => room.Screen.Card is { Speaker: "ENGINEER", Text.Length: > 0 }, "the same on the card");
        room.Until(() => !room.Service.IsBusy, "silence");
        // What it rests on.
        room.Service.Handle(new AppCommand(CommandKind.ProveIt));
        room.Until(() => room.Screen.Card.Proof.Count > 0, "the proof");
        Assert.Empty(room.Race.Faults);
    }

    [Fact]
    public void A_question_before_any_game_has_run_gets_an_honest_word()
    {
        using var room = new EngineerRoom();
        room.Apply();
        Assert.True(room.Service.Handle(new AppCommand(CommandKind.QuickAsk, "fuel")));
        room.Until(() => room.Voice.Spoken.Count == 1, "a word");
        Assert.StartsWith("There is no game running.", room.Voice.Spoken.Single(), StringComparison.Ordinal);
    }

    /// <summary>The whole way through the app: button, microphone, somebody who hears him, the race thread, a voice.</summary>
    [Theory]
    [InlineData(false, "Radio check.", "Loud and clear.")]
    [InlineData(false, "How much fuel do we have?", "There is no game running.")]
    [InlineData(true, "What's my position?", "P ")]
    public void What_he_says_with_the_button_held_is_answered_without_a_brain(bool isLive, string said, string answer)
    {
        using var room = Hearing(isLive, said);
        room.Press(held: 500);
        room.Until(() => room.Voice.Spoken.Any(text => text.Contains(answer, StringComparison.Ordinal)), "his answer");
        room.Until(() => room.Screen.Card is { Speaker: "ENGINEER", Text.Length: > 0 }, "the same on the card");
        Assert.DoesNotContain(room.Web.Calls, call => call.Address.EndsWith("/responses", StringComparison.Ordinal));
    }

    [Fact]
    public void A_harder_question_goes_to_the_brain_and_the_app_fills_in_its_number()
    {
        using var room = Hearing(isLive: true, "Is it worth it to push harder than now?");
        room.Web.On("https://api.grok.com/v1/responses", _ => FakeWeb.Reply(200, """
            data: {"type":"response.output_text.delta","delta":"No. You are on lap {session.lap} and nobody ","output_index":0}

            data: {"type":"response.output_text.delta","delta":"is near.","output_index":0}

            data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","id":"m","role":"assistant","content":[{"type":"output_text","text":"No. You are on lap {session.lap} and nobody is near."}]}],"usage":{"input_tokens":50,"output_tokens":9,"total_tokens":59}}}


            """));
        room.Press(held: 500);
        room.Until(() => room.Voice.Spoken.Any(text => text.StartsWith("No. You are on lap ", StringComparison.Ordinal)), "his answer");
        Assert.DoesNotContain(room.Voice.Spoken, text => text.Contains('{'));
        Assert.Contains("Is it worth it to push harder than now?", FakeWeb.BodyOf(room.Web.Calls.Single(call => call.Address.EndsWith("/responses", StringComparison.Ordinal))), StringComparison.Ordinal);
    }

    /// <summary>xAI hears and thinks, Windows speaks.</summary>
    private static EngineerRoom Hearing(bool isLive, string said)
    {
        var room = new EngineerRoom(isLive);
        room.Secrets["xai"] = Key;
        room.Web.On("https://api.grok.com/v1/models/", 200, "{}");
        var ears = room.Web.Live("wss://api.grok.com/v1/stt");
        ears.Arrive("""{"type":"transcript.created"}""");
        ears.Arrive($$"""{"type":"transcript.done","text":"{{said}}","duration":0.5}""");
        room.Apply(settings => settings.Engineer.Voice.Provider = "windows");
        return room;
    }

    [Fact]
    public void Switched_off_in_the_middle_of_a_sentence_he_is_silent_and_everything_is_gone()
    {
        using var room = new EngineerRoom(isLive: true) { Voice = { SecondsPerWord = 1 } };
        room.Apply();
        room.Service.SayHello();
        room.Until(() => room.Sound.IsLoud, "he speaks");
        room.Apply(settings => settings.Engineer.On = false);
        Assert.Equal((ServiceState.Off, false), (room.Service.State, room.Service.IsBusy));
        Thread.Sleep(250);
        room.Sound.Listen();
        Thread.Sleep(150);
        Assert.False(room.Sound.IsLoud);
        Assert.Null(room.Race.Follower);
        Assert.Equal((EngineerCard.Empty, "", PointedCar.None), (room.Screen.Card, room.Screen.Tap, room.Screen.Pointed));
    }

    [Fact]
    public void Louder_or_more_talkative_he_goes_on_with_his_sentence_but_another_language_ends_it()
    {
        using var room = new EngineerRoom { Voice = { SecondsPerWord = 0.5 } };
        room.Apply();
        room.Service.SayHello();
        room.Until(() => room.Sound.IsLoud, "he speaks");
        room.Apply(settings => (settings.Engineer.Volume, settings.Engineer.TalkLevel, settings.Engineer.SessionLimit) = (0.5f, TalkLevel.Quiet, 1));
        room.Service.Check();
        Thread.Sleep(100);
        Assert.True(room.Service.IsBusy);
        room.Apply(settings => settings.Engineer.Language = "pt-BR");
        room.Until(() => !room.Service.IsBusy, "the end of it", most: 0.4);
    }

    [Fact]
    public void A_key_counts_from_the_next_second_on_and_is_never_written_down()
    {
        var log = new ConcurrentQueue<string>();
        void Read(string line) => log.Enqueue(line);
        Log.Written += Read;
        try
        {
            using var room = new EngineerRoom();
            room.Apply();
            Assert.Equal(("Windows voice", "", ""), (room.Service.Crew.Voice, room.Service.Crew.Ears, room.Service.Crew.Quick));
            Assert.Contains("With a key", room.Service.State.Text, StringComparison.Ordinal);

            room.Secrets["openai"] = Key;
            room.Service.Check();
            Assert.Equal(("Windows voice", "ChatGPT", "ChatGPT", ""), (room.Service.Crew.Voice, room.Service.Crew.Ears, room.Service.Crew.Quick, room.Service.Crew.Missing));
            Assert.Contains("thinks with ChatGPT", room.Service.State.Text, StringComparison.Ordinal);
            Assert.NotNull(room.Service.EarsFor(room.Settings.Engineer));

            room.Web.On("https://api.openai.com/", 401, $$$"""{"error":{"code":"invalid_api_key","message":"Incorrect API key provided: {{{Key}}}."}}""");
            room.Service.TryKey("openai");
            room.Until(() => room.Service.KeyNote("openai").Contains("not accept", StringComparison.Ordinal), "the answer of the service");
            room.Web.On("https://api.openai.com/", 200, """{"data":[{"id":"gpt-6-luna"}]}""");
            room.Service.TryKey("openai");
            room.Until(() => room.Service.KeyNote("openai") == "The key works.", "the good answer");

            room.Secrets.Remove("openai");
            room.Service.Check();
            Assert.Equal("", room.Service.Crew.Quick);
            Assert.DoesNotContain(log, line => line.Contains(Key, StringComparison.Ordinal));
            Assert.DoesNotContain(Key, room.Service.KeyNote("openai") + room.Service.State.Text, StringComparison.Ordinal);
        }
        finally
        {
            Log.Written -= Read;
        }
    }

    [Fact]
    public void A_voice_that_was_chosen_and_has_no_key_is_told_and_Windows_speaks()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.Voice.Provider = "xai");
        Assert.Equal(ServiceHealth.Attention, room.Service.State.Health);
        Assert.Contains("Until then Windows speaks", room.Service.State.Text, StringComparison.Ordinal);
        room.Service.SayHello();
        room.Until(() => room.Voice.Spoken.Count == 1, "Windows speaks");
    }

    [Fact]
    public void Signing_in_opens_the_browser_and_can_be_begun_again()
    {
        using var room = new EngineerRoom();
        IPlanSignIn plan = room.Logins;
        Assert.Equal((false, ""), (plan.SignedIn, plan.Note));
        plan.Begin();
        room.Until(() => room.Opened.Count == 1, "the browser");
        Assert.StartsWith("https://auth.openai.com/", room.Opened.First(), StringComparison.Ordinal);
        Assert.Contains("browser", plan.Note, StringComparison.Ordinal);
        plan.Begin();
        room.Until(() => room.Opened.Count == 2, "the browser again");
        plan.SignOut();
        room.Until(() => plan.Note.Length == 0, "nothing was signed in");
        Assert.False(room.Service.Crew.Quick.Length > 0);
    }

    [Fact]
    public void A_touch_of_the_talk_button_that_means_nothing_else_marks_the_moment()
    {
        using var room = new EngineerRoom();
        room.Apply();
        room.Press(held: 20);
        room.Until(() => room.Sent.Contains(new AppCommand(CommandKind.Mark)), "the mark");
        Assert.Empty(room.Voice.Spoken);
    }
}

/// <summary>The app around the engineer, made of stand-ins that work in real time. The thread of the race is a real one.</summary>
internal sealed class EngineerRoom : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-engineer-").FullName;
    private EngineerService? _service;

    public EngineerRoom(bool isLive = false)
    {
        Race = new RaceThread(isLive);
        Screen = new OverlayContext(Race.State);
        Settings.Engineer.WarningAccepted = EngineerPage.WarningVersion;
        var keys = new Keys(Secrets);
        Logins = new EngineerLogins(keys, new ChatGptSignIn(Web, keys, Opened.Enqueue));
    }

    public AppSettings Settings { get; } = new();
    public Dictionary<string, string> Secrets { get; } = [];
    public FakeWeb Web { get; } = new();
    public RaceThread Race { get; }
    public OverlayContext Screen { get; }
    public QuickVoice Voice { get; init; } = new();
    public CountedSound Sound { get; } = new();
    public EngineerLogins Logins { get; }
    public ConcurrentQueue<string> Opened { get; } = new();
    public ConcurrentQueue<AppCommand> Sent { get; } = new();
    public bool Drives { get; set; }

    public EngineerService Service => _service ??= new EngineerService(new EngineerSurroundings
    {
        Race = Race, Screen = Screen, Pits = new NoPits(), Worker = RunAtOnce.Instance, Folder = _folder, Change = change => change(Settings), Send = Sent.Enqueue,
        Lab = new SetupLab(NoKnowledge.Instance, NoCars.Instance, RunAtOnce.Instance), Cars = NoCars.Instance, Manual = _ => "", Races = new RaceMemory(_folder, RunAtOnce.Instance), Drives = () => Drives,
    }, Sound, Voice, Web, Logins, _folder);

    public void Apply(Action<AppSettings>? change = null)
    {
        change?.Invoke(Settings);
        Service.Apply(Settings.Copy());
    }

    public bool Press(int held = 0)
    {
        var isTaken = Service.Handle(new AppCommand(CommandKind.Talk));
        Thread.Sleep(held);
        Service.Handle(new AppCommand(CommandKind.Talk, Released: true));
        return isTaken;
    }

    public void Until(Func<bool> happened, string what, double most = 8)
    {
        for (var watch = Stopwatch.StartNew(); !happened(); Thread.Sleep(5)) Assert.True(watch.Elapsed.TotalSeconds < most, $"did not happen: {what}");
    }

    public void Dispose()
    {
        _service?.Dispose();
        Race.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // The last costs are still being written.
        }
    }

    private sealed class Keys(Dictionary<string, string> secrets) : ISecretStore
    {
        public bool Has(string name) => secrets.ContainsKey(name);
        public string? Read(string name) => secrets.GetValueOrDefault(name);

        public void Write(string name, string? value)
        {
            if (value is null) secrets.Remove(name);
            else secrets[name] = value;
        }
    }

    private sealed class NoPits : IPitCommands
    {
        public bool Supported => false;
        public Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop) => Task.FromResult(PitOrderResult.NotSupported);
    }
}

/// <summary>Like the loop of the app: questions and frames one after the other on a thread of its own.</summary>
internal sealed class RaceThread : IRaceAccess, IDisposable
{
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly RaceSimulator? _race;
    private readonly Frame _frame = new();
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile Action<RaceState>? _follower;
    private int _asked, _follows;

    public RaceThread(bool isLive)
    {
        if (isLive) _race = new RaceSimulator(DemoScript.Dry);
        _thread = new Thread(Run) { IsBackground = true };
        _thread.Start();
    }

    public RaceState State { get; } = new(NoKnowledge.Instance);
    public int Asked => _asked;
    /// <summary>How often somebody began to follow.</summary>
    public int Follows => _follows;
    public int Frames { get; private set; }
    public Action<RaceState>? Follower => _follower;
    public ConcurrentQueue<Exception> Faults { get; } = new();
    public double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Follow(Action<RaceState>? everyFrame)
    {
        if (everyFrame is not null) _follows++;
        _follower = everyFrame;
    }

    public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop)
    {
        Interlocked.Increment(ref _asked);
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posts.Enqueue(() => answer.SetResult(question(State)));
        _wake.Set();
        return answer.Task.WaitAsync(stop);
    }

    private void Run()
    {
        const double frame = 1 / 60.0;
        _race?.RunUntil(200, 0.5, _frame, _ => State.Update(_frame, _race.Info));
        while (!_stop)
        {
            _wake.WaitOne(_race is null ? 1000 : (int)(frame * 1000));
            try
            {
                while (_posts.TryDequeue(out var post)) post();
                if (_race is null) continue;
                _race.Step(frame, _frame);
                _frame.Clock = Clock;
                State.Update(_frame, _race.Info);
                Frames++;
                _follower?.Invoke(State);
            }
            catch (Exception error)
            {
                Faults.Enqueue(error);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join();
        _wake.Dispose();
    }
}

/// <summary>Speaks quickly, and remembers what.</summary>
internal sealed class QuickVoice : ILocalVoice
{
    private int _asked;

    public double SecondsPerWord { get; set; } = 0.03;
    public ConcurrentQueue<string> Spoken { get; } = new();
    /// <summary>How often somebody wanted to know the voices or to hear one.</summary>
    public int Asked => _asked;

    public string Provider => "windows";
    public int SampleRate => Mixer.Rate;
    public bool Exact => true;
    public TimeSpan LeadTime => TimeSpan.Zero;

    public IReadOnlyList<VoiceInfo> Voices
    {
        get
        {
            Interlocked.Increment(ref _asked);
            return [new("one", "One", ["en-US", "pt-BR"], true)];
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        Interlocked.Increment(ref _asked);
        await Task.Yield();
        Spoken.Enqueue(text);
        var sound = new byte[(int)(text.Split(' ').Length * SecondsPerWord * SampleRate) * 2];
        // A tone that every ear would hear.
        for (var i = 1; i < sound.Length; i += 40) sound[i] = 40;
        yield return sound;
    }
}

/// <summary>Counts what is opened, and listens to what comes out.</summary>
internal sealed class CountedSound : ISoundSystem
{
    private readonly NoSound _nowhere = new();
    private int _opened, _microphones;
    private volatile bool _isLoud;

    public int Opened => _opened;
    public int Microphones => _microphones;
    /// <summary>Something was to be heard since <see cref="Listen"/>.</summary>
    public bool IsLoud => _isLoud;
    public void Listen() => _isLoud = false;

    public IReadOnlyList<AudioDevice> Speakers() => _nowhere.Speakers();
    IReadOnlyList<AudioDevice> ISoundSystem.Microphones() => _nowhere.Microphones();
    public string DefaultSpeaker() => _nowhere.DefaultSpeaker();

    public IOpenSpeaker OpenSpeaker(string deviceId)
    {
        Interlocked.Increment(ref _opened);
        return new Ear(this, _nowhere.OpenSpeaker(deviceId));
    }

    public IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate)
    {
        Interlocked.Increment(ref _opened);
        Interlocked.Increment(ref _microphones);
        return _nowhere.OpenMicrophone(deviceId, sampleRate);
    }

    private sealed class Ear(CountedSound owner, IOpenSpeaker speaker) : IOpenSpeaker
    {
        public string Id => speaker.Id;
        public bool Muted => speaker.Muted;
        public int Waiting => speaker.Waiting;
        public (long Samples, double Time) Heard => speaker.Heard;

        public void Write(ReadOnlySpan<short> sound)
        {
            if (sound.ContainsAnyExceptInRange((short)-50, (short)50)) owner._isLoud = true;
            speaker.Write(sound);
        }

        public void Dispose() => speaker.Dispose();
    }
}
