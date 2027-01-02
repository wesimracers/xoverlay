using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Guard;

/// <summary>What must be put back even after a crash. Written before the change.</summary>
/// <param name="Bell">Where "Do not disturb" stood.</param>
// internal sealed record QuietChanges(uint? FocusTimeout, IReadOnlyList<MovedWindow>? Moved = null);  // 261226-174142 CLA
internal sealed record QuietChanges(uint? FocusTimeout, IReadOnlyList<MovedWindow>? Moved = null, string? Bell = null);  // 261226-174142 CLA

/// <summary>A window of another program that was moved away or hidden, and where it was.</summary>
/// <param name="Process">The one Windows names for this window: it may give the number of a window to another one later.</param>
internal sealed record MovedWindow(long Window, uint Process, int X, int Y, int Width, int Height, bool WasHidden);

[JsonSerializable(typeof(QuietChanges))]
internal sealed partial class QuietJson : JsonSerializerContext;

/// <summary>
/// Keeps other programs from interrupting a race. Windows tells when a window appears or comes to the front;
/// <see cref="QuietRules"/> decides. Lives on the window thread, needs no special rights, and puts everything back when the
/// game closes, when it is switched off and when the app starts after a crash: then as soon as no game runs any more.
/// </summary>
/// <param name="post">Runs something on the window thread soon.</param>
internal sealed unsafe class QuietRace(Action<Action> post, string folder) : IAppService, IQuietList
{
    private static QuietRace? _instance;
    private readonly string _changesFile = Path.Combine(folder, "quiet.json");
    /// <summary>Holds the version of Windows that did not do what it was asked for. The next one is asked again.</summary>
    private readonly string _refusedFile = Path.Combine(folder, "quiet-refused.txt");
    /// <summary>Seconds in which a window that has opened counts as new.</summary>
    private const double New = 5;
    private readonly Dictionary<nint, double> _opened = [];
    private readonly List<MovedWindow> _moved = [];
    private readonly List<Interruption> _list = [];
    /// <summary>Programs that came with what a button has started while this game runs.</summary>
    private readonly HashSet<string> _welcome = new(StringComparer.OrdinalIgnoreCase);
    private ShieldSettings _settings = new() { On = false };
    // private nint _frontHook, _desktopHook, _showHook;  // 261226-174142 CLA
    private nint _frontHook, _desktopHook, _showHook, _cloakHook;  // 261226-174142 CLA
    private nint _game, _gameProcess;
    private uint _gameId;
    private double _gameInFrontUntil;
    /// <summary>Windows' own value while ours is in force.</summary>
    private uint? _focusTimeout;
    /// <summary>Where "Do not disturb" stood before we switched it on.</summary>
    private string? _bell;
    private int _bellTries;
    private bool _paused;

    public string Name => "Quiet while racing";
    public string Page => "Quiet";

    /// <summary>When our own button mapping last sent keys: they are not the user reaching for the keyboard.</summary>
    public static uint OwnKeysAt { get; set; }

    /// <summary>When a button started something the last time.</summary>
    private long _startedAt = long.MinValue / 2;

    /// <summary>Seconds in which something that a button starts has shown itself, or at least started the program that does.</summary>
    internal double StartingTakes { get; init; } = 10;

    /// <summary>A button starts something: the driver wants to see it. From any thread.</summary>
    public static void DriverStarts()
    {
        if (_instance is { } guard) Volatile.Write(ref guard._startedAt, Environment.TickCount64);
    }

    public IReadOnlyList<Interruption> Interruptions => _list;
    public bool WindowsRefuses { get; private set; }

    public ServiceState State => !_settings.On ? ServiceState.Off
        : _paused ? new ServiceState(Health.Off, "Paused until the game is started again")
        : _game == 0 ? new ServiceState(Health.Waiting, "Waiting for a game")
        : new ServiceState(Health.Good, _list.Count == 0 ? "Watching" : $"Watching, {Format.Count(_list.Count, "program")} kept quiet");

    public void Apply(AppSettings settings)
    {
        var wasQuiet = _settings.DoNotDisturb;
        _settings = settings.Copy().Shield;
        if (_game != 0 && _settings.On && wasQuiet != _settings.DoNotDisturb)
        {
            if (_settings.DoNotDisturb) MuteWindows();
            else UnmuteWindows();
        }
        if (_settings.On == (_frontHook != 0)) return;
        if (_settings.On) Start();
        else Stop();
    }

    public bool Handle(AppCommand command)
    {
        if (command.Kind is not (CommandKind.ProtectionOff or CommandKind.ProtectionOn)) return false;
        post(() =>
        {
            _paused = command.Kind == CommandKind.ProtectionOff;
            // if (_paused) PutBack();  // 261226-174142 CLA
            if (_paused)  // 261226-174142 CLA
            {
                PutBack();
                return;
            }
            if (_game != 0 && _settings.DoNotDisturb) MuteWindows();
            // else Look(User32.GetForegroundWindow());  // 261226-174142 CLA
            Look(User32.GetForegroundWindow());  // 261226-174142 CLA
        });
        return true;
    }

    private void Start()
    {
        _instance = this;
        TakeOver();
        // Our own window too: whoever has left the game for it is not racing just now.
        _frontHook = Hook(User32.EVENT_SYSTEM_FOREGROUND, except: 0);
        _desktopHook = Hook(User32.EVENT_SYSTEM_DESKTOPSWITCH);
        Look(User32.GetForegroundWindow());
    }

    private static nint Hook(uint what, uint except = User32.WINEVENT_SKIPOWNPROCESS) => User32.SetWinEventHook(what, what, 0, &Happened, 0, 0, User32.WINEVENT_OUTOFCONTEXT | except);

    private void Stop()
    {
        LeaveGame();
        Unhook(ref _frontHook);
        Unhook(ref _desktopHook);
        _instance = null;
    }

    private static void Unhook(ref nint hook)
    {
        if (hook != 0) User32.UnhookWinEvent(hook);
        hook = 0;
    }

    [UnmanagedCallersOnly]
    private static void Happened(nint hook, uint what, nint window, int item, int child, uint thread, uint time)
    {
        try
        {
            if (item != 0 || child != 0 || _instance is not { } guard) return;
            if (what == User32.EVENT_SYSTEM_DESKTOPSWITCH) guard.SecurityQuestion();
            // else guard.Look(window, appeared: what == User32.EVENT_OBJECT_SHOW);  // 261226-174142 CLA
            else guard.Look(window, appeared: what is User32.EVENT_OBJECT_SHOW or User32.EVENT_OBJECT_UNCLOAKED);  // 261226-174142 CLA
        }
        catch (Exception error)
        {
            Log.Error("quiet while racing", error);
        }
    }

    private void Look(nint window, bool appeared = false)
    {
        const uint root = 2;
        if (window == 0 || (appeared && User32.GetAncestor(window, root) != window)) return;
        var process = OwnerOf(window);
        if (process == Environment.ProcessId)
        {
            // Else a program that he opens from here would be hidden, and the game would come to the front over our window.
            if (!appeared) _gameInFrontUntil = 0;
            return;
        }
        if (process == _gameId && _game != 0)
        {
            if (!appeared) (_game, _gameInFrontUntil) = (window, double.PositiveInfinity);
            return;
        }
        var path = Programs.PathOf(process);
        var program = Path.GetFileNameWithoutExtension(path);
        if (!appeared && QuietRules.IsGame(program, _settings))
        {
            EnterGame(window, process);
            return;
        }
        if (_game == 0 || _paused) return;
        if (Programs.HasEnded(_gameProcess))
        {
            LeaveGame();
            return;
        }
        var front = !appeared;
        var wasInFront = _gameInFrontUntil > Now;
        if (front && double.IsPositiveInfinity(_gameInFrontUntil)) _gameInFrontUntil = Now + 2;
        // if (!wasInFront || !User32.IsWindowVisible(window)) return;  // 261226-174142 CLA
        if (!User32.IsWindowVisible(window) || User32.IsCloaked(window)) return;  // 261226-174142 CLA
        if (appeared) NoteOpened(window);
        if (!wasInFront) return;
        var stranger = Describe(window, process, program, path, front);
        Act(window, stranger, QuietRules.For(stranger, _settings, OtherMonitor() is not null));
    }

    private void NoteOpened(nint window)
    {
        const int most = 200;
        if (_opened.Count >= most) foreach (var (old, at) in _opened.ToArray()) if (Now - at > New) _opened.Remove(old);
        _opened[window] = Now;
    }

    /// <summary>The window of a store app belongs to a helper of Windows. The app itself has the window inside it.</summary>
    private static uint OwnerOf(nint window)
    {
        User32.GetWindowThreadProcessId(window, out var process);
        var inside = User32.FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
        if (inside != 0) User32.GetWindowThreadProcessId(inside, out process);
        return process;
    }

    private static double Now => Environment.TickCount64 / 1000.0;

    private void EnterGame(nint window, uint process)
    {
        var again = process == _gameId && _game != 0;
        (_game, _gameId, _gameInFrontUntil) = (window, process, double.PositiveInfinity);
        if (again) return;
        Programs.Release(_gameProcess);
        _gameProcess = Programs.Watch(process);
        _paused = false;
        if (_showHook == 0) _showHook = Hook(User32.EVENT_OBJECT_SHOW);
        // Store apps and the notifications of Windows are there all the time, and only uncovered.
        if (_cloakHook == 0) _cloakHook = Hook(User32.EVENT_OBJECT_UNCLOAKED);
        if (_settings.LockFocus) LengthenFocusTimeout();
        if (_settings.DoNotDisturb) MuteWindows();
    }

    /// <summary>The game has closed or the guard is switched off: everything goes back to where it was.</summary>
    private void LeaveGame()
    {
        Unhook(ref _showHook);
        Unhook(ref _cloakHook);
        _opened.Clear();
        Programs.Release(_gameProcess);
        (_game, _gameProcess, _gameId) = (0, 0, 0);
        _welcome.Clear();
        PutBack();
    }

    /// <summary>Called once per second: a game that ends does not always give another window the front.</summary>
    public void Check()
    {
        if (_game != 0 ? Programs.HasEnded(_gameProcess) : HasChanges && !Programs.Runs(_settings.Games)) LeaveGame();
    }

    private StrangerWindow Describe(nint window, uint process, string program, string path, bool front)
    {
        const int extendedStyle = -20;
        var style = (uint)User32.GetWindowLongPtr(window, extendedStyle);
        // var overlay = (style & User32.WS_EX_TRANSPARENT) != 0 || (style & (User32.WS_EX_NOACTIVATE | User32.WS_EX_TOPMOST)) == (User32.WS_EX_NOACTIVATE | User32.WS_EX_TOPMOST);  // 261226-174142 CLA
        var overlay = (style & User32.WS_EX_TRANSPARENT) != 0;  // 261226-174142 CLA
        var passive = (style & (User32.WS_EX_NOACTIVATE | User32.WS_EX_TOPMOST)) == (User32.WS_EX_NOACTIVATE | User32.WS_EX_TOPMOST);
        User32.GetWindowRect(window, out var place);
        var (screens, own) = (Screens.All(), GameScreen());
        // var screen = Screens.All().Find(candidate => candidate.Handle == GameScreen());  // 261226-174142 CLA
        var screen = screens.Find(candidate => candidate.Handle == own);  // 261226-174142 CLA
        var box = Box.FromEdges(place.Left, place.Top, place.Right, place.Bottom);
        var over = screen is null ? 0 : screen.Area.Intersect(box).Area;
        var text = stackalloc char[128];
        var length = User32.GetClassName(window, text, 128);
        // return new StrangerWindow(program, path, new string(text, 0, length), front, over > 0, overlay, screen is not null && over >= screen.Area.Area * 0.95, SinceUserActed(), WasAskedFor(process, program));  // 261226-174142 CLA
        return new StrangerWindow(program, path, new string(text, 0, length), front, over > 0, overlay, screen is not null && over >= screen.Area.Area * 0.95, SinceUserActed(), WasAskedFor(process, program),  // 261226-174142 CLA
            Elsewhere: screens.Exists(other => other.Handle != own && other.Area.Intersect(box).Area > 0), IsNew: _opened.TryGetValue(window, out var opened) && Now - opened < New, Passive: passive);
    }

    /// <summary>
    /// Whatever opens right after a button has started something: it may be a program that runs already. Later only programs
    /// that began to run in that time: what the button starts is often a small one that starts another, whose window takes a while.
    /// </summary>
    private bool WasAskedFor(uint process, string program)
    {
        var since = (Environment.TickCount64 - Volatile.Read(ref _startedAt)) / 1000.0;
        var born = since - Programs.AgeOf(process);
        if (born >= 0 && born < StartingTakes) _welcome.Add(program);
        return since < StartingTakes || _welcome.Contains(program);
    }

    /// <summary>Seconds since mouse or keyboard were used. A steering wheel does not count, and neither do keys our own mapping has sent.</summary>
    private static double SinceUserActed()
    {
        var last = new LastInput { Size = (uint)sizeof(LastInput) };
        if (User32.GetLastInputInfo(ref last) == 0 || Math.Abs((int)(last.Tick - OwnKeysAt)) < 60) return double.PositiveInfinity;
        return unchecked((uint)Environment.TickCount - last.Tick) / 1000.0;
    }

    private void Act(nint window, in StrangerWindow stranger, QuietDecision decision)
    {
        const int hide = 0;
        if (decision == QuietDecision.Nothing) return;
        if (decision.Action == QuietAction.SendOff)
        {
            const int outOfSight = -32000;
            const uint asItIs = User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | 0x4000;
            var isGone = User32.SetWindowPos(window, 0, outOfSight, outOfSight, 0, 0, asItIs);
            Note(InterruptionAdvice.Notifications, "", isGone ? InterruptionResult.Hidden : InterruptionResult.Refused);
            return;
        }
        var result = InterruptionResult.FocusReturned;
        User32.GetWindowRect(window, out var place);
        var box = Box.FromEdges(place.Left, place.Top, place.Right, place.Bottom);
        var target = decision.Action == QuietAction.MoveAway ? OtherMonitor() : null;
        if (decision.Action != QuietAction.LeaveAlone && !_moved.Exists(moved => moved.Window == window))
        {
            User32.GetWindowThreadProcessId(window, out var process);
            _moved.Add(new MovedWindow(window, process, box.X, box.Y, box.Width, box.Height, target is null));
            Remember();
        }
        if (target is not null)
        {
            var width = Math.Min(box.Width, target.Work.Width);
            var height = Math.Min(box.Height, target.Work.Height);
            var moved = Move(window, target.Work.X + ((target.Work.Width - width) / 2), target.Work.Y + ((target.Work.Height - height) / 2), width, height);
            result = moved ? InterruptionResult.MovedAway : InterruptionResult.Refused;
        }
        else if (decision.Action != QuietAction.LeaveAlone)
        {
            result = User32.ShowWindowAsync(window, hide) ? InterruptionResult.Hidden : InterruptionResult.Refused;
        }
        if (result == InterruptionResult.Refused && _moved.RemoveAll(moved => moved.Window == window) > 0) Remember();
        if (decision.ReturnFocus && User32.SetForegroundWindow(_game)) _gameInFrontUntil = double.PositiveInfinity;
        Note(stranger.Program, stranger.Path, result);
    }

    /// <summary>Its program does it when it gets to it: one that hangs does not hold us up.</summary>
    private static bool Move(nint window, int x, int y, int width, int height)
    {
        const uint asynchronous = 0x4000;
        return User32.SetWindowPos(window, 0, x, y, width, height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | asynchronous);
    }

    /// <summary>Windows shows such questions on a desktop of their own. We only learn that it happened.</summary>
    private void SecurityQuestion()
    {
        if (_game != 0 && _gameInFrontUntil > Now) Note("Windows", "", InterruptionResult.SecurityQuestion);
    }

    private void Note(string program, string path, InterruptionResult result)
    {
        // One line per program: that it was hidden says more than that it also took the keyboard.
        var known = _list.FindIndex(item => item.Program == program);
        if (known >= 0 && result == InterruptionResult.FocusReturned) result = _list[known].Result;
        var entry = new Interruption(DateTimeOffset.Now, program, path, result, known < 0 ? 1 : _list[known].Times + 1);
        if (known >= 0) _list.RemoveAt(known);
        _list.Insert(0, entry);
        if (_list.Count > 50) _list.RemoveAt(50);
        if (known < 0) Log.Info($"quiet while racing: {program} {result}");
    }

    private nint GameScreen()
    {
        const uint nearest = 2;
        return User32.MonitorFromWindow(_game, nearest);
    }

    private Core.Overlays.Screen? OtherMonitor()
    {
        if (!_settings.MovePopupsToOtherMonitor) return null;
        var game = GameScreen();
        var others = Screens.All().FindAll(screen => screen.Handle != game);
        return others.Find(screen => screen.Id == _settings.OtherMonitor) ?? (others.Count > 0 ? others[0] : null);
    }

    // ---- what has to be put back ----

    // private bool HasChanges => _focusTimeout is not null || _moved.Count > 0;  // 261226-174142 CLA
    private bool HasChanges => _focusTimeout is not null || _bell is not null || _moved.Count > 0;  // 261226-174142 CLA

    private void PutBack()
    {
        const int showQuietly = 8;
        foreach (var moved in _moved)
        {
            User32.GetWindowThreadProcessId((nint)moved.Window, out var process);
            if (process != moved.Process) continue;     // it is gone
            if (moved.WasHidden) User32.ShowWindowAsync((nint)moved.Window, showQuietly);
            else Move((nint)moved.Window, moved.X, moved.Y, moved.Width, moved.Height);
        }
        _moved.Clear();
        if (_focusTimeout is { } timeout && SetFocusTimeout(timeout)) _focusTimeout = null;
        UnmuteWindows();
        Remember();
    }

    // ---- the bell of Windows ----

    private void MuteWindows()
    {
        if (_bell is not null) return;
        WindowsRefuses = SafeFile.Read(_refusedFile, static bytes => System.Text.Encoding.UTF8.GetString(bytes)) == Environment.OSVersion.VersionString;
        if (WindowsRefuses) return;
        // It is quiet already, his own way: nothing to do, and nothing to put back.
        if (DoNotDisturb.Now() is not { } before || before != DoNotDisturb.Off) return;
        (_bell, _bellTries) = (before, 0);
        if (!Remember())
        {
            _bell = null;
            return;
        }
        if (DoNotDisturb.Set(DoNotDisturb.On))
        {
            Log.Info("quiet while racing: Windows does not disturb");
            return;
        }
        // Notifications are sent out of sight all the same, see QuietAction.SendOff.
        Log.Warn("quiet while racing: this Windows does not let us switch on \"Do not disturb\"");
        WindowsRefuses = true;
        UnmuteWindows();
        Remember();
        SafeFile.Write(_refusedFile, System.Text.Encoding.UTF8.GetBytes(Environment.OSVersion.VersionString), keepOld: false);
    }

    /// <summary>As it stood before, unless he has thrown it himself meanwhile.</summary>
    private void UnmuteWindows()
    {
        const int mostTries = 3;
        if (_bell is not { } before) return;
        var now = DoNotDisturb.Now();
        if ((now is not null && now != DoNotDisturb.On) || (now is not null && DoNotDisturb.Set(before)) || ++_bellTries >= mostTries) _bell = null;
    }

    /// <summary>For the case that this app falls over. False when the disk refuses.</summary>
    private bool Remember()
    {
        try
        {
            // if (HasChanges) SafeFile.Write(_changesFile, JsonSerializer.SerializeToUtf8Bytes(new QuietChanges(_focusTimeout, _moved), QuietJson.Default.QuietChanges), keepOld: false);  // 261226-174142 CLA
            if (HasChanges) SafeFile.Write(_changesFile, JsonSerializer.SerializeToUtf8Bytes(new QuietChanges(_focusTimeout, _moved, _bell), QuietJson.Default.QuietChanges), keepOld: false);  // 261226-174142 CLA
            else File.Delete(_changesFile);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("quiet while racing", error);
            return false;
        }
    }

    /// <summary>What an earlier run of the app could not put back any more. While he is still racing it stays away.</summary>
    private void TakeOver()
    {
        if (SafeFile.Read(_changesFile, bytes => JsonSerializer.Deserialize(bytes, QuietJson.Default.QuietChanges)) is not { } left) return;
        // _focusTimeout = left.FocusTimeout;  // 261226-174142 CLA
        (_focusTimeout, _bell) = (left.FocusTimeout, left.Bell);  // 261226-174142 CLA
        _moved.AddRange(left.Moved ?? []);
        if (!Programs.Runs(_settings.Games)) PutBack();
    }

    /// <summary>Windows' own rule against programs that push themselves to the front. Normally it ends 200 seconds after the last click.</summary>
    private void LengthenFocusTimeout()
    {
        const uint read = 0x2000, untilTheEnd = int.MaxValue;
        uint before;
        if (!User32.SystemParametersInfo(read, 0, (nint)(&before), 0) || before == untilTheEnd) return;
        _focusTimeout = before;
        if (Remember() && SetFocusTimeout(untilTheEnd)) return;
        _focusTimeout = null;
        Remember();
    }

    private static bool SetFocusTimeout(uint milliseconds)
    {
        const uint write = 0x2001;
        return User32.SystemParametersInfo(write, 0, unchecked((nint)milliseconds), 0);
    }

    public void Dispose() => Stop();
}
