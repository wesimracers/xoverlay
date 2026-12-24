using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>Plays an invented race up to a moment and draws every overlay over a picture of a road, one below the other.</summary>
internal static class OverlaySheet
{
    public static int Run(string output, string scene, double seconds, float scale, string only)
    {
        var script = scene switch { "dry" => DemoScript.Dry, "drying" => DemoScript.Drying, "lmu" => DemoScript.Busy with { Sim = Sim.LeMansUltimate }, _ => DemoScript.Busy };
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        var frame = new Frame();
        simulator.RunUntil(seconds, 1 / 20.0, frame, f => race.Update(f, simulator.Info));
        var context = new OverlayContext(race) { Heart = new HeartRate(142, race.Now) };
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in AllOverlays.Create())
        {
            if (only.Length > 0 && !only.Split(',').Contains(overlay.Spec.Id)) continue;
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), fonts, scale, script.Sim);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            pictures.Add(($"{overlay.Spec.Title}  {width} x {height}{(overlay.HasData(context) ? "" : "  (hidden: no data)")}", list));
        }
        const int gap = 22, titleHeight = 20, column = 760;
        var label = fonts.Get(BuiltInFonts.Family, 500, 13);
        var sheet = new DisplayList();
        int x = gap, y = gap, right = column, bottom = 0, limit = 1100;
        var places = new List<(string Title, DisplayList List, int X, int Y)>();
        foreach (var (title, list) in pictures)
        {
            if (y > gap && y + titleHeight + list.Height > limit) (x, y) = (right + gap, gap);
            places.Add((title, list, x, y));
            right = Math.Max(right, x + Math.Max(list.Width, 260));
            y += titleHeight + list.Height + gap;
            bottom = Math.Max(bottom, y);
        }
        sheet.Begin(right + gap, bottom, Rgba.Rgb(0x55606B));
        for (var i = 0; i < 24; i++) sheet.Fill(new Box(0, sheet.Height * i / 24, sheet.Width, (sheet.Height / 24) + 1), Rgba.Rgb(0x6F8FAF).Mix(Rgba.Rgb(0x3E4144), i / 23f));
        foreach (var (title, list, left, top) in places)
        {
            sheet.Text(new Box(left, top, 700, titleHeight), title, label, Rgba.White);
            sheet.Include(list, left, top + titleHeight);
        }
        using var surface = new Surface(sheet.Width, sheet.Height);
        Painter.PaintAll(surface, sheet, fonts);
        Png.Save(output, surface);
        Console.WriteLine($"{places.Count} overlays, {sheet.Width} x {sheet.Height}, race time {simulator.Time:F0} s");
        return 0;
    }
}
