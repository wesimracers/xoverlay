using System.Diagnostics;
using System.Globalization;
using Wsr.Core.Drawing;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>The overlay Inputs with what a real driver did, out of a telemetry file (.ibt), beside the best lap of another file: exactly as it would have stood on the screen at some moments, and what it costs.</summary>
internal static class InputsSheet
{
    /// <param name="moments">Seconds from the beginning of the file.</param>
    /// <param name="options">Those of the overlay, as they stand in the settings.</param>
    public static int Run(string output, string driven, string other, IReadOnlyList<double> moments, (int Width, int Height) size, Dictionary<string, string> options, bool seeThrough, string ground)
    {
        var (overlay, race) = (new InputsOverlay(), new RaceState(NoKnowledge.Instance));
        var (context, settings) = (new OverlayContext(race), new OverlaySettings { Width = size.Width, Height = size.Height, Options = options, SeeThrough = seeThrough ? true : null });
        var file = other.Length > 0 ? IbtFiles.BestLapOf(other, NoCars.Instance)?.Lap : null;
        var (pictures, next, began) = (new List<(string Title, DisplayList List)>(), 0, double.NaN);
        OverlayStyle? style = null;
        var (now, before, changed) = (new DisplayList(), new DisplayList(), new DirtyRegion());
        using var surface = new Surface(size.Width, size.Height);
        using var backdrop = new Backdrop();
        var (drawn, painted, pixels, count) = (0L, 0L, 0L, 0);
        TelemetryTape.Play(driven, 1, 0, (frame, info) =>
        {
            race.Update(frame, info);
            if (file is not null && race.Target.ByName.File is null)
            {
                race.Target.Ask();
                race.Target.Name(null, file);
            }
            if (race.Target.Lap is null && (file ?? race.Target.Own) is { } lap) race.Target.Choose(lap);
            if (!(frame.Player.Speed > 1)) return;
            if (double.IsNaN(began)) began = race.Now;
            style ??= CockpitStage.Dress(overlay, info, 15, settings);
            var started = Stopwatch.GetTimestamp();
            now.Begin(size.Width, size.Height, style.Background);
            overlay.Compose(context, style, now);
            changed.Compare(before, now);
            var ready = Stopwatch.GetTimestamp();
            // As the app does it.
            if (now.StandsOnSame(before)) Painter.PaintMoving(surface, before, now, CockpitStage.Fonts, backdrop);
            else Painter.Paint(surface, now, CockpitStage.Fonts, changed.Boxes, backdrop);
            // The first seconds are slow, because .NET is still compiling.
            if (race.Now - began > 60) (drawn, painted, pixels, count) = (drawn + ready - started, painted + Stopwatch.GetTimestamp() - ready, pixels + changed.Area, count + 1);
            (now, before) = (before, now);
            if (next == moments.Count || race.Now - began < moments[next]) return;
            var picture = new DisplayList();
            pictures.Add((string.Create(CultureInfo.InvariantCulture, $"{moments[next++]:F2} s, {frame.Player.Speed * 3.6f:F0} km/h, wheel {float.RadiansToDegrees(frame.Player.Steering):F0}"), CockpitStage.Draw(context, overlay, style, picture)));
        });
        var sheet = OverlaySheet.Save(output, pictures, pictures.Count * (size.Height + 40), ground == "bright" ? OverlaySheet.Bright : OverlaySheet.Night);
        double Each(long ticks) => ticks * 1e6 / Stopwatch.Frequency / Math.Max(1, count);
        Console.WriteLine($"{pictures.Count} pictures, {sheet.Width} x {sheet.Height}. Each of {count}: {Each(drawn):F0} us to draw, {Each(painted):F0} us to paint, {pixels / Math.Max(1, count)} pixels; sixty in a second: {(Each(drawn) + Each(painted)) * 60 / 1000:F1} ms");
        return 0;
    }
}
