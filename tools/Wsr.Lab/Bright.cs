using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>Scratch only: see-through overlays over white, grey and black, in both colour sets.</summary>
internal static class Bright
{
    public static int Run(string output)
    {
        var context = SampleRace.Make(DemoScript.Busy with { Player = 30 }, 900);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var sheet = new DisplayList();
        sheet.Begin(1240, 1500, Rgba.Black);
        var x = 0;
        foreach (var ground in new[] { 0xFFFFFF, 0x9A9A9A, 0x000000 })
        {
            sheet.Fill(new Box(x, 0, 413, 1500), Rgba.Rgb(ground));
            var y = 12;
            foreach (var overlay in new Overlay[] { new StrategyOverlay(), new MapOverlay(), new EngineerOverlay(), new RelativeOverlay() })
                foreach (var blind in new[] { false, true })
                {
                    var style = new OverlayStyle(overlay.Spec, new OverlaySettings { SeeThrough = true }, new LookSettings { Colors = blind ? ColorSet.ColorBlind : ColorSet.Standard }, context.Race.Info, fonts, 15);
                    var (width, height) = overlay.Measure(context, style);
                    var list = new DisplayList();
                    list.Begin(width, height, style.Background);
                    overlay.Compose(context, style, list);
                    sheet.Include(list, x + 20, y);
                    y += height + 12;
                    if (y > 1450) break;
                }
            x += 413;
        }
        using var surface = new Surface(sheet.Width, sheet.Height);
        Painter.PaintAll(surface, sheet, fonts);
        Png.Save(output, surface);
        return 0;
    }
}
