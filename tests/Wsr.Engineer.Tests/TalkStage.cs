using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Wsr.Core.Doctor;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>
/// A cockpit with everything around the engineer made of stand-ins, in a time of its own: nothing happens by itself, everything
/// happens in the same order every time, and ten minutes take a few milliseconds. The sound of a word carries its number, so
/// the stage knows exactly which words the driver has heard.
/// </summary>
internal sealed class TalkStage
{
    public const double Step = 0.01;
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> Faults = new();
    private readonly Pump _pump = new();
    private int _asked;

    /// <summary>The app writes its faults down and goes on. Here they end the test.</summary>
    static TalkStage() => Log.Written += line =>
    {
        if (line.Contains(" error engineer:", StringComparison.Ordinal) || line.Contains(" error line of the engineer", StringComparison.Ordinal)) Faults.Enqueue(line);
    };

    public TalkStage(EngineerSettings? settings = null, Action<TalkStage>? prepare = null)
    {
        Speaker = new StageSpeaker(this);
        Microphone = new StageMicrophone(this);
        Race = new StageRace(this);
        (Voice, Mouth, Windows) = (new StageVoice(this), new StageMouth(this, "xai"), new StageMouth(this, "windows") { FirstSound = 0.05 });
        (Brain, Other, Ears) = (new StageBrain(this, "brain"), new StageBrain(this, "other"), new StageEars(this));
        if (settings is not null) Settings = settings;
        prepare?.Invoke(this);
        Radio = new Radio(Speaker, Microphone, Race, Setup, Clock, _pump) { Book = Book };
        Radio.Changed += () => Cards.Add(Radio.Card);
        Radio.Tapped += () => Taps++;
        Radio.Direct = (heard, race) =>
        {
            Handled.Add(heard);
            return Direct(heard, race);
        };
    }

    public FakeTime Clock { get; } = new(running: 0);
    public Radio Radio { get; }
    public StageSpeaker Speaker { get; }
    public StageMicrophone Microphone { get; }
    public StageRace Race { get; }
    public StageVoice Voice { get; }
    public StageMouth Mouth { get; }
    public StageMouth Windows { get; }
    public StageEars Ears { get; }
    public StageBrain Brain { get; }
    /// <summary>Answers instead while he drives.</summary>
    public StageBrain Other { get; }
    public EngineerSettings Settings { get; set; } = new() { Voice = new() { Provider = "xai" } };
    public bool HasBrain { get; set; } = true;
    public bool HasOther { get; set; }
    public bool HasVoice { get; set; } = true;
    public bool Writes { get; set; }
    /// <summary>What may leave this PC.</summary>
    public (bool Names, bool BoughtSetups, bool BoughtLaps) Allowed { get; set; } = (true, false, false);
    public ClipStore? Store { get; set; }
    /// <summary>What the switch "Debug" keeps. To be set before the radio is there.</summary>
    public DebugBook Book { get; set; } = DebugBook.None;
    /// <summary>False: the driver's own limit is reached.</summary>
    public bool MaySpend { get; set; } = true;
    public AnswerMeter Meter { get; } = new();
    public FactSheet Facts { get; set; } = Words.Picture.Fixed();
    public List<ToolSpec> LookUps { get; } = [OtherAi.GetCar];
    public List<OwnWord> OwnWords { get; } = [];
    /// <summary>What he wants him to know in every talk.</summary>
    public IReadOnlyList<string> Notes { get; set; } = [];
    /// <summary>What is known about his car in general.</summary>
    public string CarSheet { get; set; } = "";
    /// <summary>For the program itself. Null = nobody can change it.</summary>
    public IAppHands? Hands { get; set; }
    public Func<ToolCall, FactSheet> LookUp { get; set; } = _ => new FactSheet(new Units(true, true), true).Block("car_63").Word("car", "63").Add("gap", 9.4f, FactKind.Seconds, 1);

    /// <summary>What the director does with words that need no brain.</summary>
    public Func<Heard, RaceState, bool> Direct { get; set; } = (_, _) => false;
    public List<Heard> Handled { get; } = [];
    public List<EngineerCard> Cards { get; } = [];
    public int Taps { get; private set; }

    /// <summary>What the driver says while he holds the button.</summary>
    public string Saying { get; private set; } = "";

    /// <summary>Everything he was given to say, by its number in the sound.</summary>
    public List<string> Texts { get; } = [];

    public double Now => Clock.Seconds;

    /// <summary>The parts for the present choices. A live voice is one that hears by itself and is not bound to our words.</summary>
    public RadioSetup Setup
    {
        get
        {
            var isWindows = Settings.Voice.Provider == "windows";
            var mouth = isWindows ? Windows : Mouth;
            var parts = new EngineerParts(new(HasOther ? Other : null, "other-model", ""), new(HasBrain ? Brain : null, "brain-model", HasBrain ? "" : "No key yet."),
                new(HasVoice && !Writes ? Voice : null, "", ""), new(Writes ? null : mouth, "", ""), new(HasVoice ? Ears : null, "", HasVoice ? "" : "To hear you, the engineer needs a key."), "Kore") { Checker = HasVoice ? Ears : null };
            var knows = new Knowledge((_, _) => Facts, LookUps, (call, _, _, _) => Task.FromResult(LookUp(call))) { Words = () => OwnWords, CarSheet = _ => CarSheet, Notes = () => Notes };
            return new RadioSetup(parts, Windows, Settings, new PictureRules(new Units(true, true), Allowed.Names, Allowed.BoughtSetups) { BoughtLaps = Allowed.BoughtLaps })
            {
                // The app takes its own voice of two parts for somebody who only reads. That one has a time of its own.
                Line = HasVoice ? Voice : null,
                Knows = Hands is { } hands ? knows.With(hands) : knows, Store = Store, MaySpend = () => MaySpend, Meter = Meter,
            };
        }
    }

    /// <summary>Lets time pass. Whatever is due happens at its own moment.</summary>
    public TalkStage Run(double seconds)
    {
        for (var steps = (int)Math.Round(seconds / Step); steps > 0; steps--)
        {
            _pump.Run();
            Clock.Advance(Step);
            Speaker.Move();
            Microphone.Move();
            _pump.Run();
        }
        if (Faults.TryDequeue(out var fault)) Assert.Fail(fault);
        return this;
    }

    public TalkStage Until(Func<bool> happened, string what, double most = 60)
    {
        for (var end = Now + most; !happened(); Run(Step)) Assert.True(Now < end, $"did not happen: {what}");
        return this;
    }

    public TalkStage UntilSilent(double most = 60) => Until(() => Radio.State == LineState.Silent, "silence", most);

    /// <summary>The driver holds the button for a while and says something.</summary>
    public TalkStage Ask(string question, double held = 1.2)
    {
        Down(question);
        Run(held);
        Up();
        return this;
    }

    public void Down(string question = "")
    {
        (Saying, _asked) = (question, _asked + 1);
        Radio.Down();
        _pump.Run();
    }

    public void Up()
    {
        Radio.Up();
        _pump.Run();
    }

    public void Settle() => _pump.Run();

    /// <summary>The number that the sound of a text carries.</summary>
    public int NumberOf(string text)
    {
        if (Texts.IndexOf(text) is >= 0 and var known) return known;
        Texts.Add(text);
        return Texts.Count - 1;
    }

    /// <summary>Sound of three tenths of a second per word, in which every sample tells its text and its word.</summary>
    public byte[] SoundOf(string text, int from = 0, int count = int.MaxValue)
    {
        var number = NumberOf(text);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var sound = new List<short>();
        for (var word = from; word < words && word - from < count; word++)
            for (var sample = 0; sample < StageSpeaker.PerWord / 2; sample++) sound.AddRange([(short)number, (short)word]);
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(sound)).ToArray();
    }

    public Task Wait(double seconds, CancellationToken stop = default) => Task.Delay(TimeSpan.FromSeconds(seconds), Clock, stop);

    /// <summary>Everything that lives in here runs one after the other, when the stage says so.</summary>
    private sealed class Pump : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Work, object? State)> _waiting = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_waiting) _waiting.Enqueue((d, state));
        }

        public void Run()
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                while (true)
                {
                    (SendOrPostCallback Work, object? State) next;
                    lock (_waiting) if (!_waiting.TryDequeue(out next)) return;
                    next.Work(next.State);
                }
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }
}

/// <summary>Plays in the time of the stage and writes down every word the driver hears.</summary>
internal sealed class StageSpeaker(TalkStage stage) : ISpeaker
{
    /// <summary>Samples of one word: three tenths of a second.</summary>
    public const int Rate = 24_000, PerWord = Rate * 3 / 10;
    private readonly Queue<short[]> _waiting = new();
    private double _rest;
    private long _heard, _given;
    private int _at;
    /// <summary>A new piece has begun: the same word again is another one.</summary>
    private bool _isNew = true;

    /// <summary>Text and word, with the time, in the order they were heard.</summary>
    public List<(int Text, int Word, double At)> Words { get; } = [];
    public List<bool> Clicks { get; } = [];
    public bool IsPlaying => _waiting.Count > 0;
    /// <summary>The text that is heard now.</summary>
    public int Playing => _waiting.Peek()[0];
    /// <summary>Looks at every piece of sound before it is taken.</summary>
    public Action<int>? OnPlay { get; set; }
    /// <summary>No speaker is plugged in: sound is thrown away.</summary>
    public bool Dead { get; set; }

    public TimeSpan Heard => TimeSpan.FromSeconds(_heard / (double)Rate);

    /// <summary>What was heard, text by text. A text that was cut off ends with dots.</summary>
    public List<string> Said
    {
        get
        {
            List<string> said = [];
            for (var i = 0; i < Words.Count;)
            {
                var (text, first, _) = Words[i];
                var last = first;
                for (i++; i < Words.Count && Words[i].Text == text && Words[i].Word == last + 1; i++) last++;
                var words = stage.Texts[text].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                said.Add(string.Join(' ', words[first..(last + 1)]) + (last + 1 < words.Length ? " ..." : ""));
            }
            return said;
        }
    }

    public void Configure(string deviceId, float volume, bool radio)
    {
    }

    public TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate)
    {
        var sound = MemoryMarshal.Cast<byte, short>(pcm).ToArray();
        Assert.Equal(Rate, sampleRate);
        OnPlay?.Invoke(sound[0]);
        if (Dead) return TimeSpan.FromSeconds((_given + sound.Length) / (double)Rate);
        _waiting.Enqueue(sound);
        _given += sound.Length;
        return TimeSpan.FromSeconds(_given / (double)Rate);
    }

    public TimeSpan Stop()
    {
        _waiting.Clear();
        (_at, _given, _isNew) = (0, _heard, true);
        return Heard;
    }

    public async Task WhenSilentAsync(CancellationToken stop)
    {
        while (_waiting.Count > 0) await stage.Wait(0.02, stop);
    }

    public void Click(bool down) => Clicks.Add(down);

    public void Move()
    {
        _rest = _waiting.Count == 0 ? 0 : _rest + (TalkStage.Step * Rate);
        while (_rest >= 1 && _waiting.TryPeek(out var piece))
        {
            var count = Math.Min((int)_rest, piece.Length - _at);
            for (var i = _at & ~1; i < _at + count; i += 2)
                if (_isNew || Words[^1].Text != piece[i] || Words[^1].Word != piece[i + 1])
                {
                    Words.Add((piece[i], piece[i + 1], stage.Now));
                    _isNew = false;
                }
            (_at, _heard, _rest) = (_at + count, _heard + count, _rest - count);
            if (_at < piece.Length) continue;
            _waiting.Dequeue();
            (_at, _isNew) = (0, true);
        }
    }
}

/// <summary>Gives a piece of sound every 20 ms while somebody records.</summary>
internal sealed class StageMicrophone(TalkStage stage) : IMicrophone
{
    private readonly List<(SoundHandler OnSound, double Since)> _open = [];
    private int _steps;

    public string Problem { get; set; } = "";
    public int Open => _open.Count;
    public int Opened { get; private set; }
    /// <summary>Seconds a slow one needs before it hears anything.</summary>
    public double WakesUpAfter { get; set; } = 0.05;

    public IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound)
    {
        Opened++;
        var recording = (onSound, stage.Now);
        _open.Add(recording);
        return new Ending(() => _open.Remove(recording));
    }

    public void Move()
    {
        if (++_steps % 2 == 0) return;
        foreach (var (onSound, since) in _open.ToArray())
            if (stage.Now - since >= WakesUpAfter) onSound(new byte[640]);
    }

    private sealed class Ending(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}

/// <summary>The race thread of the stage answers at its next step.</summary>
internal sealed class StageRace(TalkStage stage) : IRaceAccess
{
    public RaceState State { get; } = Running();
    /// <summary>A game runs.</summary>
    public bool Runs { get => State.Live; set => Planted.Set(State, nameof(RaceState.Live), value); }
    /// <summary>Seconds until it has a moment. Infinity: it hangs.</summary>
    public double Delay { get; set; } = 0.016;
    public double Clock => stage.Now;

    private static RaceState Running()
    {
        var state = new RaceState(NoKnowledge.Instance);
        Planted.Set(state, nameof(RaceState.Live), true);
        return state;
    }

    public void Follow(Action<RaceState>? everyFrame)
    {
    }

    public async Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop)
    {
        await (double.IsInfinity(Delay) ? Task.Delay(Timeout.InfiniteTimeSpan, stage.Clock, stop) : stage.Wait(Delay, stop));
        return question(State);
    }
}

/// <summary>What a voice, a brain or an ear does next. A test hands in what goes wrong.</summary>
internal enum Trouble : byte
{
    None,
    /// <summary>It answers nothing at all.</summary>
    Hangs,
    /// <summary>It gives an error before anything has come.</summary>
    Fails,
    /// <summary>It breaks off in the middle.</summary>
    Breaks,
    /// <summary>It says something else than it was given.</summary>
    Lies,
    /// <summary>It is done in the middle of the sentence and does not know it.</summary>
    Stops,
}

/// <summary>A voice that hears and speaks, in real time. Word for word or in its own words.</summary>
internal sealed class StageVoice(TalkStage stage) : ILiveVoice
{
    public string Provider { get; set; } = "stage";
    public LiveVoiceTraits Traits => new(24_000, StageSpeaker.Rate, Exact, Bills);

    public bool Exact { get; set; }
    public bool Bills { get; set; } = true;
    /// <summary>Seconds until the line is open, until a question is understood, and until a sentence begins.</summary>
    public double Opens { get; set; } = 0.3;
    public double Understands { get; set; } = 0.4;
    public double Begins { get; set; } = 0.4;
    /// <summary>Seconds of nothing at all before it breaks off: the internet stands still.</summary>
    public double Stalls { get; set; }
    /// <summary>What happens to the next question, and to the next sentence.</summary>
    public Func<Trouble> OnQuestion { get; set; } = () => Trouble.None;
    public Func<Trouble> OnSentence { get; set; } = () => Trouble.None;
    public Func<Trouble> OnConnect { get; set; } = () => Trouble.None;
    /// <summary>How sure it is of what it has heard. Most do not say.</summary>
    public float Certainty { get; set; } = float.NaN;
    /// <summary>What the ears have written down before the app put it right, and what it may have been instead.</summary>
    public string AsHeard { get; set; } = "";
    public string Other { get; set; } = "";
    /// <summary>What keeps it from listening. It knows that while the driver is still talking.</summary>
    public AiError? Deaf { get; set; }
    public AiError Error { get; set; } = AiFaults.New(AiErrorKind.Network, "stage", "test").Error;
    public List<Session> Sessions { get; } = [];
    public int Open => Sessions.Count(session => !session.IsClosed);

    public async Task<ILiveVoiceSession> ConnectAsync(LiveVoiceRequest request, CancellationToken stop)
    {
        var trouble = OnConnect();
        if (trouble == Trouble.Fails) throw new AiException(Error);
        if (trouble == Trouble.Hangs) await Task.Delay(Timeout.InfiniteTimeSpan, stage.Clock, stop);
        await stage.Wait(Opens, stop);
        var session = new Session(stage, this, request);
        Sessions.Add(session);
        return session;
    }

    internal sealed class Session(TalkStage stage, StageVoice voice, LiveVoiceRequest request) : ILiveVoiceSession
    {
        private readonly Channel<(int Turn, LiveVoiceEvent Event)> _events = Channel.CreateUnbounded<(int, LiveVoiceEvent)>();
        private readonly List<string> _owed = [];
        private int _turn, _questions, _speaking;
        private string _question = "", _saying = "";
        private bool _listening;

        public LiveVoiceRequest Request => request;
        public bool IsClosed { get; private set; }
        public int Heard { get; private set; }
        public List<string> Told { get; } = [];

        public ValueTask BeginListenAsync(TimeSpan heard, CancellationToken stop)
        {
            Next();
            (_listening, _question, _saying, Heard) = (true, "", stage.Saying, 0);
            if (voice.Deaf is { } why) Post(_turn, new LiveFailed(why));
            return default;
        }

        public void Send(ReadOnlySpan<byte> pcm)
        {
            if (_listening) Heard += pcm.Length;
        }

        public ValueTask EndListenAsync(bool answer, CancellationToken stop)
        {
            _listening = false;
            if (answer && voice.Deaf is null) _ = UnderstandAsync(_turn, _saying);
            return default;
        }

        private async Task UnderstandAsync(int turn, string words)
        {
            await stage.Wait(voice.Understands);
            switch (voice.OnQuestion())
            {
                case Trouble.Hangs: return;
                case Trouble.Fails: Post(turn, new LiveFailed(voice.Error)); return;
                case Trouble.Breaks: _events.Writer.TryComplete(new AiException(voice.Error)); return;
            }
            if (turn != _turn) return;
            if (Heard == 0)
            {
                Post(turn, new LiveFailed(new AiError(AiErrorKind.Unknown, "nothing_heard", "I did not hear anything.", null, true)));
                return;
            }
            _question = $"q{++_questions}";
            Post(turn, new LiveHeard(words));
            Post(turn, new LiveQuestion(_question, words) { Certainty = voice.Certainty, AsHeard = voice.AsHeard, Other = voice.Other });
        }

        /// <summary>The line is gone for good.</summary>
        public void Break() => _events.Writer.TryComplete(new AiException(voice.Error));

        public ValueTask AddSaidAsync(string text, CancellationToken stop)
        {
            Told.Add(text);
            return default;
        }

        public ValueTask SayAsync(string text, string? questionId, CancellationToken stop)
        {
            if (questionId is not null && questionId != _question) return default;
            _owed.Add(text);
            if (_owed.Count == 1) _ = SpeakAsync(_turn, ++_speaking);
            return default;
        }

        private async Task SpeakAsync(int turn, int speaking)
        {
            while (_owed.Count > 0 && _speaking == speaking)
            {
                await stage.Wait(voice.Begins);
                if (_speaking != speaking || IsClosed) return;
                var text = _owed[0];
                var trouble = voice.OnSentence();
                if (trouble == Trouble.Hangs) return;
                if (trouble == Trouble.Fails)
                {
                    _owed.Clear();
                    Post(turn, new LiveFailed(voice.Error));
                    return;
                }
                if (trouble == Trouble.Lies) text = text.Replace("three", "seven", StringComparison.Ordinal).Replace("eleven", "twelve", StringComparison.Ordinal);
                var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (voice.Exact) Post(turn, new LiveSaid(text + " "));
                for (var word = 0; word < words.Length; word++)
                {
                    if (trouble is Trouble.Breaks or Trouble.Stops && word == words.Length / 2)
                    {
                        await stage.Wait(voice.Stalls);
                        if (_speaking != speaking || IsClosed) return;
                        _owed.Clear();
                        // All our voices report the end of what is still to be heard, and then why there is no more.
                        if (word > 0) Post(turn, new LiveSilent());
                        if (word == 0 || trouble == Trouble.Breaks) Post(turn, new LiveFailed(voice.Error));
                        return;
                    }
                    if (!voice.Exact) Post(turn, new LiveSaid(words[word] + " "));
                    Post(turn, new LiveSound(stage.SoundOf(text, word, 1)));
                    await stage.Wait(0.28);
                    if (_speaking != speaking || IsClosed) return;
                }
                _owed.RemoveAt(0);
            }
            if (_speaking == speaking) Post(turn, new LiveSilent());
        }

        public ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop)
        {
            Next();
            return default;
        }

        public async IAsyncEnumerable<LiveVoiceEvent> EventsAsync([EnumeratorCancellation] CancellationToken stop)
        {
            // Not with ReadAllAsync: that one goes on elsewhere, and the time of the stage would not wait for it.
            while (await _events.Reader.WaitToReadAsync(stop))
                while (_events.Reader.TryRead(out var next))
                    if (next.Turn == _turn) yield return next.Event;
        }

        public ValueTask DisposeAsync()
        {
            Next();
            IsClosed = true;
            _events.Writer.TryComplete();
            return default;
        }

        private void Next()
        {
            _turn++;
            _speaking++;
            _owed.Clear();
        }

        private void Post(int turn, LiveVoiceEvent happened) => _events.Writer.TryWrite((turn, happened));
    }
}

/// <summary>Makes a whole clip after a while.</summary>
internal sealed class StageMouth(TalkStage stage, string provider) : ITextToSpeech
{
    public string Provider => provider;
    public int SampleRate => StageSpeaker.Rate;
    /// <summary>Empty = it speaks everything.</summary>
    public IReadOnlyList<VoiceInfo> Voices { get; set; } = [];
    public bool Exact { get; set; } = true;
    public double FirstSound { get; set; } = 0.5;
    public Func<Trouble> OnSentence { get; set; } = () => Trouble.None;
    public AiError Error { get; set; } = AiFaults.New(AiErrorKind.Network, "xai", "test").Error;
    public List<string> Made { get; } = [];

    /// <summary>The language and the voice of each sentence.</summary>
    public List<(string Language, string Voice)> Spoke { get; } = [];

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        Made.Add(text);
        Spoke.Add((language, voice));
        await stage.Wait(FirstSound, stop);
        switch (OnSentence())
        {
            case Trouble.Hangs: await Task.Delay(Timeout.InfiniteTimeSpan, stage.Clock, stop); break;
            case Trouble.Fails: throw new AiException(Error);
            case Trouble.Lies: text = text.Replace("three", "seven", StringComparison.OrdinalIgnoreCase); break;
        }
        yield return stage.SoundOf(text);
    }
}

/// <summary>Writes down a clip: what its sound carries.</summary>
internal sealed class StageEars(TalkStage stage) : ISpeechToText
{
    public string Provider => "stage";
    public int SampleRate => StageSpeaker.Rate;
    public int Asked { get; private set; }
    public Func<Trouble> OnClip { get; set; } = () => Trouble.None;

    public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
    {
        Assert.Empty(words);
        Asked++;
        return Task.FromResult<ISpeechToTextSession>(new Session(this, stage));
    }

    private sealed class Session(StageEars ears, TalkStage stage) : ISpeechToTextSession
    {
        private int _text = -1;

        public void Send(ReadOnlySpan<byte> pcm) => _text = MemoryMarshal.Cast<byte, short>(pcm)[0];

        public async Task<string> FinishAsync(CancellationToken stop)
        {
            await stage.Wait(0.5, stop);
            var trouble = ears.OnClip();
            if (trouble == Trouble.Hangs) await Task.Delay(Timeout.InfiniteTimeSpan, stage.Clock, stop);
            return trouble == Trouble.Fails ? throw AiFaults.New(AiErrorKind.Network, "stage", "test") : stage.Texts[_text];
        }

        public ValueTask DisposeAsync() => default;
    }
}

/// <summary>Answers from a script: every item is one run. Text comes word by word; "tool:name {json}" is a look-up.</summary>
internal sealed class StageBrain(TalkStage stage, string provider) : IBrain
{
    public string Provider => provider;
    public IReadOnlyList<string> Recommended(bool quick) => [provider];
    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([]);

    public Queue<string[]> Script { get; } = new();
    /// <summary>When the script is empty.</summary>
    public Func<BrainRequest, string[]> Answers { get; set; } = _ => ["Fuel for {fuel.left_laps}."];
    public Func<Trouble> OnRun { get; set; } = () => Trouble.None;
    public AiError Error { get; set; } = AiFaults.New(AiErrorKind.Overloaded, provider, "test").Error;
    public StopReason Ends { get; set; } = StopReason.Finished;
    public double FirstWord { get; set; } = 0.6;
    public List<BrainRequest> Requests { get; } = [];
    /// <summary>What was read into the memory of the service while he still talked, the newest one.</summary>
    public BrainRequest? WarmedUp { get; private set; }
    /// <summary>Runs that were begun, and those that were paid for: a run that is given up is paid for too.</summary>
    public int Started { get; private set; }
    public int Paid { get; private set; }

    /// <summary>Seconds the service takes to read what comes with every question.</summary>
    public double Reads { get; set; }

    public async ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop)
    {
        WarmedUp = stablePart;
        if (Reads > 0) await stage.Wait(Reads, stop);
    }

    public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
    {
        Requests.Add(request);
        Started++;
        try
        {
            MustBeComplete(request);
            var parts = Script.TryDequeue(out var next) ? next : Answers(request);
            var trouble = OnRun();
            await stage.Wait(FirstWord, stop);
            if (trouble == Trouble.Fails) throw new AiException(Error);
            if (trouble == Trouble.Hangs) await Task.Delay(Timeout.InfiniteTimeSpan, stage.Clock, stop);
            var text = "";
            List<ToolCall> calls = [];
            foreach (var part in parts)
            {
                if (part.StartsWith("tool:", StringComparison.Ordinal))
                {
                    var space = part.IndexOf(' ', StringComparison.Ordinal);
                    calls.Add(new ToolCall($"c{Started}.{calls.Count}", space < 0 ? part[5..] : part[5..space], space < 0 ? "{}" : part[(space + 1)..]));
                    continue;
                }
                foreach (var word in part.Split(' '))
                {
                    var delta = text.Length > 0 ? " " + word : word;
                    text += delta;
                    yield return new BrainText(delta);
                    await stage.Wait(0.02, stop);
                    if (trouble == Trouble.Breaks) throw new AiException(Error);
                }
            }
            yield return new BrainDone(calls.Count > 0 && request.MayLookUp ? StopReason.NeedsTools : Ends, new BrainTurn(request.CacheKey, request.Model, text, request.MayLookUp ? calls : [], default));
        }
        finally
        {
            Paid++;
        }
    }

    /// <summary>The rule all services have: a look-up without its answer spoils every later question.</summary>
    private static void MustBeComplete(BrainRequest request)
    {
        var open = new HashSet<string>();
        foreach (var item in request.History)
        {
            if (item is BrainTurn or DriverSaid or EngineerSaid) Assert.Empty(open);
            if (item is BrainTurn turn) open.UnionWith(turn.Calls.Select(call => call.Id));
            if (item is ToolAnswered answer) Assert.True(open.Remove(answer.CallId));
        }
        Assert.Empty(open);
    }
}
