using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Buttons;
using Wsr.Core.Util;

namespace Wsr.App.Input;

/// <summary>
/// Key combinations that Windows itself keeps for us. They work with any program in front and need no hook and no thread:
/// a small invisible window on the window thread gets the message. Windows tells only the press, so while a key is held
/// the release is looked for.
/// </summary>
internal sealed unsafe class HotKeys : IDisposable
{
    private const string ClassName = "wesimracers.hotkeys";
    private const nuint ReleaseTimer = 1;
    private static HotKeys? _instance;
    private readonly Action<InputId, bool> _pressed;
    private readonly Dictionary<int, InputId> _registered = [];
    private readonly List<InputId> _held = [];
    private readonly nint _window;
    private int _lastId;

    /// <param name="pressed">Called on this thread with true for the press and false for the release.</param>
    public HotKeys(Action<InputId, bool> pressed)
    {
        (_instance, _pressed) = (this, pressed);
        fixed (char* name = ClassName)
        {
            var type = new WindowClass { Size = (uint)sizeof(WindowClass), Procedure = &Handler, Instance = Kernel32.GetModuleHandle(0), ClassName = name };
            User32.RegisterClassEx(type);
        }
        const int onlyMessages = -3;
        _window = User32.CreateWindowEx(0, ClassName, "", 0, 0, 0, 0, 0, onlyMessages, 0, Kernel32.GetModuleHandle(0), 0);
    }

    /// <summary>Combinations that another program already owns.</summary>
    public IReadOnlyList<InputId> Taken { get; private set; } = [];

    public void Use(IReadOnlyList<InputId> keys)
    {
        foreach (var (id, key) in _registered.ToArray())
        {
            if (keys.Contains(key)) continue;
            InputApi.UnregisterHotKey(_window, id);
            _registered.Remove(id);
        }
        var taken = new List<InputId>();
        foreach (var key in keys)
        {
            const uint once = 0x4000;
            if (_registered.ContainsValue(key)) continue;
            var modifiers = (key.Mods.HasFlag(KeyMods.Alt) ? 1u : 0) | (key.Mods.HasFlag(KeyMods.Ctrl) ? 2u : 0) | (key.Mods.HasFlag(KeyMods.Shift) ? 4u : 0) | (key.Mods.HasFlag(KeyMods.Win) ? 8u : 0);
            _lastId = (_lastId + 1) & 0x3FFF;
            if (InputApi.RegisterHotKey(_window, _lastId, modifiers | once, (uint)key.Plain.Code)) _registered[_lastId] = key;
            else taken.Add(key);
        }
        Taken = taken;
    }

    private void Receive(uint message, nuint w)
    {
        const uint hotKey = 0x312, releaseCheckMilliseconds = 30;
        if (message == hotKey && _registered.TryGetValue((int)w, out var key))
        {
            if (_held.Contains(key)) return;
            _held.Add(key);
            User32.SetTimer(_window, ReleaseTimer, releaseCheckMilliseconds, 0);
            _pressed(key, true);
        }
        if (message != User32.WM_TIMER) return;
        foreach (var held in _held.ToArray())
        {
            if (User32.GetAsyncKeyState(held.Plain.Code) < 0) continue;
            _held.Remove(held);
            _pressed(held, false);
        }
        if (_held.Count == 0) User32.KillTimer(_window, ReleaseTimer);
    }

    [UnmanagedCallersOnly]
    private static nint Handler(nint handle, uint message, nuint w, nint l)
    {
        try
        {
            _instance?.Receive(message, w);
        }
        catch (Exception error)
        {
            Log.Error("hotkeys", error);
        }
        return User32.DefWindowProc(handle, message, w, l);
    }

    public void Dispose()
    {
        _instance = null;
        Use([]);
        User32.DestroyWindow(_window);
    }
}
