using InputForge.Core;
using SharpGen.Runtime;
using Vortice.DirectInput;

namespace InputForge.Platform;

/// <summary>
/// Reads every attached game controller (wheels, button boxes, gamepads) through DirectInput in
/// background/non-exclusive mode, so it works while a game has focus and never fights the game
/// for force feedback. Supports 128 buttons and 4 POV hats per device.
/// Buffered data catches button pulses shorter than the poll interval (e.g. encoders); the current
/// state is then compared as a safety net so a missed event can never leave a button "stuck".
/// </summary>
internal sealed class JoystickReader : IDisposable
{
    private sealed class Device
    {
        public required IDirectInputDevice8 Dev;
        public required string Name;
        public required Guid Instance;
        public readonly bool[] Buttons = new bool[InputId.MaxButtons];
        public readonly int[] Pov = { -1, -1, -1, -1 };
        public JoystickState State = new(); // reused every poll (no per-poll allocation)
        public int Failures;
    }

    private readonly Action<InputEvent> _onInput;
    private readonly Action<string> _onDeviceRemoved;
    private readonly nint _windowHandle;
    private readonly Thread _thread;
    private readonly List<Device> _devices = new();
    private volatile bool _stop;
    private volatile bool _rescanRequested = true;
    private volatile int _pollMs = 4;
    private volatile IReadOnlyList<string> _deviceNames = Array.Empty<string>();
    private IDirectInput8? _di;
    private DateTime _nextAutoRescan = DateTime.MinValue;

    public event Action? DevicesChanged;

    public JoystickReader(nint windowHandle, Action<InputEvent> onInput, Action<string> onDeviceRemoved)
    {
        _windowHandle = windowHandle;
        _onInput = onInput;
        _onDeviceRemoved = onDeviceRemoved;
        _thread = new Thread(Run) { IsBackground = true, Name = "InputForge controllers", Priority = ThreadPriority.AboveNormal };
    }

    public IReadOnlyList<string> DeviceNames => _deviceNames;

    public int PollIntervalMs
    {
        get => _pollMs;
        set => _pollMs = Math.Clamp(value, 1, 50);
    }

    public void Start() => _thread.Start();

    public void RequestRescan() => _rescanRequested = true;

    private void Run()
    {
        using var sleeper = new PreciseSleeper();
        try
        {
            _di = DInput.DirectInput8Create();
        }
        catch (Exception ex)
        {
            Log.Error("DirectInput is not available; controllers will not work", ex);
            return;
        }

        while (!_stop)
        {
            try
            {
                if (_rescanRequested || (_devices.Count == 0 && DateTime.UtcNow >= _nextAutoRescan))
                {
                    _rescanRequested = false;
                    _nextAutoRescan = DateTime.UtcNow.AddSeconds(10);
                    Rescan();
                }
                for (int i = _devices.Count - 1; i >= 0; i--)
                    ReadDevice(_devices[i]);
            }
            catch (Exception ex)
            {
                Log.Error("Controller loop error", ex);
                sleeper.Sleep(500);
            }
            sleeper.Sleep(_pollMs);
        }

        foreach (var d in _devices.ToList()) Close(d, notify: false);
        _di?.Dispose();
    }

    private void Rescan()
    {
        var found = _di!.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly);
        var foundIds = found.Select(f => f.InstanceGuid).ToHashSet();
        bool changed = false;

        foreach (var d in _devices.Where(d => !foundIds.Contains(d.Instance)).ToList())
        {
            Close(d, notify: true);
            changed = true;
        }

        foreach (var inst in found)
        {
            if (_devices.Any(d => d.Instance == inst.InstanceGuid)) continue;
            var name = UniqueName(Clean(inst.ProductName) is { Length: > 0 } pn ? pn : Clean(inst.InstanceName));
            try
            {
                var dev = _di.CreateDevice(inst.InstanceGuid);
                dev.SetDataFormat<RawJoystickState>();
                dev.SetCooperativeLevel(_windowHandle, CooperativeLevel.Background | CooperativeLevel.NonExclusive);
                dev.Properties.BufferSize = 1024;
                dev.Acquire();
                var device = new Device { Dev = dev, Name = name, Instance = inst.InstanceGuid };
                // Start from the current state silently so buttons already held do not fire on connect.
                SyncSilently(device);
                _devices.Add(device);
                changed = true;
                Log.Info($"Controller connected: {name}");
            }
            catch (Exception ex)
            {
                Log.Error($"Could not open controller '{name}'", ex);
            }
        }

        if (changed)
        {
            _deviceNames = _devices.Select(d => d.Name).ToList();
            DevicesChanged?.Invoke();
        }
    }

    private static string Clean(string? s) => (s ?? "").Replace("\0", "").Trim();

    private string UniqueName(string name)
    {
        if (name.Length == 0) name = "Controller";
        var n = name;
        for (int i = 2; _devices.Any(d => string.Equals(d.Name, n, StringComparison.OrdinalIgnoreCase)); i++) n = $"{name} #{i}";
        return n;
    }

    private static void SyncSilently(Device d)
    {
        try
        {
            d.Dev.Poll();
            d.Dev.GetBufferedJoystickData(); // drain
            d.Dev.GetCurrentState<JoystickState, RawJoystickState, JoystickUpdate>(ref d.State);
            var s = d.State;
            for (int i = 0; i < InputId.MaxButtons && i < s.Buttons.Length; i++) d.Buttons[i] = s.Buttons[i];
            for (int p = 0; p < 4 && p < s.PointOfViewControllers.Length; p++) d.Pov[p] = s.PointOfViewControllers[p];
        }
        catch
        {
            // Will be retried by the normal read path.
        }
    }

    private void ReadDevice(Device d)
    {
        try
        {
            d.Dev.Poll();
            foreach (var u in d.Dev.GetBufferedJoystickData())
            {
                int off = (int)u.Offset;
                if (off >= (int)JoystickOffset.Buttons0 && off <= (int)JoystickOffset.Buttons127)
                    SetButton(d, off - (int)JoystickOffset.Buttons0, (u.Value & 0x80) != 0);
                else if (off >= (int)JoystickOffset.PointOfViewControllers0 && off <= (int)JoystickOffset.PointOfViewControllers3 && (off - (int)JoystickOffset.PointOfViewControllers0) % 4 == 0)
                    SetPov(d, (off - (int)JoystickOffset.PointOfViewControllers0) / 4, u.Value);
            }

            // Safety net: reconcile with the live state (covers buffer overflow or events lost during re-acquire).
            d.Dev.GetCurrentState<JoystickState, RawJoystickState, JoystickUpdate>(ref d.State);
            var s = d.State;
            for (int i = 0; i < InputId.MaxButtons && i < s.Buttons.Length; i++)
                if (s.Buttons[i] != d.Buttons[i]) SetButton(d, i, s.Buttons[i]);
            for (int p = 0; p < 4 && p < s.PointOfViewControllers.Length; p++)
                if (s.PointOfViewControllers[p] != d.Pov[p]) SetPov(d, p, s.PointOfViewControllers[p]);
            d.Failures = 0;
        }
        catch (SharpGenException)
        {
            // Lost/not acquired: try to re-acquire; give up after repeated failures (device unplugged/powered off).
            d.Failures++;
            try { d.Dev.Acquire(); } catch { /* retry next cycle */ }
            if (d.Failures > 250) // ~1 s at the default poll rate
            {
                Log.Warn($"Controller '{d.Name}' stopped responding; will reconnect when available.");
                Close(d, notify: true);
                _deviceNames = _devices.Select(x => x.Name).ToList();
                DevicesChanged?.Invoke();
                _nextAutoRescan = DateTime.UtcNow.AddSeconds(2);
                _rescanRequested = false;
            }
        }
    }

    private void SetButton(Device d, int index, bool down)
    {
        if (index < 0 || index >= InputId.MaxButtons || d.Buttons[index] == down) return;
        d.Buttons[index] = down;
        _onInput(new InputEvent(InputId.JoyButton(d.Name, index + 1), down ? InputPhase.Down : InputPhase.Up));
    }

    private void SetPov(Device d, int pov, int value)
    {
        var before = InputId.PovToDirections(d.Pov[pov]).ToHashSet();
        var after = InputId.PovToDirections(value).ToHashSet();
        d.Pov[pov] = value;
        foreach (var dir in before.Where(x => !after.Contains(x)))
            _onInput(new InputEvent(InputId.JoyPov(d.Name, pov, dir), InputPhase.Up));
        foreach (var dir in after.Where(x => !before.Contains(x)))
            _onInput(new InputEvent(InputId.JoyPov(d.Name, pov, dir), InputPhase.Down));
    }

    private void Close(Device d, bool notify)
    {
        _devices.Remove(d);
        try { d.Dev.Unacquire(); } catch { /* ignore */ }
        try { d.Dev.Dispose(); } catch { /* ignore */ }
        if (notify)
        {
            Log.Info($"Controller disconnected: {d.Name}");
            _onDeviceRemoved(d.Name);
        }
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>Sleeps with ~1 ms precision using a high-resolution waitable timer; falls back to Thread.Sleep.</summary>
    private sealed class PreciseSleeper : IDisposable
    {
        private readonly nint _timer;
        private readonly bool _usedTimePeriod;

        public PreciseSleeper()
        {
            _timer = Native.CreateWaitableTimerExW(0, null, Native.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Native.TIMER_ALL_ACCESS);
            if (_timer == 0)
            {
                Native.timeBeginPeriod(1);
                _usedTimePeriod = true;
            }
        }

        public void Sleep(int ms)
        {
            if (_timer != 0)
            {
                long due = -10_000L * ms; // relative, in 100 ns units
                if (Native.SetWaitableTimer(_timer, ref due, 0, 0, 0, false))
                {
                    Native.WaitForSingleObject(_timer, (uint)(ms + 1000));
                    return;
                }
            }
            Thread.Sleep(ms);
        }

        public void Dispose()
        {
            if (_timer != 0) Native.CloseHandle(_timer);
            if (_usedTimePeriod) Native.timeEndPeriod(1);
        }
    }
}
