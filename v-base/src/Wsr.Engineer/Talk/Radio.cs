using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>The last talk over the talk button, for whoever wants to see whether it works.</summary>
/// <param name="Heard">What was understood of the driver. Empty = nothing yet.</param>
/// <param name="Answer">What came back, as it stands on the card.</param>
/// <param name="Trouble">What keeps him from hearing, and what to do about it.</param>
public sealed record LastTalk(string Heard, string Answer, string Trouble)
{
    public static readonly LastTalk None = new("", "", "");
}

/// <summary>
/// The radio between the driver and his engineer: the talk button, what was understood, the answer, and every word that is said.
/// All of it happens on one loop, one step after the other. So there is never more than one voice, a press of the button is
/// always the last word, and it is known what was really heard. Everybody else only posts something here and goes on.
/// <para>Radio.Button.cs listens, Radio.Answer.cs finds the answer, Radio.Voice.cs speaks.</para>
/// </summary>
public sealed partial class Radio : IVoiceLine, IAsyncDisposable
{
    /// <summary>In seconds: a line that costs money while it is open stays so long after the last word, because the next question often comes at once.</summary>
    private const double KeepLine = 10, KeepLineAfterDriving = 600;
    /// <summary>Who stays connected does not knock at a closed door every second.</summary>
    private const double PauseAfterLoss = 30;

    private readonly ISpeaker _speaker;
    private readonly IMicrophone _microphone;
    private readonly IRaceAccess _race;
    private readonly TimeProvider _clock;
    private readonly SynchronizationContext _loop;
    private readonly long _born;
    private readonly CancellationTokenSource _gone = new();
    /// <summary>He is switched off. True at once, while whoever waited for something still gets his turn: nobody may begin to speak then.</summary>
    private volatile bool _isOver;

    // For everybody.
    private volatile bool _busy, _inCar;
    private volatile LineState _state;
    private volatile Spoken? _last;
    private volatile EngineerCard _card = EngineerCard.Empty;
    private volatile LastTalk _talk = LastTalk.None;
    /// <summary>Calls that were handed in and are not over yet.</summary>
    private int _asked;

    // From here on only the loop.
    private RadioSetup _setup;
    private volatile Language _language;
    private SpeakingTime _time;
    private Phrases _phrases;
    private Clips _clips;
    private Thinker _thinker;
    private Story _story = new();
    private bool _shortening, _hasChangedOver;
    /// <summary>What he is after this answer: the driver has asked for the change himself, and waits for the word that it is done.</summary>
    private RadioSetup? _next;
    private double _quietSince, _droveAt = double.NegativeInfinity, _lineLostAt = double.NegativeInfinity;

    public Radio(ISpeaker speaker, IMicrophone microphone, IRaceAccess race, RadioSetup setup, TimeProvider? clock = null, SynchronizationContext? loop = null)
    {
        (_speaker, _microphone, _race, _clock, _loop) = (speaker, microphone, race, clock ?? TimeProvider.System, loop ?? new OneByOne());
        _born = _clock.GetTimestamp();
        (_setup, _language, _time, _phrases, _clips, _thinker) = Prepare(setup);
    }

    /// <summary>Answers what needs no brain, <see cref="Director.Handle(Heard, RaceState)"/>. On the race thread.</summary>
    public Func<Heard, RaceState, bool> Direct { get; set; } = static (_, _) => false;

    /// <summary>What the driver says next is a note for himself: nobody listens but the recorder.</summary>
    public Func<bool> IsForHimself { get; set; } = static () => false;

    /// <summary>The note he has spoken, with its sample rate.</summary>
    public event Action<ReadOnlyMemory<byte>, int>? Noted;

    /// <summary>The language he speaks, "pt-BR". Any thread.</summary>
    public string LanguageNow => _language.Code();

    /// <summary>The driver has spoken another one of his languages, and he goes on in it: his settings shall know. When he is silent again, on the loop.</summary>
    public event Action<string>? ChangedOver;

    /// <summary>The talk button was only touched.</summary>
    public event Action? Tapped;

    /// <summary>There is something new on the card. On the loop.</summary>
    public event Action? Changed;

    /// <summary>The driver brakes or turns hard: an answer waits a moment before it begins. Any thread.</summary>
    public bool Busy { get => _busy; set => _busy = value; }

    /// <summary>The driver is in the car. Any thread.</summary>
    public bool InCar { get => _inCar; set => _inCar = value; }

    /// <summary>The driver speaks to somebody else, to his chat: the microphone would hear both. Then it is as if he spoke to the engineer. Any thread.</summary>
    public Func<bool> IsTaken { get; set; } = static () => false;

    public LineState State => IsTaken() ? LineState.Listening : _state != LineState.Silent ? _state : Volatile.Read(ref _asked) > 0 ? LineState.Speaking : LineState.Silent;

    public Spoken? Last => _last;

    /// <summary>What was understood, what he says, or what keeps him from it.</summary>
    public EngineerCard Card => _card;

    /// <summary>What came of the last press of the talk button.</summary>
    public LastTalk Talk => _talk;

    /// <summary>Why the chosen voice does not work now. Null when it does.</summary>
    public AiError? VoiceFault { get; private set; }

    /// <summary>Somebody else shall listen, think or speak, or in another way. Whatever he is doing ends.</summary>
    public void Use(RadioSetup setup) => Post(() =>
    {
        if (_question is { IsChange: true } && !setup.Rules.Forbids(_setup.Rules)) _next = setup;
        else Become(setup);
    });

    private void TakeNext()
    {
        if (_next is not { } next || _question is not null) return;
        // His answer stays on the page.
        var talk = _talk;
        Become(next);
        _talk = talk;
    }

    private void Become(RadioSetup setup)
    {
        _next = null;
        Quieten();
        // The story goes along with every question, so what must not leave any more must not be in it.
        if (setup.Rules.Forbids(_setup.Rules)) _story = new Story();
        (_setup, _language, _time, _phrases, _clips, _thinker) = Prepare(setup);
        (_moment, _lineLostAt) = (null, double.NegativeInfinity);
        // What was missing may be there now.
        _talk = LastTalk.None;
        Settle();
    }

    /// <summary>Another practice or race: he starts with a fresh story.</summary>
    public void NewSession() => Post(() =>
    {
        _story = new Story();
        if (_link is not null) _link.EndsSoon = true;
    });

    /// <summary>Once per second: closes what costs money and nobody needs.</summary>
    public void Tick() => Post(() =>
    {
        if (_inCar) _droveAt = Now;
        if (_inCar && _clips.WantsStock) Go(StockAsync);
        if (_state != LineState.Silent) return;
        if (_hasChangedOver && _promised is null)
        {
            _hasChangedOver = false;
            ChangedOver?.Invoke(_language.Code());
        }
        // A line of ears and mouth opens nothing by itself, so it may always be there.
        var stays = _setup is { Speaks: true, Line.Traits.BillsWhileOpen: false } || (_setup.Settings.StayConnected && _setup.MaySpend() && Now - _droveAt < KeepLineAfterDriving);
        if (_link is { } link && (link.EndsSoon || (!stays && Now - _quietSince > KeepLine))) CloseLine();
        else if (_link is null && stays && Now - _lineLostAt > PauseAfterLoss && _setup.Line is { } voice) Go(async () =>
        {
            var names = await _race.AskAsync(Names, _gone.Token);
            if (_link is null && _setup.Line == voice) OpenLine(voice, names);
        });
        if (_story.IsLong && !_shortening) Go(ShortenAsync);
    });

    /// <summary>Silent at once, nothing left open. What a service still has to be told is told in the background.</summary>
    public async ValueTask DisposeAsync()
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _loop.Post(_ =>
        {
            _isOver = true;
            Quieten();
            _gone.CancelSoon();
            ended.TrySetResult();
        }, null);
        await ended.Task;
        await _closing;
    }

    private double Now => _clock.GetElapsedTime(_born).TotalSeconds;

    private (RadioSetup, Language, SpeakingTime, Phrases, Clips, Thinker) Prepare(RadioSetup setup)
    {
        var language = Languages.Parse(setup.Settings.Language);
        var time = new SpeakingTime(language);
        var phrases = new Phrases(language, setup.Settings.Character, time);
        return (setup, language, time, phrases, new Clips(setup, time, _clock), new Thinker(setup, _race, (heard, race) => Direct(heard, race), time, _clock));
    }

    private void Post(Action work) => _loop.Post(_ =>
    {
        if (!_isOver) work();
    }, null);

    /// <summary>Starts something that goes on by itself. A fault in it ends there, and not in the app.</summary>
    private static async void Go(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Log.Error("engineer", error);
        }
    }

    private Task Wait(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds), _clock, _gone.Token);

    /// <summary>The end of everything that is going on.</summary>
    private void Quieten()
    {
        if (_press is { } press) End(press);
        Interrupt();
        GiveUp();
        _prepared?.Stop.CancelSoon();
        _prepared = null;
        _stocking.CancelSoon();
        _stocking = new();
        CloseLine();
    }

    /// <summary>What he is doing now follows from what there is. Called after every change of that.</summary>
    private void Settle()
    {
        var state = _press is not null ? LineState.Listening : _onAir is not null ? LineState.Speaking : _question is not null ? LineState.Thinking : LineState.Silent;
        if (state == LineState.Silent && _state != LineState.Silent) _quietSince = Now;
        _state = state;
        VoiceFault = _clips.Fault;
        // Without ears nobody listens, and the panel must not say so.
        Renew(_card with { Listening = state == LineState.Listening && (_press!.IsNote || _setup.Line is not null), Thinking = state == LineState.Thinking });
    }

    /// <param name="who">Empty = a note of the app.</param>
    /// <param name="changed">What has changed in the program, behind his words.</param>
    private void Show(string text, string who, string changed = "") =>
        Renew(_card with { Text = (who == Engineer ? CardText.Of(text, _language) : text) + (changed.Length > 0 ? $" ({changed})" : ""), Speaker = who, Clock = _race.Clock });

    private void Renew(EngineerCard card)
    {
        if (card == _card) return;
        _card = card;
        Changed?.Invoke();
    }

    private async Task ShortenAsync()
    {
        _shortening = true;
        try
        {
            var story = _story;
            var summary = await _thinker.SummariseAsync(story, _gone.Token);
            // Not in the middle of an answer: it would go into the old one.
            if (_story == story && _question is null) _story = story.Shortened(summary);
        }
        finally
        {
            _shortening = false;
        }
    }
}
