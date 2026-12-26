using System.Collections.Concurrent;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>
/// The talking engineer as one part of the app: who thinks, listens and speaks with the driver's choices and keys, what that
/// costs, and what the settings page wants to know. Everything that lives is in <see cref="EngineerShift"/>, and that is there
/// only while he is switched on.
/// </summary>
internal sealed class EngineerService : IAppService, IEngineerDesk, IRaceQuestions
{
    private static readonly Chosen<IBrain> Nobody = new(null, "", "");

    private readonly EngineerSurroundings _with;
    private readonly ILocalVoice _windows;
    private readonly Speaker _speaker;
    private readonly Microphone _microphone;
    private readonly EngineerLogins _logins;
    private readonly CostBook _costs;
    private readonly AiServices _services;
    private volatile AppSettings _settings = new();
    private volatile EngineerShift? _shift;
    private volatile EngineerParts? _parts;
    private volatile RadioSetup? _setup;
    private readonly SummaryWriter _writer;
    private readonly PastRaceTalk _past;
    /// <summary>The questions about sessions that are over, by the id of the session.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<RaceAnswer>> _answers = new();
    /// <summary>What the parts were chosen for.</summary>
    private string _choices = "", _language = "", _thinks = "";
    /// <summary>What an answer takes and costs with the AI he has chosen: another one starts anew.</summary>
    private AnswerMeter _meter = new();
    /// <summary>What the services say about their models. Empty as long as they are asked, or when they do not answer.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _models = new();
    private int _windowsVoices;

    /// <param name="ears">The free ones of this PC.</param>
    /// <param name="folder">Of the settings: what was spent belongs to the limits in them.</param>
    public EngineerService(EngineerSurroundings with, ISoundSystem sound, ILocalVoice windows, LocalEars ears, IWeb web, EngineerLogins logins, string folder)
    {
        (_with, _windows, _logins) = (with, windows, logins);
        (_speaker, _microphone) = (new Speaker(sound), new Microphone(sound));
        _costs = new CostBook(folder, () => _settings.Engineer);
        _services = new AiServices(web, logins, _costs, windows, ears) { Book = with.Book };
        (_writer, _past) = (new SummaryWriter(with.Races, with.Worker, with.Lab), new PastRaceTalk(with.Races));
        _writer.Written += _ => _shift?.HasWritten();
    }

    public string Name => "Engineer";

    public ServiceState State
    {
        get
        {
            if (_shift is not { } shift || _parts is not { } parts) return ServiceState.Off;
            var engineer = _settings.Engineer;
            if (!shift.MayTalk) return Attention("He stays silent until you have read the note on his page.");
            if (_speaker.Problem.Length > 0) return Attention(_speaker.Problem);
            if (!_costs.MaySpend) return Attention($"Your spending limit is reached. {(MayThink(parts.Deep.Part ?? parts.Quick.Part) ? "Your ChatGPT plan, fixed" : "Fixed")} sentences and the Windows voice go on.");
            if (shift.VoiceFault is { } fault) return Attention(parts.Mouth.Part is null or ILocalVoice ? fault.Message : $"{fault.Message} Windows speaks meanwhile.");
            if (shift.BrainNote is { Length: > 0 } note) return Attention(note);
            // Only what he has chosen himself can be missing. Without any key the engineer is complete too, he only knows less.
            (ProviderChoice, string)[] all = [(engineer.Voice, parts.Voice.Missing), (engineer.DeepBrain, parts.Deep.Missing), (engineer.QuickBrain, parts.Quick.Missing), (engineer.Ears, parts.Ears.Missing)];
            foreach (var (choice, missing) in all)
                if (choice.Provider.Length > 0 && missing.Length > 0) return Attention(missing);
            var speaks = parts.Mouth.Part switch
            {
                null => "Writes on its card", ILocalVoice => "Speaks with a Windows voice", var mouth => $"Speaks with the voice of {NameOf(mouth.Provider)}",
            };
            var hears = parts.Listener is not null;
            // He has done half of it, and would wait for an answer that cannot come.
            if (hears && !_settings.Buttons.Has(CommandKind.Talk)) return Attention($"{speaks}. He can hear you, but you have no button to talk with him yet: choose one on his page.");
            if (!hears && (parts.Deep.Part ?? parts.Quick.Part) is { } deaf) return Attention($"{speaks} and thinks with {NameOf(deaf.Provider)}, but he cannot hear you. {parts.Ears.Missing}".TrimEnd());
            var spent = _costs.Session.Usd;
            return new ServiceState(Health.Good, (parts.Deep.Part ?? parts.Quick.Part) switch
            {
                { } brain when hears => $"{speaks}, thinks with {NameOf(brain.Provider)}{(spent >= 0.005m ? $", ${spent:F2} in this session" : "")}",
                _ when parts.Ears.Missing.Length > 0 => $"{speaks}. {parts.Ears.Missing}",
                _ when hears => $"{speaks} and hears you{(parts.Listener == LocalEars.Id ? " on this PC" : "")}, without an AI",
                _ => $"{speaks}, only fixed sentences",
            });

            static ServiceState Attention(string text) => new(Health.Attention, text);
        }
    }

    /// <summary>Who he is and how he is set, for whoever looks for a fault. Any thread.</summary>
    public string InWords
    {
        get
        {
            var (engineer, crew) = (_settings.Engineer, Crew);
            if (_parts is not { } parts) return engineer.On ? "The engineer is not there yet." : "The engineer is off.";
            return $"Engineer: {engineer.TalkLevel}, {engineer.SpeakPlace}, {engineer.Character}, {engineer.Language}. Speaks: {Named(crew.Voice, parts.Voice.Model)}. Hears: {Named(crew.Ears, parts.Ears.Model)}. "
                + $"Thinks while he drives: {Named(crew.Quick, parts.Quick.Model)}, with more time: {Named(crew.Deep, parts.Deep.Model)}.";

            static string Named(string name, string model) => name.Length == 0 ? "nobody" : $"{name} {model}".TrimEnd();
        }
    }

    // ---- for the workshop ----

    /// <summary>Who mends the program, with the driver's choice and key. Also while the engineer is off.</summary>
    public Chosen<IBrain> Thinker => _services.ForTheWorkshop(_settings.Engineer);

    /// <summary>US dollars, and whether his limits allow more.</summary>
    public decimal SpentUsd => _costs.All.Usd;
    public bool MaySpend => _costs.MaySpend;

    /// <summary>At the driver's own limit only what costs him nothing goes on.</summary>
    private bool MayThink(IBrain? brain) => brain is { CostsNothing: true } || (brain is not null && _costs.MaySpend);

    // ---- for the chat, any thread ----

    /// <summary>He talks, listens, thinks or is about to.</summary>
    public bool IsBusy => _shift is { State: not LineState.Silent };

    public IMicrophone Microphone => _microphone;

    // ---- for the ticks before a corner ----

    /// <summary>The device and the volume that he has chosen, also while the engineer is off.</summary>
    public Speaker Speaker => _speaker;

    /// <summary>On the race thread.</summary>
    public bool SaysUrgent => _shift?.SaysUrgent ?? false;

    /// <summary>He may talk, and it is this PC that hears the driver.</summary>
    public bool ListensHere => _shift is { MayTalk: true } && _parts?.Listener == LocalEars.Id;

    /// <summary>Who writes down what the driver says to others. Null when nobody can.</summary>
    public (ISpeechToText Ears, string Model)? EarsFor(EngineerSettings engineer) =>
        _services.Make(engineer).Ears is { Part: { } ears } chosen ? (ears is LocalEars here ? here.Dictation : ears, chosen.Model) : null;

    // ---- the page after the race, on the race thread ----

    public IReadOnlyList<Core.Review.CallNote> Calls => _shift?.Calls ?? [];

    // ---- window thread ----

    public void Apply(AppSettings settings)
    {
        _settings = settings;
        var engineer = settings.Engineer;
        _speaker.Configure(engineer.Speaker, engineer.Volume, engineer.RadioSound);
        _speaker.Delays = engineer.SpeakerDelays;
        if (engineer.On) Arrange(settings);
        else _ = End();
    }

    /// <summary>A key may have come or gone, and Windows takes a moment until it knows its voices.</summary>
    public void Check()
    {
        var drives = _with.Drives();
        _past.Tidy(drives);
        // Without the engineer too: then in fixed sentences.
        _writer.Look(_settings, _shift is { MayTalk: true } && _parts is { } parts && MayThink(parts.Deep.Part) ? parts.Deep : Nobody, drives);
        if (_shift is not { } shift) return;
        Arrange(_settings);
        shift.Tick();
    }

    private void Arrange(AppSettings settings)
    {
        var engineer = settings.Engineer;
        // Between two looks there are none. One more is a language that he can speak now.
        _windowsVoices = Math.Max(_windowsVoices, _windows.Voices.Count);
        // Whatever is not in here changes nothing for a talk that is under way: volume, limits, when and how much he says.
        var choices = string.Join('\n', engineer.Voice.Provider, engineer.Voice.Model, engineer.VoiceName, engineer.Ears.Provider, engineer.Ears.Model,
            ChoiceOf(engineer.QuickBrain), ChoiceOf(engineer.DeepBrain),
            engineer.Character, engineer.StayConnected, engineer.SendNames, engineer.Microphone, settings.Look.MetricUnits, settings.Look.Celsius,
            // settings.SetupLab.BoughtSetupsAllowed, settings.Race.Target.BoughtAllowed, _windowsVoices, string.Join(' ', AiServices.All.Select(service => service.Id).Where(_services.IsReady)));  // 261226-201731 CLA
            settings.SetupLab.BoughtSetupsAllowed, settings.Race.Target.BoughtAllowed, _windowsVoices, _with.Handbook.Text.GetHashCode(StringComparison.Ordinal), string.Join(' ', AiServices.All.Select(service => service.Id).Where(_services.IsReady)));  // 261226-201731 CLA
        if (_shift is null || choices != _choices || engineer.Language != _language)
        {
            // He has gone over to the language of the driver, and the settings have followed him: nothing has to be interrupted for that.
            var isHisOwn = choices == _choices && _shift?.LanguageNow == engineer.Language;
            (_choices, _language) = (choices, engineer.Language);
            var parts = _parts = _services.Make(engineer);
            var thinks = $"{ChoiceOf(engineer.QuickBrain)} {ChoiceOf(engineer.DeepBrain)} {parts.Deep.Part?.Provider} {parts.Deep.Model}";
            if (thinks != _thinks) (_thinks, _meter) = (thinks, new AnswerMeter(() => _costs.All.Usd));
            var rules = new PictureRules(new Units(settings.Look.MetricUnits, settings.Look.Celsius), engineer.SendNames, settings.SetupLab.BoughtSetupsAllowed, _with.Lab.Shelf) { BoughtLaps = settings.Race.Target.BoughtAllowed };
            var setup = _setup = new RadioSetup(parts, _windows, engineer, rules) { MaySpend = () => _costs.MaySpend, Meter = _meter, Store = new ClipStore(Path.Combine(_with.Folder, "voice"), _with.Worker) };
            if (_shift is null) _shift = new EngineerShift(_with, _speaker, _microphone, setup, () => _settings, _costs.StartSession);
            else if (!isHisOwn) _shift.Use(setup);
        }
        _shift.MayTalk = engineer.WarningAccepted >= EngineerPage.WarningVersion;
    }

    private static string ChoiceOf(BrainChoice brain) => $"{brain.Provider} {brain.Model} {brain.Effort} {brain.Still} {brain.Fast}";

    private Task End()
    {
        if (_shift is not { } shift) return Task.CompletedTask;
        (_shift, _parts, _setup, _choices) = (null, null, null, "");
        return shift.DisposeAsync().AsTask();
    }

    public bool Handle(AppCommand command)
    {
        if (_shift is { } shift) return shift.Handle(command);
        if (command.Kind != CommandKind.Talk) return false;
        // A button that does nothing looks broken.
        if (!command.Released)
        {
            const string isOff = "Your engineer is off. Switch him on on his page.";
            _ = _with.Race.AskAsync(_ => _with.Screen.Card = EngineerCard.Empty with { Text = isOff, Clock = _with.Race.Clock }, CancellationToken.None);
            _with.Tell(isOff);
            _with.Book.Say("YOU", "(pressed the talk button)", isOff);
        }
        return true;
    }

    /// <summary>A service that is still connected is told that it is over, because it counts the minutes. But nobody waits long for that.</summary>
    public void Dispose()
    {
        _past.Dispose();
        _writer.Dispose();
        End().Wait(TimeSpan.FromSeconds(2));
        _costs.Dispose();
        _logins.Dispose();
    }

    // ---- the settings page ----

    public TalkNow Talk => _shift is not { } shift ? new TalkNow() : new TalkNow(shift.State switch
    {
        LineState.Listening => TalkPhase.Listening, LineState.Thinking => TalkPhase.Thinking, LineState.Speaking => TalkPhase.Speaking, _ => TalkPhase.Silent,
    }, shift.Talk.Heard, shift.Talk.Answer, shift.Talk.Trouble);

    /// <summary>A service that fails is no reason: Windows speaks meanwhile.</summary>
    public string Mute => _speaker.Problem.Length > 0 ? _speaker.Problem : _shift?.VoiceFault is { } fault && _parts?.Mouth.Part is null or ILocalVoice ? fault.Message : "";

    public float Loudness => _microphone.Loudness;

    string? IEngineerDesk.Microphone => AudioDevice.InUse(_microphone.Devices, _settings.Engineer.Microphone) is { } used ? used.Name : _microphone.KnowsDevices ? "" : null;

    public Crew Crew => _parts is not { } parts ? new Crew("", "", "", "", "")
        : new Crew(NameOf(parts.Mouth.Part?.Provider), NameOf(parts.Listener),
            NameOf(parts.Quick.Part?.Provider), NameOf(parts.Deep.Part?.Provider), parts.Missing) { Brain = new BrainNow(parts.Deep.Part?.Provider ?? "", parts.Deep.Model, _meter.Mean.Seconds, _meter.Mean.Cents) };

    public IReadOnlyList<BrainModel> Models(string service, bool quick)
    {
        if (_services.Brain(service) is not { } brain) return [];
        // One free call, the first time the page wants to know.
        if (_services.IsReady(service) && _models.TryAdd(service, [])) _ = AskAsync();
        var first = brain.Recommended(quick);
        var found = _models.GetValueOrDefault(service) is { Count: > 0 } known ? known : [.. first.Union(brain.Recommended(!quick))];
        return [.. first.Where(found.Contains).Concat(found.Except(first)).Select(id =>
        {
            var traits = ModelTraits.Of(service, id);
            return new BrainModel(id, traits.Name, traits.Most, traits.StillUpTo, traits.FastTimes, traits.Hurries);
        })];

        async Task AskAsync()
        {
            try
            {
                _models[service] = await brain.ListModelsAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (AiException)
            {
                // Then he sees those the app knows. What is wrong with the key stands beside it.
            }
        }
    }

    public IReadOnlyList<(string Id, string Title)> Voices
    {
        get
        {
            var language = _settings.Engineer.Language;
            return _parts?.Mouth.Part is { } mouth ? [.. mouth.Voices.Where(voice => AiServices.Speaks(voice, language)).Select(voice => (voice.Name, voice.Title))] : [];
        }
    }

    public IReadOnlyList<(string Id, string Title)> Microphones => [.. _microphone.Devices.Select(device => (device.Id, device.Bluetooth ? $"{device.Name} (Bluetooth)" : device.Name))];

    public string MicrophoneNote => AudioDevice.InUse(_microphone.Devices, _settings.Engineer.Microphone) is { Bluetooth: true } ? "A Bluetooth headset: while you talk, the whole game sounds like a telephone. Better use another microphone." : "";

    public IReadOnlyList<(string Id, string Title)> Speakers => [.. _speaker.Devices.Select(device => (device.Id, device.Name))];

    public (decimal Session, decimal Month) Spent => (_costs.Session.Usd, _costs.Month.Usd);

    public void TryKey(string service)
    {
        if (_services.Brain(service) is { } brain) _ = _logins.TryAsync(service, brain);
    }

    public string KeyNote(string service) => _logins.NoteOf(service);

    public void SayHello() => _shift?.SayHello();

    /// <summary>Reads something out that another part of the app has for the driver, in his language. Not while he drives.</summary>
    public void Read(string text) => _shift?.Read(text);

    // ---- questions about a session that is over, window thread ----

    public string Missing => _shift is not { MayTalk: true } || _parts is not { } parts ? "Switch your engineer on, and you can ask him about any lap, stop or rival."
        : parts.Quick.Part is null && parts.Deep.Part is null ? "With a key for an AI you can ask him about any lap, stop or rival."
        : !MayThink(parts.Quick.Part) && !MayThink(parts.Deep.Part) ? "Your spending limit is reached, so he cannot answer questions now."
        : _with.Drives() ? "He answers when you are out of the car." : "";

    public IReadOnlyList<RaceAnswer> About(string session) => _answers.GetValueOrDefault(session) ?? [];

    public void Ask(SessionRecord session, string question)
    {
        if (Missing.Length > 0 || _setup is not { } setup) return;
        _answers.AddOrUpdate(session.Id, [new(question, "")], (_, known) => [.. known, new(question, "")]);
        _ = Task.Run(async () =>
        {
            string answer;
            try
            {
                answer = await _past.AskAsync(session, question, setup).ConfigureAwait(false);
            }
            catch (AiException error)
            {
                answer = error.Error.Message;
            }
            catch (OperationCanceledException)
            {
                answer = "No answer: you were driving, or it took too long.";
            }
            catch (Exception error)
            {
                Log.Error("question about a race", error);
                answer = "That did not work. The log says why.";
            }
            _answers.AddOrUpdate(session.Id, [], (_, known) => [.. known.SkipLast(1), new(question, answer)]);
        });
    }

    /// <summary>As the settings page calls them.</summary>
    private static string NameOf(string? provider) => provider switch
    {
        "openai" => "ChatGPT", "openai-plan" => "ChatGPT plan", "anthropic" => "Claude", "google" => "Gemini", "xai" => "Grok", "windows" => "Windows voice", LocalEars.Id => "This PC", _ => "",
    };
}
