using Wsr.Core.Doctor;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.App.Host;

/// <summary>What the engineer borrows from the app.</summary>
internal sealed record EngineerSurroundings
{
    public required IRaceAccess Race { get; init; }
    public required OverlayContext Screen { get; init; }
    public required IPitCommands Pits { get; init; }
    public required IWorker Worker { get; init; }
    /// <summary>The folder of this Windows user alone: for the notes the driver has spoken for himself, and for the sentences that cannot wait.</summary>
    public required string Folder { get; init; }
    /// <summary>Knows which setup is a bought one, plans tests and compares.</summary>
    public required SetupLab Lab { get; init; }
    public required ICarLibrary Cars { get; init; }
    /// <summary>The text of a car's manual, empty when there is none. On the worker.</summary>
    public required Func<CarOfManual, string> Manual { get; init; }
    /// <summary>The sessions that are over.</summary>
    public required IRaceArchive Races { get; init; }
    /// <summary>Any thread.</summary>
    public required Func<bool> Drives { get; init; }
    /// <summary>He speaks an answer for his chat, and the engineer keeps quiet. Any thread.</summary>
    public Func<bool> Dictates { get; init; } = static () => false;
    /// <summary>Changes the settings on the thread they belong to, and saves them.</summary>
    public required Action<Action<AppSettings>> Change { get; init; }
    /// <summary>For the other parts of the app. Any thread.</summary>
    public required Action<AppCommand> Send { get; init; }
    /// <summary>What the switch "Debug" keeps of him.</summary>
    public DebugBook Book { get; init; } = DebugBook.None;
    /// <summary>His page shows something else now. Any thread.</summary>
    public Action Shown { get; init; } = static () => { };
    /// <summary>For what he asks to be different in the program itself. Null = the engineer cannot do that.</summary>
    public IAppHands? Hands { get; init; }
    /// <summary>What he wants his engineer to know in every talk.</summary>
    public DriverBook Notes { get; init; } = new();
    /// <summary>What he looks for and knows, as the driver has it.</summary>
    public AiBook Handbook { get; init; } = new();
    /// <summary>For a driver who sits before no game and would see nothing on a card: one sentence, and a click on it opens his page. Any thread.</summary>
    public Action<string> Tell { get; init; } = static _ => { };
}

/// <summary>
/// Everything that lives while the engineer is switched on: the radio, the desk for the pit settings and the director, who
/// watches the race. When it ends, nothing of it is left: no line, no microphone, nobody on the race thread.
/// </summary>
internal sealed class EngineerShift : IAsyncDisposable
{
    private readonly EngineerSurroundings _with;
    private readonly Func<AppSettings> _settings;
    private readonly Action<string> _newSession;
    private readonly Radio _radio;
    private readonly PitDesk _pits;
    private readonly GarageDesk _garage;
    private readonly Director _director;
    private volatile bool _mayTalk, _ended;
    private ITextToSpeech? _mouth;

    // Only the race thread.
    private int _epoch = -1;
    private bool _isNamed;
    private EngineerCard? _said;
    private IReadOnlyList<string>? _proof;
    private PitProposal? _proposal;
    private GarageCard _beside = GarageCard.Empty;
    /// <summary>The settings for which the next two are true: he has a button to talk with, and one to say yes with.</summary>
    private AppSettings? _handsOf;
    private bool _canTap, _canAgree;

    /// <param name="newSession">Gets a name for every event that begins, always the same for the same one. On the race thread.</param>
    public EngineerShift(EngineerSurroundings with, ISpeaker speaker, IMicrophone microphone, RadioSetup setup, Func<AppSettings> settings, Action<string> newSession)
    {
        (_with, _settings, _newSession) = (with, settings, newSession);
        _garage = new GarageDesk(with.Lab, settings, with.Cars, with.Manual, with.Races);
        _radio = new Radio(speaker, microphone, with.Race, setup with { Knows = Knows }) { IsTaken = with.Dictates, Book = with.Book };
        _pits = new PitDesk(with.Pits, () => with.Race.Clock, () => _canAgree);
        _director = new Director(_radio, _pits, settings, _garage) { Notes = new VoiceNotes(Path.Combine(with.Folder, "notes"), with.Worker), Shelf = with.Lab.Shelf };
        _director.Calls.Book = with.Book;
        _radio.Direct = Answer;
        _radio.IsForHimself = () => _director.ListensForNote;
        _radio.Noted += (sound, rate) => OnRaceThread(_ => _director.KeepNote(sound, rate));
        _radio.Tapped += () => OnRaceThread(race =>
        {
            if (!_director.Handle(new AppCommand(CommandKind.Talk), race, tapped: true)) _with.Send(new AppCommand(CommandKind.Mark));
        });
        _radio.Changed += () =>
        {
            OnRaceThread(ShowCard);
            with.Shown();
        };
        _radio.ChangedOver += language => _with.Change(all => all.Engineer.Language = language);
        _pits.Changed += () => OnRaceThread(ShowCard);
        _director.SwitchedOff += kind => _with.Change(all =>
        {
            if (!all.Engineer.SilentKinds.Contains(kind)) all.Engineer.SilentKinds.Add(kind);
        });
        Tell(setup);
    }

    // private Knowledge Knows => (_with.Hands is { } hands ? _garage.Knows.With(hands) : _garage.Knows) with { Notes = () => _with.Notes.Lines };  // 261226-201731 CLA
    private Knowledge Knows => (_with.Hands is { } hands ? _garage.Knows.With(hands) : _garage.Knows) with { Notes = () => _with.Notes.Lines, Handbook = () => _with.Handbook.Text };  // 261226-201731 CLA

    public LineState State => _radio.State;

    /// <summary>The one he speaks now.</summary>
    public string LanguageNow => _radio.LanguageNow;

    /// <summary>What came of the last press of the talk button.</summary>
    public LastTalk Talk => _radio.Talk;

    /// <summary>Why the chosen voice does not work now. Null when it does.</summary>
    public AiError? VoiceFault => _radio.VoiceFault;
    public string BrainNote => _radio.BrainNote;

    /// <summary>See <see cref="Director.SaysUrgent"/>. On the race thread.</summary>
    public bool SaysUrgent => _director.SaysUrgent;

    /// <summary>What he has said and held back, for the page after the race. On the race thread.</summary>
    public IReadOnlyList<Core.Review.CallNote> Calls => _director.Calls.ForReview();

    /// <summary>The driver has read what there is to know about the rules of the games. Before that the engineer is there, but silent.</summary>
    public bool MayTalk
    {
        get => _mayTalk;
        set
        {
            if (value == _mayTalk) return;
            _mayTalk = value;
            _with.Race.Follow(value ? Watch : null);
            // He looks at the race before the first command can reach him. The hint on the card has done its work.
            if (value) OnRaceThread(race =>
            {
                _said = null;
                if (race.Live) Watch(race);
                else ShowCard(race);
            });
        }
    }

    /// <summary>Somebody else shall listen, think or speak.</summary>
    public void Use(RadioSetup setup)
    {
        _radio.Use(setup with { Knows = Knows });
        Tell(setup);
    }

    /// <summary>The text about a session is ready. Any thread.</summary>
    public void HasWritten() => OnRaceThread(_ => _garage.HasWritten());

    private void Tell(RadioSetup setup)
    {
        var parts = setup.Parts;
        Take(parts.Mouth.Part);
        var thinks = parts.Quick.Part is not null || parts.Deep.Part is not null;
        var hears = setup.Line is not null;
        OnRaceThread(_ => (_director.CanThink, _director.StaysHere, _director.Hears, _garage.Hears) = (thinks && hears, !thinks && (!setup.Speaks || setup.WindowsSpeaks), hears, hears));
    }

    /// <summary>Some mouths keep a line open for the next sentence. The one that is not needed any more hangs up.</summary>
    private void Take(ITextToSpeech? mouth)
    {
        (_mouth as IDisposable)?.Dispose();
        _mouth = mouth;
    }

    public void SayHello() => _radio.Hello();

    /// <summary>Never while he drives: whoever wants to be heard asks again.</summary>
    public void Read(string text)
    {
        if (_mayTalk && !_with.Drives()) _radio.Read(text);
    }

    /// <summary>What needs no brain. The director knows a race from its first frame on: before that there is nothing to tell, but he can be heard.</summary>
    private bool Answer(Heard heard, RaceState race)
    {
        if (_settings().Clip.On && ClipWords.Asks(heard.Said))
        {
            _with.Send(new AppCommand(CommandKind.SaveClip));
            _radio.Tell("radio.copy");
            return true;
        }
        if (_director.Handle(heard, race)) return true;
        if (race.Live || heard.Kind is not (HeardKind.Question or HeardKind.RadioCheck)) return false;
        _radio.Tell(heard.Kind == HeardKind.RadioCheck ? "radio.check" : "radio.no-game");
        return true;
    }

    /// <summary>Once per second: closes what nobody needs. Without a game nobody else looks after the card.</summary>
    public void Tick()
    {
        _radio.Tick();
        OnRaceThread(race =>
        {
            if (race.Live) return;
            (_radio.InCar, _radio.Busy) = (false, false);
            _pits.Watch(race);
            ShowCard(race);
        });
    }

    /// <summary>Any thread. True when it was for the engineer.</summary>
    public bool Handle(AppCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.Talk or CommandKind.QuickAsk or CommandKind.RepeatLast or CommandKind.QuietEngineer or CommandKind.ProveIt when !_mayTalk:
                if (!command.Released) Note("Please read the note on the Engineer page of the settings first.");
                return true;
            case CommandKind.Talk:
                if (command.Released) _radio.Up();
                else
                {
                    OnRaceThread(_director.BeginsToSpeak);
                    _radio.Down();
                }
                return true;
            case CommandKind.Dismiss:
                // What waits on the card for a yes or a no is meant first.
                OnRaceThread(race => _ = (_pits.State != PitDeskState.Waiting && _radio.TakeBack(race)) || _director.Handle(command, race));
                return true;
            case CommandKind.QuickAsk or CommandKind.RepeatLast or CommandKind.QuietEngineer or CommandKind.ProveIt or CommandKind.Confirm:
                OnRaceThread(race =>
                {
                    if (!_director.Handle(command, race) && command.Kind == CommandKind.QuickAsk) _radio.Tell(race.Live ? "radio.unknown" : "radio.no-game");
                });
                return true;
            // While he asks something about the plan for a test. All other presses are for the setup lab.
            case CommandKind.NextTestStep or CommandKind.BetterThanBefore or CommandKind.SameAsBefore or CommandKind.WorseThanBefore when _mayTalk && _garage.TakesButtons:
                OnRaceThread(race => _director.Handle(command, race));
                return true;
            case CommandKind.Mark:
                // The recorder and the chat want it too.
                if (_mayTalk) OnRaceThread(race => _director.Handle(command, race));
                return false;
            default: return false;
        }
    }

    /// <summary>He may not speak, so it is written where the driver looks: on the card, or without a game beside the clock.</summary>
    private void Note(string text)
    {
        var note = EngineerCard.Empty with { Text = text, Clock = _with.Race.Clock };
        OnRaceThread(_ => _with.Screen.Card = note);
        _with.Tell(text);
        _with.Book.Say("YOU", "(pressed a button for him)", text);
    }

    /// <summary>After this nothing is heard and nothing is open.</summary>
    public async ValueTask DisposeAsync()
    {
        MayTalk = false;
        _ended = true;
        _pits.Dispose();
        OnRaceThread(_ => (_with.Screen.Card, _with.Screen.Tap, _with.Screen.Pointed) = (EngineerCard.Empty, "", PointedCar.None));
        Take(null);
        await _radio.DisposeAsync().ConfigureAwait(false);
    }

    // ---- race thread ----

    /// <summary>After every frame. An ordinary one costs some comparisons and allocates nothing.</summary>
    private void Watch(RaceState race)
    {
        if (race.Epoch != _epoch)
        {
            (_epoch, _isNamed) = (race.Epoch, false);
            _radio.NewSession();
        }
        var settings = _settings();
        if (!ReferenceEquals(settings, _handsOf)) (_handsOf, _canTap, _canAgree) = (settings, settings.Buttons.Has(CommandKind.Talk), settings.Buttons.Has(CommandKind.Talk, CommandKind.Confirm));
        // Its texts come a moment later than its numbers.
        if (!_isNamed && race.Info.SessionId == race.Frame.SessionId)
        {
            _isNamed = true;
            _newSession(race.Info.EventKey is { Length: > 0 } key ? key : $"{race.Info.Sim} {race.Info.SessionId}");
        }
        // He has asked, so he hears the answer in a fast bend too. Only braking, sliding and hard steering come first: two thirds of a lap are "busy".
        var isHard = race.Track.Load >= 3 && settings.Engineer.SpeakPlace != SpeakPlace.Anywhere;
        (_radio.InCar, _radio.Busy) = (race is { Live: true, Frame.Player.Driving: true }, isHard);
        _pits.Watch(race);
        _director.Watch(race);
        // Whoever has no talk button would look in vain for what to tap.
        (_with.Screen.Tap, _with.Screen.Pointed) = (_canTap ? _director.Tap : "", _director.Pointed);
        ShowCard(race);
    }

    private void ShowCard(RaceState race)
    {
        var (said, proof, proposal, beside) = (_radio.Card, _director.Proof, _pits.State == PitDeskState.Waiting ? _pits.Proposal : null, _garage.Card);
        if (_ended || (ReferenceEquals(said, _said) && ReferenceEquals(proof, _proof) && ReferenceEquals(proposal, _proposal) && ReferenceEquals(beside, _beside))) return;
        (_said, _proof, _proposal, _beside) = (said, proof, proposal, beside);
        var look = _settings().Look;
        _with.Screen.Card = said with
        {
            Proof = proof, Proposal = proposal is null ? beside.Proposal : PitDesk.Describe(proposal.Order, race.Info.PlayerCar.TyreMarks, new Units(look.MetricUnits, look.Celsius)),
            Steps = beside.Steps, Title = beside.Title, Keys = beside.Keys, Passage = beside.Passage, ByVoice = proposal is { ByVoice: true }, InCar = beside.InCar,
        };
    }

    private void OnRaceThread(Action<RaceState> work) => _ = _with.Race.AskAsync(race =>
    {
        try
        {
            work(race);
        }
        catch (Exception error)
        {
            Log.Error("engineer on the race thread", error);
        }
        return true;
    }, CancellationToken.None);
}
