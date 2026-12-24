using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;

namespace Wsr.App.Tools;

/// <summary>Measures on the PC it runs on what drawing overlays really costs. Started with --bench and a folder for the results.</summary>
internal static unsafe partial class Bench
{
    private static readonly StringBuilder Report = new();

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        User32.SetProcessDpiAwarenessContext(-4);
        Line($"aot={!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported} windows={Environment.OSVersion.Version} cpus={Environment.ProcessorCount}");
        Line($"start to here: {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms");
        Memory("empty process");
        using var system = new GdiFontSource();
        var fonts = new FontSet([new BuiltInFonts(), system], BuiltInFonts.Family);
        Fonts(fonts, folder);
        Memory("after fonts");
        Overlays(fonts, folder);
        File.WriteAllText(Path.Combine(folder, "bench.txt"), Report.ToString());
        return 0;
    }

    private static void Fonts(FontSet fonts, string folder)
    {
        string[] families = [BuiltInFonts.Family, "Segoe UI", "Bahnschrift", "Bahnschrift SemiCondensed", "Consolas", "Arial", "Tahoma", "Verdana"];
        var list = new DisplayList();
        list.Begin(1000, 34 * families.Length * 2, Rgba.Rgb(0x0F1217));
        var y = 0;
        foreach (var family in families)
        {
            foreach (var weight in (int[])[400, 600])
            {
                list.Text(new Box(8, y, 640, 34), $"{family} {weight}  P12 #827 Ã. Conceição 1:42.318 +0.847 Žukov Жуков 山田", fonts.Get(family, weight, 14), Rgba.Rgb(0xE8ECF1));
                list.Text(new Box(650, y, 340, 34), "FUEL 38.4 L  69%", fonts.Get(family, weight, 22), Rgba.Rgb(0x36D399));
                y += 34;
            }
        }
        using var picture = new Dib(list.Width, list.Height);
        Painter.PaintAll(picture.Surface, list, fonts);
        Png.Save(Path.Combine(folder, "fonts.png"), picture.Surface);
    }

    private static void Overlays(FontSet fonts, string folder)
    {
        const int count = 13, width = 420, height = 220;
        var windows = new List<OverlayWindow>();
        var lists = new (DisplayList Now, DisplayList Before)[count];
        for (var i = 0; i < count; i++)
        {
            var glass = i switch { 10 => Glass.Bitmap, 11 => Glass.Layered, _ => Glass.Solid };
            windows.Add(new OverlayWindow($"bench {i}", new Box(10 + (i % 4 * (width + 10)), 10 + (i / 4 * (height + 10)), width, height), glass, clickThrough: i == 9, passive: false));
            lists[i] = (new DisplayList(), new DisplayList());
        }
        Line($"alpha bitmap attribute: 0x{windows[10].GlassResult:X8}");
        var region = new DirtyRegion();
        for (var i = 0; i < count; i++)
        {
            Compose(lists[i].Now, fonts, i, 0, windows[i].Glass);
            Painter.PaintAll(windows[i].Surface, lists[i].Now, fonts);
            windows[i].Present([windows[i].Surface.Bounds]);
            windows[i].Show(true);
        }
        Pump();
        Memory("13 windows shown");
        Thread.Sleep(300);
        Pump();
        Screenshot(Path.Combine(folder, "screen.png"));

        const int rounds = 1500;
        long compose = 0, compare = 0, paint = 0, present = 0, boxes = 0;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var cpu = Environment.CpuUsage.TotalTime;
        for (var round = 1; round <= rounds; round++)
        {
            for (var i = 0; i < count; i++)
            {
                var (now, before) = (lists[i].Before, lists[i].Now);
                var t0 = Stopwatch.GetTimestamp();
                Compose(now, fonts, i, round, windows[i].Glass);
                var t1 = Stopwatch.GetTimestamp();
                region.Compare(before, now);
                var t2 = Stopwatch.GetTimestamp();
                Painter.Paint(windows[i].Surface, now, fonts, region.Boxes);
                var t3 = Stopwatch.GetTimestamp();
                windows[i].Present(region.Boxes);
                var t4 = Stopwatch.GetTimestamp();
                compose += t1 - t0;
                compare += t2 - t1;
                paint += t3 - t2;
                present += t4 - t3;
                boxes += region.Count;
                lists[i] = (now, before);
            }
            Pump();
        }
        cpu = Environment.CpuUsage.TotalTime - cpu;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        double Micro(long ticks) => ticks * 1e6 / Stopwatch.Frequency / rounds / count;
        Line($"per overlay update: compose {Micro(compose):F1} us, compare {Micro(compare):F1} us, paint {Micro(paint):F1} us, present {Micro(present):F1} us, boxes {boxes / (double)rounds / count:F2}");
        Line($"allocated during {rounds} rounds: {allocated} bytes; cpu {cpu.TotalMilliseconds:F0} ms");
        Memory("after drawing");
        Compositor(windows, lists[0].Now, fonts);
        foreach (var window in windows) window.Dispose();
    }

    /// <summary>A table like Relative: 6 rows, 10 columns, a few cells change each round.</summary>
    private static void Compose(DisplayList list, FontSet fonts, int seed, int round, Glass glass)
    {
        var text = fonts.Get(BuiltInFonts.Family, 600, 14);
        var small = fonts.Get(BuiltInFonts.Family, 500, 11);
        list.Begin(420, 220, glass == Glass.Solid ? Rgba.Rgb(0x0F1217) : Rgba.Transparent);
        if (glass != Glass.Solid) list.Fill(new Box(0, 0, 420, 220), new Rgba(0x8010141A), 10);
        Span<char> number = stackalloc char[16];
        for (var row = 0; row < 7; row++)
        {
            var y = 6 + (row * 30);
            if (row == 3) list.Fill(new Box(4, y, 412, 28), Rgba.Rgb(0x1E2A3A), 4);
            for (var column = 0; column < 10; column++)
            {
                var box = new Box(8 + (column * 41), y, 38, 28);
                var value = column < 7 ? (row * 100) + column + seed : (row * 1000) + (column * 10) + round;
                if (row == 0)
                {
                    list.Text(box, "HEAD", small, Rgba.Rgb(0x7D8794), TextAlign.Center);
                    continue;
                }
                value.TryFormat(number, out var length);
                list.Text(box, number[..length], text, Rgba.Rgb(column == 3 ? 0x36D399 : 0xE8ECF1), TextAlign.Right);
            }
        }
    }

    /// <summary>Counts how often Windows had to build a new screen picture while only our windows changed.</summary>
    private static void Compositor(List<OverlayWindow> windows, DisplayList list, FontSet fonts)
    {
        if (!NativeLibrary.TryLoad("dcomp.dll", out var library) || !NativeLibrary.TryGetExport(library, "DCompositionGetFrameId", out var address))
        {
            Line("compositor frame counter: not available");
            return;
        }
        var frameId = (delegate* unmanaged<int, ulong*, int>)address;
        ulong Frame()
        {
            ulong id = 0;
            var result = frameId(2, &id);
            return result == 0 ? id : 0;
        }
        void Count(string name, int updatesPerSecond, bool passive, bool pacemaker)
        {
            foreach (var window in windows)
            {
                var on = passive && !(pacemaker && ReferenceEquals(window, windows[0])) ? 1 : 0;
                Dwm.DwmSetWindowAttribute(window.Handle, Dwm.PassiveUpdateMode, on, sizeof(int));
            }
            Thread.Sleep(200);
            var first = Frame();
            var watch = Stopwatch.StartNew();
            var steps = 0;
            while (watch.ElapsedMilliseconds < 2000)
            {
                if (updatesPerSecond > 0 && watch.Elapsed.TotalSeconds * updatesPerSecond >= steps)
                {
                    steps++;
                    for (var i = pacemaker || !passive ? 0 : 1; i < windows.Count; i++) windows[i].Present([new Box(20 + (steps % 50), 20, 40, 20)]);
                }
                Pump();
                Thread.Sleep(1);
            }
            Line($"compositor frames per second, {name}: {(Frame() - first) / watch.Elapsed.TotalSeconds:F1} (updates per second {steps / watch.Elapsed.TotalSeconds:F1})");
        }
        Line($"passive attribute: 0x{Dwm.DwmSetWindowAttribute(windows[0].Handle, Dwm.PassiveUpdateMode, 1, sizeof(int)):X8}");
        Count("nothing changes", 0, false, false);
        Count("13 normal windows", 10, false, false);
        Count("12 passive windows only", 10, true, false);
        Count("12 passive windows and one pacemaker", 10, true, true);
    }

    private static void Pump()
    {
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
    }

    private static void Screenshot(string path)
    {
        int width = User32.GetSystemMetrics(0), height = User32.GetSystemMetrics(1);
        using var picture = new Dib(width, height);
        var screen = User32.GetDC(0);
        Gdi32.BitBlt(picture.Dc, 0, 0, width, height, screen, 0, 0, Gdi32.SRCCOPY);
        User32.ReleaseDC(0, screen);
        Gdi32.GdiFlush();
        for (long i = 0; i < (long)width * height; i++) picture.Surface.Pixels[i] |= 0xFF000000;
        Png.Save(path, picture.Surface);
    }

    private static void Memory(string moment)
    {
        var memory = new ProcessMemory { Size = (uint)sizeof(ProcessMemory) };
        if (!Kernel32.GetProcessMemoryInfo(Kernel32.GetCurrentProcess(), ref memory, memory.Size)) Line($"memory call failed: {Marshal.GetLastPInvokeError()}");
        Line($"memory, {moment}: private working set {memory.PrivateWorkingSet / 1048576.0:F1} MB, commit {memory.PrivateUsage / 1048576.0:F1} MB, working set {memory.WorkingSet / 1048576.0:F1} MB");
    }

    private static void Line(string text) => Report.AppendLine(text);
}
