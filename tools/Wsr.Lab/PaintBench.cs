using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Lab;

internal static class PaintBench
{
    public static int Run(int cars, string only, float pixels)
    {
        var script = DemoScript.Busy;
        var usual = script.Field.Sum(part => part.Cars);
        if (cars > 0) script = script with { Field = [.. script.Field.Select(part => (part.Class, part.Cars * cars / usual))] };
        var context = SampleRace.Make(script, 900);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        foreach (var overlay in AllOverlays.Create())
        {
            if (only.Length > 0 && !only.Split(',').Contains(overlay.Spec.Id)) continue;
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings { On = true }, new LookSettings(), context.Race.Info, fonts, pixels);
            var (width, height) = overlay.Measure(context, style);
            if (width <= 0 || height <= 0) continue;
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            using var surface = new Surface(width, height);
            for (var i = 0; i < 50; i++) Painter.PaintAll(surface, list, fonts);
            const int rounds = 400;
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < rounds; i++) { list.Begin(width, height, style.Background); overlay.Compose(context, style, list); }
            var compose = watch.Elapsed.TotalMicroseconds / rounds;
            watch.Restart();
            for (var i = 0; i < rounds; i++) Painter.PaintAll(surface, list, fonts);
            var paint = watch.Elapsed.TotalMicroseconds / rounds;
            Console.WriteLine($"{overlay.Spec.Id,-10} {width} x {height}: {list.Count} commands, compose {compose:F1} us, paint all {paint:F1} us");
            foreach (var kind in Enum.GetValues<DrawKind>())
            {
                var part = new DisplayList();
                part.Begin(width, height, style.Background);
                var count = 0;
                foreach (ref readonly var c in list.Commands)
                {
                    if (c.Kind != kind) continue;
                    count++;
                    part.Clip = c.Clip;
                    switch (kind)
                    {
                        case DrawKind.Fill: part.Fill(c.Box, c.Color, c.Size); break;
                        case DrawKind.Stroke: part.Stroke(c.Box, c.Color, c.Thickness, c.Size); break;
                        case DrawKind.Shape: part.Shape(c.Box, c.Resource, c.Color, c.Size); break;
                        case DrawKind.Line: part.Line(c.X0, c.Y0, c.X1, c.Y1, c.Size, c.Color); break;
                        case DrawKind.Trace: part.Trace(c.Box, list.ValuesOf(c), c.Size, c.Color); break;
                        case DrawKind.Text: part.Text(c.Box, list.TextOf(c), fonts.ById(c.Resource), c.Color, c.Align); break;
                    }
                }
                if (count == 0) continue;
                watch.Restart();
                for (var i = 0; i < rounds; i++) Painter.PaintAll(surface, part, fonts);
                Console.WriteLine($"    {kind,-7} {count,4}: {watch.Elapsed.TotalMicroseconds / rounds,8:F1} us");
            }
        }
        return 0;
    }
}
