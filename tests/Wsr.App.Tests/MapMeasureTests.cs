using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>Not kept: what the map costs, in the time of a real race.</summary>
public sealed partial class MapMeasureTests
{
    [LibraryImport("winmm.dll")] private static partial uint timeBeginPeriod(uint ms);

    [Fact]
    public void Tell()
    {
        _ = timeBeginPeriod(1);
        var lines = new List<string> { $"{Environment.ProcessorCount} processors, {Environment.OSVersion}" };
        var script = DemoScript.Busy with { Field = [(DemoScript.Gtp, 18), (DemoScript.Lmp2, 18), (DemoScript.Gt3, 24)], Player = 45, Incidents = [] };
        foreach (var game in new[] { Sim.IRacing, Sim.LeMansUltimate })
        {
            foreach (var (name, on, width, height) in new (string, Func<string, bool>, int, int)[] { ("warming up", _ => true, 0, 0), ("nothing", _ => false, 0, 0), ("map alone, 384 x 272", id => id == "map", 384, 272), ("map alone, its own start size", id => id == "map", 0, 0), ("map alone, 800 x 560", id => id == "map", 800, 560), ("all but the map", id => id != "map", 0, 0), ("all with the map, 384 x 272", _ => true, 384, 272) })
            {
                var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script with { Sim = game }), new Frame());
                simulator.RunUntil(600, 0.25, frame, now => race.Update(now, simulator.Info));
                using var host = new OverlayHost(AllOverlays.Create());
                host.Attach(race);
                var settings = new AppSettings();
                var place = 0;
                foreach (var overlay in AllOverlays.Create())
                {
                    var one = settings.EditOverlay(overlay.Spec);
                    one.On = on(overlay.Spec.Id);
                    (one.Placed, one.X, one.Y) = (true, 10 + (place % 6 * 300), 10 + (place++ / 6 * 220));
                    if (overlay.Spec.Id == "map" && width > 0) (one.Width, one.Height) = (width, height);
                }
                host.Apply(settings);
                double seconds = name == "warming up" ? 4 : 12;
                Go(2, null);
                var (steps, times) = (new List<double>(), (Mine: Process.GetCurrentProcess().TotalProcessorTime, Dwm: Dwm()));
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                Go(seconds, steps);
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                var (mine, dwm) = ((Process.GetCurrentProcess().TotalProcessorTime - times.Mine).TotalMilliseconds / seconds, (Dwm() - times.Dwm).TotalMilliseconds / seconds);
                steps.Sort();
                var map = host.Costs.Where(cost => cost.Id == "map").Select(cost => $"map {cost.Microseconds / 1000:F1} ms, {cost.Pictures} pictures, {cost.Pixels / 1000} thousand pixels a second").FirstOrDefault("");
                lines.Add($"{game,-15} {name,-30} race thread {steps.Sum() / seconds,6:F1} ms a second; a step: middle {steps[steps.Count / 2]:F3}, 95 % under {steps[(int)(steps.Count * 0.95)]:F3}, 99 % under {steps[(int)(steps.Count * 0.99)]:F3}, worst {steps[^1]:F2} ms, {steps.Count(step => step > 2)} of {steps.Count} over 2 ms; process {mine:F1}, dwm {dwm:F1} ms a second; {allocated / 1024 / seconds:F1} KB a second; {map}");

                void Go(double length, List<double>? into)
                {
                    var (watch, began, next) = (Stopwatch.StartNew(), frame.Clock, 0.0);
                    while (watch.Elapsed.TotalSeconds < length)
                    {
                        var now = watch.Elapsed.TotalSeconds;
                        if (now < next)
                        {
                            Thread.Sleep(1);
                            continue;
                        }
                        next += 1 / 60.0;
                        simulator.Step(1 / 60.0, frame);
                        frame.Clock = began + now;
                        var before = Stopwatch.GetTimestamp();
                        race.Update(frame, simulator.Info);
                        host.Step(frame.Clock);
                        into?.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
                        // The windows want their messages now and then, as in the app.
                        while (Wsr.App.Native.User32.PeekMessage(out var message, 0, 0, 0, 1)) Wsr.App.Native.User32.DispatchMessage(message);
                    }
                }
            }
        }
        var folder = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!, "out");
        Directory.CreateDirectory(folder);
        File.AppendAllLines(Path.Combine(folder, "map-measure.txt"), lines);

        static TimeSpan Dwm()
        {
            try { return TimeSpan.FromTicks(Process.GetProcessesByName("dwm").Sum(one => one.TotalProcessorTime.Ticks)); }
            catch (Exception) { return TimeSpan.Zero; }
        }
    }
}
