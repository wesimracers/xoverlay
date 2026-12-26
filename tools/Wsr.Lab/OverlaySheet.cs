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

    /// <param name="scale">Of the monitor: 1 = one whose ordinary value has 15 pixels.</param>
    /// <param name="percent">The size that the driver has given all of them.</param>
    /// <param name="look">The driver's choices for all overlays.</param>
    /// <param name="options">For all of them that have such a one.</param>
    /// <param name="moving">He arranges them: with examples, frames and names.</param>
    // public static int Run(string output, string scene, double seconds, float scale, int percent, string only, LookSettings look, bool moving)  // 261226-160929 CLA
    public static int Run(string output, string scene, double seconds, float scale, int percent, string only, LookSettings look, bool moving, Dictionary<string, string> options, bool isClear, float wide, float high)  // 261226-160929 CLA
    {
        var context = SampleRace.Make(Script(scene), seconds);
        context.Example = moving;
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in (Overlay[])[.. AllOverlays.Create(), new TestCard()])
        {
            if (only.Length > 0 ? !only.Split(',').Contains(overlay.Spec.Id) : overlay is TestCard) continue;
            // var style = CockpitStage.Dress(overlay, context.Race.Info, 15 * scale, new OverlaySettings { TextSize = overlay.Spec.HundredPercent * percent / 100 }, look);  // 261226-160929 CLA
            var style = CockpitStage.Dress(overlay, context.Race.Info, 15 * scale, new OverlaySettings { TextSize = overlay.Spec.HundredPercent * percent / 100, Options = options, SeeThrough = isClear ? true : null, Wide = wide, High = high }, look);  // 261226-160929 CLA
            var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
            pictures.Add(($"{overlay.Spec.Title}  {list.Width} x {list.Height}{(overlay.HasData(context) ? "" : "  (hidden: no data)")}", moving ? Moved(overlay, style, list) : list));
            Console.WriteLine($"{overlay.Spec.Title,-14} {list.Width,4} x {list.Height,-4} free at the edges: {Free(list)}");
        }
        var size = Save(output, pictures, 1100, Noon);
        Console.WriteLine($"{pictures.Count} overlays, {size.Width} x {size.Height}, race time {seconds:F0} s");
        return 0;
    }

    /// <summary>Every overlay as the driver can make it: small and large, and pulled at its edges, one picture for each.</summary>
    public static int Sizes(string folder, string scene, double seconds, float scale, string only)
    {
        Directory.CreateDirectory(folder);
        var context = SampleRace.Make(Script(scene), seconds);
        foreach (var overlay in AllOverlays.Create().Where(overlay => only.Length == 0 || only.Split(',').Contains(overlay.Spec.Id)))
        {
            var (pixels, start) = (15 * scale, new OverlaySettings { TextSize = overlay.Spec.HundredPercent });
            var pictures = new List<(string Title, DisplayList List)>();
            foreach (var percent in (int[])[50, 75, 100, 150, 200, 300]) Add($"{percent} %", new() { TextSize = overlay.Spec.HundredPercent * percent / 100 });
            var sizing = new Sizing(overlay, context, start, new LookSettings(), CockpitStage.Fonts, pixels);
            if (!sizing.KeepsShape)
                foreach (var (title, wide, high, held) in new (string, float, float, Edges)[]
                {
                    ("narrower", 0.75f, 1, Edges.Right), ("wider", 1.4f, 1, Edges.Right), ("much wider", 2, 1, Edges.Right), ("lower", 1, 0.75f, Edges.Bottom), ("higher", 1, 1.3f, Edges.Bottom), ("much higher", 1, 2, Edges.Bottom),
                    ("a corner", 1.25f, 1.25f, Edges.Right | Edges.Bottom), ("narrowest", 0, 1, Edges.Right), ("lowest", 1, 0, Edges.Bottom), ("smallest", 0, 0, Edges.Right),
                }) Add(title, sizing.To((int)(sizing.Now.Width * wide), (int)(sizing.Now.Height * high), held, out _));
            if (sizing.Between > 0)
                foreach (var space in (int[])[1, 2, 10, 20]) Add($"{space} pixels between its columns", sizing.Spaced(space));
            Save(Path.Combine(folder, overlay.Spec.Id + ".png"), pictures, 1500, Noon);
            Console.WriteLine($"{overlay.Spec.Title}: {string.Join(", ", pictures.Select(static picture => picture.Title))}");

            void Add(string title, OverlaySettings settings)
            {
                var style = CockpitStage.Dress(overlay, context.Race.Info, pixels, settings);
                var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
                pictures.Add(($"{title}  {list.Width} x {list.Height}, text {style.Value.Size}", list));
            }
        }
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
