using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Wsr.App.Host;
using Wsr.Core.Chat;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Tests;

namespace Wsr.App.Tests;

public sealed class ChatSoundTests
{
    private readonly Mixer _mixer = new();
    private readonly EngineerSettings _settings = new() { Language = "pt-BR", Volume = 0.8f };
    private ISpeechToText? _ears;
    private volatile bool _engineerTalks;
    private int _began;
    private readonly Action _begins;

    public ChatSoundTests() => _begins = () => _began++;

    private ChatSound Sound => new(_mixer, _ => _ears is null ? null : (_ears, "model"), _mixer, _mixer, () => _engineerTalks);

    [Fact]
    public async Task The_chat_speaks_quieter_and_with_another_voice_than_the_engineer()
    {
        Assert.True(await new ChatVoice(Sound, () => _settings).SayAsync("hello", _begins, default));
        Assert.Equal((0.6f, "second"), (_mixer.Volume, _mixer.Voice));
        Assert.Equal((2, 0, 1), (_mixer.Played, _mixer.Stops, _began));
        _settings.VoiceName = "second";
        Assert.True(await new ChatVoice(Sound, () => _settings).SayAsync("hello", _begins, default));
        Assert.Equal("first", _mixer.Voice);
    }

    [Fact]
    public async Task The_first_message_waits_until_Windows_has_listed_its_voices()
    {
        _mixer.LooksUntilFound = 2;
        Assert.True(await new ChatVoice(Sound, () => _settings).SayAsync("hello", _begins, default));
        Assert.Equal("second", _mixer.Voice);
    }

    [Fact]
    public async Task A_PC_without_a_voice_says_what_to_do()
    {
        _mixer.Trouble = new AiException(new AiError(AiErrorKind.Unknown, "no-voice", "Windows has no voice for this language.", null, false));
        Assert.Equal("Windows has no voice for this language.", (await Assert.ThrowsAsync<ChatException>(() => new ChatVoice(Sound, () => _settings).SayAsync("hello", _begins, default))).Message);
    }

    [Fact]
    public async Task It_does_not_begin_while_the_engineer_talks_and_stops_when_he_begins()
    {
        _engineerTalks = true;
        Assert.False(await new ChatVoice(Sound, () => _settings).SayAsync("hello", _begins, default));
        Assert.Equal((0, 0), (_mixer.Played, _began));
        _engineerTalks = false;
        _mixer.Endless = true;
        var saying = new ChatVoice(Sound, () => _settings).SayAsync("a long story", _begins, default);
        await Task.Delay(30);
        Assert.False(saying.IsCompleted);
        _engineerTalks = true;
        Assert.False(await saying.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, _mixer.Stops);
    }

    [Fact]
    public async Task What_is_said_while_the_line_still_opens_is_not_lost()
    {
        var service = new Service();
        _ears = service;
        await using var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default);
        _mixer.Speak(1);
        _mixer.Speak(2);
        service.Opens.SetResult();
        await Task.Delay(10);
        _mixer.Speak(3);
        Assert.Equal("heard 1 2 3 in pt-BR", await recording.FinishAsync(default));
        Assert.Equal([true, false], _mixer.Clicks);
        Assert.False(_mixer.Recording);
    }

    [Fact]
    public async Task A_recording_that_is_thrown_away_closes_microphone_and_line()
    {
        var service = new Service();
        _ears = service;
        var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default);
        service.Opens.SetResult();
        await Task.Delay(10);
        await recording.DisposeAsync();
        Assert.False(_mixer.Recording);
        Assert.True(service.Closed);
    }

    [Fact]
    public async Task What_is_missing_is_said_in_words()
    {
        Assert.Contains("The page Engineer shows how", (await Assert.ThrowsAsync<ChatException>(() => new ChatEars(Sound, () => _settings).ListenAsync(default))).Message);
        _ears = new Service { Trouble = new AiException(new AiError(AiErrorKind.NoCredit, "", "", null, false)) };
        await using (var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default))
            Assert.Contains("no credit", (await Assert.ThrowsAsync<ChatException>(() => recording.FinishAsync(default))).Message);
        // The free ears are no service, and they know best what keeps them from listening.
        _ears = new Service { Provider = "pc", Trouble = new AiException(new AiError(AiErrorKind.Unknown, "ears_off", "Too little memory is free.", null, false)) };
        await using (var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default))
            Assert.Equal("Too little memory is free.", (await Assert.ThrowsAsync<ChatException>(() => recording.FinishAsync(default))).Message);
        // Without sound the service that listens has nothing to work with: the microphone is the reason.
        _mixer.Problem = "The microphone is silent.";
        await using (var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default))
            Assert.Equal("The microphone is silent.", (await Assert.ThrowsAsync<ChatException>(() => recording.FinishAsync(default))).Message);
    }

    [Fact]
    public async Task Another_microphone_than_the_chosen_one_is_no_reason_to_lose_what_was_said()
    {
        var service = new Service();
        (_ears, _mixer.Problem) = (service, "The chosen microphone is not connected, so the Windows default is used.");
        await using var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default);
        service.Opens.SetResult();
        _mixer.Speak(7);
        Assert.Equal("heard 7 in pt-BR", await recording.FinishAsync(default));
    }

    /// <summary>"Why did he wait so long?": because a message was read to the driver. What others have written stays out of the files.</summary>
    [Fact]
    public async Task Debug_keeps_that_something_was_heard_and_said_and_not_a_word_of_it()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-").FullName;
        var book = new Core.Doctor.DebugBook(folder, new OneAtATime());
        book.Set(true, 5000);
        var sound = Sound with { Book = book };
        Assert.True(await new ChatVoice(sound, () => _settings).SayAsync("gossip", _begins, default));
        _engineerTalks = true;
        Assert.False(await new ChatVoice(sound, () => _settings).SayAsync("gossip", _begins, default));
        foreach (var trouble in (AiException?[])[null, new AiException(new AiError(AiErrorKind.NoCredit, "", "", null, false))])
        {
            var service = new Service { Trouble = trouble };
            _ears = service;
            await using var recording = await new ChatEars(sound, () => _settings).ListenAsync(default);
            service.Opens.SetResult();
            _mixer.Speak(7);
            if (trouble is null) Assert.StartsWith("heard 7", await recording.FinishAsync(default), StringComparison.Ordinal);
            else await Assert.ThrowsAsync<ChatException>(() => recording.FinishAsync(default));
        }
        book.Set(false, 5000);
        var lines = File.ReadAllLines(Path.Combine(Assert.Single(Directory.GetDirectories(folder)), "talk.txt")).Select(line => line[19..]);
        Assert.Equal(
        [
            "CHAT       (a message was read to him)",
            "CHAT       (he has spoken an answer for his chat)",
            "CHAT       (he has spoken an answer for his chat, and nothing was understood)  [The service that listens has no credit left, or your own limit is reached.]",
        ], lines);
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>Microphone, speaker and Windows voice in one.</summary>
    private sealed class Mixer : IMicrophone, ISpeaker, ILocalVoice
    {
        private SoundHandler? _onSound;

        private readonly VoiceInfo[] _voices = [new("first", "", ["pt-BR"]), new("second", "", ["pt-BR"]), new("other", "", ["en-US"])];

        public bool Endless;
        public int LooksUntilFound;
        public AiException? Trouble;
        public string Problem { get; set; } = "";
        public float Volume;
        public string Voice = "";
        public int Played, Stops;
        public List<bool> Clicks { get; } = [];
        public bool Recording => _onSound is not null;
        public int SampleRate => 16000;
        public string Provider => "windows";
        public bool Exact => true;
        public TimeSpan Heard => TimeSpan.Zero;
        public IReadOnlyList<VoiceInfo> Voices => LooksUntilFound-- > 0 ? [] : _voices;

        public void Speak(byte sound) => _onSound?.Invoke([sound]);

        public IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound)
        {
            _onSound = onSound;
            return new Closing(() => _onSound = null);
        }

        public void Configure(string deviceId, float volume, bool radio) => Volume = volume;

        public TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate)
        {
            Played++;
            return TimeSpan.Zero;
        }

        public TimeSpan Stop()
        {
            Stops++;
            return TimeSpan.Zero;
        }

        public Task WhenSilentAsync(CancellationToken stop) => Endless ? Task.Delay(Timeout.Infinite, stop) : Task.CompletedTask;

        public void Click(bool down) => Clicks.Add(down);

        public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
        {
            if (Trouble is not null) throw Trouble;
            Voice = voice;
            yield return new byte[2];
            await Task.Yield();
            yield return new byte[2];
        }
    }

    private sealed class Closing(Action close) : IDisposable
    {
        public void Dispose() => close();
    }

    private sealed class Service : ISpeechToText, ISpeechToTextSession
    {
        private readonly ConcurrentQueue<byte> _heard = new();
        private string _language = "";

        public TaskCompletionSource Opens { get; } = new();
        public AiException? Trouble { get; init; }
        public bool Closed { get; private set; }
        public string Provider { get; init; } = "test";
        public int SampleRate => 16000;

        public async Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
        {
            Assert.Empty(words);
            if (Trouble is not null) throw Trouble;
            await Opens.Task.WaitAsync(stop);
            _language = language;
            return this;
        }

        public void Send(ReadOnlySpan<byte> pcm) => _heard.Enqueue(pcm[0]);

        public Task<string> FinishAsync(CancellationToken stop) => Task.FromResult($"heard {string.Join(' ', _heard)} in {_language}");

        public ValueTask DisposeAsync()
        {
            Closed = true;
            return default;
        }
    }
}
