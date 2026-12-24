using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Wsr.App.Host;
using Wsr.Core.Chat;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;

namespace Wsr.App.Tests;

public sealed class ChatSoundTests
{
    private readonly Mixer _mixer = new();
    private readonly EngineerSettings _settings = new() { Language = "pt-BR", Volume = 0.8f };
    private ISpeechToText? _ears;
    private volatile bool _engineerTalks;

    private ChatSound Sound => new(_mixer, _ => _ears is null ? null : (_ears, "model"), _mixer, _mixer, () => _engineerTalks);

    [Fact]
    public async Task The_chat_speaks_quieter_and_with_another_voice_than_the_engineer()
    {
        Assert.True(await new ChatVoice(Sound, () => _settings).SayAsync("hello", default));
        Assert.Equal((0.6f, "second"), (_mixer.Volume, _mixer.Voice));
        Assert.Equal((2, 0), (_mixer.Played, _mixer.Stops));
    }

    [Fact]
    public async Task It_does_not_begin_while_the_engineer_talks_and_stops_when_he_begins()
    {
        _engineerTalks = true;
        Assert.False(await new ChatVoice(Sound, () => _settings).SayAsync("hello", default));
        Assert.Equal(0, _mixer.Played);
        _engineerTalks = false;
        _mixer.Endless = true;
        var saying = new ChatVoice(Sound, () => _settings).SayAsync("a long story", default);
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
        Assert.Contains("engineer page", (await Assert.ThrowsAsync<ChatException>(() => new ChatEars(Sound, () => _settings).ListenAsync(default))).Message);
        _ears = new Service { Trouble = new AiException(new AiError(AiErrorKind.NoCredit, "", "", null, false)) };
        await using var recording = await new ChatEars(Sound, () => _settings).ListenAsync(default);
        Assert.Contains("no credit", (await Assert.ThrowsAsync<ChatException>(() => recording.FinishAsync(default))).Message);
        _mixer.Broken = true;
        Assert.Contains("microphone", (await Assert.ThrowsAsync<ChatException>(() => new ChatEars(Sound, () => _settings).ListenAsync(default))).Message);
    }

    /// <summary>Microphone, speaker and Windows voice in one.</summary>
    private sealed class Mixer : IMicrophone, ISpeaker, ILocalVoice
    {
        private SoundHandler? _onSound;

        public bool Endless, Broken;
        public float Volume;
        public string Voice = "";
        public int Played, Stops;
        public List<bool> Clicks { get; } = [];
        public bool Recording => _onSound is not null;
        public IReadOnlyList<AudioDevice> Devices => [];
        public int SampleRate => 16000;
        public string Provider => "windows";
        public bool Exact => true;
        public TimeSpan LeadTime => TimeSpan.Zero;
        public TimeSpan Heard => TimeSpan.Zero;
        public IReadOnlyList<VoiceInfo> Voices { get; } = [new("first", "", ["pt-BR"], true), new("second", "", ["pt-BR"], false), new("other", "", ["en-US"], false)];

        public void Speak(byte sound) => _onSound?.Invoke([sound]);

        public IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound)
        {
            if (Broken) throw new InvalidOperationException("no device");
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
        public string Provider => "test";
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
