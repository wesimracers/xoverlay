using Wsr.App.Native;
using Wsr.Core.Buttons;

namespace Wsr.App.Input;

/// <summary>
/// Watches keys and mouse buttons without standing in their way: Windows sends a copy of every event, whatever program is
/// in front. Belongs to the input thread, which hands over its messages.
/// </summary>
internal sealed unsafe class RawInput : IDisposable
{
    private const uint Input = 0xFF;
    private const ushort Desktop = 1, Mouse = 2, Keyboard = 6;
    private readonly nint _window;
    private bool _keys, _mouse;

    public RawInput()
    {
        const int onlyMessages = -3;
        _window = User32.CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, onlyMessages, 0, Kernel32.GetModuleHandle(0), 0);
    }

    public bool HearsKeys => _keys;

    public void Use(bool keys, bool mouse)
    {
        if (keys != _keys) Register(Keyboard, _keys = keys);
        if (mouse != _mouse) Register(Mouse, _mouse = mouse);
    }

    private void Register(ushort usage, bool on)
    {
        const uint alsoInBackground = 0x100, remove = 1;
        var device = new RawDevice { Page = Desktop, Usage = usage, Flags = on ? alsoInBackground : remove, Window = on ? _window : 0 };
        InputApi.RegisterRawInputDevices(&device, 1, (uint)sizeof(RawDevice));
    }

    /// <summary>Adds what this message tells about. Our own keys are left out.</summary>
    public static void Read(in Message message, List<HookEvent> happened)
    {
        const uint wholeEvent = 0x10000003;
        const uint headerSize = 24;
        if (message.Id != Input) return;
        RawEvent data;
        var size = (uint)sizeof(RawEvent);
        if (InputApi.GetRawInputData(message.L, wholeEvent, &data, ref size, headerSize) is 0 or uint.MaxValue) return;
        if (data.Type == 1 && data.KeyExtra != InputApi.Ours) ReadKey(data, happened);
        else if (data.Type == 0 && data.MouseExtra != InputApi.Ours && data.MouseButtons != 0) ReadMouse(data, happened);
    }

    private static void ReadKey(in RawEvent data, List<HookEvent> happened)
    {
        const int up = 1, right = 2, rightShiftScan = 0x36, unicode = 0xE7;
        // Exactly what the hook leaves out too: the HookWitness compares both.
        if (data.Key is 0 or unicode or >= 255) return;
        var isRight = (data.KeyFlags & right) != 0;
        var key = data.Key switch { 0x10 => data.KeyScan == rightShiftScan ? 0xA1 : 0xA0, 0x11 => isRight ? 0xA3 : 0xA2, 0x12 => isRight ? 0xA5 : 0xA4, _ => data.Key };
        happened.Add(new HookEvent(InputId.Key(key, (KeyMods)HookThread.HeldModifiers()), (data.KeyFlags & up) == 0, 0));
    }

    /// <summary>Two bits per button: went down, went up.</summary>
    private static void ReadMouse(in RawEvent data, List<HookEvent> happened)
    {
        const int wheel = 0x400, sideways = 0x800;
        for (var button = MouseButton.Left; button <= MouseButton.X2; button++)
        {
            var bits = data.MouseButtons >> ((int)button * 2);
            if ((bits & 1) != 0) happened.Add(new HookEvent(InputId.Mouse(button), true, 0));
            if ((bits & 2) != 0) happened.Add(new HookEvent(InputId.Mouse(button), false, 0));
        }
        var turned = data.MouseWheel;
        if ((data.MouseButtons & wheel) != 0) happened.Add(new HookEvent(InputId.Mouse(turned > 0 ? MouseButton.WheelUp : MouseButton.WheelDown), true, Math.Abs(turned)));
        if ((data.MouseButtons & sideways) != 0) happened.Add(new HookEvent(InputId.Mouse(turned > 0 ? MouseButton.WheelRight : MouseButton.WheelLeft), true, Math.Abs(turned)));
    }

    public void Dispose()
    {
        Use(keys: false, mouse: false);
        User32.DestroyWindow(_window);
    }
}
