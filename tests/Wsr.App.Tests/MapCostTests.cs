using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

public sealed class MapCostTests
{
    [Fact]
    public void Tell()
    {
        var lines = new List<string>();
        foreach (var game in new[] { Sim.IRacing, Sim.LeMansUltimate })
            foreach (var (width, height, shape) in new[] { (240, 170, "map"), (384, 272, "map"), (800, 560, "map"), (700, 100, "strip") })
            {
                var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Busy with { Sim = game, Player = 45 }), new Frame());
                simulator.RunUntil(900, 0.25, frame, now => race.Update(now, simulator.Info));
                var worked = new double[2];
                var told = "";
                foreach (var on in new[] { false, true })
                {
                    using var host = new OverlayHost([new MapOverlay()]);
                    host.Attach(race);
                    host.Apply(new AppSettings { Overlays = { ["map"] = new OverlaySettings { On = on, Width = width, Height = height, Placed = true, X = 20, Y = 20, Options = { ["shape"] = shape } } } });
                    Go(3);
                    var before = Usage.Worked;
                    var watch = Stopwatch.StartNew();
                    Go(15);
                    worked[on ? 1 : 0] = (Usage.Worked - before).TotalMilliseconds / 15;
                    if (on) told = string.Join(" ", host.Costs.Select(cost => $"{cost}"));

                    void Go(double seconds)
                    {
                        for (var end = simulator.Time + seconds; simulator.Time < end;)
                        {
                            simulator.Step(1 / 60.0, frame);
                            race.Update(frame, simulator.Info);
                            host.Step(frame.Clock);
                        }
                    }
                }
                lines.Add($"{game} {shape} {width} x {height}: {worked[1] - worked[0]:F2} ms of the processor in a second = {(worked[1] - worked[0]) / 8 / 10:F3} % of 8 cores   ({told})");
            }
        var folder = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!, "out");
        Directory.CreateDirectory(folder);
        File.AppendAllLines(Path.Combine(folder, "map-cost.txt"), lines);
    }
}
