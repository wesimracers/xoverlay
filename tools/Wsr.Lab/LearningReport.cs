using System.Diagnostics;
using System.Text.Json;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Knowledge;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>
/// Reads old telemetry as the app does it on day one, and prints what it has learned and how long that took. The knowledge
/// goes into a folder of its own, never into that of the app. Prints no names of people.
/// </summary>
internal static class LearningReport
{
    /// <param name="folder">With .ibt files, or LMU's folder "UserData".</param>
    /// <param name="keep">Where the knowledge stays. Empty = it is deleted again.</param>
    public static int Run(string folder, string keep)
    {
        var target = keep.Length > 0 ? Directory.CreateDirectory(keep).FullName : Directory.CreateTempSubdirectory("wsr-learn").FullName;
        var knowledge = new KnowledgeStore(Path.Combine(target, "knowledge"), RunAtOnce.Instance);
        var cars = new CarLibrary();
        var files = new AllTelemetryFiles((".ibt", new IbtFiles(folder, cars, RunAtOnce.Instance)), (".duckdb", new LmuRecording(() => folder, new CarNames(knowledge), RunAtOnce.Instance)));
        var clock = Stopwatch.StartNew();
        var heads = files.HeadsAsync(default).GetAwaiter().GetResult();
        Console.WriteLine($"{heads.Count} files, {heads.Sum(head => head.Bytes) / 1e6:F0} MB, looked through in {clock.Elapsed.TotalSeconds:F2} s");
        var learning = new Learning(target, knowledge, files, cars, RunAtOnce.Instance)
        {
            Driven = (_, run, test) => Console.WriteLine($"  a run for the setups: {run.Car.Path} at {run.Track.Name}, {run.At:yyyy-MM-dd HH:mm}, {run.GameBuild}, session {test.Session}, {test.Laps.Count} laps, best {test.Laps.Where(lap => lap.IsClean).Select(lap => lap.Time).DefaultIfEmpty(float.NaN).Min():F3}, setup \"{run.Car.SetupName}\" {test.Print:x}"),
        };
        foreach (var head in heads)
            foreach (var run in files.RunsAsync(new RecordedSession(head.At, head.Track, head.Car, "", [head.File]), default).GetAwaiter().GetResult())
                Console.WriteLine($"  {run.At:yyyy-MM-dd HH:mm} {run.Kind} {run.Car.Name} at {run.Track.Name}: {string.Join(", ", run.Laps.Select(lap => $"{lap.Lap.Time:F1} {(lap.Lap.IsClean ? "clean" : lap.Lap.Marks)}"))}");
        clock.Restart();
        var before = Process.GetCurrentProcess().TotalProcessorTime;
        learning.GoOnAsync(1000, default).GetAwaiter().GetResult();
        Console.WriteLine($"{learning.State!.Text} {clock.Elapsed.TotalSeconds:F1} s, {(Process.GetCurrentProcess().TotalProcessorTime - before).TotalSeconds:F1} s of a processor");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(target, "knowledge"), "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using var text = JsonDocument.Parse(File.ReadAllBytes(file));
            Console.WriteLine($"  {Path.GetRelativePath(Path.Combine(target, "knowledge"), file).Replace('\\', '/')}: {Say(Path.GetFileNameWithoutExtension(file), text.RootElement)}");
        }
        if (keep.Length == 0) Directory.Delete(target, recursive: true);
        return 0;
    }

    private static string Say(string topic, JsonElement known)
    {
        switch (topic)
        {
            case "fuel" or "energy":
                var (dry, wet) = (known.GetProperty("Dry"), known.GetProperty("Wet"));
                return $"dry {dry.GetProperty("PerLap")} +/- {dry.GetProperty("Noise")} from {dry.GetProperty("Laps")} laps, wet {wet.GetProperty("PerLap")} from {wet.GetProperty("Laps")}, version \"{known.GetProperty("GameBuild")}\"";
            case "track":
                var corners = known.GetProperty("Corners").EnumerateArray().Select(corner => $"{corner.GetProperty("Apex").GetSingle() * 100:F1}% {corner.GetProperty("Degrees").GetSingle():F0} deg {corner.GetProperty("ApexSpeed").GetSingle() * 3.6:F0} km/h").ToList();
                return $"{known.GetProperty("Length")} m, {known.GetProperty("Laps")} laps, map of {known.GetProperty("Shape").GetArrayLength() / 2} points, {corners.Count} corners: {string.Join(", ", corners)}";
            case "lap-dry" or "lap-wet": return $"a normal lap of {known.GetProperty("Seconds").EnumerateArray().Sum(step => step.GetSingle()):F2} s";
            case "pace": return $"the class drives {known.GetProperty("Lap").GetSingle():F2} s";
            case "best-lap": return $"{known.GetProperty("Seconds").EnumerateArray().Last().GetSingle():F3} s";
            default: return "";
        }
    }
}
