using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>Scratch only: what the overlays cost.</summary>
internal static class Bench
{
    public static int Run()
    {
        foreach (var scale in new[] { 1f, 1f, 2f })
        {
            var race = new RaceState(NoKnowledge.Instance);
            var simulator = new RaceSimulator(DemoScript.Busy with { Player = 30 });
            var frame = new Frame();
            simulator.RunUntil(400, 0.5, frame, _ => race.Update(frame, simulator.Info));
            simulator.RunUntil(700, 1 / 20.0, frame, _ => race.Update(frame, simulator.Info));
            var context = new OverlayContext(race);
            var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
            foreach (var (name, overlay, settings) in new (string, Overlay, OverlaySettings)[] { ("map", new MapOverlay(), new()), ("strip", new MapOverlay(), new() { Options = { ["shape"] = "strip" } }), ("strategy", new StrategyOverlay(), new()), ("engineer", new EngineerOverlay(), new()), ("relative", new RelativeOverlay(), new()) })
            {
                var style = new OverlayStyle(overlay.Spec, settings, new LookSettings(), race.Info, fonts, 15 * scale);
                var (width, height) = overlay.Measure(context, style);
                var (now, before, dirty) = (new DisplayList(), new DisplayList(), new DirtyRegion());
                using var surface = new Surface(width, height);
                now.Begin(width, height, style.Background);
                overlay.Compose(context, style, now);
                Painter.PaintAll(surface, now, fonts);
                var (compose, paint, area, boxes, count) = (0L, 0L, 0L, 0, 0);
                for (var i = 0; i < 400; i++)
                {
                    simulator.RunUntil(simulator.Time + 0.5, 0.25, frame, _ => race.Update(frame, simulator.Info));
                    (now, before) = (before, now);
                    var start = Stopwatch.GetTimestamp();
                    now.Begin(width, height, style.Background);
                    overlay.Compose(context, style, now);
                    var middle = Stopwatch.GetTimestamp();
                    dirty.Compare(before, now);
                    Painter.Paint(surface, now, fonts, dirty.Boxes);
                    if (i < 100) continue;
                    (compose, paint, area, boxes, count) = (compose + middle - start, paint + Stopwatch.GetTimestamp() - middle, area + dirty.Area, boxes + dirty.Count, count + (dirty.IsEmpty ? 0 : 1));
                }
                if (name is "map" or "strip")
                    foreach (var kind in Enum.GetValues<DrawKind>())
                    {
                        // by kind
                        var only = new DisplayList();
                        only.Begin(width, height, style.Background);
                        foreach (var command in now.Commands)
                            if (command.Kind == kind)
                                switch (kind)
                                {
                                    case DrawKind.Fill: only.Fill(command.Box, command.Color, command.Size); break;
                                    case DrawKind.Line: only.Line(command.X0, command.Y0, command.X1, command.Y1, command.Size, command.Color); break;
                                    case DrawKind.Shape: only.Shape(command.Box, command.Resource, command.Color, command.Size); break;
                                    case DrawKind.Text: only.Text(command.Box, now.TextOf(command), fonts.ById(command.Resource), command.Color, command.Align); break;
                                }
                        if (only.Count == 0) continue;
                        for (var i = 0; i < 200; i++) Painter.PaintAll(surface, only, fonts);
                        var start = Stopwatch.GetTimestamp();
                        for (var i = 0; i < 200; i++) Painter.PaintAll(surface, only, fonts);
                        Console.WriteLine($"    {kind}: {only.Count} pieces, {Stopwatch.GetElapsedTime(start).TotalMicroseconds / 200:F1} us for the whole window");
                    }
                Console.WriteLine($"{name,-9} x{scale}: {width} x {height}, {now.Count} pieces, compose {compose * 1e6 / Stopwatch.Frequency / 300:F1} us, paint {paint * 1e6 / Stopwatch.Frequency / 300:F1} us, {area / 300.0 / width / height:P0} of the window, {boxes / 300.0:F1} boxes, painted {count} of 300 times");
            }
        }
        return 0;
    }
}
