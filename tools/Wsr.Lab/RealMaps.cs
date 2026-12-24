using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>Scratch only: maps of real tracks from telemetry files.</summary>
internal static class RealMaps
{
    public static int Run(string output, string[] files, float scale)
    {
        var context = SampleRace.Make(DemoScript.Busy with { Player = 30 }, 900);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var pictures = new List<(string, DisplayList)>();
        foreach (var file in files)
        {
            var race = new RaceState(NoKnowledge.Instance);
            TelemetryTape.Play(file, 1, 10, (frame, info) => race.Update(frame, info));
            Console.WriteLine($"{race.Info.Track.Name}: {race.Track.Outline.Count} points, {race.Track.Corners.Count} corners");
            foreach (var turn in new[] { "fit", "0" })
            {
                var overlay = new MapOverlay();
                var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Options = { ["turned"] = turn } }, new LookSettings(), context.Race.Info, fonts, 15 * scale);
                var (width, height) = overlay.Measure(context, style);
                var list = new DisplayList();
                list.Begin(width, height, style.Background);
                overlay.Draw(new TrackView { Outline = race.Track.Outline, Corners = race.Track.Corners, Damp = 0b111 << 20 }, context, style, list);
                pictures.Add(($"{race.Info.Track.Name} {turn}, {list.Count} pieces", list));
            }
        }
        OverlaySheet.Save(output, pictures, fonts, (int)(1100 * scale));
        return 0;
    }
}
