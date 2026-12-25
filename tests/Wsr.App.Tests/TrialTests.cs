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

public sealed class TrialTests
{
    [Fact]
    public void What_stands_on_the_screen_while_an_overlay_grows()
    {
        var folder = Path.GetFullPath(Environment.GetEnvironmentVariable("FILM") ?? "film");
        Directory.CreateDirectory(folder);
        var race = new RaceState(NoKnowledge.Instance);
        Overlay[] overlays = [new StandingsOverlay(), new RelativeOverlay(), new MapOverlay(), new InfoOverlay(), new HeartOverlay(), new WindOverlay(), new FuelOverlay(), new TyresOverlay()];
        using var host = new OverlayHost(overlays);
        host.Attach(race);
        var simulator = new RaceSimulator(DemoScript.Busy with { Player = 30 });
        var frame = new Frame();
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        var settings = new AppSettings();
        var at = 0;
        foreach (var overlay in overlays)
        {
            var one = settings.EditOverlay(overlay.Spec);
            (one.On, one.Placed, one.X, one.Y) = (true, true, 20 + (at % 2 * 620), 20 + (at / 2 * 250));
            at++;
        }
        host.Apply(settings);
        var clock = 100.0;
        void Steps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                clock += 1 / 30.0;
                simulator.Step(1 / 30.0, frame);
                race.Update(frame, simulator.Info);
                Pump();
                host.Step(clock);
            }
        }
        Steps(60);
        Thread.Sleep(100);
        Shot(Path.Combine(folder, "0-before.png"));
        settings = settings.Copy();
        settings.Look.TextSize = 1.4f;
        foreach (var one in settings.Overlays.Values) one.TextSize = 1.4f;
        host.Apply(settings);
        Thread.Sleep(60);
        Shot(Path.Combine(folder, "1-resized.png"));
        Pump();
        Thread.Sleep(60);
        Shot(Path.Combine(folder, "2-after-messages.png"));
        for (var i = 1; i < 8; i++)
        {
            Steps(1);
            Thread.Sleep(60);
            Shot(Path.Combine(folder, $"3-step-{i}.png"));
        }
        Console.WriteLine($"Windows build {Environment.OSVersion.Version}");
    }

    private static void Pump()
    {
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
    }

    private static void Shot(string path)
    {
        var screen = Windows.Screens.Primary(Windows.Screens.All()).Area;
        using var seen = new Dib(screen.Width, screen.Height);
        var dc = User32.GetDC(0);
        Gdi32.BitBlt(seen.Dc, 0, 0, screen.Width, screen.Height, dc, 0, 0, Gdi32.SRCCOPY | 0x40000000);
        _ = User32.ReleaseDC(0, dc);
        // The screen has no transparency, and Windows leaves it at 0.
        unsafe
        {
            for (var i = 0; i < screen.Width * screen.Height; i++) seen.Surface.Pixels[i] |= 0xFF000000;
        }
        Png.Save(path, seen.Surface);
    }
}
