using System.Diagnostics;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>The overlay Inputs with a target lap: an invented driver on his way into, through and out of a corner, over a dark or a bright game.</summary>
internal static class TargetSheet
{
    /// <summary>Metres from the line: before, at and in the braking, in the corner, on the way out, and two corners close behind each other.</summary>
    private static readonly float[] Moments = [430, 500, 545, 600, 700, 1240, 1950, 2110, 3300];

    public static int Run(string output, float scale, string ground, bool blind, string seconds)
    {
        var (overlay, look) = (new InputsOverlay(), new LookSettings { Colors = blind ? ColorSet.ColorBlind : ColorSet.Standard });
        var settings = new OverlaySettings { Options = seconds.Length > 0 ? new() { ["ahead"] = seconds } : [] };
        var pictures = new List<(string Title, DisplayList List)>();
        var stage = new TargetStage();
        var context = new OverlayContext(stage.Race);
        var (coach, luck) = (TargetStage.AtTheLimit(), new Random(4));
        stage.Race.Target.Choose(TargetStage.Lap(coach));
        // He brakes too early for the first corner, gets off the brake late in the third and waits with the throttle.
        coach[0] = coach[0] with { Brakes = coach[0].Brakes - 18 };
        coach[2] = coach[2] with { Slowest = coach[2].Slowest - 2, Throttle = coach[2].Throttle + 15 };
        stage.Drive(TargetStage.Lap(TargetStage.Human(coach, luck)));
        var next = 0;
        stage.Drive(TargetStage.Lap(TargetStage.Human(coach, luck)), each: metres =>
        {
            if (next == Moments.Length || metres < Moments[next]) return;
            pictures.Add(($"at {Moments[next++]:F0} m", CockpitStage.Draw(context, overlay, CockpitStage.Dress(overlay, stage.Info, 15 * scale, settings, look), new DisplayList())));
        });
        foreach (var ahead in (string[])["0", "3"]) Cost(stage, context, CockpitStage.Dress(overlay, stage.Info, 19, new OverlaySettings { Options = new() { ["ahead"] = ahead } }, look), TargetStage.Lap(coach));
        var size = OverlaySheet.Save(output, pictures, (int)(560 * scale), ground == "bright" ? OverlaySheet.Bright : OverlaySheet.Night);
        Console.WriteLine($"{pictures.Count} pictures, {size.Width} x {size.Height}");
        return 0;
    }

    /// <summary>What one lap costs, drawn and painted as on the screen.</summary>
    private static void Cost(TargetStage stage, OverlayContext context, OverlayStyle style, TargetLap lap)
    {
        var (overlay, changed, now, before) = (new InputsOverlay(), new DirtyRegion(), new DisplayList(), new DisplayList());
        using var surface = new Surface(style.Size.Width, style.Size.Height);
        var (drawn, painted, paints, pixels, pictures) = (0.0, 0.0, 0, 0L, 0);
        // The first lap is slow because .NET is still compiling.
        for (var round = 0; round < 2; round++)
        {
            (drawn, painted, paints, pixels, pictures) = (0, 0, 0, 0, 0);
            stage.Drive(lap, each: _ =>
            {
                if (++pictures % (60 / overlay.Spec.Rate) != 0) return;
                var started = Stopwatch.GetTimestamp();
                now.Begin(surface.Width, surface.Height, style.Background);
                overlay.Compose(context, style, now);
                changed.Compare(before, now);
                drawn += Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                started = Stopwatch.GetTimestamp();
                Painter.Paint(surface, now, CockpitStage.Fonts, changed.Boxes);
                painted += Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                (now, before, pixels, paints) = (before, now, pixels + changed.Area, paints + 1);
            });
        }
        Console.WriteLine($"{(style.Number("ahead") > 0 ? "with" : "without")} the target, {surface.Width} x {surface.Height}: {drawn / paints:F0} us to draw, {painted / paints:F0} us to paint, {pixels / paints} pixels, {(drawn + painted) / lap.Time / 1000:F2} ms per second");
    }
}
