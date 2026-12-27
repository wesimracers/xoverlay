using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using InputForge.Core;

namespace InputForge.Platform;

/// <summary>
/// Executes output commands on its own thread, in order. Producers (hook / controller threads) never block:
/// if the queue is somehow full, the command is dropped and logged rather than stalling system input.
/// </summary>
internal sealed class OutputExecutor : IDisposable
{
    private readonly BlockingCollection<OutputCommand> _queue = new(new ConcurrentQueue<OutputCommand>(), 4096);
    private readonly Thread _thread;
    private readonly Action<string> _onError;
    private long _dropped;

    public OutputExecutor(Action<string> onError)
    {
        _onError = onError;
        _thread = new Thread(Run) { IsBackground = true, Name = "InputForge output", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Enqueue(OutputCommand cmd)
    {
        if (!_queue.TryAdd(cmd) && Interlocked.Increment(ref _dropped) % 100 == 1)
            Log.Warn("Output queue full; dropping commands.");
    }

    private void Run()
    {
        foreach (var cmd in _queue.GetConsumingEnumerable())
        {
            try
            {
                Execute(cmd);
            }
            catch (Exception ex)
            {
                Log.Error($"Output {cmd.GetType().Name} failed", ex);
            }
        }
    }

    private void Execute(OutputCommand cmd)
    {
        switch (cmd)
        {
            case KeyOutput k:
                Send(KeyInput(k.Vk, k.Down));
                break;
            case MouseOutput m:
                Send(MouseInput(m.Button, m.Down));
                break;
            case TypeTextOutput t:
                Send(TextInputs(t.Text));
                break;
            case LaunchOutput l:
                // Launching can take a moment (disk, shell); keep the key queue moving.
                ThreadPool.QueueUserWorkItem(_ => Launch(l));
                break;
        }
    }

    private static void Send(params Native.INPUT[] inputs)
    {
        if (inputs.Length == 0) return;
        uint sent = Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
        if (sent != inputs.Length)
            Log.Warn($"SendInput delivered {sent}/{inputs.Length} events (target app may be running as administrator; run InputForge as administrator too).");
    }

    private static bool IsExtended(int vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 // PgUp PgDn End Home arrows
        or 0x2C or 0x2D or 0x2E // PrintScreen Insert Delete
        or 0x5B or 0x5C or 0x5D // Win keys, Apps
        or 0x6F or 0x90 // NumDivide, NumLock
        or 0xA3 or 0xA5 // RCtrl RAlt
        or (>= 0xA6 and <= 0xB7); // browser / volume / media / launch keys

    private static Native.INPUT KeyInput(int vk, bool down)
    {
        uint scanEx = Native.MapVirtualKeyW((uint)vk, Native.MAPVK_VK_TO_VSC_EX);
        bool ext = IsExtended(vk) || (scanEx & 0xFF00) is 0xE000 or 0xE100;
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            u = new Native.InputUnion
            {
                ki = new Native.KEYBDINPUT
                {
                    wVk = (ushort)vk,
                    wScan = (ushort)(scanEx & 0xFF),
                    dwFlags = (down ? 0 : Native.KEYEVENTF_KEYUP) | (ext ? Native.KEYEVENTF_EXTENDEDKEY : 0),
                    dwExtraInfo = Native.InjectedTag,
                },
            },
        };
    }

    private static Native.INPUT MouseInput(MouseButton b, bool down)
    {
        uint flags, data = 0;
        switch (b)
        {
            case MouseButton.Left: flags = down ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP; break;
            case MouseButton.Right: flags = down ? Native.MOUSEEVENTF_RIGHTDOWN : Native.MOUSEEVENTF_RIGHTUP; break;
            case MouseButton.Middle: flags = down ? Native.MOUSEEVENTF_MIDDLEDOWN : Native.MOUSEEVENTF_MIDDLEUP; break;
            case MouseButton.X1: flags = down ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP; data = Native.XBUTTON1; break;
            case MouseButton.X2: flags = down ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP; data = Native.XBUTTON2; break;
            case MouseButton.WheelUp: flags = Native.MOUSEEVENTF_WHEEL; data = unchecked((uint)Native.WHEEL_DELTA); break;
            case MouseButton.WheelDown: flags = Native.MOUSEEVENTF_WHEEL; data = unchecked((uint)-Native.WHEEL_DELTA); break;
            case MouseButton.WheelRight: flags = Native.MOUSEEVENTF_HWHEEL; data = unchecked((uint)Native.WHEEL_DELTA); break;
            case MouseButton.WheelLeft: flags = Native.MOUSEEVENTF_HWHEEL; data = unchecked((uint)-Native.WHEEL_DELTA); break;
            default: return default;
        }
        return new Native.INPUT
        {
            type = Native.INPUT_MOUSE,
            u = new Native.InputUnion { mi = new Native.MOUSEINPUT { mouseData = data, dwFlags = flags, dwExtraInfo = Native.InjectedTag } },
        };
    }

    private static Native.INPUT[] TextInputs(string text)
    {
        var list = new List<Native.INPUT>(text.Length * 2);
        foreach (char c in text)
        {
            switch (c)
            {
                case '\r':
                    continue;
                case '\n':
                    list.Add(KeyInput(0x0D, true));
                    list.Add(KeyInput(0x0D, false));
                    continue;
                case '\t':
                    list.Add(KeyInput(0x09, true));
                    list.Add(KeyInput(0x09, false));
                    continue;
            }
            foreach (bool down in new[] { true, false })
            {
                list.Add(new Native.INPUT
                {
                    type = Native.INPUT_KEYBOARD,
                    u = new Native.InputUnion
                    {
                        ki = new Native.KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = c,
                            dwFlags = Native.KEYEVENTF_UNICODE | (down ? 0 : Native.KEYEVENTF_KEYUP),
                            dwExtraInfo = Native.InjectedTag,
                        },
                    },
                });
            }
        }
        return list.ToArray();
    }

    private void Launch(LaunchOutput l)
    {
        try
        {
            var path = Environment.ExpandEnvironmentVariables(l.Path.Trim().Trim('"'));
            var psi = new ProcessStartInfo
            {
                FileName = path,
                Arguments = l.Arguments is null ? "" : Environment.ExpandEnvironmentVariables(l.Arguments),
                UseShellExecute = true, // handles .exe, documents, folders, URLs, ms-settings:, shell:AppsFolder\...
            };
            if (l.WorkingDirectory is not null)
                psi.WorkingDirectory = Environment.ExpandEnvironmentVariables(l.WorkingDirectory);
            else if (File.Exists(path) && Path.GetDirectoryName(path) is { Length: > 0 } dir)
                psi.WorkingDirectory = dir;
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error($"Launch failed for '{l.Path}'", ex);
            _onError($"Could not open \"{l.Path}\": {ex.Message}");
        }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}
