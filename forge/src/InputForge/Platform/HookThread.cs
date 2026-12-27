using InputForge.Core;

namespace InputForge.Platform;

/// <summary>
/// Installs low-level keyboard and mouse hooks on a dedicated thread with its own message loop,
/// so a busy UI can never delay system input. The handler returns true to block the event.
/// Hooks are re-installed periodically because Windows silently removes a low-level hook that
/// ever exceeds the system hook timeout (e.g. during a heavy system stall).
/// </summary>
internal sealed class HookThread : IDisposable
{
    private const uint RehookIntervalMs = 60_000;

    private readonly Func<InputEvent, bool> _handler;
    private readonly Native.LowLevelProc _kbProc;   // kept in fields so the GC never collects the callbacks
    private readonly Native.LowLevelProc _mouseProc;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new();
    private nint _kbHook, _mouseHook;
    private uint _threadId;
    private long _errors;

    public HookThread(Func<InputEvent, bool> handler)
    {
        _handler = handler;
        _kbProc = KeyboardProc;
        _mouseProc = MouseProc;
        _thread = new Thread(Run) { IsBackground = true, Name = "InputForge hooks", Priority = ThreadPriority.Highest };
    }

    public bool IsRunning => _kbHook != 0 && _mouseHook != 0;

    public void Start()
    {
        _thread.Start();
        _started.Wait(TimeSpan.FromSeconds(5));
    }

    private void Run()
    {
        _threadId = Native.GetCurrentThreadId();
        Install();
        _started.Set();
        var timer = Native.SetTimer(0, 0, RehookIntervalMs, 0);
        try
        {
            while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (msg.message == Native.WM_TIMER && msg.hwnd == 0)
                {
                    Uninstall();
                    Install();
                }
            }
        }
        finally
        {
            Native.KillTimer(0, timer);
            Uninstall();
        }
    }

    private void Install()
    {
        var hMod = Native.GetModuleHandleW(null);
        _kbHook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _mouseHook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _mouseProc, hMod, 0);
        if (_kbHook == 0 || _mouseHook == 0)
            Log.Error($"Installing input hooks failed (keyboard={_kbHook != 0}, mouse={_mouseHook != 0}, win32 error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
    }

    private void Uninstall()
    {
        if (_kbHook != 0) Native.UnhookWindowsHookEx(_kbHook);
        if (_mouseHook != 0) Native.UnhookWindowsHookEx(_mouseHook);
        _kbHook = _mouseHook = 0;
    }

    private bool SafeHandle(InputEvent e)
    {
        try
        {
            return _handler(e);
        }
        catch (Exception ex)
        {
            // An exception must never escape into the native hook chain.
            if (Interlocked.Increment(ref _errors) <= 20) Log.Error("Input handler failed", ex);
            return false;
        }
    }

    private unsafe nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            var k = (Native.KBDLLHOOKSTRUCT*)lParam;
            if (k->dwExtraInfo != Native.InjectedTag)
            {
                int msg = (int)wParam;
                bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
                bool up = msg is Native.WM_KEYUP or Native.WM_SYSKEYUP;
                int vk = (int)k->vkCode;
                // 0xE7 = VK_PACKET (injected Unicode characters), 0xFF = reserved/no key.
                if ((down || up) && vk is > 0 and < 0xFF and not 0xE7)
                {
                    if (SafeHandle(new InputEvent(InputId.Key(vk), down ? InputPhase.Down : InputPhase.Up)))
                        return 1;
                }
            }
        }
        return Native.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private unsafe nint MouseProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            if (msg != Native.WM_MOUSEMOVE)
            {
                var m = (Native.MSLLHOOKSTRUCT*)lParam;
                if (m->dwExtraInfo != Native.InjectedTag)
                {
                    InputEvent? e = msg switch
                    {
                        Native.WM_LBUTTONDOWN => new(InputId.Mouse(MouseButton.Left), InputPhase.Down),
                        Native.WM_LBUTTONUP => new(InputId.Mouse(MouseButton.Left), InputPhase.Up),
                        Native.WM_RBUTTONDOWN => new(InputId.Mouse(MouseButton.Right), InputPhase.Down),
                        Native.WM_RBUTTONUP => new(InputId.Mouse(MouseButton.Right), InputPhase.Up),
                        Native.WM_MBUTTONDOWN => new(InputId.Mouse(MouseButton.Middle), InputPhase.Down),
                        Native.WM_MBUTTONUP => new(InputId.Mouse(MouseButton.Middle), InputPhase.Up),
                        Native.WM_XBUTTONDOWN or Native.WM_XBUTTONUP => XButton(m->mouseData, msg == Native.WM_XBUTTONDOWN),
                        Native.WM_MOUSEWHEEL => new(InputId.Mouse(WheelDelta(m->mouseData) > 0 ? MouseButton.WheelUp : MouseButton.WheelDown), InputPhase.Tap),
                        Native.WM_MOUSEHWHEEL => new(InputId.Mouse(WheelDelta(m->mouseData) > 0 ? MouseButton.WheelRight : MouseButton.WheelLeft), InputPhase.Tap),
                        _ => null,
                    };
                    if (e is { } ev && SafeHandle(ev))
                        return 1;
                }
            }
        }
        return Native.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private static short WheelDelta(uint mouseData) => unchecked((short)(mouseData >> 16));

    private static InputEvent? XButton(uint mouseData, bool down)
    {
        uint which = mouseData >> 16;
        var b = which == Native.XBUTTON1 ? MouseButton.X1 : which == Native.XBUTTON2 ? MouseButton.X2 : (MouseButton?)null;
        return b is null ? null : new InputEvent(InputId.Mouse(b.Value), down ? InputPhase.Down : InputPhase.Up);
    }

    public void Dispose()
    {
        if (_threadId != 0) Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
        _started.Dispose();
    }
}
