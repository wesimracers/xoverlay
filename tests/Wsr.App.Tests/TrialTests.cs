using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

[Collection(Alone.Name)]
public sealed partial class TrialTests
{
    [Fact]
    public void Film()
    {
        var folder = Path.GetFullPath(Environment.GetEnvironmentVariable("FILM") ?? "film");
        Directory.CreateDirectory(folder);
        var race = new RaceState(NoKnowledge.Instance);
        Overlay[] overlays = [new StandingsOverlay(), new RelativeOverlay(), new MapOverlay(), new InfoOverlay(), new HeartOverlay(), new WindOverlay(), new FuelOverlay(), new TyresOverlay(), new WeatherOverlay()];
        using var host = new OverlayHost(overlays);
        host.Attach(race);
        var simulator = new RaceSimulator(DemoScript.Busy with { Player = 30 });
        var frame = new Frame();
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        var settings = new AppSettings();
        (int X, int Y)[] places = [(20, 40), (520, 40), (1000, 40), (520, 300), (820, 300), (900, 300), (520, 420), (520, 540), (820, 420)];
        for (var i = 0; i < overlays.Length; i++)
        {
            var one = settings.EditOverlay(overlays[i].Spec);
            (one.On, one.Placed, one.X, one.Y) = (true, true, places[i].X, places[i].Y);
        }
        host.Apply(settings);
        var clock = 100.0;
        var drives = true;
        Steps(40);
        Thread.Sleep(100);
        Shot("0-before");
        var larger = settings.Copy();
        larger.MakeLarger(1.4f);
        host.Apply(larger);
        Thread.Sleep(60);
        Shot("1-resized");
        Pump();
        Thread.Sleep(60);
        Shot("2-after-messages");
        for (var i = 1; i < 10; i++)
        {
            Steps(1);
            Thread.Sleep(60);
            Shot($"3-step-{i}");
        }
        // Now he arranges them and pulls the relative with the mouse.
        drives = false;
        foreach (var overlay in overlays) settings.EditOverlay(overlay.Spec).On = overlay.Spec.Id is "relative" or "info" or "tyres" or "standings";
        foreach (var (id, x, y) in new[] { ("relative", 20, 60), ("info", 20, 640), ("tyres", 760, 480), ("standings", 20, 280) }) (settings.Overlays[id].X, settings.Overlays[id].Y) = (x, y);
        host.Apply(settings);
        host.Edit(true, "");
        Steps(20);
        Thread.Sleep(100);
        Shot("4-arranging");
        User32.GetWindowRect(User32.FindWindow("wesimracers.overlay", "wesimracers Relative"), out var place);
        SetCursorPos(place.Right - 3, place.Bottom - 3);
        Steps(3);
        Mouse(2, 0, 0, 0, 0);
        Steps(2);
        var times = new List<double>();
        for (var pulled = 4; pulled <= 320; pulled += 4)
        {
            SetCursorPos(place.Right - 3 + pulled, place.Bottom - 3 + (pulled / 3));
            Pump();
            var started = Stopwatch.GetTimestamp();
            host.Step(clock += 1 / 30.0);
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Thread.Sleep(5);
            if (pulled % 80 == 0) Shot($"5-corner-{pulled}");
        }
        Mouse(4, 0, 0, 0, 0);
        Steps(3);
        times.Sort();
        Console.WriteLine($"one step while he pulls a corner: middle {times[times.Count / 2]:F2} ms, longest {times[^1]:F2} ms");
        User32.GetWindowRect(User32.FindWindow("wesimracers.overlay", "wesimracers Standings"), out place);
        SetCursorPos(place.Right - 3, place.Top + 100);
        Steps(3);
        Mouse(2, 0, 0, 0, 0);
        Steps(2);
        SetCursorPos(place.Right - 3 + 90, place.Top + 100);
        Steps(2);
        Shot("6-edge-90");
        Mouse(4, 0, 0, 0, 0);
        Steps(3);
        Console.WriteLine($"Windows build {Environment.OSVersion.Version}");

        void Steps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                clock += 1 / 30.0;
                simulator.Step(1 / 30.0, frame);
                if (!drives) (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
                race.Update(frame, simulator.Info);
                Pump();
                Thread.Sleep(3);
                Pump();
                host.Step(clock);
            }
        }

        void Shot(string name)
        {
            var screen = Windows.Screens.Primary(Windows.Screens.All()).Area;
            using var seen = new Dib(screen.Width, screen.Height);
            var dc = User32.GetDC(0);
            Gdi32.BitBlt(seen.Dc, 0, 0, screen.Width, screen.Height, dc, 0, 0, Gdi32.SRCCOPY | 0x40000000);
            _ = User32.ReleaseDC(0, dc);
            unsafe
            {
                for (var i = 0; i < screen.Width * screen.Height; i++) seen.Surface.Pixels[i] |= 0xFF000000;
            }
            Png.Save(Path.Combine(folder, name + ".png"), seen.Surface);
        }
    }

    [Fact]
    public unsafe void Who_gets_the_mouse()
    {
        var race = new RaceState(NoKnowledge.Instance);
        Overlay[] overlays = [new StandingsOverlay(), new RelativeOverlay(), new MapOverlay(), new FuelOverlay()];
        using var host = new OverlayHost(overlays);
        host.Attach(race);
        var settings = new AppSettings();
        (int X, int Y)[] places = [(20, 40), (520, 40), (20, 420), (520, 420)];
        for (var i = 0; i < overlays.Length; i++)
        {
            var one = settings.EditOverlay(overlays[i].Spec);
            (one.On, one.Placed, one.X, one.Y) = (true, true, places[i].X, places[i].Y);
        }
        var moved = new List<string>();
        host.Moved += (id, place, _, _) => moved.Add($"{id} {place}");
        host.Apply(settings);
        host.Edit(true, "");
        var clock = 100.0;
        Steps(20);
        foreach (var round in (string[])["as it is", "after a frame change"])
            foreach (var overlay in overlays)
            {
                var window = User32.FindWindow("wesimracers.overlay", "wesimracers " + overlay.Spec.Title);
                User32.GetWindowRect(window, out var place);
                if (round != "as it is") User32.SetWindowPos(window, 0, 0, 0, 0, 0, 0x37);
                var (x, y) = (place.Left + 60, place.Top + 30);
                SetCursorPos(x, y);
                Steps(3);
                User32.GetCursorPos(out var at);
                var under = WindowFromPoint((uint)at.X | ((long)at.Y << 32));
                char* name = stackalloc char[200];
                GetWindowText(under, name, 200);
                var info = new CursorInfo { Size = sizeof(CursorInfo) };
                GetCursorInfo(&info);
                var before = moved.Count;
                Mouse(2, 0, 0, 0, 0);
                Steps(2);
                SetCursorPos(x + 40, y + 40);
                Steps(3);
                Mouse(4, 0, 0, 0, 0);
                Steps(2);
                User32.GetWindowRect(window, out var after);
                Console.WriteLine($"{round}: {overlay.Spec.Title} at {place.Left},{place.Top} style {User32.GetWindowLongPtr(window, -20):X}, cursor at {at.X},{at.Y} over \"{new string(name)}\" {under == window}, cursor {info.Cursor:X} (all {User32.LoadCursor(0, 32646):X}, arrow {User32.LoadCursor(0, 32512):X}), now at {after.Left},{after.Top}, saved {string.Join(" / ", moved.Skip(before))}");
            }

        void Steps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Pump();
                Thread.Sleep(20);
                Pump();
                host.Step(clock += 1 / 30.0);
            }
        }
    }

    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Cursor;
        public Point32 At;
    }

    [LibraryImport("user32")]
    private static unsafe partial int GetCursorInfo(CursorInfo* info);

    [LibraryImport("user32")]
    private static partial nint WindowFromPoint(long at);

    [LibraryImport("user32", EntryPoint = "GetWindowTextW")]
    private static unsafe partial int GetWindowText(nint window, char* text, int most);

    private static void Pump()
    {
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
    }

    [LibraryImport("user32")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32", EntryPoint = "mouse_event")]
    private static partial void Mouse(uint what, int x, int y, uint data, nuint extra);
}
