using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>Every topic of the Now panel and every state of the small overlays around the wheel in one picture, over a bright or a dark game.</summary>
internal static class CockpitSheet
{
    /// <param name="what">now, small, or empty for both.</param>
    /// <param name="ground">bright or dark.</param>
    public static int Run(string output, string what, float scale, string ground, bool blind)
    {
        var look = new LookSettings { Colors = blind ? ColorSet.ColorBlind : ColorSet.Standard };
        var pictures = new List<(string Title, DisplayList List)>();
        if (what is "" or "now")
            foreach (var (title, stage) in CockpitStage.Moments()) pictures.Add((title, stage.Draw(new NowOverlay(), 15 * scale, null, look)));
        if (what is "" or "small")
            foreach (var (title, overlay, stage, settings) in CockpitStage.Signs())
            {
                // Some remember what they have seen: what is there for a moment only is no warning, and a new one flashes for a second.
                stage.Draw(overlay, 15 * scale, settings, look);
                stage.Run(0.4).Draw(overlay, 15 * scale, settings, look);
                pictures.Add((title, stage.Run(1.2).Draw(overlay, 15 * scale, settings, look)));
            }
        CockpitStage.Paint(Sheet(pictures, scale, ground == "bright"), output);
        Console.WriteLine($"{pictures.Count} pictures");
        return 0;
    }

    private static DisplayList Sheet(List<(string Title, DisplayList List)> pictures, float scale, bool bright)
    {
        const int titleHeight = 18;
        var gap = (int)(18 * scale);
        var font = CockpitStage.Font(13);
        var places = new List<(string Title, DisplayList List, int X, int Y)>();
        int x = gap, y = gap, right = 0, bottom = 0;
        var limit = Math.Max(1500, (int)(1100 * scale));
        foreach (var (title, list) in pictures)
        {
            if (y > gap && y + titleHeight + list.Height > limit) (x, y) = (right + gap, gap);
            places.Add((title, list, x, y));
            right = Math.Max(right, x + Math.Max(list.Width, 180));
            y += titleHeight + list.Height + gap;
            bottom = Math.Max(bottom, y);
        }
        var sheet = new DisplayList();
        sheet.Begin(right + gap, bottom, Rgba.Black);
        var (top, ground) = bright ? (Rgba.Rgb(0xCFE3F2), Rgba.Rgb(0x9A9C98)) : (Rgba.Rgb(0x1B222C), Rgba.Rgb(0x0A0B0D));
        for (var i = 0; i < 24; i++) sheet.Fill(new Box(0, sheet.Height * i / 24, sheet.Width, (sheet.Height / 24) + 1), top.Mix(ground, i / 23f));
        foreach (var (title, list, left, above) in places)
        {
            sheet.Text(new Box(left, above, 700, titleHeight), title, font, bright ? Rgba.Black : Rgba.White);
            sheet.Include(list, left, above + titleHeight);
        }
        return sheet;
    }
}
