using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

/// <summary>Every file of the data folder damaged in every way: the app must work on. ZZ_MINUTES=50 ZZ_SEED=1</summary>
public sealed partial class ZzBrokenFiles(ITestOutputHelper output) : WithFolder
{
    private static readonly double Minutes = double.Parse(Environment.GetEnvironmentVariable("ZZ_MINUTES") ?? "0.3");
    private static readonly int First = int.Parse(Environment.GetEnvironmentVariable("ZZ_SEED") ?? "1");
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, FuelAtStart = 0.25f, RaceSeconds = 420 };
    private readonly Dictionary<string, (int Times, string Example)> _faults = [];
    private StandInApp? _model;

    [GeneratedRegex(@"NaN|∞|Infinity|[0-9]{7,}|E\+")]
    private static partial Regex Nonsense();

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void A_damaged_folder(Sim sim)
    {
        var (whole, cut) = (Path.Combine(_folder, "whole"), Path.Combine(_folder, "cut"));
        var key = sim == Sim.IRacing ? "iracing-71-0" : "";
        // One evening that went well, and one race whose app fell over after 240 s.
        var game = new RunningGame(Small with { Sim = sim }, key);
        Drive(whole, game, 560, 0.1, paint: false, crash: false);
        var seconds = new RunningGame(Small with { Sim = sim, Seed = 7, RaceSeconds = 900 }, sim == Sim.IRacing ? "iracing-72-0" : "");
        CopyFolder(whole, cut);
        Drive(cut, seconds, 240, 0.1, paint: false, crash: true);
        var files = Directory.EnumerateFiles(cut, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(cut, file)).Order(StringComparer.Ordinal).ToList();
        output.WriteLine($"{sim}: {files.Count} files\n  {string.Join("\n  ", files)}");
        var (began, seed) = (Stopwatch.StartNew(), First);
        for (; began.Elapsed.TotalMinutes < Minutes; seed++) One(sim, cut, files, seed);
        output.WriteLine($"{seed - First} folders");
        foreach (var (fault, (times, example)) in _faults.OrderByDescending(fault => fault.Value.Times)) output.WriteLine($"{times} x {fault}\n    e.g. {example}\n");
        Assert.True(_faults.Count == 0, $"{_faults.Count} kinds of faults in {seed - First} folders\n\n" + string.Join("\n\n", _faults.OrderByDescending(fault => fault.Value.Times).Take(60).Select(fault => $"{fault.Value.Times} x {fault.Key}\n    e.g. {fault.Value.Example}")));
    }

    private void Fault(string what, string example)
    {
        lock (_faults) _faults[what] = _faults.TryGetValue(what, out var known) ? (known.Times + 1, known.Example) : (1, example);
    }

    private void One(Sim sim, string from, List<string> files, int seed)
    {
        var random = new Random(seed);
        var folder = Path.Combine(_folder, $"seed-{seed}");
        CopyFolder(from, folder);
        var diary = new StringBuilder($"seed {seed}: ");
        for (var i = random.Next(1, 4); i > 0; i--)
        {
            var file = files[random.Next(files.Count)];
            diary.Append(Damage(Path.Combine(folder, file), random)).Append(" in ").Append(file.Replace('\\', '/')).Append("; ");
            // Without its last good version the damaged one counts.
            if (random.Next(2) == 0) File.Delete(Path.Combine(folder, file + ".bak"));
        }
        var me = Environment.CurrentManagedThreadId;
        void Hear(Exception error)
        {
            if (Environment.CurrentManagedThreadId != me) return;
            var stack = (error.StackTrace ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Contains("Wsr.", StringComparison.Ordinal)).Take(5).ToList();
            // To say that a file cannot be read is right.
            if (stack.Exists(line => line.Contains("SafeFile.Read", StringComparison.Ordinal)) || (error is InvalidDataException or JsonException && stack.Exists(line => line.Contains("Comeback", StringComparison.Ordinal) || line.Contains("Recorder.TakeOver", StringComparison.Ordinal)))) return;
            Fault($"{error.GetType().Name}: {(error.Message.Length > 160 ? error.Message[..160] : error.Message)}\n    {string.Join("\n    ", stack.Select(line => line.Split(" in ")[0]))}", diary.ToString());
        }
        Log.Failed += Hear;
        var (watch, before) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
        try
        {
            // The race goes on, or another one begins.
            var goesOn = random.Next(2) == 0;
            var game = new RunningGame(Small with { Sim = sim, Seed = goesOn ? 7 : 3, RaceSeconds = 900 }, sim == Sim.IRacing ? goesOn ? "iracing-72-0" : "iracing-73-0" : "");
            if (goesOn) game.Run(245, 0.1);
            Drive(folder, game, goesOn ? 330 : 110, 0.1, paint: true, crash: false, diary);
        }
        catch (Exception error)
        {
            Hear(error);
        }
        finally
        {
            Log.Failed -= Hear;
        }
        var (took, used) = (watch.Elapsed.TotalSeconds, (GC.GetAllocatedBytesForCurrentThread() - before) >> 20);
        if (took > 15) Fault("slow: more than 15 s", $"{took:F0} s, {diary}");
        if (used > 1500) Fault("memory: more than 1500 MB went through", $"{used} MB, {diary}");
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ---- damage ----

    private static string Damage(string path, Random random)
    {
        if (!File.Exists(path)) return "gone already";
        var bytes = File.ReadAllBytes(path);
        if (random.Next(3) > 0 && path.EndsWith(".json", StringComparison.Ordinal) && Twisted(bytes, random) is var (twisted, how))
        {
            File.WriteAllBytes(path, twisted);
            return how;
        }
        switch (random.Next(7))
        {
            case 0: File.WriteAllBytes(path, bytes[..random.Next(bytes.Length + 1)]); return "cut";
            case 1: File.WriteAllBytes(path, new byte[bytes.Length]); return "zeros";
            case 2: File.WriteAllBytes(path, []); return "empty";
            case 3: File.Delete(path); return "deleted";
            case 4: File.WriteAllBytes(path, [.. bytes, .. bytes]); return "twice";
            case 5 when bytes.Length > 10:
                var (at, length) = (random.Next(bytes.Length), random.Next(1, 4096));
                bytes.AsSpan(at, Math.Min(length, bytes.Length - at)).Clear();
                File.WriteAllBytes(path, bytes);
                return "a hole";
            default:
                for (var n = random.Next(1, 9); n > 0 && bytes.Length > 0; n--) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
                File.WriteAllBytes(path, bytes);
                return "odd bytes";
        }
    }

    internal static (byte[], string)? Twisted(byte[] json, Random random)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (root is null) return null;
        var all = new List<JsonNode>();
        Collect(root, all);
        var how = new List<string>();
        for (var i = random.Next(1, 3); i > 0; i--)
        {
            var node = all[random.Next(all.Count)];
            var path = node.GetPath();
            var parent = node.Parent;
            if (parent is null) continue;
            JsonNode? other = random.Next(16) switch
            {
                0 or 1 => null, 2 => new JsonArray(), 3 => new JsonObject(), 4 => "", 5 => 0, 6 => -1, 7 => 1e30, 8 => -1e30, 9 => "NaN", 10 => int.MaxValue, 11 => "text", 12 => true, 13 => 1e-30, 14 => "Infinity", _ => int.MinValue,
            };
            var what = other?.ToJsonString() ?? "null";
            switch (random.Next(5))
            {
                case 0 when parent is JsonObject some:
                    some.Remove(node.GetPropertyName());
                    what = "gone";
                    break;
                case 1 when node is JsonArray { Count: > 0 } list:
                    var copies = random.Next(3) == 0 ? 3000 : 3;
                    var last = list[^1];
                    for (var n = 0; n < copies; n++) list.Add(last?.DeepClone());
                    what = $"{copies} more";
                    break;
                case 2 when node is JsonArray { Count: > 0 } list:
                    for (var n = random.Next(1, list.Count + 1); n > 0; n--) list.RemoveAt(list.Count - 1);
                    what = "shorter";
                    break;
                default:
                    if (parent is JsonObject one) one[node.GetPropertyName()] = other;
                    else ((JsonArray)parent)[node.GetElementIndex()] = other;
                    break;
            }
            how.Add($"{path} = {what}");
        }
        return (Encoding.UTF8.GetBytes(root.ToJsonString()), string.Join(", ", how));

        static void Collect(JsonNode node, List<JsonNode> all)
        {
            all.Add(node);
            if (node is JsonObject some)
                foreach (var (_, value) in some)
                    if (value is not null) Collect(value, all);
            if (node is JsonArray list)
                foreach (var value in list)
                    if (value is not null) Collect(value, all);
        }
    }

    // ---- the app ----

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private void Drive(string folder, RunningGame game, double until, double step, bool paint, bool crash, StringBuilder? diary = null)
    {
        var app = new AppRun(folder, game, null, new WallClock(game));
        var cars = new CarLibrary(Path.Combine(folder, "my-cars.json"));
        var lab = new SetupLab(app.Memory.Knowledge, cars, RunAtOnce.Instance);
        var laps = new TargetShelf(app.Memory.Knowledge, cars, RunAtOnce.Instance, Path.Combine(folder, "no-such-place"));
        app.Watcher = race =>
        {
            laps.Follow(race);
            lab.Follow(race);
        };
        app.Memory.NameOfSetup = sheet => lab.Shelf.ForAi(sheet).Label;
        if (!paint)
        {
            app.Memory.Marks.Set(new DriverMark(game.Race.Info.Sim, 1002, "Somebody", "brakes late", DateTimeOffset.UnixEpoch));
            game.Run(until, step, app);
            if (crash) app.Crash();
            else app.Dispose();
            return;
        }
        var overlays = AllOverlays.Create();
        var context = new OverlayContext(app.Race);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        for (var steps = 0; game.Race.Time < until; steps++)
        {
            game.Step(step);
            app.Step();
            if (steps % 61 != 0 || !app.Race.Live) continue;
            foreach (var overlay in overlays)
            {
                try
                {
                    var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), app.Race.Info, fonts, 15);
                    var (width, height) = overlay.Measure(context, style);
                    var list = new DisplayList();
                    list.Begin(width, height, style.Background);
                    overlay.Compose(context, style, list);
                    foreach (ref readonly var command in list.Commands)
                        if (command.Kind == DrawKind.Text && list.TextOf(command) is var text && Nonsense().IsMatch(text)) Fault($"{overlay.Spec.Id} shows nonsense", $"\"{text}\" at {game.Race.Time:F0} s, {diary}");
                }
                catch (Exception error)
                {
                    Log.Error($"overlay {overlay.Spec.Id}", error);
                }
            }
        }
        app.Dispose();
        // Then he looks at his races.
        if (_model is null)
        {
            _model = new StandInApp();
            WholeApp.Furnish(_model, Path.Combine(_folder, "furniture"));
            _model.Extras.InsertRange(0, [cars, lab, laps, app.Memory]);
        }
        var model = _model;
        (model.Extras[0], model.Extras[1], model.Extras[2], model.Extras[3]) = (cars, lab, laps, app.Memory);
        try
        {
            var stage = new Stage(model, WholeApp.Pages(), forgiving: false);
            foreach (var page in (string[])["Home", "Before the race", "After the race", "Races", "Setup", "Target lap"])
            {
                stage.Open(page);
                stage.Clock += 5;
                stage.Send(default);
                foreach (var text in stage.Texts)
                    if (Nonsense().IsMatch(text)) Fault($"page {page} shows nonsense", $"\"{text}\", {diary}");
            }
        }
        catch (Exception error)
        {
            Fault($"a page: {error.GetType().Name} {error.Message.Split('\n')[0]}\n    {string.Join("\n    ", error.Message.Split('\n').Skip(1).Take(5))}", diary?.ToString() ?? "");
        }
    }
}
