using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>Plays an invented race up to a moment and draws every overlay over a picture of a road, one below the other.</summary>
internal static class OverlaySheet
{
    public static DemoScript Script(string scene) => scene switch
    {
        "dry" => DemoScript.Dry, "drying" => DemoScript.Drying, "rain" => DemoScript.RainBegins,
        "lmu" => DemoScript.Busy with { Sim = Sim.LeMansUltimate }, "rf2" => DemoScript.Busy with { Sim = Sim.RFactor2 }, _ => DemoScript.Busy,
    };

    public static int Run(string output, string scene, double seconds, float scale, string only)
    {
        var context = SampleRace.Make(Script(scene), seconds);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in (Overlay[])[.. AllOverlays.Create(), new TestCard()])
        {
            if (only.Length > 0 ? !only.Split(',').Contains(overlay.Spec.Id) : overlay is TestCard) continue;
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), context.Race.Info, fonts, 15 * scale);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            pictures.Add(($"{overlay.Spec.Title}  {width} x {height}{(overlay.HasData(context) ? "" : "  (hidden: no data)")}", list));
        }
        var size = Save(output, pictures, fonts);
        Console.WriteLine($"{pictures.Count} overlays, {size.Width} x {size.Height}, race time {seconds:F0} s");
        return 0;
    }

    /// <summary>Pictures with their titles in columns, over a road at noon or over other colours at the top and at the bottom.</summary>
    public static (int Width, int Height) Save(string output, IReadOnlyList<(string Title, DisplayList List)> pictures, FontSet fonts, int limit = 1100, (int Top, int Bottom)? ground = null)
    {
        const int gap = 22, titleHeight = 20, column = 260;
        var label = fonts.Get(BuiltInFonts.Family, 500, 13);
        var sheet = new DisplayList();
        int x = gap, y = gap, right = 0, bottom = 0;
        var places = new List<(string Title, DisplayList List, int X, int Y)>();
        foreach (var (title, list) in pictures)
        {
            if (y > gap && y + titleHeight + list.Height > limit) (x, y) = (right + gap, gap);
            places.Add((title, list, x, y));
            right = Math.Max(right, x + Math.Max(list.Width, column));
            y += titleHeight + list.Height + gap;
            bottom = Math.Max(bottom, y);
        }
        sheet.Begin(right + gap, bottom, Rgba.Rgb(0x55606B));
        for (var i = 0; i < 24; i++) sheet.Fill(new Box(0, sheet.Height * i / 24, sheet.Width, (sheet.Height / 24) + 1), Rgba.Rgb(ground?.Top ?? 0x6F8FAF).Mix(Rgba.Rgb(ground?.Bottom ?? 0x3E4144), i / 23f));
        foreach (var (title, list, left, top) in places)
        {
            sheet.Text(new Box(left, top, 700, titleHeight), title, label, Rgba.Rgb(ground?.Top ?? 0x6F8FAF).ReadableInk);
            sheet.Include(list, left, top + titleHeight);
        }
        using var surface = new Surface(sheet.Width, sheet.Height);
        Painter.PaintAll(surface, sheet, fonts);
        Png.Save(output, surface);
        return (sheet.Width, sheet.Height);
    }
}
