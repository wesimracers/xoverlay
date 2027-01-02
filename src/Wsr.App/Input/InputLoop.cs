using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Input;

/// <summary>What the input thread tells the rest of the app, on its own thread.</summary>
internal interface IInputHost
{
    void Do(AppCommand command);

    /// <summary><see cref="InputLoop.State"/> is new.</summary>
    void Changed();

    /// <summary>A button switched to this profile.</summary>
    void ProfileChosen(string name);

    /// <summary>A known controller was found in another place or for the first time.</summary>
    void Learned(string id, FoundDevice device);

    /// <summary>What a button could not do, in a sentence for the driver. Empty = the last one worked. From any thread.</summary>
    void Say(string problem);
}

/// <param name="HotKeys">Combinations of <paramref name="Plan"/> to reserve at Windows at this moment.</param>
/// <param name="Barrier">Why keys do not reach the game <paramref name="Program"/>.</param>
/// <param name="HooksRefused">Windows did not let us listen to keyboard or mouse.</param>
/// <param name="Refused">Names of the driver's controllers that Windows did not let us listen to.</param>
internal sealed record InputState(ButtonsNow Now, ButtonPlan Plan, IReadOnlyList<InputId> HotKeys, KeyBarrier Barrier, string Program, bool HooksRefused, IReadOnlyList<string> Refused);

/// <summary>
/// The input thread. It sleeps until a key, a mouse button or a controller has news, asks the engine what to do and does
/// it. Without news it does not wake up at all. Exists only while there is something to listen to.
/// </summary>
internal sealed unsafe class InputLoop : IDisposable
{
    public const double WatchSeconds = 3;
    private const double ListenSeconds = 15, GlowSeconds = 0.3, MouseCheckSeconds = 5, FrontSettlesSeconds = 0.25;
    private const int MostHandles = 62, ErrorsBeforeEnd = 20, WheelNotch = 120;
    private const byte All = ButtonPlan.Tell | ButtonPlan.Block;
    private static readonly byte[] NoKey = new byte[256 * 16], EveryKey = [.. NoKey.Select(_ => All)], EveryButtonButLeft = [0, All, All, All, All, All, All, All, All];
    // Windows calls a static function, always on the input thread.
    private static bool _frontChanged, _desktopChanged;

    /// <summary>Everything that decides which hooks and controllers are needed.</summary>
    private readonly record struct Needs(ButtonPlan Plan, int Layer, bool MayType, InputListener? Listener, bool Watching, bool Refused);

    private readonly IInputHost _host;
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly nint _wake = InputApi.CreateEvent(0, manual: 0, set: 0, 0), _timer;
    private readonly ContactFilter _contacts;
    private readonly ButtonEngine _engine;
    private readonly ProfileChooser _chooser = new();
    private readonly KeySender _sender = new();
    private readonly HookWitness _witness = new();
    private readonly FrontWatch _front;
    private readonly List<HookEvent> _watched = [];
    private readonly Dictionary<InputId, double> _lit = [];
    private Controllers _controllers = null!;
    private RawInput _raw = null!;
    private HookThread? _hooks;
    private ButtonSettings _settings = new();
    private HashSet<string> _used = [];
    private Situation _race = Situation.None;
    private Needs _needs = new(ButtonPlan.Empty, 0, true, null, false, false);
    private InputListener? _listener;
    private Action<string, FoundDevice?>? _heard;
    private InputId? _last;
    private InputId _turning;
    private int _turned, _mouseMoves;
    private nint _frontWindow;
    private double _now, _listenUntil, _watchUntil, _mouseCheckAt, _frontAgainAt, _timerAt;
    private Point32 _cursor;
    private List<ControllerNow> _shown = [];
    private bool _keysHooked, _mouseHooked, _hooksLeave, _lookAgain = true, _news, _lostSight;
    private volatile InputState? _state;
    private volatile bool _stop, _failed;

    /// <param name="games">Program names without ".exe". Sim.None for games that this app knows only by name.</param>
    /// <param name="race">See <see cref="Follow"/>.</param>
    public InputLoop(IInputHost host, IReadOnlyDictionary<string, Sim> games, ButtonSettings settings, Situation race)
    {
        const uint highResolution = 2, allRights = 0x1F0003;
        (_host, _front, _contacts) = (host, new FrontWatch(games), new ContactFilter(Act));
        _engine = new ButtonEngine(_contacts.IsKnob);
        _posts.Enqueue(() =>
        {
            Take(settings, onlyProfile: false);
            Meet(race);
            _sender.LiftGhosts(PlansOf(settings).SelectMany(plan => plan.SentKeys));
        });
        _timer = InputApi.CreateTimer(0, 0, highResolution, allRights);
        if (_timer == 0) _timer = InputApi.CreateTimer(0, 0, 0, allRights);
        _thread = new Thread(Run) { Name = "input", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Null until the thread has looked around for the first time.</summary>
    public InputState? State => _state;

    /// <summary>The thread has given up after repeated errors.</summary>
    public bool Failed => _failed;

    private static double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private bool Watching => _now < _watchUntil;

    // ---- wishes from other threads ----

    /// <param name="onlyProfile">Nothing but <see cref="ButtonSettings.ActiveProfile"/> is new: what is held stays held.</param>
    public void Use(ButtonSettings settings, bool onlyProfile) => Post(() => Take(settings, onlyProfile));

    /// <summary>Other programs count as games from now on.</summary>
    public void Know(IReadOnlyDictionary<string, Sim> games) => Post(() =>
    {
        _front.Know(games);
        Meet(_race);
    });

    public void ChooseProfile(string name) => Post(() =>
    {
        _chooser.ChooseByHand(_settings, name);
        Choose(changed: false);
    });

    /// <summary>Session and car, from the race thread.</summary>
    public void Follow(Situation race) => Post(() => Meet(race));

    public void HotKey(InputId key, bool down) => Post(() =>
    {
        // Windows does not tell a hand from this app. A key that answers itself would never stop.
        if (!down || !_sender.Holds(key.Plain.Code)) Move(key, down);
    });

    /// <summary>The page is visible: listen to everything for a few seconds.</summary>
    public void Watch() => Post(() => _watchUntil = _now + WatchSeconds);

    /// <param name="heard">Gets the answer, empty when nothing came, and the controller it came from. Called on the input thread.</param>
    public void Listen(ListenFor what, Action<string, FoundDevice?> heard) => Post(() =>
    {
        _engine.LetGo(_ => true, _now);
        (_listener, _heard, _listenUntil, _news) = (new InputListener(what), heard, _now + ListenSeconds, true);
    });

    public void StopListening() => Post(() => Answer(null));

    private void Post(Action action)
    {
        _posts.Enqueue(action);
        InputApi.SetEvent(_wake);
    }

    // ---- the thread ----

    private void Run()
    {
        const uint frontWindow = 3, desktopSwitch = 0x20;
        (_controllers, _raw) = (new Controllers(ButtonMoved), new RawInput());
        _controllers.Moved += ControllerMoved;
        var (front, desktop) = (InputApi.SetWinEventHook(frontWindow, frontWindow, 0, &Notice, 0, 0, 0), InputApi.SetWinEventHook(desktopSwitch, desktopSwitch, 0, &Notice, 0, 0, 0));
        (_frontChanged, _desktopChanged) = (true, false);
        for (var errors = 0; !_stop && !_failed;)
        {
            try
            {
                Step();
                Wait();
                errors = 0;
            }
            catch (Exception error)
            {
                Log.Error("input", error);
                _failed = ++errors == ErrorsBeforeEnd;
            }
        }
        if (_failed) _host.Changed();
        _engine.KeysUp(Clock);
        _engine.LetGo(_ => true, Clock);
        CarryOut();
        _sender.AllUp();
        _hooks?.Dispose();
        InputApi.UnhookWinEvent(front);
        InputApi.UnhookWinEvent(desktop);
        _raw.Dispose();
        _controllers.Dispose();
        _front.Dispose();
    }

    private void Wait()
    {
        const int timer = 1, game = 2;
        var handles = stackalloc nint[MostHandles];
        (handles[0], handles[timer], handles[game]) = (_wake, _timer, _front.GameEnd);
        var count = _controllers.AddEvents(handles, _front.GameEnd == 0 ? game : game + 1, MostHandles, _now);
        SetTimer(NextDue());
        var woken = User32.MsgWaitForMultipleObjectsEx((uint)count, handles, uint.MaxValue, User32.QS_ALLINPUT, User32.MWMO_INPUTAVAILABLE);
        if (woken == uint.MaxValue) throw new InvalidOperationException($"waiting failed: {Marshal.GetLastPInvokeError()}");
        if (woken == timer) _timerAt = 0;
        if (woken != game || _front.GameEnd == 0) return;
        _front.Forget();
        _frontChanged = true;
    }

    private void SetTimer(double due)
    {
        const double never = 86400;
        if (due == _timerAt) return;
        _timerAt = due;
        var inHundredNanoseconds = -(long)(Math.Clamp(due - Clock, 0, never) * 1e7);
        InputApi.SetWaitableTimer(_timer, inHundredNanoseconds, 0, 0, 0, 0);
    }

    private double NextDue()
    {
        var due = Math.Min(Math.Min(_engine.NextDue, _contacts.NextDue), _controllers.NextDue(_now));
        if (_listener is not null) due = Math.Min(due, _listenUntil);
        if (_needs.Watching) due = Math.Min(due, _watchUntil);
        foreach (var until in _lit.Values) due = Math.Min(due, until);
        if (_mouseHooked) due = Math.Min(due, _mouseCheckAt);
        if (_frontAgainAt > _now) due = Math.Min(due, _frontAgainAt);
        return _sender.Owes ? Math.Min(due, _now + 1) : due;
    }

    private void Step()
    {
        _now = Clock;
        ReadMessages();
        // Windows tells when another window comes to the front, but a button can be faster than this notice.
        if (_frontChanged || User32.GetForegroundWindow() != _frontWindow) LookAtFront();
        while (_posts.TryDequeue(out var action)) action();
        ReadHooks();
        foreach (var happened in _watched) TakeWatched(happened);
        // Only now: what was pressed before must be let go too.
        if (_lostSight) LetKeyboardGo();
        if (_desktopChanged) AfterDesktopChange();
        _controllers.Step(_now);
        _contacts.Tick(_now);
        if (_now >= _engine.NextDue) _engine.Tick(_now);
        if (_listener is not null && (_now >= _listenUntil || !Watching)) Answer("");
        if (_mouseHooked && _now >= _mouseCheckAt) CheckMouseHook();
        if (_sender.Owes) _sender.PayDebts();
        CarryOut();
        FadeLights();
        Adapt();
        if (_news) Publish();
    }

    private void ReadHooks()
    {
        while (_hooks is { } hooks)
        {
            var any = hooks.TryRead(out var happened, out var lost);
            if (lost) _engine.LetGo(input => input.Kind != InputKind.Controller, _now);
            if (!any) return;
            if (!HookIsDeaf || happened.Input.Kind != InputKind.Key) Take(happened);
        }
    }

    /// <summary>
    /// Windows does not ask a program's own hook about keys for its own window while that program listens to raw input too.
    /// Then raw input tells about them alone. It cannot keep a key from the window, so it is off while the page asks for a key.
    /// </summary>
    private bool HookIsDeaf => _front.IsOurs && _raw.HearsKeys;

    private void ReadMessages()
    {
        _watched.Clear();
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE))
        {
            RawInput.Read(message, _watched);
            User32.DispatchMessage(message);
        }
    }

    [UnmanagedCallersOnly]
    private static void Notice(nint hook, uint kind, nint window, int part, int child, uint thread, uint time)
    {
        const uint frontWindow = 3;
        if (kind == frontWindow) _frontChanged = true;
        else _desktopChanged = true;
    }

    // ---- what happened ----

    /// <summary>Raw input tells about every key on the PC, a hook only about those that mean something.</summary>
    private void TakeWatched(in HookEvent happened)
    {
        var input = happened.Input;
        var isKey = input.Kind == InputKind.Key;
        if (isKey && _keysHooked && !_front.IsOurs)
        {
            if (happened.Down) CheckKeyHook();
            Light(input, happened.Down);
            return;
        }
        var answers = isKey ? _needs.Plan.KeyAnswers(_needs.Layer, _needs.MayType) : _needs.Plan.MouseAnswers(_needs.Layer, _needs.MayType);
        var place = isKey ? (input.Plain.Code * 16) + (int)input.Mods : input.Code;
        if (!happened.Down || (answers is not null && (answers[place] & ButtonPlan.Tell) != 0)) Take(happened);
        else Light(input, true);
    }

    private void Take(in HookEvent happened)
    {
        var input = happened.Input;
        if (!input.IsNotch)
        {
            Move(input, happened.Down);
            return;
        }
        // Finer wheels report parts of a notch. Turning back starts over.
        if (_turning != input) (_turning, _turned) = (input, 0);
        for (_turned += happened.Wheel; _turned >= WheelNotch; _turned -= WheelNotch)
        {
            Act(input, true);
            Act(input, false);
        }
    }

    private void ButtonMoved(Controller controller, int code, InputChange change)
    {
        var input = new InputId(InputKind.Controller, code, controller.Id);
        if (change is InputChange.WasDown or InputChange.Unclear) _contacts.WasDown(input, change == InputChange.Unclear ? _now : double.NegativeInfinity);
        if (change == InputChange.WasDown) _engine.WasDown(input, _now);
        else if (change == InputChange.Unclear) _engine.MayBeDown(input, _now);
        else Move(input, change == InputChange.Down);
    }

    /// <summary>What the contact of a button does.</summary>
    private void Move(InputId input, bool down)
    {
        if (down) _contacts.Press(input, _now);
        else _contacts.Release(input, _now);
    }

    /// <summary>What the finger does.</summary>
    private void Act(InputId input, bool down)
    {
        Light(input, down);
        if (_listener is not null && down) _engine.Ignore(input, _now);
        else if (down) _engine.Press(input, _now);
        else _engine.Release(input, _now);
        if (_listener is not { } asking) return;
        asking.Hear(input, down);
        _news = true;
        if (asking.Answer.Length > 0) Answer(asking.Answer);
    }

    /// <param name="answer">Null = nobody waits for it any more.</param>
    private void Answer(string? answer)
    {
        if (_heard is not { } heard) return;
        (_listener, _heard, _news) = (null, null, true);
        if (answer is not null) heard(answer, InputId.TryParse(answer, out var input) ? _controllers.Present.FirstOrDefault(controller => controller.Id == input.Device)?.Info : null);
    }

    private void Light(InputId input, bool down)
    {
        if (!Watching) return;
        _lit[input.Plain] = down ? double.PositiveInfinity : _now + GlowSeconds;
        // With the left mouse button the driver uses the page that shows this.
        if (down && input != InputId.Mouse(MouseButton.Left)) _last = input;
        _news = true;
    }

    private void FadeLights()
    {
        if (_lit.Count == 0) return;
        foreach (var (input, until) in _lit.ToArray())
        {
            if (_now < until && Watching) continue;
            _lit.Remove(input);
            _news = true;
        }
    }

    // ---- what to do ----

    private void CarryOut()
    {
        while (_engine.Outputs.TryDequeue(out var output))
        {
            switch (output.Kind)
            {
                case OutputKind.Key: _sender.Press(output.Code, output.Down); break;
                case OutputKind.Lift: _sender.Lift((KeyMods)output.Code); break;
                case OutputKind.Wheel: _sender.Scroll((MouseButton)output.Code); break;
                // case OutputKind.Text: _sender.Type(output.Action!.Text); break;  // 261226-140050 CLA
                case OutputKind.Text when !output.Action!.Asks: _sender.Type(output.Action.Text); break;  // 261226-140050 CLA
                // case OutputKind.Launch: Launcher.Start(output.Action!, _host.Say); break;  // 261226-121615 CLA
                case OutputKind.Launch when !output.Action!.Asks: Launcher.Start(output.Action, _host.Say); break;  // 261226-121615 CLA
                case OutputKind.Command: _host.Do(output.Command); break;
                case OutputKind.Profile:
                    if (_chooser.ChooseByHand(_settings, output.Action!.Profile) is { } profile) _host.ProfileChosen(profile.Name);
                    Choose(changed: false);
                    break;
            }
        }
    }

    // ---- settings, profile, game in front ----

    private void Take(ButtonSettings settings, bool onlyProfile)
    {
        _settings = settings;
        if (onlyProfile)
        {
            Choose(changed: false);
            return;
        }
        _used = [.. PlansOf(settings).SelectMany(plan => plan.Devices)];
        NameControllers();
        Choose(changed: true);
    }

    private static IEnumerable<ButtonPlan> PlansOf(ButtonSettings settings) => (settings.On ? settings.Profiles : []).Select(profile => new ButtonPlan(settings, profile)).Append(new ButtonPlan(settings, null));

    /// <param name="changed">The settings are new, so a new plan is needed even for the same profile.</param>
    private void Choose(bool changed)
    {
        var profile = _settings.On ? _chooser.Choose(_settings) : null;
        if (changed || profile?.Name != _engine.Plan.Profile?.Name) _engine.Use(new ButtonPlan(_settings, profile), _now);
        // Not into this app: a button that means Enter would press whatever was clicked last on the page.
        _engine.AllowTyping(!_front.IsOurs && (!_engine.Plan.NeedsGame || (_front.Front != Sim.None && (profile!.When.Game == Sim.None || profile.When.Game == _front.Front))), _now);
        _news = true;
    }

    private void Meet(Situation race)
    {
        _race = race;
        if (_front.Game == Sim.None && race.Game != Sim.None) _front.Find(race.Game);
        LookAtFront();
    }

    private void LookAtFront()
    {
        // The notice may come while Windows is still changing over. Then the second look finds the right window.
        if (_frontChanged) _frontAgainAt = _now + FrontSettlesSeconds;
        (_frontChanged, _frontWindow) = (false, User32.GetForegroundWindow());
        var wasOurs = _front.IsOurs;
        _front.Look(_frontWindow);
        // The hook has not seen them go down, so it would not tell that they come up.
        if (wasOurs && !_front.IsOurs) _engine.LetGo(input => input.Kind == InputKind.Key, _now);
        _chooser.Situation = _front.Game == Sim.None ? Situation.None : _race.Game == _front.Game ? _race : new Situation(_front.Game);
        _lostSight |= _front.Blind;
        Choose(changed: false);
    }

    /// <summary>Lock screen, administrator question, Ctrl+Alt+Del, and the way back from them.</summary>
    private void AfterDesktopChange()
    {
        _desktopChanged = false;
        LetKeyboardGo();
        CarryOut();
        _sender.PayDebts();
        Answer("");
    }

    /// <summary>From here on releases of keyboard and mouse may never reach us. Controllers are not affected, only the keys they hold.</summary>
    private void LetKeyboardGo()
    {
        _lostSight = false;
        _engine.KeysUp(_now);
        _engine.LetGo(input => input.Kind != InputKind.Controller, _now);
        _hooks?.ForgetKeys();
    }

    // ---- hooks and controllers ----

    /// <summary>Takes in and out what the present moment needs: a blocked key a hook, a watched one raw input, a mapped controller an open door.</summary>
    private void Adapt()
    {
        var needs = new Needs(_engine.Plan, _engine.Layer, _engine.MayType, _listener, Watching, _hooks is { Failed: true });
        if (needs != _needs || _lookAgain)
        {
            (_needs, _lookAgain, _news) = (needs, false, true);
            var (plan, layer, mayType) = (needs.Plan, needs.Layer, needs.MayType);
            var asksForKeys = _listener is { What: ListenFor.Input or ListenFor.Keys };
            var keys = asksForKeys ? EveryKey : plan.Blocks(InputKind.Key, mayType) ? plan.KeyAnswers(layer, mayType) : null;
            var mouse = _listener is { What: ListenFor.Input } ? EveryButtonButLeft : plan.Blocks(InputKind.Mouse, mayType) ? plan.MouseAnswers(layer, mayType) : null;
            Hook(keys, mouse, asksForKeys ? (int)ListenSeconds + 1 : 0);
            _raw.Use(keys: !asksForKeys && (_keysHooked || needs.Watching || plan.Uses(InputKind.Key, mayType)), mouse: !_mouseHooked && plan.Uses(InputKind.Mouse, mayType));
            var toAll = needs.Watching || _listener is not null || _used.Contains(InputId.AnyDevice);
            _controllers.Listen(controller => toAll || _used.Contains(controller.Id), _now);
        }
        if (!_hooksLeave || HookThread.HoldsBack) return;
        _hooks?.Dispose();
        (_hooks, _lookAgain) = (null, true);
        Adapt();
    }

    private void Hook(byte[]? keys, byte[]? mouse, int seconds)
    {
        // A key we have kept from others until now is still down: the hook stays until it is up, or its repeats would slip through.
        _hooksLeave = keys is null && mouse is null && _hooks is not null;
        if (_hooksLeave) (keys, mouse) = (NoKey, null);
        if (keys is not null && !_keysHooked) _witness.Start(HookThread.KeyPresses);
        if (mouse is not null && !_mouseHooked) _mouseCheckAt = _now + MouseCheckSeconds;
        (_keysHooked, _mouseHooked) = (keys is not null, mouse is not null);
        if (_keysHooked || _mouseHooked) (_hooks ??= new HookThread(_wake)).Use(keys, mouse, seconds);
    }

    private void CheckKeyHook()
    {
        if (!_witness.SawPress(HookThread.KeyPresses)) return;
        Log.Warn("Windows had removed the keyboard hook");
        _hooks!.Reinstall();
    }

    /// <summary>A mouse hook can be lost in the same way: the pointer has moved, but the hook was not asked.</summary>
    private void CheckMouseHook()
    {
        _mouseCheckAt = _now + MouseCheckSeconds;
        User32.GetCursorPos(out var cursor);
        var moves = HookThread.MouseMoves;
        if (moves == _mouseMoves && (cursor.X, cursor.Y) != (_cursor.X, _cursor.Y)) _hooks!.Reinstall();
        (_cursor, _mouseMoves) = (cursor, moves);
    }

    private void ControllerMoved(Controller controller, bool arrived)
    {
        if (!arrived) _engine.Lost(controller.Id, _now);
        NameControllers();
        Log.Info($"controller {(arrived ? "found" : "gone")}: {controller.Info.Vendor:X4}:{controller.Info.Product:X4}");
    }

    /// <summary>Finds out which controller is which and gives new ones a name for the time being.</summary>
    private void NameControllers()
    {
        var match = DeviceMatcher.Match(_settings.Devices, [.. _controllers.Present.Select(controller => controller.Info)]);
        var entries = new List<InputDevice>(_settings.Devices);
        var shown = new List<ControllerNow>();
        foreach (var controller in _controllers.Present)
        {
            var known = match.TryGetValue(controller.Info, out var entry);
            if (!known) entries.Add(entry = DeviceMatcher.NewEntry(entries, controller.Info));
            else if (!DeviceMatcher.Knows(entry!, controller.Info)) _host.Learned(entry!.Id, controller.Info);
            if (controller.Id != entry!.Id)
            {
                if (controller.Id.Length > 0) _engine.Lost(controller.Id, _now);
                controller.Id = entry.Id;
            }
            shown.Add(new ControllerNow(entry, controller.Info, known));
        }
        (_shown, _lookAgain, _news) = (shown, true, true);
    }

    private void Publish()
    {
        _news = false;
        _state = new InputState(new ButtonsNow
        {
            Controllers = _shown, Lit = _lit.Keys.ToHashSet(), Last = _last, Profile = _engine.Plan.Profile?.Name ?? "", Layer = _engine.Layer, Situation = _chooser.Situation,
            Listening = _listener?.What ?? ListenFor.Nothing, KeysSoFar = _listener?.SoFar ?? "",
            Missing = [.. _engine.Plan.Devices.Where(id => id != InputId.AnyDevice && !_shown.Exists(controller => controller.Known && controller.Entry.Id == id))],
        }, _engine.Plan, [.. _engine.Plan.HotKeys(_engine.MayType)], _engine.Plan.Sends ? _front.Barrier : KeyBarrier.None, _front.GameName, _needs.Refused,
            [.. _shown.Where(shown => shown.Known && _controllers.Present.Any(controller => controller.Refused && controller.Id == shown.Entry.Id)).Select(shown => shown.Entry.Name)]);
        _host.Changed();
    }

    public void Dispose()
    {
        _stop = true;
        InputApi.SetEvent(_wake);
        if (_thread.Join(3000))
        {
            InputApi.CloseHandle(_wake);
            InputApi.CloseHandle(_timer);
        }
    }
}
