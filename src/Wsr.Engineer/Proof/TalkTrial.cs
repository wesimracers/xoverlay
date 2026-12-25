using System.Diagnostics;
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
}

/// <param name="Said">What the driver has heard.</param>
/// <param name="By">The fixed answer of the PC, "answer.fuel". Empty = the AI has answered.</param>
/// <param name="First">Seconds from letting go of the button until the first sentence can be spoken, NaN = nothing came. The ears and the voice come on top.</param>
/// <param name="Last">The same for the last sentence.</param>
/// <param name="Usd">Of everything that was asked for it.</param>
internal sealed record TalkAnswer(TalkScene Scene, TalkMoment Moment, TalkQuestion Question, string Said, string By, double First, double Last, IReadOnlyList<BrainRun> Runs, IReadOnlyList<AiUsage> Used, decimal Usd)
{
    /// <summary>What the check has made of every sentence that the AI has written.</summary>
    public IReadOnlyList<SentenceFate> Fates { get; } = SentenceFate.Of([.. Runs.Select(run => run.Written.ToString())], Said, SpokenLanguage.Of(Question.Text, Languages.Parse(Scene.Language)).FirstOrDefault(Languages.Parse(Scene.Language)));
    /// <summary>He has asked and got nothing.</summary>
    public bool IsEmpty => Said.Length == 0;
}

/// <summary>
/// Puts questions to the engineer as he is set up on this PC, at moments of an invented race and of a practice, and writes down what comes back. From the text of the question
/// on everything goes the way it goes after a press of the talk button. Nobody hears a word of it, and nothing of the driver's is changed.
/// </summary>
/// <param name="settings">Those of the driver. Only read.</param>
/// <param name="make">The parts of the engineer for these settings, with our purse, our silent voice and our book in place of his.</param>
/// <param name="limit">US dollars: when they are spent it ends.</param>
public sealed class TalkTrial(AppSettings settings, Func<ISpending, ITextToSpeech, DebugBook, EngineerParts> make, decimal limit)
{
    // In seconds.
    private const double Held = 0.3, Look = 0.02, LongestAnswer = 400;
    /// <summary>The director may wait for a quiet place on the track before he answers.</summary>
    private const double LongestSilence = 7, Afterwards = 0.3;
    /// <summary>"One moment": he hears it while an answer takes long, and it is none.</summary>
    private const string IsAtWork = "radio.checking";
    private readonly Purse _purse = new(limit);

    internal IReadOnlyList<TalkScene> Scenes { get; init; } = TalkPaper.Scenes;

    /// <param name="folder">Gets result.md and result.json, renewed after every question, and what the switch "Debug" keeps of a talk.</param>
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
        var sheet = new TalkSheet(folder, limit, missing);
        sheet.Write([], _purse.Usd, "");
        tell(missing.Length > 0 ? $"No AI is set up here, so only this PC answers. {missing}" : "It begins.");
        List<BrainRun> runs = [];
        parts = parts with
        {
            Quick = Watched(parts.Quick), Deep = Watched(parts.Deep), Voice = new(new CascadeVoice(paper, "", mouth), "", ""), Mouth = new(mouth, "", ""), Ears = new(paper, "", ""), VoiceName = "", Checker = null,
        };
        List<TalkAnswer> answers = [];
        foreach (var scene in Scenes)
        {
            var lab = new SetupLab(NoKnowledge.Instance, NoCars.Instance, RunAtOnce.Instance);
            using var race = new PlayedRace(scene.Script, scene.IsPractice, lab.Follow);
            await using var talk = new Seat(race, lab, parts, mouth, Own(scene.Language), book);
            foreach (var moment in scene.Moments)
            {
                talk.Rest();
                await race.GoToAsync(moment.At, moment.IsOut, stop).ConfigureAwait(false);
                talk.Begin();
                foreach (var question in moment.Questions)
                {
                    if (!_purse.MaySpend)
                    {
                        sheet.Write(answers, _purse.Usd, $"It has stopped after {answers.Count} questions, because {limit:0.00} dollars are spent.");
                        tell("The money for this trial is spent.");
                        return false;
                    }
                    runs.Clear();
                    _purse.Turn();
                    (paper.Next, paper.Certainty) = (question.Text, question.Certainty);
                    var (said, by, first, last) = await AskAsync(talk.Radio, stop).ConfigureAwait(false);
                    answers.Add(new TalkAnswer(scene, moment, question, said, by, first, last, [.. runs], _purse.Used, _purse.Now));
                    sheet.Write(answers, _purse.Usd, "");
                    tell($"{answers.Count}. {question.Text} -> {(said.Length > 0 ? said : "(nothing)")}");
                }
            }
        }
        sheet.Write(answers, _purse.Usd, "It has come to its end.");
        return missing.Length == 0;

        Chosen<IBrain> Watched(Chosen<IBrain> chosen) => chosen.Part is { } brain ? chosen with { Part = new WatchedBrain(brain, runs) } : chosen;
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
    private static async Task<(string Said, string By, double First, double Last)> AskAsync(Radio radio, CancellationToken stop)
    {
        var (before, answer) = (radio.Last, "");
        List<Spoken> said = [];
        var (first, last, silent) = (double.NaN, double.NaN, 0.0);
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
                if (double.IsNaN(first)) first = passed;
            }
            if (radio.Last is { } spoken && spoken != before)
            {
                before = spoken;
                if (spoken.Text.Length > 0 && spoken.Call?.Name != IsAtWork) said.Add(spoken);
            }
            silent = radio.State == LineState.Silent ? silent + Look : 0;
        }
        return (string.Join(' ', said.Select(spoken => spoken.Text)), said is [{ Call: { } call }, ..] ? call.Name : "", first, last);
    }

    /// <summary>The seat of the driver: the engineer with everything he needs, put together as in the app.</summary>
    private sealed class Seat : IAsyncDisposable
    {
        private readonly PlayedRace _race;
        private readonly PitDesk _pits;
        private readonly Director _director;

        public Seat(PlayedRace race, SetupLab lab, EngineerParts parts, Nowhere sound, AppSettings settings, DebugBook book)
        {
            _race = race;
            var garage = new GarageDesk(lab, () => settings) { Hears = true };
            var rules = new PictureRules(new Units(settings.Look.MetricUnits, settings.Look.Celsius), settings.Engineer.SendNames, BoughtSetups: true, lab.Shelf) { BoughtLaps = true };
            Radio = new Radio(sound, sound, race, new RadioSetup(parts, sound, settings.Engineer, rules) { Knows = garage.Knows }) { Book = book };
            _pits = new PitDesk(new Obedient(), () => race.Clock);
            _director = new Director(Radio, _pits, () => settings, garage) { Shelf = lab.Shelf, CanThink = parts.Quick.Part is not null || parts.Deep.Part is not null, Hears = true };
            Radio.Direct = _director.Handle;
        }

        public Radio Radio { get; }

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
        private readonly Lock _gate = new();
        private readonly List<AiUsage> _used = [];
        private decimal _all, _now;

        public bool MaySpend => Usd < limit;
        public decimal Usd { get { lock (_gate) return _all; } }
        public decimal Now { get { lock (_gate) return _now; } }
        public IReadOnlyList<AiUsage> Used { get { lock (_gate) return [.. _used]; } }

        public void Add(AiUsage usage)
        {
            var usd = PriceList.CostOf(usage, DateOnly.FromDateTime(DateTime.Now)).Usd;
            lock (_gate)
            {
                (_all, _now) = (_all + usd, _now + usd);
                _used.Add(usage);
            }
        }

        /// <summary>The next question begins.</summary>
        public void Turn()
        {
            lock (_gate)
            {
                _now = 0;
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
            var run = new BrainRun($"{Provider}, {request.Model}, effort {manner.Effort.ToString().ToLowerInvariant()}{(manner.Still ? ", without thinking first" : "")}{(manner.Fast ? ", fast" : "")}")
            {
                Because = request.History.TakeLast(2).OfType<RaceFacts>().Select(facts => AiJson.TryParse(Encoding.UTF8.GetBytes(facts.Json), out var json) ? json.Text("because") : "").LastOrDefault(""),
            };
            runs.Add(run);
            await foreach (var news in brain.RunAsync(request, stop).ConfigureAwait(false))
            {
                if (news is BrainText words) run.Written.Append(words.Delta);
                else if (news is BrainDone done) run.Calls.AddRange(done.Turn.Calls.Select(call => call.Name));
                yield return news;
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
    private sealed class Nowhere : ITextToSpeech, ISpeaker, IMicrophone, IDisposable
    {
        private const int Faster = 40, BytesPerLetter = 3000;
        private readonly Lock _gate = new();
        /// <summary>Seconds of sound that were given, and heard until <see cref="_at"/>.</summary>
        private double _given, _heard;
        private long _at = Stopwatch.GetTimestamp();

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

        public TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate)
        {
            lock (_gate)
            {
                Go();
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

        private double Rest { get { lock (_gate) return _given - Go().TotalSeconds; } }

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
