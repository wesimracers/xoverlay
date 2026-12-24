using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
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
    /// <summary>Knows which setup is a bought one. Null: every setup that is not a fixed one counts as bought.</summary>
    public ISetupShelf? Shelf { get; init; }
    /// <summary>Changes the settings on the thread they belong to, and saves them.</summary>
    public required Action<Action<AppSettings>> Change { get; init; }
    /// <summary>For the other parts of the app. Any thread.</summary>
    public required Action<AppCommand> Send { get; init; }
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
    private readonly Director _director;
    private volatile bool _mayTalk, _ended;
    private ITextToSpeech? _mouth;

    // Only the race thread.
    private int _epoch = -1;
    private bool _isNamed;
    private EngineerCard? _said;
    private IReadOnlyList<string>? _proof;
    private PitProposal? _proposal;

    /// <param name="newSession">Gets a name for every event that begins, always the same for the same one. On the race thread.</param>
    public EngineerShift(EngineerSurroundings with, ISpeaker speaker, IMicrophone microphone, RadioSetup setup, Func<AppSettings> settings, Action<string> newSession)
    {
        (_with, _settings, _newSession) = (with, settings, newSession);
        _radio = new Radio(speaker, microphone, with.Race, setup);
        _pits = new PitDesk(with.Pits, () => with.Race.Clock);
        _director = new Director(_radio, _pits, settings) { Notes = new VoiceNotes(Path.Combine(with.Folder, "notes"), with.Worker), Shelf = with.Shelf };
        _radio.Direct = Answer;
        _radio.IsForHimself = () => _director.ListensForNote;
        _radio.Noted += (sound, rate) => OnRaceThread(_ => _director.KeepNote(sound, rate));
        _radio.Tapped += () => OnRaceThread(race =>
        {
            if (!_director.Handle(new AppCommand(CommandKind.Talk), race, tapped: true)) _with.Send(new AppCommand(CommandKind.Mark));
        });
        _radio.Changed += () => OnRaceThread(ShowCard);
        _pits.Changed += () => OnRaceThread(ShowCard);
        _director.SwitchedOff += kind => _with.Change(all =>
        {
            if (!all.Engineer.SilentKinds.Contains(kind)) all.Engineer.SilentKinds.Add(kind);
        });
        Tell(setup);
    }

    public LineState State => _radio.State;

    /// <summary>Why the chosen voice does not work now. Null when it does.</summary>
    public AiError? VoiceFault => _radio.VoiceFault;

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
        _radio.Use(setup);
        Tell(setup);
    }

    private void Tell(RadioSetup setup)
    {
        var parts = setup.Parts;
        Take(parts.Mouth.Part);
        var thinks = parts.Quick.Part is not null || parts.Deep.Part is not null;
        OnRaceThread(_ => (_director.CanThink, _director.StaysHere) = (thinks && setup.Line is not null, !thinks && (!setup.Speaks || setup.WindowsSpeaks)));
    }

    /// <summary>Some mouths keep a line open for the next sentence. The one that is not needed any more hangs up.</summary>
    private void Take(ITextToSpeech? mouth)
    {
        (_mouth as IDisposable)?.Dispose();
        _mouth = mouth;
    }

    public void SayHello() => _radio.Hello();

    /// <summary>What needs no brain. The director knows a race from its first frame on: before that there is nothing to tell, but he can be heard.</summary>
    private bool Answer(Heard heard, RaceState race)
    {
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
                var note = EngineerCard.Empty with { Text = "Please read the note on the Engineer page of the settings first.", Clock = _with.Race.Clock };
                if (!command.Released) OnRaceThread(_ => _with.Screen.Card = note);
                return true;
            case CommandKind.Talk:
                if (command.Released) _radio.Up();
                else _radio.Down();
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
            case CommandKind.Mark:
                // The recorder and the chat want it too.
                if (_mayTalk) OnRaceThread(race => _director.Handle(command, race));
                return false;
            default: return false;
        }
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
    private static void Timed(string what, Action work)
    {
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        work();
        if (System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds is > 0.8 and var took) Log.Info($"  slow engineer {what}: {took:0.00} ms");
    }

    private void Watch(RaceState race) => Timed("all", () => Watch2(race));

    private void Watch2(RaceState race)
    {
        if (race.Epoch != _epoch)
        {
            (_epoch, _isNamed) = (race.Epoch, false);
            Timed("radio", _radio.NewSession);
        }
        // Its texts come a moment later than its numbers.
        if (!_isNamed && race.Info.SessionId == race.Frame.SessionId)
        {
            _isNamed = true;
            Timed("costs", () => _newSession(race.Info.EventKey is { Length: > 0 } key ? key : $"{race.Info.Sim} {race.Info.SessionId}"));
        }
        // He has asked, so he hears the answer in a fast bend too. Only braking, sliding and hard steering come first: two thirds of a lap are "busy".
        var isHard = race.Track.Load >= 3 && _settings().Engineer.SpeakPlace != SpeakPlace.Anywhere;
        (_radio.InCar, _radio.Busy) = (race is { Live: true, Frame.Player.Driving: true }, isHard);
        Timed("pits", () => _pits.Watch(race));
        Timed("director", () => _director.Watch(race));
        (_with.Screen.Tap, _with.Screen.Pointed) = (_director.Tap, _director.Pointed);
        ShowCard(race);
    }

    private void ShowCard(RaceState race)
    {
        var (said, proof, proposal) = (_radio.Card, _director.Proof, _pits.State == PitDeskState.Waiting ? _pits.Proposal : null);
        if (_ended || (ReferenceEquals(said, _said) && ReferenceEquals(proof, _proof) && ReferenceEquals(proposal, _proposal))) return;
        (_said, _proof, _proposal) = (said, proof, proposal);
        var look = _settings().Look;
        _with.Screen.Card = said with { Proof = proof, Proposal = proposal is null ? "" : PitDesk.Describe(proposal.Order, race.Info.PlayerCar.TyreMarks, new Units(look.MetricUnits, look.Celsius)) };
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
