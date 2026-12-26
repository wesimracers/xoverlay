using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Wsr.Core.Doctor;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Spoken = Wsr.Engineer.Talk.Spoken;

namespace Wsr.Engineer.Proof;

/// <summary>One time that an AI was asked.</summary>
/// <param name="How">Service, model and how long it may think.</param>
internal sealed record BrainRun(string How)
{
    public StringBuilder Written { get; } = new();
    /// <summary>What it has looked up or filled in.</summary>
    public List<string> Calls { get; } = [];
    /// <summary>What was wrong with the answer before, in the words of our check. Empty = nothing.</summary>
    public string Because { get; init; } = "";
    /// <summary>Why it did not come to its end. Null = it did.</summary>
    public AiError? Fault { get; set; }
}

/// <summary>What the check has made of a sentence that an AI has written.</summary>
/// <param name="Spoken">Empty = the driver has never heard it.</param>
/// <param name="Why">What is wrong with it. Empty = nothing: then he has heard it as it was, or had listened long enough.</param>
internal sealed record SentenceFate(string Written, string Spoken, string Why)
{
    public bool IsStopped => Spoken.Length == 0;
    public bool IsChanged => Spoken.Length > 0 && Why.Length > 0;
}

/// <param name="Truth">What the data showed at the beginning of this moment: with it the answers can be judged.</param>
/// <param name="Said">What the driver has heard.</param>
/// <param name="By">The fixed answer of the PC, "answer.fuel". Empty = the AI has answered.</param>
/// <param name="Ready">Seconds from letting go of the button until the first sentence can be spoken, NaN = nothing came. The ears and the voice come on top.</param>
/// <param name="First">The same until he begins with it: he lets "one moment" come to its end, and waits for the end of a corner.</param>
/// <param name="Last">The same until the last sentence can be spoken.</param>
/// <param name="Cost">Of everything that was asked for it.</param>
internal sealed record TalkAnswer(TalkScene Scene, TalkMoment Moment, FactSheet Truth, TalkQuestion Question, string Said, string By, double Ready, double First, double Last,
    IReadOnlyList<BrainRun> Runs, IReadOnlyList<SentenceFate> Fates, IReadOnlyList<AiUsage> Used, Money Cost)
{
    /// <summary>He has asked and got nothing.</summary>
    public bool IsEmpty => Said.Length == 0;
    public bool IsByAi => !IsEmpty && By.Length == 0;
    /// <summary>Why the AI has not answered, or not to the end. Null when it has, or was not asked.</summary>
    public AiError? Fault => Runs is [.., { Fault: { } why }] ? why : null;
}

/// <summary>
/// Puts questions to the engineer as he is set up on this PC, at moments of an invented race and of a practice, and writes down what comes back. From the text of the question
/// on everything goes the way it goes after a press of the talk button. Nobody hears a word of it, and nothing of the driver's is changed.
/// </summary>
/// <param name="settings">Those of the driver. Only read.</param>
/// <param name="make">The parts of the engineer for these settings, with our purse, our silent voice and our book in place of his.</param>
/// <param name="limit">US dollars. It ends before a question that could go over it, judged by the dearest one so far.</param>
public sealed class TalkTrial(AppSettings settings, Func<ISpending, ITextToSpeech, DebugBook, EngineerParts> make, decimal limit)
{
    // In seconds.
    private const double Look = 0.02, LongestAnswer = 400;
    /// <summary>
    /// So long somebody needs for a short question. Meanwhile the service reads what comes again with every question; when the question were there before it is through, it would read all of it
    /// twice, and the driver would pay for both.
    /// </summary>
    private const double Held = 1.5;
    /// <summary>The director may wait for a quiet place on the track before he answers.</summary>
    private const double LongestSilence = 7, Afterwards = 0.3;
    /// <summary>"One moment": he hears it while an answer takes long, and it is none.</summary>
    private const string IsAtWork = "radio.checking";
    /// <summary>After so many questions in a row that the AI has left without an answer nobody learns anything from the next one.</summary>
    private const int MostFaults = 3;
    private readonly Purse _purse = new(limit);

    internal IReadOnlyList<TalkScene> Scenes { get; init; } = TalkPaper.Scenes;

    /// <summary>Names of the scenes, for <see cref="Only"/>.</summary>
    public static IReadOnlyList<string> SceneNames { get; } = [.. TalkPaper.Scenes.Select(static scene => scene.Name)];

    /// <summary>Only the questions of this scene. Empty = all of them.</summary>
    public string Only { get; init; } = "";

    /// <summary>Where the engineer has the sheet of a car from.</summary>
    public ICarLibrary Cars { get; init; } = NoCars.Instance;

    /// <param name="folder">Gets result.md and result.json, renewed after every question, and what the switch "Debug" keeps of a talk.</param>
    /// <param name="worker">Writes down what "Debug" keeps, so it has to live until this is over.</param>
    /// <param name="tell">How far it is.</param>
    /// <returns>True when an AI was there and has got all the questions.</returns>
    public async Task<bool> RunAsync(string folder, IWorker worker, Action<string> tell, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        using var book = new DebugBook(Path.Combine(folder, "debug"), worker);
        book.Set(on: true, mostMb: 100);
        var (paper, mouth) = (new PaperEars(), new Nowhere());
        var parts = make(_purse, mouth, book);
        var missing = parts.Quick.Part is null && parts.Deep.Part is null ? parts.Deep.Missing : "";
        var sheet = new TalkSheet(folder, limit, missing, tell);
        sheet.Write([], _purse.All, "");
        tell(missing.Length > 0 ? $"No AI is set up here, so only this PC answers. {missing}" : "It begins.");
        List<BrainRun> runs = [];
        List<SentenceFate> fates = [];
        parts = parts with
        {
            Quick = Watched(parts.Quick), Deep = Watched(parts.Deep), Voice = new(new CascadeVoice(paper, "", mouth), "", ""), Mouth = new(mouth, "", ""), Ears = new(paper, "", ""), VoiceName = "", Checker = null,
        };
        List<TalkAnswer> answers = [];
        foreach (var scene in Scenes.Where(scene => Only.Length == 0 || scene.Name.Equals(Only, StringComparison.OrdinalIgnoreCase)))
        {
            var own = Own(scene.Language);
            var lab = new SetupLab(NoKnowledge.Instance, Cars, RunAtOnce.Instance);
            lab.Apply(own.SetupLab);
            using var race = new PlayedRace(scene.Script, scene.IsPractice, lab.Follow, scene.Car);
            await using var talk = new Seat(race, lab, Cars, parts, mouth, own, book, (written, result) => fates.Add(new SentenceFate(written, result.Text, result.Complaint)));
            foreach (var moment in scene.Moments)
            {
                talk.Rest();
                await race.GoToAsync(moment.At, moment.IsOut, stop).ConfigureAwait(false);
                talk.Begin();
                var truth = await talk.SeeAsync(moment == scene.Moments[0], stop).ConfigureAwait(false);
                foreach (var question in moment.Questions)
                {
                    if (WhyNoMore(answers) is { Length: > 0 } why)
                    {
                        sheet.Write(answers, _purse.All, $"It has stopped after {(answers.Count == 1 ? "one question" : $"{answers.Count} questions")}. {why}");
                        tell(why);
                        return false;
                    }
                    runs.Clear();
                    fates.Clear();
                    _purse.Turn();
                    (paper.Next, paper.Certainty) = (question.Text, question.Certainty);
                    var (said, by, ready, first, last) = await AskAsync(talk.Radio, mouth, stop).ConfigureAwait(false);
                    answers.Add(new TalkAnswer(scene, moment, truth, question, said, by, ready, first, last, [.. runs], [.. fates], _purse.Used, _purse.Now));
                    sheet.Write(answers, _purse.All, "");
                    tell($"{answers.Count}. {question.Text} -> {(said.Length > 0 ? said : "(nothing)")}{(answers[^1].Fault is { } fault ? $" ({fault.Message})" : "")}");
                }
            }
        }
        sheet.Write(answers, _purse.All, "It has come to its end.");
        return missing.Length == 0;

        Chosen<IBrain> Watched(Chosen<IBrain> chosen) => chosen.Part is { } brain ? chosen with { Part = new WatchedBrain(brain, runs) } : chosen;
    }

    /// <summary>Why the next question is not asked any more. Empty = it is.</summary>
    private string WhyNoMore(IReadOnlyList<TalkAnswer> answers)
    {
        if (!_purse.HasRoom) return string.Create(CultureInfo.InvariantCulture, $"One more could cost more than is left of the {limit * 100:0.##} cents.");
        // The answers of the PC in between say nothing about the AI.
        var failed = answers.Where(answer => answer.Runs.Count > 0).Reverse().TakeWhile(answer => answer.Fault is not null).ToList();
        return failed is not [{ Fault: { } why }, ..] ? ""
            : why.Kind is AiErrorKind.BadKey or AiErrorKind.SignInNeeded or AiErrorKind.NoCredit or AiErrorKind.LimitReached ? why.Message
            : failed.Count >= MostFaults ? $"The AI has left the last {failed.Count} without a whole answer. {why.Message}" : "";
    }

    /// <summary>His own, except what would disturb: here he speaks only when he is asked.</summary>
    private AppSettings Own(string language)
    {
        var own = settings.Copy();
        (own.Engineer.Language, own.Engineer.TalkLevel, own.Engineer.StayConnected) = (language, TalkLevel.Quiet, false);
        // The setup and the target lap are invented too, so there is nothing to protect.
        own.SetupLab.BoughtSetupsAllowed = true;
        return own;
    }

    /// <summary>One press of the button, and everything that comes of it.</summary>
    private static async Task<(string Said, string By, double Ready, double First, double Last)> AskAsync(Radio radio, Nowhere mouth, CancellationToken stop)
    {
        var (before, answer) = (radio.Last, "");
        List<Spoken> said = [];
        var (ready, first, last, silent) = (double.NaN, double.NaN, double.NaN, 0.0);
        radio.Down();
        await Task.Delay(TimeSpan.FromSeconds(Held), stop).ConfigureAwait(false);
        radio.Up();
        var began = Stopwatch.GetTimestamp();
        while (silent < (said.Count > 0 ? Afterwards : LongestSilence) && Stopwatch.GetElapsedTime(began).TotalSeconds is var passed && passed < LongestAnswer)
        {
            await Task.Delay(TimeSpan.FromSeconds(Look), stop).ConfigureAwait(false);
            if (radio.Talk.Answer is { Length: > 0 } now && now != answer)
            {
                (answer, last) = (now, passed);
                if (double.IsNaN(ready)) ready = passed;
            }
            if (double.IsNaN(first) && Stopwatch.GetElapsedTime(began, mouth.Began).TotalSeconds is var at && at >= ready) first = at;
            if (radio.Last is { } spoken && spoken != before)
            {
                before = spoken;
                if (spoken.Text.Length > 0 && spoken.Call?.Name != IsAtWork) said.Add(spoken);
            }
            silent = radio.State == LineState.Silent ? silent + Look : 0;
        }
        // The box counts down, or it is time to ask how the car feels: what he says of himself in between is no part of an answer.
        if (said.Exists(static spoken => spoken.Call is null)) said.RemoveAll(static spoken => spoken.Call is not null);
        return (string.Join(' ', said.Select(spoken => spoken.Text)), said is [{ Call: { } call }, ..] ? call.Name : "", ready, first, last);
    }

    /// <summary>The seat of the driver: the engineer with everything he needs, put together as in the app.</summary>
    private sealed class Seat : IAsyncDisposable
    {
        private readonly PlayedRace _race;
        private readonly Knowledge _knows;
        private readonly PictureRules _rules;
        private readonly PitDesk _pits;
        private readonly Director _director;

        public Seat(PlayedRace race, SetupLab lab, ICarLibrary cars, EngineerParts parts, Nowhere sound, AppSettings settings, DebugBook book, Action<string, Checked> judged)
        {
            _race = race;
            var garage = new GarageDesk(lab, () => settings, cars) { Hears = true };
            _rules = new PictureRules(new Units(settings.Look.MetricUnits, settings.Look.Celsius), settings.Engineer.SendNames, BoughtSetups: true, lab.Shelf) { BoughtLaps = true };
            _knows = garage.Knows;
            Radio = new Radio(sound, sound, race, new RadioSetup(parts, sound, settings.Engineer, _rules) { Knows = _knows }) { Book = book, Judged = judged };
            _pits = new PitDesk(new Obedient(), () => race.Clock);
            _director = new Director(Radio, _pits, () => settings, garage) { Shelf = lab.Shelf, CanThink = parts.Quick.Part is not null || parts.Deep.Part is not null, Hears = true };
            Radio.Direct = _director.Handle;
        }

        public Radio Radio { get; }

        /// <summary>The race as the data shows it now: what an AI gets with every question.</summary>
        /// <param name="alsoSeldom">Also what hardly changes: the track, and the setup on the car.</param>
        public Task<FactSheet> SeeAsync(bool alsoSeldom, CancellationToken stop) => _race.AskAsync(race =>
        {
            var seen = _knows.Picture(race, _rules);
            if (alsoSeldom && _knows.Background(race, _rules) is { } seldom) foreach (var fact in seldom.Facts) seen.Take(fact);
            return seen;
        }, stop);

        /// <summary>He takes no part in the laps that are only played to get to a moment.</summary>
        public void Rest() => _race.Follow(null);

        public void Begin() => _race.Follow(race =>
        {
            (Radio.InCar, Radio.Busy) = (race is { Live: true, Frame.Player.Driving: true }, race.Track.Load >= 3);
            _pits.Watch(race);
            _director.Watch(race);
        });

        public async ValueTask DisposeAsync()
        {
            Rest();
            _pits.Dispose();
            await Radio.DisposeAsync().ConfigureAwait(false);
        }

        /// <summary>A game that takes every order for the stop.</summary>
        private sealed class Obedient : IPitCommands
        {
            public bool Supported => true;
            public Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop) => Task.FromResult(PitOrderResult.Done);
        }
    }

    /// <summary>What was used and what it costs, for one question and for all.</summary>
    private sealed class Purse(decimal limit) : ISpending
    {
        /// <summary>Tokens. What a model thinks until it is cut off is paid for too, and nobody tells how much that was.</summary>
        private const int ThinksPerSecond = 100;
        private readonly Lock _gate = new();
        private readonly List<AiUsage> _used = [];
        private Money _all, _now;
        private decimal _dearest;
        private long _turned;

        public bool MaySpend => All.Usd < limit;
        /// <summary>One more question like the dearest one so far can still be paid.</summary>
        public bool HasRoom { get { lock (_gate) return _all.Usd < limit && _all.Usd + Math.Max(_dearest, _now.Usd) <= limit; } }
        public Money All { get { lock (_gate) return _all; } }
        public Money Now { get { lock (_gate) return _now; } }
        public IReadOnlyList<AiUsage> Used { get { lock (_gate) return [.. _used]; } }

        public void Add(AiUsage usage)
        {
            lock (_gate)
            {
                if (usage.Guessed && _turned != 0) usage = usage with { OutputTokens = usage.OutputTokens + (long)(Stopwatch.GetElapsedTime(_turned).TotalSeconds * ThinksPerSecond) };
                var cost = PriceList.CostOf(usage, DateOnly.FromDateTime(DateTime.Now));
                (_all, _now) = (_all + cost, _now + cost);
                _used.Add(usage);
            }
        }

        /// <summary>The next question begins.</summary>
        public void Turn()
        {
            lock (_gate)
            {
                (_dearest, _now, _turned) = (Math.Max(_dearest, _now.Usd), default, Stopwatch.GetTimestamp());
                _used.Clear();
            }
        }
    }

    /// <summary>The way to an AI, with everything written down that goes along it.</summary>
    private sealed class WatchedBrain(IBrain brain, List<BrainRun> runs) : IBrain
    {
        public string Provider => brain.Provider;
        public bool CostsNothing => brain.CostsNothing;
        public IReadOnlyList<string> Recommended(bool quick) => brain.Recommended(quick);
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => brain.ListModelsAsync(stop);
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => brain.WarmUpAsync(stablePart, stop);

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
        {
            // What the model does not know is left out when it is asked.
            var manner = ModelTraits.Of(Provider, request.Model).Fitting(request.Manner);
            var run = new BrainRun($"{Provider}, {request.Model}, effort {manner.Effort.ToString().ToLowerInvariant()}{(manner.Still ? ", without thinking first" : manner.Hurries ? ", with little thinking" : "")}{(manner.Fast ? ", fast" : "")}")
            {
                Because = request.History.TakeLast(2).OfType<RaceFacts>().Select(facts => AiJson.TryParse(Encoding.UTF8.GetBytes(facts.Json), out var json) ? json.Text("because") : "").LastOrDefault(""),
            };
            runs.Add(run);
            await using var events = brain.RunAsync(request, stop).GetAsyncEnumerator(stop);
            while (true)
            {
                try
                {
                    if (!await events.MoveNextAsync().ConfigureAwait(false)) yield break;
                }
                catch (Exception error)
                {
                    run.Fault = error switch
                    {
                        AiException { Error: var why } => why,
                        OperationCanceledException => AiFaults.New(AiErrorKind.Timeout, Provider, "too_slow").Error,
                        _ => new AiError(AiErrorKind.Unknown, "", $"A fault of this app: {error.GetType().Name}, {error.Message}", null, false),
                    };
                    throw;
                }
                if (events.Current is BrainText words) run.Written.Append(words.Delta);
                else if (events.Current is BrainDone done) run.Calls.AddRange(done.Turn.Calls.Select(call => call.Name));
                yield return events.Current;
            }
        }
    }

    /// <summary>Ears that get the question in writing.</summary>
    private sealed class PaperEars : ISpeechToText
    {
        public string Next { get; set; } = "";
        public float Certainty { get; set; } = 1;
        public string Provider => "paper";
        public int SampleRate => 16_000;
        public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) => Task.FromResult<ISpeechToTextSession>(new Sheet(Next, Certainty));

        private sealed class Sheet(string text, float certainty) : ISpeechToTextSession
        {
            public float Certainty => certainty;
            public void Send(ReadOnlySpan<byte> pcm)
            {
            }

            public Task<string> FinishAsync(CancellationToken stop) => Task.FromResult(text);
            public ValueTask DisposeAsync() => default;
        }
    }

    /// <summary>A voice without a sound, a speaker that plays into nothing, much faster than anybody speaks, and a microphone that hears nobody.</summary>
    internal sealed class Nowhere : ITextToSpeech, ISpeaker, IMicrophone, IDisposable
    {
        private const int Faster = 40, BytesPerLetter = 3000;
        private readonly Lock _gate = new();
        /// <summary>Seconds of sound that were given, and heard until <see cref="_at"/>.</summary>
        private double _given, _heard;
        private long _at = Stopwatch.GetTimestamp(), _began;

        public string Provider => "paper";
        public int SampleRate => Mixer.Rate;
        public IReadOnlyList<VoiceInfo> Voices => [];
        public bool Exact => true;
        public string Problem => "";

        public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
        {
            await Task.Yield();
            yield return new byte[text.Length * BytesPerLetter];
        }

        public TimeSpan Heard { get { lock (_gate) return Go(); } }

        /// <summary>When the last sound began that came after a silence.</summary>
        public long Began { get { lock (_gate) return _began; } }

        public TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate)
        {
            lock (_gate)
            {
                Go();
                if (_heard >= _given) _began = _at;
                return TimeSpan.FromSeconds(_given += pcm.Length / 2.0 / sampleRate);
            }
        }

        public TimeSpan Stop()
        {
            lock (_gate)
            {
                var heard = Go();
                _given = _heard;
                return heard;
            }
        }

        public async Task WhenSilentAsync(CancellationToken stop)
        {
            while (Rest > 0) await Task.Delay(5, stop).ConfigureAwait(false);
        }

        /// <summary>From the same numbers as <see cref="Go"/>: what that returns is rounded, and then a rest of nearly nothing would never end.</summary>
        private double Rest
        {
            get
            {
                lock (_gate)
                {
                    Go();
                    return _given - _heard;
                }
            }
        }

        private TimeSpan Go()
        {
            _heard = Math.Min(_given, _heard + (Stopwatch.GetElapsedTime(_at).TotalSeconds * Faster));
            _at = Stopwatch.GetTimestamp();
            return TimeSpan.FromSeconds(_heard);
        }

        public void Configure(string deviceId, float volume, bool radio)
        {
        }

        public void Click(bool down)
        {
        }

        public IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound) => this;

        public void Dispose()
        {
        }
    }
}
