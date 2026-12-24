using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>Scratch only: maps of real tracks from telemetry files, and of recorded races at some moments.</summary>
internal static class RealMaps
{
    public static int Run(string output, string[] files, float scale)
    {
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var pictures = new List<(string, DisplayList)>();
        var busy = SampleRace.Make(DemoScript.Busy with { Player = 45 }, 900);
        foreach (var file in files.Where(file => file.EndsWith(".ibt")))
        {
            var race = new RaceState(NoKnowledge.Instance);
            TelemetryTape.Play(file, 1, 10, (frame, info) => race.Update(frame, info));
            Console.WriteLine($"{race.Info.Track.Name}: {race.Track.Outline.Count} points, {race.Track.Corners.Count} corners: {string.Join(' ', race.Track.Corners.Select(corner => corner.Official))}");
            Add($"{race.Info.Track.Name}", busy, new TrackView { Outline = race.Track.Outline, Corners = race.Track.Corners, Traps = new TrapPlace[] { new(0.33f, 5, 5, false) }, Damp = 0b111 << 20 }, "map");
        }
        foreach (var file in files.Where(file => file.Contains(".jsonl")))
        {
            var parts = file.Split('@');
            var times = parts[1].Split(',').Select(double.Parse).ToList();
            var race = new RaceState(NoKnowledge.Instance);
            var context = new OverlayContext(race);
            var warnings = new Dictionary<string, int>();
            var looks = 0;
            foreach (var (frame, info) in new OldRecording(parts[0]).Read())
            {
                race.Update(frame, info);
                if (race.Session.IsRace && race.Session.Racing)
                {
                    looks++;
                    for (var car = 0; car < frame.CarCount; car++)
                        if (frame.Cars[car].InWorld && info.Driver(car) is { IsPaceCar: false } && race.Status.IsInTrouble(car)) warnings[$"{race.Status[car]}"] = warnings.GetValueOrDefault($"{race.Status[car]}") + 1;
                }
                if (times.Count == 0 || !race.Session.IsRace || !(race.Session.TimeGone >= times[0])) { if (times.Count == 0) break; continue; }
                Add($"{info.Track.Name} {times[0]} s, {frame.CarCount} cars", context, TrackView.Of(race), "map");
                Add($"{info.Track.Name} {times[0]} s", context, TrackView.Of(race), "strip");
                times.RemoveAt(0);
            }
            Console.WriteLine($"{parts[0].Split('/')[^1]}: outline {race.Track.Outline.Count}, corners {string.Join(' ', race.Track.Corners.Select(corner => corner.Official))}; in {looks} looks cars in trouble by state: {string.Join(", ", warnings.Select(pair => $"{pair.Key} {pair.Value / (double)looks:F2} per look"))}");
        }
        OverlaySheet.Save(output, pictures, fonts, (int)(1100 * scale));
        return 0;

        void Add(string title, OverlayContext context, TrackView track, string shape)
        {
            var overlay = new MapOverlay();
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Options = { ["shape"] = shape } }, new LookSettings(), context.Race.Info, fonts, 15 * scale);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Draw(track, context, style, list);
            pictures.Add(($"{title}, {list.Count} pieces", list));
        }
    }
}
