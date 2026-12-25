using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>Plays an invented race up to a moment and draws every overlay over a picture of a road, one below the other.</summary>
internal static class OverlaySheet
{
    /// <summary>Colours of a game at the top and at the bottom of a picture.</summary>
    public static readonly (int Top, int Bottom) Noon = (0x6F8FAF, 0x3E4144), Bright = (0xCFE3F2, 0x9A9C98), Night = (0x1B222C, 0x0A0B0D);

    public static DemoScript Script(string scene) => scene switch
    {
        "dry" => DemoScript.Dry, "drying" => DemoScript.Drying, "rain" => DemoScript.RainBegins,
        "lmu" => DemoScript.Busy with { Sim = Sim.LeMansUltimate }, "rf2" => DemoScript.Busy with { Sim = Sim.RFactor2 }, _ => DemoScript.Busy,
    };

    public static int Run(string output, string scene, double seconds, float scale, string only)
    {
        var context = SampleRace.Make(Script(scene), seconds);
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in (Overlay[])[.. AllOverlays.Create(), new TestCard()])
        {
            if (only.Length > 0 ? !only.Split(',').Contains(overlay.Spec.Id) : overlay is TestCard) continue;
            var style = CockpitStage.Dress(overlay, context.Race.Info, 15 * scale);
            var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
            pictures.Add(($"{overlay.Spec.Title}  {list.Width} x {list.Height}{(overlay.HasData(context) ? "" : "  (hidden: no data)")}", list));
        }
        var size = Save(output, pictures, 1100, Noon);
        Console.WriteLine($"{pictures.Count} overlays, {size.Width} x {size.Height}, race time {seconds:F0} s");
        return 0;
    }

    /// <summary>Pictures with their titles in columns.</summary>
    public static (int Width, int Height) Save(string output, IReadOnlyList<(string Title, DisplayList List)> pictures, int limit, (int Top, int Bottom) ground)
    {
        const int gap = 18, titleHeight = 18, column = 200;
        var label = CockpitStage.Font(13);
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
        sheet.Begin(right + gap, bottom, Rgba.Rgb(ground.Bottom));
        for (var i = 0; i < 24; i++) sheet.Fill(new Box(0, sheet.Height * i / 24, sheet.Width, (sheet.Height / 24) + 1), Rgba.Rgb(ground.Top).Mix(Rgba.Rgb(ground.Bottom), i / 23f));
        foreach (var (title, list, left, top) in places)
        {
            sheet.Text(new Box(left, top, 700, titleHeight), title, label, Rgba.Rgb(ground.Top).ReadableInk);
            sheet.Include(list, left, top + titleHeight);
        }
        CockpitStage.Paint(sheet, output);
        return (sheet.Width, sheet.Height);
    }
}
