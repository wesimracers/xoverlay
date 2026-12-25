using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>What the changed areas of an overlay cost, by kind of drawing.</summary>
internal static class MapBench
{
    public static int Run(string id, int cars, float pixels, double every)
    {
        var script = DemoScript.Busy;
        var usual = script.Field.Sum(part => part.Cars);
        if (cars > 0) script = script with { Field = [.. script.Field.Select(part => (part.Class, part.Cars * cars / usual))] };
        var (simulator, frame, race) = (new RaceSimulator(script), new Frame(), new RaceState(NoKnowledge.Instance));
        simulator.RunUntil(900, 0.1, frame, f => { f.Clock = simulator.Time; race.Update(f, simulator.Info); });
        var context = new OverlayContext(race);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var overlay = AllOverlays.Create().First(o => o.Spec.Id == id);
        var style = new OverlayStyle(overlay.Spec, new OverlaySettings { On = true }, new LookSettings(), race.Info, fonts, pixels);
        var (width, height) = overlay.Measure(context, style);
        var lists = new List<(DisplayList List, Box[] Areas)>();
        var dirty = new DirtyRegion();
        for (var i = 0; i < 60; i++)
        {
            simulator.RunUntil(simulator.Time + every, 1 / 60.0, frame, f => { f.Clock = simulator.Time; race.Update(f, simulator.Info); });
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            if (i > 0) dirty.Compare(lists[^1].List, list);
            lists.Add((list, i == 0 ? [] : dirty.Boxes.ToArray()));
        }
        using var surface = new Surface(width, height);
        double Time(Func<DrawCommand, bool>? which)
        {
            var use = lists.Select(entry => (List: which is null ? entry.List : Part(entry.List, which, fonts, style.Background), entry.Areas)).ToList();
            var best = double.MaxValue;
            for (var round = 0; round < 60; round++)
            {
                var from = Stopwatch.GetTimestamp();
                foreach (var (list, areas) in use) Painter.Paint(surface, list, fonts, areas);
                best = Math.Min(best, Stopwatch.GetElapsedTime(from).TotalMicroseconds / (use.Count - 1));
            }
            return best;
        }
        Console.WriteLine($"{id} {width} x {height}, {lists[^1].List.Count} commands, {lists.Average(l => l.Areas.Length):F1} areas, {lists.Average(l => l.Areas.Sum(a => a.Area)):F0} pixels: {Time(null):F1} us");
        Console.WriteLine($"   background {Time(_ => false):F1} us");
        foreach (var kind in Enum.GetValues<DrawKind>()) Console.WriteLine($"   {kind} {lists[^1].List.Commands.ToArray().Count(c => c.Kind == kind)}: {Time(c => c.Kind == kind):F1} us");
        var best2 = double.MaxValue;
        for (var round = 0; round < 60; round++)
        {
            var from = Stopwatch.GetTimestamp();
            for (var i = 1; i < lists.Count; i++) dirty.Compare(lists[i - 1].List, lists[i].List);
            best2 = Math.Min(best2, Stopwatch.GetElapsedTime(from).TotalMicroseconds / (lists.Count - 1));
        }
        Console.WriteLine($"   compare {best2:F1} us");
        return 0;
    }

    private static DisplayList Part(DisplayList list, Func<DrawCommand, bool> which, FontSet fonts, Rgba background)
    {
        var part = new DisplayList();
        part.Begin(list.Width, list.Height, background);
        foreach (ref readonly var c in list.Commands)
        {
            if (!which(c)) continue;
            part.Clip = c.Clip;
            switch (c.Kind)
            {
                case DrawKind.Fill: part.Fill(c.Box, c.Color, c.Size); break;
                case DrawKind.Stroke: part.Stroke(c.Box, c.Color, c.Thickness, c.Size); break;
                case DrawKind.Shape: part.Shape(c.Box, c.Resource, c.Color, c.Size); break;
                case DrawKind.Line: part.Line(c.X0, c.Y0, c.X1, c.Y1, c.Size, c.Color); break;
                case DrawKind.Trace: part.Trace(c.Box, list.ValuesOf(c), c.Size, c.Color); break;
                case DrawKind.Text: part.Text(c.Box, list.TextOf(c), fonts.ById(c.Resource), c.Color, c.Align); break;
            }
        }
        return part;
    }
}
