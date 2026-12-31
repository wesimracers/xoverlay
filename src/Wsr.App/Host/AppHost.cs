using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Doctor;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.App.Host;

/// <summary>
/// Puts the parts together and owns the window thread: tray, settings window, saving. Everything else runs elsewhere and
/// talks to it by posting.
/// </summary>
internal sealed unsafe class AppHost : IAppModel, IDisposable
{
    public const string WindowClass = "wesimracers.host";
    private const uint TrayMessage = User32.WM_APP + 1, PostMessageId = User32.WM_APP + 2;
    public const uint OpenMessage = User32.WM_APP + 3, QuitMessage = User32.WM_APP + 4;
    private const nuint StatusTimer = 7;
    private const nint ForAnUpdate = 1;
    private static AppHost? _instance;
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly SettingsStore _store;
    private readonly Dictionary<Type, object> _services = [];
    private readonly Usage _usage;
    private readonly CostDiary _costs = new();
    private readonly uint _taskbarCreated;
    private readonly nint _window;
    private readonly Tray _tray;
    private readonly Parts _parts;
    /// <summary>Milliseconds between two cars of which a manual is looked for.</summary>
    private const long ManualsEvery = 60_000;
    private long _manualsAt = Environment.TickCount64;
    private readonly Shell _shell;
    private readonly bool _demo;
    private bool _arranging, _hidden, _ended, _windowWasOpen;
    private string _pastProblem = "";
    /// <summary>It was a game that ran and told us nothing.</summary>
    private bool _wasSilent;
    /// <summary>The page that the last notification was about.</summary>
    private string _toldOf = "";

    public AppHost(Folders folders, bool demo, string? replay, ISoundSystem sound)
    {
        _instance = this;
        _demo = demo;
        Folders = folders;
        // _store = new SettingsStore(folders.Data);  // 261226-224151 CLA
        _store = new SettingsStore(folders.Data, new WholeSettings(folders.Own, folders.Data));  // 261226-224151 CLA
        Bus = new CommandBus();
        _taskbarCreated = User32.RegisterWindowMessage("TaskbarCreated");
        _window = CreateWindow();
        _tray = new Tray(_window, TrayMessage);
        _parts = new Parts(this, folders.Data, folders.Own, demo, replay, sound);
        // _usage = new Usage(() => _parts.Ears.Local.Cost);  // 261226-110601 CLA
        _usage = new Usage(() => _parts.Ears.Local.Cost, () => _parts.Clip.Cost);  // 261226-110601 CLA
        _shell = new Shell(_parts.Pages);
        PlaceNewOverlays();
        _store.Changed += Apply;
        Bus.Add(HandleOwn);
        foreach (var service in _parts.Services) Bus.Add(service.Handle);
        _parts.Overlays.Moved += (id, place, screen, size) =>
        {
            var (layout, game) = (_parts.Overlays.Layout?.Name ?? "", _parts.Overlays.Game);
            Post(() => SavePlace(id, place, screen, size, layout, game));
        };
        _parts.Overlays.Clicked += Bus.Send;
    }

    public Folders Folders { get; }
    public CommandBus Bus { get; }
    public AppSettings Settings => _store.Master;
    public AppStatus Status { get; private set; } = AppStatus.Empty;
    /// <summary>The window's own objects, for names, sizes and previews. Those on the screen belong to the race thread.</summary>
    public IReadOnlyList<Overlay> Overlays { get; } = AllOverlays.Create();
    public bool FirstStart => !_store.Current.General.FirstRunDone;
    /// <summary>For a report: what the app has cost lately, as long as the driver wants it written down.</summary>
    public string Costs => _store.Current.Limits.Debug ? _costs.Last : "";

    public void Save(bool sameStep = false) => _store.Commit(sameStep);

    /// <summary>settings.json as he copies it by hand, complete and as it is now.</summary>
    public byte[] WholeSettings() => _store.Whole();

    public void Undo() => _store.Undo();

    public void Do(AppCommand command) => Bus.Send(command);

    public T Service<T>() where T : class => (T)_services[typeof(T)];

    /// <summary>Offers a part of the app to the pages under one of its interfaces.</summary>
    public void Offer<T>(T service) where T : class => _services[typeof(T)] = service;

    /// <summary>Runs something on the window thread soon.</summary>
    public void Post(Action action)
    {
        _posts.Enqueue(action);
        User32.PostMessage(_window, PostMessageId, 0, 0);
    }

    /// <summary>For a driver who has no window of ours before him: a notification of Windows, and a click on it opens the settings. Never while a game has a session.</summary>
    /// <param name="page">What it is about. Empty when the window shall open as he has left it.</param>
    public void Tell(string title, string text, string page = "")
    {
        if (_parts.Loop.Status.Connected || MainWindow.IsInFront) return;
        _toldOf = page;
        _tray.Notify(title, text);
    }

    public int Run(bool openWindow)
    {
        // The other programs end first when the PC goes off, and write down their settings: ours comes after them, so its backup has those too.
        const uint afterTheOthers = 0x27F;
        Kernel32.SetProcessShutdownParameters(afterTheOthers, 0);
        _tray.Show();
        _parts.Loop.Start();
        Apply(_store.Current);
        User32.SetTimer(_window, StatusTimer, 1000, 0);
        if (openWindow) OpenSettings();
        while (User32.GetMessage(out var message, 0, 0, 0) > 0)
        {
            User32.TranslateMessage(message);
            User32.DispatchMessage(message);
        }
        return 0;
    }

    private void Apply(AppSettings settings)
    {
        _parts.Loop.Post(() => _parts.Overlays.Apply(settings));
        foreach (var service in _parts.Services)
        {
            try
            {
                service.Apply(settings);
            }
            catch (Exception error)
            {
                Log.Error($"starting {service.Name}", error);
            }
        }
        MainWindow.Current?.Refresh();
    }

    private void PlaceNewOverlays()
    {
        var primary = Screens.Primary(Screens.All());
        var screen = primary.Area;
        // Nobody has said yet how far away he sits.
        if (FirstStart && Settings.Look.EyeDistance == new LookSettings().EyeDistance) Settings.Look.EyeDistance = primary.UsualDistance;
        for (var i = 0; i < Overlays.Count; i++)
        {
            var settings = Settings.EditOverlay(Overlays[i].Spec);
            if (!settings.Placed) Placement.PlaceNew(Overlays[i].Spec.Id, settings, screen, i);
            foreach (var places in Settings.Places.Values) places.TryAdd(Overlays[i].Spec.Id, OverlayPlace.Of(settings));
        }
        _store.Commit();
        _store.ForgetSteps();
    }

    private void SavePlace(string id, Core.Drawing.Box place, Screen screen, OverlaySize size, string layout, Sim game)
    {
        _store.ReloadIfNewer();
        if (Overlays.FirstOrDefault(overlay => overlay.Spec.Id == id)?.Spec is not { } spec) return;
        Settings.Change(spec, game, settings =>
        {
            // Placement.Store(settings, place, screen.Area, screen.Id);  // 261231-193552 CLA
            Placement.Store(settings, place, screen.Area, screen.Id, spec.GrowsDown);  // 261231-193552 CLA
            settings.SetSize(size);
        }, Settings.Layouts.Find(known => known.Name == layout));
        Save();
    }

    private bool HandleOwn(AppCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.OpenSettings: Post(OpenSettings); return true;
            case CommandKind.Quit: Post(() => User32.PostQuitMessage(0)); return true;
            case CommandKind.EditLayout: Post(() => Arrange(!_arranging, command.Argument)); return true;
            case CommandKind.ToggleOverlay:
                _parts.Loop.Post(() => _parts.Overlays.Toggle(command.Argument));
                return true;
            case CommandKind.SwitchLayout:
                Post(() => SwitchLayout(command.Argument));
                return true;
            case CommandKind.ToggleAllOverlays: Post(() => Hide(!_hidden)); return true;
            default: return false;
        }
    }

    private void Arrange(bool on, string what)
    {
        _arranging = on;
        Status = Status with { Arranging = on, ArrangedFor = "" };
        MainWindow.Current?.Refresh();
        _parts.Loop.Post(() =>
        {
            _parts.Overlays.Edit(on, what);
            // Only now it is known whose places they are.
            Post(() =>
            {
                Status = Status with { ArrangedFor = _arranging ? PlacesInWords() : "" };
                MainWindow.Current?.Refresh();
            });
        });
    }

    private string PlacesInWords()
    {
        var game = Settings.SamePlaces || Settings.FirstGame == Sim.None ? "" : (Settings.HasOwnPlaces(_parts.Overlays.Game) ? _parts.Overlays.Game : Settings.FirstGame).Name();
        return _parts.Overlays.Layout is not { } layout ? game : game.Length == 0 ? $"the layout {layout.Name}" : $"the layout {layout.Name} in {game}";
    }

    private void Hide(bool hidden)
    {
        _hidden = hidden;
        _parts.Loop.Post(() => _parts.Overlays.Hidden = hidden);
        Status = Status with { Hidden = hidden };
        MainWindow.Current?.Refresh();
    }

    private void OpenSettings()
    {
        _store.ReloadIfNewer();
        MainWindow.Open(_shell, this, _tray.AppIcon, Folders.Own);
    }

    private void SwitchLayout(string name)
    {
        var layouts = Settings.Layouts;
        if (name == "<next>")
        {
            var next = layouts.FindIndex(layout => layout.Name == Settings.FixedLayout) + 1;
            name = next < layouts.Count ? layouts[next].Name : "";
        }
        Settings.FixedLayout = name;
        Save(sameStep: true);
    }

    private void UpdateStatus()
    {
        _store.Flush();
        // Another Windows user may be signed in too, with his own copy of the app on the same file: neither may write over the other.
        if (Folders.Data != Folders.Own) _store.ReloadIfNewer();
        var loop = _parts.Loop.Status;
        // Forgotten on the way to the track, it would let overlays catch clicks and show examples in a race. A game that has closed leaves its last moment behind.
        if (_arranging && loop is { Connected: true, Moving: true } && !_demo) Arrange(false, "");
        _usage.Measure(_store.Current.Limits, _parts.Loop.CatchesUp, loop.Driving);
        _parts.Overlays.Slower = _usage.Slower;
        if (_store.Current.Limits.Debug
            // && _costs.Take(loop.Connected ? new AppCost(_usage.CpuPercent, _usage.MemoryMb, loop.FramesPerSecond, loop.WorstStepMs, _parts.Worker.Busy, GC.GetTotalPauseDuration(), _usage.Slower, _parts.Overlays.Costs) { EarsMb = _usage.HelperMb } : null)) Log.Info(_costs.Last);  // 261226-110601 CLA
            && _costs.Take(loop.Connected ? new AppCost(_usage.CpuPercent, _usage.MemoryMb, loop.FramesPerSecond, loop.WorstStepMs, _parts.Worker.Busy, GC.GetTotalPauseDuration(), _usage.Slower, _parts.Overlays.Costs) { EarsMb = _usage.HelperMb, ClipMb = _usage.ClipMb } : null)) Log.Info(_costs.Last);  // 261226-110601 CLA
        var isOpen = MainWindow.Current is not null;
        if (_windowWasOpen && !isOpen)
        {
            // Nobody finds "Done moving" any more: overlays with frames and examples would stay on the desktop.
            if (_arranging) Arrange(false, "");
            if (!loop.Connected) TellWhereItIs();
        }
        _windowWasOpen = isOpen;
        // From now on what is moved in this game moves only here.
        if (!_demo && Settings.Meet(loop.Sim)) Save(sameStep: true);
        if (_store.Current.SetupLab.CheckManuals && loop.Connected) _parts.Manuals.Drives(loop.Sim, loop.CarPath, loop.Car);
        else if (_store.Current.SetupLab.CheckManuals && loop.Sim == Sim.None && Environment.TickCount64 - _manualsAt > ManualsEvery)
        {
            // Then those of his other cars, one each time.
            _manualsAt = Environment.TickCount64;
            Task.Run(() => _parts.Manuals.LookFor(_parts.CarsWithSetups()));
        }
        var parts = new List<PartStatus>(_parts.Services.Count);
        var (trouble, isWatched) = ("", _demo || isOpen);
        foreach (var service in _parts.Services)
        {
            ServiceState state;
            try
            {
                service.Check();
                isWatched |= service.NeedsEveryFrame;
                state = service.State;
            }
            catch (Exception error)
            {
                Log.Error($"looking after {service.Name}", error);
                state = new ServiceState(Health.Broken, $"{service.Name} has a fault. The log says why.");
            }
            if (state.Text.Length == 0) continue;       // nothing to say about it
            parts.Add(new PartStatus(state.Who.Length > 0 ? state.Who : service.Name, state.Health, state.Text, _shell.Pages.Any(page => page.Title == service.Page) ? service.Page : ""));
            if (state.Health == Health.Broken) trouble = state.Text;
        }
        _parts.Loop.IsWatched = isWatched;
        var problem = loop.Problem.Length > 0 ? loop.Problem : trouble.Length > 0 ? trouble : _store.Problem;
        if (problem.Length > 0) (_pastProblem, _wasSilent) = ($"{problem} ({DateTime.Now:HH:mm})", loop is { Connected: false, Problem.Length: > 0 });
        // Why a game did not answer is of no use any more as soon as it does.
        else if (_wasSilent && loop.Connected) (_pastProblem, _wasSilent) = ("", false);
        Status = new AppStatus
        {
            Sim = loop.Sim, Game = loop.Sim.Name(),
            Connected = loop.Connected, Problem = problem, PastProblem = problem.Length > 0 ? "" : _pastProblem, Note = loop.Note, Track = loop.Track, Session = loop.Session, Car = loop.Car, CarPath = loop.CarPath,
            // ShiftRpm = loop.ShiftRpm, Layout = _parts.Overlays.Layout?.Name ?? "", Arranging = _arranging, ArrangedFor = _arranging ? PlacesInWords() : "", Moving = !_demo && loop is { Connected: true, Moving: true }, Hidden = _hidden, CpuPercent = _usage.CpuPercent, MemoryMb = _usage.MemoryMb, EarsMb = _usage.HelperMb, Debug = _parts.Debug.Sign, Parts = parts,  // 261226-110601 CLA
            ShiftRpm = loop.ShiftRpm, Layout = _parts.Overlays.Layout?.Name ?? "", Arranging = _arranging, ArrangedFor = _arranging ? PlacesInWords() : "", Moving = !_demo && loop is { Connected: true, Moving: true }, Hidden = _hidden, CpuPercent = _usage.CpuPercent, MemoryMb = _usage.MemoryMb, EarsMb = _usage.HelperMb, ClipMb = _usage.ClipMb, Debug = _parts.Debug.Sign, Parts = parts,  // 261226-110601 CLA
        };
        var look = trouble.Length > 0 || loop.Problem.Length > 0 ? TrayLook.Attention : loop.Connected ? TrayLook.Connected : TrayLook.Waiting;
        _tray.Update(look, $"wesimracers: {(trouble.Length > 0 ? trouble : loop.Connected ? Status.Game : $"waiting for a {(Status.Game.Length > 0 ? "session" : "game")}")}");
    }

    /// <summary>Whoever closes the window for the first time may think that this was all, or look in vain for a way to end the program.</summary>
    private void TellWhereItIs()
    {
        const string note = "beside-the-clock";
        if (Settings.General.NotesRead.Contains(note)) return;
        Tell("wesimracers waits for your game", "Its sign is beside the Windows clock, perhaps behind the small arrow. Click it to open the window, right-click it to quit.");
        Settings.General.NotesRead.Add(note);
        Save(sameStep: true);
    }

    private void OpenMenu()
    {
        switch (_tray.Menu(["Open wesimracers", "Show or hide all overlays", "Move overlays", "Buttons on or off", "", "Pause \"Quiet while racing\"", "", "Quit"]))
        {
            case 1: OpenSettings(); break;
            case 2: Do(new AppCommand(CommandKind.ToggleAllOverlays)); break;
            case 3: Do(new AppCommand(CommandKind.EditLayout)); break;
            case 4: Do(new AppCommand(CommandKind.ToggleButtons)); break;
            case 6: Do(new AppCommand(CommandKind.ProtectionOff)); break;
            case 8: Do(new AppCommand(CommandKind.Quit)); break;
        }
    }

    private static nint CreateWindow()
    {
        User32.RegisterWindow(WindowClass, &Handler);
        return User32.CreateWindowEx(0, WindowClass, "wesimracers host", User32.WS_POPUP, 0, 0, 0, 0, 0, 0, Kernel32.GetModuleHandle(0), 0);
    }

    [UnmanagedCallersOnly]
    private static nint Handler(nint handle, uint message, nuint w, nint l)
    {
        try
        {
            // While it ends it answers nothing any more: whoever starts the app at that moment then knows that this one does not stay.
            if (_instance is { _shell: not null, _ended: false } host && host.Receive(message, w, l)) return message is OpenMessage or User32.WM_QUERYENDSESSION ? 1 : 0;
        }
        catch (Exception error)
        {
            Log.Error("host window", error);
        }
        return User32.DefWindowProc(handle, message, w, l);
    }

    private bool Receive(uint message, nuint w, nint l)
    {
        switch (message)
        {
            case PostMessageId:
                while (_posts.TryDequeue(out var action)) action();
                return true;
            case OpenMessage:
                OpenSettings();
                return true;
            // Close comes from other programs, for example one that starts and ends others with the game. Left to Windows it would take only this
            // window away: the app would run on, and nobody could open, end or start it any more.
            case QuitMessage or User32.WM_CLOSE:
                User32.PostQuitMessage(0);
                return true;
            case TrayMessage when (uint)l is User32.WM_LBUTTONUP:
                OpenSettings();
                return true;
            case TrayMessage when (uint)l is Tray.NotificationClicked:
                if (_toldOf.Length > 0) _shell.Open(_toldOf);
                // There the downloads have a tab of their own.
                if (_toldOf == "Setup") Service<ShopDesk>().OpensPage = true;
                OpenSettings();
                return true;
            case TrayMessage when (uint)l is User32.WM_RBUTTONUP:
                OpenMenu();
                return true;
            case TrayMessage: return true;
            case User32.WM_TIMER when w == StatusTimer:
                UpdateStatus();
                return true;
            case User32.WM_DISPLAYCHANGE:
                Apply(_store.Current);
                return true;
            // An update that wants to change a file of ours asks the same way. Then the PC stays on.
            case User32.WM_QUERYENDSESSION:
                if ((l & ForAnUpdate) == 0) _parts.Backup.Announce(_window);
                return true;
            case User32.WM_ENDSESSION when w == 0:
                _parts.Backup.Stays(_window);
                return true;
            case User32.WM_ENDSESSION when w != 0:
                // What he has just changed goes along.
                _store.Flush();
                _parts.Backup.Finish(_window);
                // Windows ends the program as soon as this returns: the running session must be stored before.
                Dispose();
                User32.PostQuitMessage(0);
                return true;
        }
        if (message != _taskbarCreated) return false;
        _tray.Show();
        return true;
    }

    public void Dispose()
    {
        if (_ended) return;
        _ended = true;
        MainWindow.Current?.Dispose();
        foreach (var service in _parts.Services)
        {
            try
            {
                service.Dispose();
            }
            catch (Exception error)
            {
                Log.Error($"stopping {service.Name}", error);
            }
        }
        _parts.Loop.Dispose();
        _parts.Dispose();
        _store.Flush(last: true);
        _tray.Dispose();
        User32.DestroyWindow(_window);
        _instance = null;
    }
}
