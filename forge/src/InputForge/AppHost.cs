using System.Security.Principal;
using InputForge.Core;
using InputForge.Platform;
using Microsoft.Win32;

namespace InputForge;

/// <summary>
/// Owns the input pipeline: hooks + controllers -> engine -> output executor.
/// Config is owned by the UI thread; the engine gets its own copy on every change.
/// Events are raised on background threads.
/// </summary>
internal sealed class AppHost : IDisposable
{
    private readonly object _swallowGate = new();
    private readonly HashSet<string> _swallowUps = new();
    private volatile Func<InputEvent, bool>? _capture;
    private HookThread? _hooks;
    private JoystickReader? _joysticks;
    private MessageWindow? _msgWindow;

    public ConfigStore Store { get; }
    public AppConfig Config { get; private set; }
    public MappingEngine Engine { get; }
    public OutputExecutor Executor { get; }
    public string? StartupWarning { get; }

    /// <summary>Every physical key/button event (not mouse movement). Keep handlers fast.</summary>
    public event Action<InputEvent>? InputSeen;
    /// <summary>Profile/enabled/layer changes produced by the engine.</summary>
    public event Action<OutputCommand>? StateChanged;
    public event Action<string>? ErrorRaised;
    public event Action? DevicesChanged;

    public AppHost(string configDirectory)
    {
        Log.Init(configDirectory);
        Store = new ConfigStore(configDirectory);
        var load = Store.Load();
        Config = load.Config;
        StartupWarning = load.Warning;
        if (load.Warning is not null) Log.Warn(load.Warning);
        Engine = new MappingEngine(Config);
        foreach (var w in Engine.Warnings) Log.Warn(w);
        Executor = new OutputExecutor(msg => ErrorRaised?.Invoke(msg));
    }

    public IReadOnlyList<string> ControllerNames => _joysticks?.DeviceNames ?? Array.Empty<string>();
    public bool HooksRunning => _hooks?.IsRunning ?? false;

    public void Start()
    {
        _msgWindow = new MessageWindow();
        _msgWindow.DeviceChange += () => _joysticks?.RequestRescan();

        _hooks = new HookThread(Handle);
        _hooks.Start();
        if (!_hooks.IsRunning) ErrorRaised?.Invoke("Keyboard/mouse hooks could not be installed. Keyboard and mouse mappings will not work.");

        _joysticks = new JoystickReader(_msgWindow.Handle, e => Handle(e), OnDeviceRemoved) { PollIntervalMs = Config.JoystickPollMs };
        _joysticks.DevicesChanged += () => DevicesChanged?.Invoke();
        _joysticks.Start();
        Log.Info($"Started. Admin={IsAdministrator}, config={Store.FilePath}");
    }

    private void OnDeviceRemoved(string device)
    {
        Dispatch(Engine.ReleaseWhere(i => i.Kind == InputKind.Joystick && string.Equals(i.Device, device, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Entry point for every physical event. Returns true to block a keyboard/mouse event.</summary>
    private bool Handle(InputEvent e)
    {
        InputSeen?.Invoke(e);
        var key = e.Input.LookupKey();

        var capture = _capture;
        if (capture is not null)
        {
            bool suppress = capture(e);
            if (e.Phase == InputPhase.Down && suppress)
            {
                lock (_swallowGate) _swallowUps.Add(key);
            }
            else if (e.Phase == InputPhase.Up)
            {
                bool swallowed;
                lock (_swallowGate) swallowed = _swallowUps.Remove(key);
                if (swallowed) suppress = true;
                Dispatch(Engine.Process(e).Commands); // releases anything the engine held from before the capture
            }
            return suppress && e.Input.CanSuppress;
        }

        if (e.Phase == InputPhase.Up)
        {
            bool swallowed;
            lock (_swallowGate) swallowed = _swallowUps.Remove(key);
            if (swallowed)
            {
                Dispatch(Engine.Process(e).Commands);
                return e.Input.CanSuppress;
            }
        }

        var r = Engine.Process(e);
        Dispatch(r.Commands);
        return r.Suppress;
    }

    private void Dispatch(IReadOnlyList<OutputCommand> cmds)
    {
        foreach (var c in cmds)
        {
            if (c is ProfileChangedOutput or EnabledChangedOutput or LayerChangedOutput)
            {
                try { StateChanged?.Invoke(c); } catch (Exception ex) { Log.Error("State handler failed", ex); }
            }
            else
            {
                Executor.Enqueue(c);
            }
        }
    }

    /// <summary>While set, events go to the handler instead of the mappings. Handler returns true to block the event.</summary>
    public void BeginCapture(Func<InputEvent, bool> handler) => _capture = handler;
    public void EndCapture() => _capture = null;

    public void SetEnabled(bool enabled) => Dispatch(Engine.SetEnabled(enabled));

    /// <summary>Pushes the UI's config to the engine and saves it. Call on the UI thread after any change.</summary>
    public bool Apply(out string? error)
    {
        Config.Normalize();
        Engine.LoadConfig(Config);
        if (_joysticks is not null) _joysticks.PollIntervalMs = Config.JoystickPollMs;
        foreach (var w in Engine.Warnings) Log.Warn(w);
        bool ok = Store.TrySave(Config, out error);
        if (!ok) Log.Error($"Saving config failed: {error}");
        return ok;
    }

    public void ReplaceConfig(AppConfig config)
    {
        Config = config;
    }

    public void RescanControllers() => _joysticks?.RequestRescan();

    public static bool IsAdministrator
    {
        get
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "InputForge";

    public static bool StartWithWindows
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue(RunValue) is string;
            }
            catch
            {
                return false;
            }
        }
        set
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue(RunValue, $"\"{Environment.ProcessPath}\" --minimized");
                else k.DeleteValue(RunValue, false);
            }
            catch (Exception ex)
            {
                Log.Error("Changing start-with-Windows failed", ex);
            }
        }
    }

    public void Dispose()
    {
        // Stop input sources first, then release everything still held so no key stays stuck down,
        // then let the executor drain (it sends those key-ups before exiting).
        _joysticks?.Dispose();
        _hooks?.Dispose();
        try
        {
            Dispatch(Engine.ReleaseAll());
        }
        catch { /* ignore */ }
        Executor.Dispose();
        _msgWindow?.DestroyHandle();
        Log.Info("Stopped.");
    }

    /// <summary>Hidden top-level window: receives device-change broadcasts and serves as the DirectInput window.</summary>
    private sealed class MessageWindow : NativeWindow
    {
        public event Action? DeviceChange;

        public MessageWindow()
        {
            CreateHandle(new CreateParams { Caption = "InputForge.MessageWindow" });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DEVICECHANGE) DeviceChange?.Invoke();
            base.WndProc(ref m);
        }
    }
}
