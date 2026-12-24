using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Learns a track from telemetry files (.ibt), an old recording (.jsonl) or an invented race, prints the corners, the last
/// corner passes and slides, and draws the map: calm stretches green, braking red, pit entry and exit, turn numbers.
/// </summary>
internal static class TrackSheet
{
    private const int Size = 1000, Margin = 90;
    /// <summary>Length of the call that must fit into a calm stretch, in seconds.</summary>
    private const float Call = 3;

    public static int Run(string output, string[] sources)
    {
        var race = new RaceState(new Memory());
        var (calm, busy) = (new bool[400], new bool[400]);
        void Watch(Frame frame)
        {
            if (!race.Track.Ready || race.Me < 0 || frame.PlayerCar is not { InWorld: true } me) return;
            var point = (int)(me.LapFraction * calm.Length) % calm.Length;
            calm[point] = race.Track.NextQuiet(Call).StartsIn == 0;
            busy[point] = race.Track.Zone == TrackZone.Braking;
        }
        if (sources is [] or [.., "busy" or "dry" or "lmu"]) Play(race, sources.LastOrDefault("dry"), Watch);
        else foreach (var file in sources) Play(race, file, race.Epoch + 1, Watch);
        Print(race);
        if (race.Track.Outline.Count == 0) Console.WriteLine("no outline: no whole lap of the player's car was seen");
        else Draw(output, race, calm, busy);
        return 0;
    }

    private static void Play(RaceState race, string scene, Action<Frame> watch)
    {
        var simulator = new RaceSimulator(scene switch { "lmu" => DemoScript.Busy with { Sim = Sim.LeMansUltimate }, "busy" => DemoScript.Busy, _ => DemoScript.Dry });
        simulator.RunUntil(700, 1 / 30.0, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            watch(frame);
        });
    }

    private static void Play(RaceState race, string file, int session, Action<Frame> watch)
    {
        if (file.EndsWith(".jsonl", StringComparison.Ordinal))
        {
            var track = "";
            foreach (var (frame, info) in new OldRecording(file).Read())
            {
                // The last block of a recording can already name the next event.
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key != track) return;
                race.Update(frame, info);
            }
            return;
        }
        var tape = new TelemetryTape(file);
        var facts = tape.Info(session);
        foreach (var frame in tape.Read(session, race.Now + 10))
        {
            race.Update(frame, facts);
            watch(frame);
        }
    }

    private static void Print(RaceState race)
    {
        var (track, length, info) = (race.Track, race.Track.Length, race.Info.Track);
        Console.WriteLine($"{info.Name} {info.Layout}, {length:F0} m, {track.Corners.Count} corners{(track.Ready ? "" : " (draft)")}, the game counts {info.TurnCount}; "
            + $"pit entry {track.PitEntry * length:F1} m, exit {track.PitExit * length:F1} m");
        foreach (var corner in track.Corners)
        {
            Console.WriteLine($"  {corner.Number,2}  T{(corner.Official > 0 ? corner.Official : "-"),-2} {(corner.Left ? "left " : "right")} {corner.Turn,3:F0} deg  "
                + $"brakes {corner.BrakingStart * length,6:F0}  entry {corner.Entry * length,6:F0}  apex {corner.Apex * length,6:F0}  exit {corner.Exit * length,6:F0} m  "
                + $"{corner.ApexSpeed * 3.6f,3:F0} km/h {corner.Speed,-6} {(corner.Slows ? "" : "flat out ")}{corner.Name}");
        }
        var driving = race.Driving;
        if (driving.LastLap is not { } lap) return;
        Console.WriteLine($"lap {lap.Lap}: {lap.Time:F2} s, full throttle {lap.FullThrottle:P0}, braking {lap.Braking:P0}, coasting {lap.Coasting:P1}, balance {lap.Balance:F2}, "
            + $"{lap.Slides} slides, too much wheel {lap.FrontOverSlip:F1} s, kerbs {lap.KerbSeconds:F1} s; {(driving.Calibrated ? "calibrated" : "not calibrated")}");
        foreach (var pass in driving.LastPasses)
        {
            Console.WriteLine($"  {pass.Corner,2}  {pass.Time,6:F2} s  lost {pass.Lost,5:F2}  {pass.EntrySpeed * 3.6f,3:F0} > {pass.ApexSpeed * 3.6f,3:F0} > {pass.ExitSpeed * 3.6f,3:F0} km/h"
                + $"  gear {pass.Gear}  brakes {pass.BrakePoint,4:F0} m before, {pass.PeakBrake:P0}, trail {pass.TrailBraking,4:F2}  throttle {pass.ThrottlePoint,4:F0} m  "
                + $"coasts {pass.CoastSeconds:F2}  balance {pass.BalanceEntry,5:F2} {pass.BalanceMiddle,5:F2} {pass.BalanceExit,5:F2}{(pass.Traffic ? "  traffic" : "")}");
        }
        foreach (var slide in driving.Slides)
            Console.WriteLine($"  {(slide.Spin ? "spin" : "slide")} in lap {slide.Lap} at {slide.Fraction * length:F0} m, {slide.Cause}, {slide.Seconds:F2} s, {slide.PeakAngle:F1} degrees");
    }

    private static void Draw(string output, RaceState race, bool[] calm, bool[] busy)
    {
        var (track, shape, theme) = (race.Track, race.Track.Outline, Theme.Standard);
        var (left, right, bottom, top) = (shape.Min(p => p.X), shape.Max(p => p.X), shape.Min(p => p.Y), shape.Max(p => p.Y));
        var scale = (Size - (2 * Margin)) / Math.Max(right - left, top - bottom);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var (number, small) = (fonts.Get(BuiltInFonts.Family, 600, 22), fonts.Get(BuiltInFonts.Family, 500, 15));
        var list = new DisplayList();
        list.Begin((int)((right - left) * scale) + (2 * Margin), (int)((top - bottom) * scale) + (2 * Margin), theme.Panel);
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < shape.Count; i++)
            {
                var (a, b) = (At(i), At(i + 1));
                if (pass == 0) list.Line(a.X, a.Y, b.X, b.Y, 11, theme.Line);
                else list.Line(a.X, a.Y, b.X, b.Y, 6, busy[i] ? theme.Brake : calm[i] ? theme.Gain : theme.Text);
            }
        }
        Across(0, 26, theme.Key);
        Mark(track.PitEntry, "PIT IN");
        Mark(track.PitExit, "PIT OUT");
        foreach (var corner in track.Corners)
        {
            var (x, y) = Beside(corner.Apex, corner.Left ? -30 : 30);
            var text = corner.Official > 0 ? $"{corner.Official}" : $"({corner.Number})";
            list.Text(new Box((int)x - 40, (int)y - 14, 80, 28), text, number, corner.Slows ? theme.Key : theme.Label, TextAlign.Center);
        }
        var legend = $"{race.Info.Track.Name}   {track.Length:F0} m   green: a call of {Call:F0} s may begin   red: braking   brackets: our own number";
        list.Text(new Box(20, 14, 900, 24), legend, small, theme.Label);
        using var surface = new Surface(list.Width, list.Height);
        Painter.PaintAll(surface, list, fonts);
        Png.Save(output, surface);

        (float X, float Y) At(int i) => (Margin + ((shape[i % shape.Count].X - left) * scale), Margin + ((top - shape[i % shape.Count].Y) * scale));

        // Positive = to the left of the driving direction, in pixels.
        (float X, float Y) Beside(float place, float pixels)
        {
            var (x, y) = At((int)(place * shape.Count));
            var (sin, cos) = MathF.SinCos(track.DirectionAt(place));
            return (x - (cos * pixels), y - (sin * pixels));
        }

        void Across(float place, float width, Rgba color)
        {
            var (a, b) = (Beside(place, width / 2), Beside(place, -width / 2));
            list.Line(a.X, a.Y, b.X, b.Y, 4, color);
        }

        void Mark(float place, string text)
        {
            if (float.IsNaN(place)) return;
            Across(place, 22, theme.Caution);
            var (x, y) = Beside(place, -44);
            list.Text(new Box((int)x - 40, (int)y - 10, 80, 20), text, small, theme.Caution, TextAlign.Center);
        }
    }

    /// <summary>Remembers as the app does, but only until the end of the program.</summary>
    private sealed class Memory : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, byte[]> _kept = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept.TryGetValue(key, out var json) ? JsonSerializer.Deserialize(json, type) : null;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept[key] = JsonSerializer.SerializeToUtf8Bytes(document, type);
    }
}
