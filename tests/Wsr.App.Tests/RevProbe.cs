using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>Only for the check of this branch, never committed: does with the real window what a file says, and writes down what happened.</summary>
[Collection(Alone.Name)]
public sealed unsafe partial class RevProbe
{
    [LibraryImport("user32")] private static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW")] private static partial int SystemParametersInfo(uint action, uint a, void* b, uint c);
    [LibraryImport("user32", EntryPoint = "ChangeDisplaySettingsExW")] private static partial int ChangeDisplaySettingsEx(char* device, void* mode, nint window, uint flags, nint parameter);
    [LibraryImport("user32", EntryPoint = "EnumDisplaySettingsW")] private static partial int EnumDisplaySettings(char* device, int number, void* mode);
    [LibraryImport("user32")] private static partial int GetWindowPlacement(nint window, int* placement);
    [LibraryImport("user32")] private static partial int SetCursorPos(int x, int y);
    [LibraryImport("user32")] private static partial void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);
    [LibraryImport("user32")] private static partial void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [LibraryImport("user32")] private static partial int QueryDisplayConfig(uint flags, uint* paths, byte* path, uint* modes, byte* mode, nint topology);
    [LibraryImport("user32")] private static partial int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [LibraryImport("user32")] private static partial int DisplayConfigGetDeviceInfo(int* packet);
    [LibraryImport("user32")] private static partial int DisplayConfigSetDeviceInfo(int* packet);

    private static readonly string Out = Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.Combine(Path.GetTempPath(), "probe.txt");

    private static void Say(string text)
    {
        Console.WriteLine(text);
        System.IO.File.AppendAllText(Out, text + "\n");
    }

    [Fact]
    public void Do()
    {
        if (Environment.GetEnvironmentVariable("PROBE_SCRIPT") is not { Length: > 0 } script) return;
        var folder = Environment.GetEnvironmentVariable("PROBE_FOLDER") ?? Directory.CreateTempSubdirectory("probe-").FullName;
        Directory.CreateDirectory(folder);
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (SetThreadDpiAwarenessContext(-4) == 0) Say("no awareness of scales");
                foreach (var line in System.IO.File.ReadLines(script)) if (line.Trim() is { Length: > 0 } step && step[0] != '#') Step(step.Split(' ', StringSplitOptions.RemoveEmptyEntries), folder);
            }
            catch (Exception error) { fault = error; }
            finally { MainWindow.Current?.Dispose(); s_app?.Kill(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) Say("FAULT " + fault);
        Assert.Null(fault);
    }

    private static System.Diagnostics.Process? s_app;
    private static nint Window => s_app is not null ? User32.FindWindow("wesimracers.window", null) : MainWindow.Current?.Handle ?? 0;
    private static nint Host => User32.FindWindow("wesimracers.host", null);
    [LibraryImport("user32")] private static partial int IsWindowVisible(nint window);

    private static void Until(string what, Func<bool> done, int milliseconds = 20000)
    {
        for (var until = Environment.TickCount64 + milliseconds; !done();)
        {
            if (Environment.TickCount64 > until) { Say($"   GAVE UP waiting: {what}"); return; }
            Pump(40);
        }
        Pump(500);
    }

    private static void App(string[] s, string folder)
    {
        var program = Environment.GetEnvironmentVariable("PROBE_APP")!;
        switch (s[1])
        {
            case "start":
                var start = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = true, WindowStyle = s.Length > 2 && s[2] == "max" ? System.Diagnostics.ProcessWindowStyle.Maximized : s.Length > 2 && s[2] == "min" ? System.Diagnostics.ProcessWindowStyle.Minimized : System.Diagnostics.ProcessWindowStyle.Normal };
                foreach (var arg in new[] { "--data", folder, "--no-sound" }) start.ArgumentList.Add(arg);
                if (s.Length > 2 && s[2] == "background") start.ArgumentList.Add("--background");
                s_app = System.Diagnostics.Process.Start(start);
                if (s.Length > 2 && s[2] == "background") Until("the host", () => Host != 0);
                else Until("the window", () => Window != 0 && IsWindowVisible(Window) != 0);
                break;
            case "again":
                var again = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = true };
                foreach (var arg in new[] { "--data", folder, "--no-sound" }) again.ArgumentList.Add(arg);
                using (var second = System.Diagnostics.Process.Start(again)) second!.WaitForExit(20000);
                Until("the window", () => Window != 0 && IsWindowVisible(Window) != 0);
                break;
            case "sign": User32.PostMessage(Host, 0x8003, 0, 0); Until("the window", () => Window != 0 && IsWindowVisible(Window) != 0); break;
            case "x": User32.PostMessage(Window, User32.WM_CLOSE, 0, 0); Until("closed", () => Window == 0); break;
            case "quit": User32.PostMessage(Host, 0x8004, 0, 0); Ended(); break;
            case "windows-ends":
                Say($"   may end: {User32.SendMessage(Host, User32.WM_QUERYENDSESSION, 0, 0)}");
                User32.SendMessage(Host, User32.WM_ENDSESSION, 1, 0);
                Say($"   file is there when Windows goes on: {System.IO.File.Exists(Path.Combine(folder, "window.json"))}");
                Ended();
                break;
            case "asked-to-close":
                using (var kill = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskkill", $"/pid {s_app!.Id}") { UseShellExecute = false, CreateNoWindow = true })) kill!.WaitForExit();
                Ended();
                break;
            case "log": foreach (var line in Directory.GetFiles(Path.Combine(folder, "logs")).SelectMany(System.IO.File.ReadAllLines).Where(line => line.Contains("error", StringComparison.OrdinalIgnoreCase)).Take(10)) Say("   log: " + line); break;
        }

        static void Ended()
        {
            Say($"   ended: {s_app!.WaitForExit(20000)}");
            s_app.Dispose();
            s_app = null;
        }
    }

    // ---- what Windows says when the desk changes, and in which order ----

    [LibraryImport("user32")] private static partial int GetSystemMetrics(int index);
    private static nint s_ears;
    private static long s_began;

    private static void Listen()
    {
        User32.RegisterWindow("probe.ears", &Ears);
        s_ears = User32.CreateWindowEx(0, "probe.ears", "ears", User32.WS_OVERLAPPEDWINDOW, 960, 400, 940, 620, 0, 0, Kernel32.GetModuleHandle(0), 0);
        User32.ShowWindow(s_ears, 1);
        s_began = Environment.TickCount64;
    }

    [UnmanagedCallersOnly]
    private static nint Ears(nint window, uint message, nuint w, nint l)
    {
        if (message is 0x7E or 0x3 or 0x5 or 0x46 or 0x47 or 0x2E0 or 0x1A or 0x231 or 0x232 or 0x112)
        {
            User32.GetWindowRect(window, out var r);
            var name = message switch { 0x7E => "DISPLAYCHANGE", 0x3 => "MOVE", 0x5 => "SIZE", 0x46 => "POSCHANGING", 0x47 => "POSCHANGED", 0x2E0 => "DPICHANGED", 0x1A => $"SETTINGCHANGE {w:x}", 0x231 => "ENTERSIZEMOVE", 0x232 => "EXITSIZEMOVE", _ => $"SYSCOMMAND {w:x}" };
            Say($"      {Environment.TickCount64 - s_began,6} ms {name,-20} desk {GetSystemMetrics(78)}x{GetSystemMetrics(79)} window {r.Left},{r.Top} {r.Width}x{r.Height}{(User32.IsIconic(window) ? " minimised" : "")}{(User32.IsZoomed(window) ? " maximised" : "")}");
        }
        return User32.DefWindowProc(window, message, w, l);
    }

    // ---- a bar at the upper edge of the screen, as the task bar of Windows 10 can be ----

    [LibraryImport("shell32")] private static partial nuint SHAppBarMessage(uint what, int* data);
    private static nint s_bar;

    private static void Bar(int height)
    {
        // cbSize, hWnd, uCallbackMessage, uEdge, rc, lParam
        var data = stackalloc int[12];
        new Span<int>(data, 12).Clear();
        data[0] = 48;
        if (s_bar == 0)
        {
            User32.RegisterWindow("probe.bar", &Plain);
            s_bar = User32.CreateWindowEx(User32.WS_EX_TOOLWINDOW | User32.WS_EX_TOPMOST, "probe.bar", "bar", User32.WS_POPUP, 0, 0, 100, height, 0, 0, Kernel32.GetModuleHandle(0), 0);
            *(nint*)(data + 2) = s_bar;
            data[4] = 0x8123;
            Say($"   a bar is known: {SHAppBarMessage(0, data)}");
        }
        *(nint*)(data + 2) = s_bar;
        if (height == 0)
        {
            SHAppBarMessage(1, data);
            User32.DestroyWindow(s_bar);
            s_bar = 0;
        }
        else
        {
            (data[5], data[6], data[7], data[8], data[9]) = (1, 0, 0, GetSystemMetrics(0), height);
            SHAppBarMessage(2, data);
            data[9] = data[7] + height;
            SHAppBarMessage(3, data);
            User32.SetWindowPos(s_bar, -1, data[6], data[7], data[8] - data[6], data[9] - data[7], User32.SWP_NOACTIVATE);
            User32.ShowWindow(s_bar, User32.SW_SHOWNOACTIVATE);
        }
        Pump(1200);
    }

    [UnmanagedCallersOnly]
    private static nint Plain(nint window, uint message, nuint w, nint l) => User32.DefWindowProc(window, message, w, l);

    private static string Where()
    {
        if (Window == 0) return "closed";
        User32.GetWindowRect(Window, out var r);
        var p = stackalloc int[11]; p[0] = 44; GetWindowPlacement(Window, p);
        var seen = Screens.All().Sum(screen => Box.FromEdges(r.Left, r.Top, r.Right, r.Bottom).Intersect(screen.Work).Area);
        return $"{r.Left},{r.Top} {r.Width}x{r.Height}{(User32.IsZoomed(Window) ? " maximised" : "")}{(User32.IsIconic(Window) ? " minimised" : "")} dpi={User32.GetDpiForWindow(Window)} seen={100 * seen / Math.Max(1, (long)r.Width * r.Height)}% normal={p[7]},{p[8]} {p[9] - p[7]}x{p[10] - p[8]}";
    }

    private static void Pump(int milliseconds)
    {
        for (var until = Environment.TickCount64 + milliseconds; Environment.TickCount64 < until; Thread.Sleep(5))
            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE))
            {
                User32.TranslateMessage(message);
                User32.DispatchMessage(message);
            }
    }

    private static void Step(string[] s, string folder)
    {
        int N(int i) => int.Parse(s[i]);
        var file = Path.Combine(folder, "window.json");
        switch (s[0])
        {
            case "app": App(s, folder); break;
            case "listen": Listen(); break;
            case "bar": Bar(N(1)); break;
            case "say": Say(string.Join(' ', s[1..])); break;
            case "screens": foreach (var screen in Screens.All()) Say($"   screen {screen.Area.X},{screen.Area.Y} {screen.Area.Width}x{screen.Area.Height} work {screen.Work.X},{screen.Work.Y} {screen.Work.Width}x{screen.Work.Height} main={screen.Primary} scale={screen.Scale} pitch={screen.Pitch} {screen.Id}"); break;
            case "open": MainWindow.Open(new Shell([new GeneralPage()]), new StandInApp(), 0, folder); Pump(60); break;
            case "close": User32.SendMessage(Window, User32.WM_CLOSE, 0, 0); Pump(30); break;
            case "end": MainWindow.Current?.Dispose(); Pump(30); break;
            case "move": User32.SetWindowPos(Window, 0, N(1), N(2), N(3), N(4), User32.SWP_NOZORDER | User32.SWP_NOACTIVATE); Pump(30); break;
            case "show": User32.ShowWindow(Window, N(1)); Pump(200); break;
            case "wait": Pump(N(1)); break;
            case "where": Say($"   {string.Join(' ', s[1..]),-52} {Where()}"); break;
            case "file": Say(System.IO.File.Exists(file) ? "   file " + System.IO.File.ReadAllText(file).ReplaceLineEndings(" ").Replace("  ", "") : "   no file"); break;
            case "forget": System.IO.File.Delete(file); System.IO.File.Delete(file + ".bak"); break;
            case "write": System.IO.File.WriteAllText(file, string.Join(' ', s[1..])); System.IO.File.Delete(file + ".bak"); break;
            case "times":
                var (before, written) = ("", DateTime.MinValue);
                for (var i = 0; i < N(1); i++)
                {
                    MainWindow.Open(new Shell([new GeneralPage()]), new StandInApp(), 0, folder);
                    Pump(20);
                    var now = Where();
                    if (i > 0 && now != before) Say($"   WANDERS at {i}: {before} -> {now}");
                    before = now;
                    // Touched and put back: the file is written each time.
                    if (s.Length > 2 && !User32.IsZoomed(Window))
                    {
                        User32.GetWindowRect(Window, out var r);
                        User32.SetWindowPos(Window, 0, r.Left + 9, r.Top + 7, r.Width, r.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                        User32.SetWindowPos(Window, 0, r.Left, r.Top, r.Width, r.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                    }
                    if (s.Length > 2 && s[2] == "min") User32.ShowWindow(Window, 6);
                    User32.SendMessage(Window, User32.WM_CLOSE, 0, 0);
                    var at = System.IO.File.Exists(file) ? System.IO.File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
                    if (i > 0 && at != written) Say($"   written again at {i}");
                    written = at;
                }
                Say($"   {N(1)} times {string.Join(' ', s[2..])}: {before}");
                break;
            case "work":
                var area = stackalloc int[4]; (area[0], area[1], area[2], area[3]) = (N(1), N(2), N(3), N(4));
                Say($"   work area set: {SystemParametersInfo(0x2F, 0, area, 2)}"); Pump(500); break;
            case "modes":
                var known = new HashSet<string>(); var mode = stackalloc byte[220];
                for (var i = 0; ; i++) { new Span<byte>(mode, 220).Clear(); *(ushort*)(mode + 68) = 220; if (EnumDisplaySettings(null, i, mode) == 0) break; known.Add($"{*(uint*)(mode + 172)}x{*(uint*)(mode + 176)}"); }
                Say("   modes " + string.Join(' ', known)); break;
            case "resolution":
                var wish = stackalloc byte[220]; new Span<byte>(wish, 220).Clear(); *(ushort*)(wish + 68) = 220; EnumDisplaySettings(null, -1, wish);
                *(uint*)(wish + 72) = 0x80000 | 0x100000; *(uint*)(wish + 172) = (uint)N(1); *(uint*)(wish + 176) = (uint)N(2);
                Say($"   resolution {s[1]}x{s[2]}: {ChangeDisplaySettingsEx(null, wish, 0, 0, 0)}"); Pump(2500); break;
            case "scale": Say($"   scale step {s[1]}: {Scale(N(1))}"); Pump(2500); break;
            case "drag":
                SetCursorPos(N(1), N(2)); Pump(60); mouse_event(2, 0, 0, 0, 0); Pump(60);
                Say("   (drag begins)");
                break;
            case "mousethread":
                // The hand moves while Windows' own loop for moving runs on this thread.
                var (x0, y0, x1, y1) = (N(1), N(2), N(3), N(4));
                var hand = new Thread(() =>
                {
                    SetCursorPos(x0, y0); Thread.Sleep(80); mouse_event(2, 0, 0, 0, 0); Thread.Sleep(120);
                    for (var i = 1; i <= 25; i++) { SetCursorPos(x0 + ((x1 - x0) * i / 25), y0 + ((y1 - y0) * i / 25)); Thread.Sleep(15); }
                    Thread.Sleep(400); mouse_event(4, 0, 0, 0, 0);
                });
                hand.Start(); Pump(2500); hand.Join(); Pump(500); break;
            case "keys":
                foreach (var key in s[1..]) keybd_event(Convert.ToByte(key, 16), 0, 0, 0);
                foreach (var key in s[1..].Reverse()) keybd_event(Convert.ToByte(key, 16), 0, 2, 0);
                Pump(900); break;
            default: throw new InvalidOperationException("unknown step " + s[0]);
        }
    }

    /// <summary>What the settings of Windows do when somebody chooses another scale: so many steps from the recommended one.</summary>
    private static string Scale(int steps)
    {
        GetDisplayConfigBufferSizes(2, out var paths, out var modes);
        var path = new byte[paths * 72]; var mode = new byte[modes * 64];
        fixed (byte* p = path) fixed (byte* m = mode)
        {
            var (a, b) = (paths, modes);
            var result = QueryDisplayConfig(2, &a, p, &b, m, 0);
            if (result != 0 || a == 0) return $"no path {result}";
            var packet = stackalloc int[8];
            (packet[0], packet[1], packet[2], packet[3], packet[4]) = (-4, 24, *(int*)p, *(int*)(p + 4), *(int*)(p + 8)); packet[5] = steps;
            return $"{DisplayConfigSetDeviceInfo(packet)}";
        }
    }
}
