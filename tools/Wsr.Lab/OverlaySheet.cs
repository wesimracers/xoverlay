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

    /// <param name="look">The driver's choices for all overlays.</param>
    /// <param name="moving">He arranges them: with examples, frames and names.</param>
    public static int Run(string output, string scene, double seconds, float scale, string only, LookSettings look, bool moving)
    {
        var context = SampleRace.Make(Script(scene), seconds);
        context.Example = moving;
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in (Overlay[])[.. AllOverlays.Create(), new TestCard()])
        {
            if (only.Length > 0 ? !only.Split(',').Contains(overlay.Spec.Id) : overlay is TestCard) continue;
            var style = CockpitStage.Dress(overlay, context.Race.Info, 15 * scale, null, look);
            var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
            pictures.Add(($"{overlay.Spec.Title}  {list.Width} x {list.Height}{(overlay.HasData(context) ? "" : "  (hidden: no data)")}", moving ? Moved(overlay, style, list) : list));
            Console.WriteLine($"{overlay.Spec.Title,-14} {list.Width,4} x {list.Height,-4} free at the edges: {Free(list)}");
        }
        var size = Save(output, pictures, 1100, Noon);
        Console.WriteLine($"{pictures.Count} overlays, {size.Width} x {size.Height}, race time {seconds:F0} s");
        return 0;
    }

    /// <summary>With its frame and its name, somewhere on an empty screen.</summary>
    private static DisplayList Moved(Overlay overlay, OverlayStyle style, DisplayList list)
    {
        var place = new Box(100, 100, list.Width, list.Height);
        var sign = MoveSign.Around(place, overlay.Spec.Title, [style.ValueBold], new Box(0, 0, 4000, 4000), [place]);
        var (around, all) = (new DisplayList(), new DisplayList());
        sign.Compose(around, overlay.Spec.Title, style.Theme);
        all.Begin(sign.Window.Width, sign.Window.Height, Rgba.Transparent);
        all.Include(list, place.X - sign.Window.X, place.Y - sign.Window.Y);
        all.Include(around, 0, 0);
        return all;
    }

    /// <summary>Pixels between the edge and the text that comes closest to it.</summary>
    private static string Free(DisplayList list)
    {
        int left = int.MaxValue, top = int.MaxValue, right = int.MaxValue, bottom = int.MaxValue;
        foreach (ref readonly var command in list.Commands)
        {
            if (command.Kind != DrawKind.Text) continue;
            var ink = CockpitStage.InkOf(list, command);
            (left, top, right, bottom) = (Math.Min(left, ink.X), Math.Min(top, ink.Y), Math.Min(right, list.Width - ink.Right), Math.Min(bottom, list.Height - ink.Bottom));
        }
        return left == int.MaxValue ? "no text" : $"left {left}, top {top}, right {right}, bottom {bottom}";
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
