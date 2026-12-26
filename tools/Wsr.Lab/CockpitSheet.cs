using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>Every topic of the Now panel and every state of the small overlays around the wheel in one picture, over a bright or a dark game.</summary>
internal static class CockpitSheet
{
    /// <param name="what">now, small, empty for both, or how the title of a small one begins.</param>
    /// <param name="ground">bright or dark.</param>
    public static int Run(string output, string what, float scale, string ground, bool blind)
    {
        var look = new LookSettings { Colors = blind ? ColorSet.ColorBlind : ColorSet.Standard };
        var pictures = new List<(string Title, DisplayList List)>();
        if (what is "" or "now")
            foreach (var (title, stage) in CockpitStage.Moments()) pictures.Add((title, stage.Draw(new NowOverlay(), 15 * scale, null, look)));
        if (what != "now")
            foreach (var (title, overlay, stage, settings) in CockpitStage.Signs())
            {
                if (what != "small" && !title.StartsWith(what, StringComparison.OrdinalIgnoreCase)) continue;
                // Some remember what they have seen: what is there for a moment only is no warning, and a new one flashes for a second.
                stage.Draw(overlay, 15 * scale, settings, look);
                stage.Run(0.4).Draw(overlay, 15 * scale, settings, look);
                pictures.Add((title, stage.Run(1.2).Draw(overlay, 15 * scale, settings, look)));
            }
        OverlaySheet.Save(output, pictures, Math.Max(1500, (int)(1100 * scale)), ground == "bright" ? OverlaySheet.Bright : OverlaySheet.Night);
        Console.WriteLine($"{pictures.Count} pictures");
        return 0;
    }
}
