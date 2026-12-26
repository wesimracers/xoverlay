using Wsr.App.Native;
using Wsr.Core.Buttons;

namespace Wsr.App.Input;

/// <summary>What a hook has seen.</summary>
/// <param name="Wheel">Only for the mouse wheel: how far, 120 is one notch.</param>
internal readonly record struct HookEvent(InputId Input, bool Down, int Wheel);

/// <summary>
/// The thread that Windows asks about every key, and about every move of the mouse while a mouse button is blocked. The
/// whole PC waits for each answer, so an answer is one look into a table: no lock, no new memory, nothing that waits. What
/// happened goes into a ring; the input thread does the rest. Exists only while something has to be blocked.
/// </summary>
internal sealed unsafe class HookThread : IDisposable
{
    private const uint Adapt = User32.WM_APP, Renew = User32.WM_APP + 1, Forget = User32.WM_APP + 2;
    private const int KeyboardHook = 13, MouseHook = 14, RingSize = 256;
    private const byte IsDown = 4;
    /// <summary>Milliseconds. The slowest keyboard starts to repeat a held key after one second. A press after a longer silence is a new one: its release got lost.</summary>
    private const uint LongestPause = 1200;

    // Windows calls static functions, and there is only one keyboard: so there is one of everything.
    private static readonly uint[] Ring = new uint[RingSize], KeyTimes = new uint[256];
    private static readonly byte[] KeyStates = new byte[256], ButtonStates = new byte[16];
    private static volatile byte[]? _keyAnswers, _mouseAnswers;
    private static volatile uint _endsAt;
    private static int _written, _keyPresses, _mouseMoves;
    private static nint _news;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private int _read;

    /// <param name="news">Event that is set when there is something to <see cref="TryRead"/>.</param>
    public HookThread(nint news)
    {
        (_news, _read) = (news, _written);
        _thread = new Thread(Run) { Name = "hooks", IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
        _ready.Wait(2000);
    }

    /// <summary>Counts every key press on the PC, for the <see cref="HookWitness"/>.</summary>
    public static int KeyPresses => Volatile.Read(ref _keyPresses);
    /// <summary>Counts everything the mouse does.</summary>
    public static int MouseMoves => Volatile.Read(ref _mouseMoves);

    /// <summary>Windows refused a hook.</summary>
    public bool Failed { get; private set; }

    /// <summary>A key is down that no other program knows about.</summary>
    public static bool HoldsBack => KeyStates.AsSpan().ContainsAny((byte)(IsDown | ButtonPlan.Block), (byte)(IsDown | ButtonPlan.Block | ButtonPlan.Tell));

    /// <summary>New answers. Without any for the keyboard or the mouse, that hook is taken out.</summary>
    /// <param name="seconds">After this time nothing is blocked any more, whatever happens to the rest of the app. 0 = no end.</param>
    public void Use(byte[]? keys, byte[]? mouse, int seconds = 0)
    {
        _endsAt = seconds == 0 ? 0 : (uint)Environment.TickCount64 + (uint)(seconds * 1000) | 1;
        var before = (_keyAnswers is null, _mouseAnswers is null);
        (_keyAnswers, _mouseAnswers) = (keys, mouse);
        if (before != (keys is null, mouse is null)) InputApi.PostThreadMessage(_threadId, Adapt, 0, 0);
    }

    /// <summary>Puts fresh hooks in.</summary>
    public void Reinstall() => InputApi.PostThreadMessage(_threadId, Renew, 0, 0);

    /// <summary>Releases may have been missed: every key counts as up.</summary>
    public void ForgetKeys() => InputApi.PostThreadMessage(_threadId, Forget, 0, 0);

    /// <summary>For the input thread. <paramref name="lost"/> is true when it was away for so long that events were overwritten.</summary>
    public bool TryRead(out HookEvent happened, out bool lost)
    {
        var written = Volatile.Read(ref _written);
        lost = written - _read > RingSize;
        if (lost) _read = written;
        happened = default;
        if (_read == written) return false;
        var packed = Ring[_read++ & (RingSize - 1)];
        var (code, mods, down) = ((int)(packed & 0xFF), (KeyMods)((packed >> 8) & 15), (packed & 0x1000) != 0);
        happened = new HookEvent((packed & 0x2000) == 0 ? InputId.Key(code, mods) : InputId.Mouse((MouseButton)code), down, (int)(packed >> 16));
        return true;
    }

    private void Run()
    {
        _threadId = InputApi.GetCurrentThreadId();
        User32.PeekMessage(out _, 0, 0, 0, 0);      // from now on this thread can receive messages
        _ready.Set();
        nint keyboard = 0, mouse = 0;
        while (User32.GetMessage(out var message, 0, 0, 0) > 0)
        {
            switch (message.Id)
            {
                case Adapt or Renew:
                    Install(ref keyboard, KeyboardHook, _keyAnswers is not null, message.Id == Renew);
                    Install(ref mouse, MouseHook, _mouseAnswers is not null, message.Id == Renew);
                    Failed = (keyboard == 0 && _keyAnswers is not null) || (mouse == 0 && _mouseAnswers is not null);
                    if (Failed) InputApi.SetEvent(_news);
                    break;
                case Forget:
                    Array.Clear(KeyStates);
                    Array.Clear(ButtonStates);
                    break;
            }
        }
        Install(ref keyboard, KeyboardHook, wanted: false, fresh: false);
        Install(ref mouse, MouseHook, wanted: false, fresh: false);
    }

    /// <summary>
    /// The new hook goes in before the old one comes out, so no key slips through. No event can reach both: Windows only
    /// calls while this thread waits for messages, and it does not in between.
    /// </summary>
    private static void Install(ref nint hook, int kind, bool wanted, bool fresh)
    {
        if (hook != 0 == wanted && !(fresh && wanted)) return;
        var old = hook;
        hook = !wanted ? 0 : InputApi.SetWindowsHookEx(kind, kind == KeyboardHook ? &OnKey : &OnMouse, Kernel32.GetModuleHandle(0), 0);
        if (old != 0) InputApi.UnhookWindowsHookEx(old);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static nint OnKey(int code, nuint message, void* hit)
    {
        const nuint keyDown = 0x100, systemKeyDown = 0x104;
        const uint unicode = 0xE7;
        ref readonly var key = ref *(KeyHit*)hit;
        if (code < 0 || key.Extra == InputApi.Ours || key.Key is 0 or >= 255 or unicode || _keyAnswers is not { } answers) return InputApi.CallNextHookEx(0, code, message, hit);
        var down = message is keyDown or systemKeyDown;
        if (down) _keyPresses++;
        var modifiers = HeldModifiers();
        // A repeated press and the release get the answer of the first press, also when the table has changed since: a
        // program that has seen a key go down must see it come up. Windows tells here how the key was before this event,
        // so a key that is down already was pressed before there was a hook.
        var answer = KeyStates[key.Key];
        if (down && (answer == 0 || key.Time - KeyTimes[key.Key] > LongestPause))
            answer = User32.GetAsyncKeyState((int)key.Key) < 0 || Ended(key.Time) ? IsDown : (byte)(answers[(key.Key * 16) + modifiers] | IsDown);
        KeyStates[key.Key] = down ? answer : (byte)0;
        KeyTimes[key.Key] = key.Time;
        if ((answer & ButtonPlan.Tell) != 0) Write(key.Key | (modifiers << 8), down);
        return (answer & ButtonPlan.Block) != 0 ? 1 : InputApi.CallNextHookEx(0, code, message, hit);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static nint OnMouse(int code, nuint message, void* hit)
    {
        const nuint move = 0x200;
        _mouseMoves++;
        ref readonly var mouse = ref *(MouseHit*)hit;
        if (message == move || code < 0 || mouse.Extra == InputApi.Ours || _mouseAnswers is not { } answers) return InputApi.CallNextHookEx(0, code, message, hit);
        var turned = (short)(mouse.Data >> 16);
        var (button, down) = message switch
        {
            0x201 => (MouseButton.Left, true), 0x202 => (MouseButton.Left, false), 0x204 => (MouseButton.Right, true), 0x205 => (MouseButton.Right, false),
            0x207 => (MouseButton.Middle, true), 0x208 => (MouseButton.Middle, false), 0x20B => (turned == 1 ? MouseButton.X1 : MouseButton.X2, true), 0x20C => (turned == 1 ? MouseButton.X1 : MouseButton.X2, false),
            0x20A => (turned > 0 ? MouseButton.WheelUp : MouseButton.WheelDown, true), 0x20E => (turned > 0 ? MouseButton.WheelRight : MouseButton.WheelLeft, true),
            _ => ((MouseButton)15, false),
        };
        var answer = down && (int)button < answers.Length && !Ended(mouse.Time) ? answers[(int)button] : ButtonStates[(int)button];
        ButtonStates[(int)button] = down ? answer : (byte)0;
        if ((answer & ButtonPlan.Tell) != 0) Write((uint)button | 0x2000 | (button >= MouseButton.WheelUp ? (uint)Math.Abs(turned) << 16 : 0), down);
        return (answer & ButtonPlan.Block) != 0 ? 1 : InputApi.CallNextHookEx(0, code, message, hit);
    }

    private static bool Ended(uint time) => _endsAt is > 0 and var end && (int)(time - end) > 0;

    /// <summary>Asked fresh every time: a remembered Ctrl whose release got lost would change what every key does.</summary>
    internal static uint HeldModifiers() => Held(0x11, KeyMods.Ctrl) | Held(0x10, KeyMods.Shift) | Held(0x12, KeyMods.Alt) | Held(0x5B, KeyMods.Win) | Held(0x5C, KeyMods.Win);

    private static uint Held(int key, KeyMods mod) => User32.GetAsyncKeyState(key) < 0 ? (uint)mod : 0;

    private static void Write(uint packed, bool down)
    {
        Ring[_written & (RingSize - 1)] = packed | (down ? 0x1000u : 0);
        Volatile.Write(ref _written, _written + 1);
        InputApi.SetEvent(_news);
    }

    public void Dispose()
    {
        InputApi.PostThreadMessage(_threadId, User32.WM_QUIT, 0, 0);
        _thread.Join(2000);
        (_keyAnswers, _mouseAnswers) = (null, null);
        Array.Clear(KeyStates);
        Array.Clear(ButtonStates);
        _ready.Dispose();
    }
}
