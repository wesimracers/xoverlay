using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class TemporaryFuzz2Tests : WithFolder
{
    private readonly Dictionary<string, int> _kinds = [];
    private readonly List<string> _found = [];
    private readonly Random _random = new(int.Parse(Environment.GetEnvironmentVariable("SEED") ?? "1"));
    private static readonly double Seconds = double.Parse(Environment.GetEnvironmentVariable("SECONDS") ?? "20");

    private void Try(string what, Action work, double patience, Func<Exception, bool>? allowed = null)
    {
        var (watch, before) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
        try
        {
            work();
        }
        catch (Exception error) when (allowed is null || !allowed(error))
        {
            var place = string.Join(" < ", (error.StackTrace?.Split('\n') ?? []).Where(line => line.Contains("Wsr.Core.", StringComparison.Ordinal) && !line.Contains("Tests", StringComparison.Ordinal)).Take(3).Select(line => line.Trim()));
            Note($"{what}: {error.GetType().Name} {place}", error.Message);
        }
        catch (Exception)
        {
        }
        var (seconds, bytes) = (watch.Elapsed.TotalSeconds, GC.GetAllocatedBytesForCurrentThread() - before);
        if (seconds > patience) Note($"{what}: slow", $"{seconds:F1} s");
        if (bytes > 400_000_000) Note($"{what}: much memory", $"{bytes / 1e6:F0} MB");
    }

    private void Note(string key, string about)
    {
        _kinds[key] = _kinds.GetValueOrDefault(key) + 1;
        if (_kinds[key] <= 2) _found.Add($"{key} | {about}");
    }

    private void Tell(string part, int rounds)
    {
        if (Environment.GetEnvironmentVariable("REPORT") is { } report)
            lock (typeof(TemporaryFuzz2Tests)) File.AppendAllLines(report, [$"== {part}: {rounds} rounds", .. _found, .. _kinds.Select(kind => $"   {kind.Value} x {kind.Key}")]);
    }

    private bool Goes(Stopwatch watch) => watch.Elapsed.TotalSeconds < Seconds;

    private byte[] Damage(byte[] good, int most, int from = 0)
    {
        var bytes = (byte[])good.Clone();
        for (var i = 1 + _random.Next(most); i > 0; i--)
        {
            var at = from + _random.Next(bytes.Length - from);
            if (_random.Next(3) == 0 && at + 4 <= bytes.Length) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), _random.Next(9) switch { 0 => -1, 1 => int.MaxValue, 2 => int.MinValue, 3 => 0, 4 => 0x7FC00000, 5 => 0x7F800000, 6 => _random.Next(100_000), 7 => 1, _ => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at)) + _random.Next(-3, 4) });
            else bytes[at] = (byte)_random.Next(256);
        }
        return _random.Next(8) == 0 ? bytes[..(from + _random.Next(bytes.Length - from))] : bytes;
    }

    [Fact]
    public void Laps()
    {
        var (good, watch, rounds) = (ShopStage.Lap("ferrari296gt3", @"monza\full"), Stopwatch.StartNew(), 0);
        for (; Goes(watch); rounds++)
        {
            // Mostly in the head and the list of sectors: there are the numbers that say how much follows.
            var bytes = _random.Next(3) == 0 ? Damage(good, 6) : [.. Damage(good[..1600], 5).Concat(good[1600..])];
            Try("lap file", () =>
            {
                if (BlapFile.Read(bytes) is not var (head, lap)) return;
                _ = lap.SecondsAt(0.3f) + lap.SecondsAt(1) + (float)lap.PedalsAt(0.99f).Throttle;
                if (!float.IsFinite(head.Time) || lap.Steps < 1) throw new InvalidOperationException("a lap without sense");
            }, 1);
            Try("lap head", () => _ = (BlapFile.ReadHead(bytes), BlapFile.LengthOf(bytes)), 0.2);
        }
        Tell("laps", rounds);
    }

    private static byte[] Drive()
    {
        using var packed = new GZipStream(typeof(LmuRecordingTests).Assembly.GetManifestResourceStream("LmuDrive")!, CompressionMode.Decompress);
        var plain = new MemoryStream();
        packed.CopyTo(plain);
        return plain.ToArray();
    }

    private static void MakeSums(byte[] bytes)
    {
        const int headers = 3 * 4096, block = 16_384;
        for (var at = 0; at + (at < headers ? 4096 : block) <= bytes.Length; at += at < headers ? 4096 : block)
        {
            var part = bytes.AsSpan(at, at < headers ? 4096 : block);
            ulong sum = 5381;
            foreach (var word in MemoryMarshal.Cast<byte, ulong>(part[8..])) sum ^= word * 0xbf58476d1ce4e5b9;
            MemoryMarshal.Write(part, in sum);
        }
    }

    [Fact]
    public void Recordings_of_LMU()
    {
        var (good, watch, rounds) = (Drive(), Stopwatch.StartNew(), 0);
        var root = Directory.CreateDirectory(Path.Combine(_folder, "lmu", "Telemetry")).FullName;
        // Where the lists are: these blocks hold texts and no numbers of a drive. Damage there leads the reader astray.
        var blocks = Enumerable.Range(0, (good.Length - 12_288) / 16_384).Where(block => good.AsSpan(12_288 + (block * 16_384), 16_384).IndexOf("Speed"u8) >= 0 || good.AsSpan(12_288 + (block * 16_384), 16_384).IndexOf("metadata"u8) >= 0).ToArray();
        for (; Goes(watch); rounds++)
        {
            var bytes = (byte[])good.Clone();
            for (var i = 1 + _random.Next(6); i > 0; i--)
            {
                var block = _random.Next(3) == 0 || blocks.Length == 0 ? _random.Next((bytes.Length - 12_288) / 16_384) : blocks[_random.Next(blocks.Length)];
                var at = 12_288 + (block * 16_384) + 8 + _random.Next(16_376 - 8);
                if (_random.Next(2) == 0) bytes[at] = (byte)_random.Next(256);
                else BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(at), _random.Next(5) switch { 0 => 0, 1 => ulong.MaxValue, 2 => (ulong)_random.Next(100), 3 => (ulong)block, _ => (ulong)_random.NextInt64() });
            }
            MakeSums(bytes);
            Try("recording of LMU, tables", () =>
            {
                var file = new DuckFile(new MemoryStream(bytes));
                foreach (var name in new[] { "Clutch RPM", "Ground Speed", "GPS Latitude", "Lap Dist", "Fuel Level" })
                    if (file.Column(name) is { } column)
                        for (long row = 0; row < column.Rows; row += 501) _ = column[row];
                _ = file.Texts("metadata", "key").Count + file.Texts("metadata", "value").Count;
            }, 3, error => error is InvalidDataException);
            var path = Path.Combine(root, "x.duckdb");
            File.WriteAllBytes(path, bytes);
            Try("recording of LMU, laps", () =>
            {
                var recordings = new LmuRecording(() => Path.GetDirectoryName(root)!, new CarNames(new KeptKnowledge()), RunAtOnce.Instance);
                foreach (var session in recordings.NewestAsync(5, default).GetAwaiter().GetResult())
                {
                    recordings.LapsAsync(session, default).GetAwaiter().GetResult();
                    recordings.RunsAsync(session, default).GetAwaiter().GetResult();
                }
            }, 10);
        }
        Tell("recordings of LMU", rounds);
    }

    [Fact]
    public void Our_own_recordings()
    {
        var place = Path.Combine(_folder, "races");
        using (var memory = new RaceMemory(place, RunAtOnce.Instance))
        {
            memory.Apply(new AppSettings());
            var (race, frame) = (new RaceState(memory.Knowledge), new Frame());
            var simulator = new RaceSimulator(DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 5)], Player = 6, Formation = 10 });
            simulator.RunUntil(150, 0.1, frame, now =>
            {
                memory.Before(race, now, simulator.Info);
                race.Update(now, simulator.Info);
                memory.After(race);
            });
            race.End();
        }
        var file = Directory.GetFiles(place, "*.wsr", SearchOption.AllDirectories).OrderByDescending(path => new FileInfo(path).Length).First();
        var (good, watch, rounds) = (File.ReadAllBytes(file), Stopwatch.StartNew(), 0);
        List<PartPlace> parts;
        using (var stream = File.OpenRead(file)) parts = RecordingFile.Parts(stream);
        for (; Goes(watch); rounds++)
        {
            byte[] bytes;
            var crafted = "";
            if (_random.Next(2) == 0) bytes = Damage(good, 12, 8);
            else
            {
                // A piece that is packed rightly and holds nonsense.
                var part = parts[_random.Next(parts.Count)];
                byte[] inside;
                crafted = part.Kind.ToString();
                using (var stream = File.OpenRead(file)) inside = RecordingFile.TextOf(RecordingFile.Read(stream, part));
                inside = Damage(inside, 5);
                var packed = new MemoryStream();
                using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(inside);
                var whole = new MemoryStream();
                whole.Write(good, 0, (int)part.At);
                var body = packed.ToArray();
                whole.Write(body);
                whole.Write(good, (int)part.End, good.Length - (int)part.End);
                bytes = whole.ToArray();
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan((int)part.At - 4), body.Length);
            }
            var path = Path.Combine(_folder, "bad.wsr");
            File.WriteAllBytes(path, bytes);
            var how = crafted.Length > 0 ? $"our recording, crafted {crafted}" : "our recording, raw damage";
            Try(how, () =>
            {
                using var replay = new ReplayReader(path);
                var (race, frame, frames) = (new RaceState(replay.Knowledge), new Frame(), 0);
                var stack = "";
#pragma warning disable SYSLIB0046
                using var limit = new CancellationTokenSource(6000);
                try
                {
                    System.Runtime.ControlledExecution.Run(() =>
                    {
                        try
                        {
                            while (replay.Read(frame) == ReadResult.Fresh && frames++ < 1200) race.Update(frame, replay.Info);
                        }
                        catch (ThreadAbortException abort)
                        {
                            stack = abort.StackTrace ?? "no stack";
                        }
                    }, limit.Token);
                }
                catch (OperationCanceledException)
                {
                }
#pragma warning restore SYSLIB0046
                if (stack.Length > 0)
                {
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("REPORT") ?? path)!, $"slow-{Environment.GetEnvironmentVariable("SEED")}-{rounds}.wsr"), bytes);
                    Note($"{how}: stopped after 6 s", $"frame {frames}, {string.Join(" < ", stack.Split('\n').Where(line => line.Contains("Wsr.Core", StringComparison.Ordinal)).Take(5).Select(line => line.Trim()))}");
                }
            }, 20, error => error is InvalidDataException);
        }
        Tell("our own recordings", rounds);
    }

    [Fact]
    public void Downloads()
    {
        using var stage = new ShopStage();
        var (watch, rounds) = (Stopwatch.StartNew(), 0);
        // What is his already: not a byte of it may ever change.
        var his = new Dictionary<string, byte[]>();
        foreach (var name in new[] { "ferrari296gt3/MON/Q.sto", "ferrari296gt3/MON/R1.sto", "bmwm4gt3/MON/Q.sto", "ferrari296gt3/mine.sto" })
        {
            var path = Path.Combine(stage.Setups, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, his[path] = ShopStage.Sto(name.Length));
        }
        File.WriteAllText(Path.Combine(stage.Root, "canary.txt"), "nobody");
        string[] folders = ["", "ferrari296gt3/Monza/", "../", "..\\", "../../", "bmwm4gt3/MON/", "/", "C:\\", "\\\\server\\share\\", "ferrari296gt3/../../../", "CON/", "a:b/", "ferrari296gt3/MON/Q.sto/", " ", ".", "...", "\u202e", new string('x', 300) + "/", "ferrari296gt3/MON/\0/"];
        string[] names = ["Q.sto", "R1.sto", "mine.sto", "q.STO", "Q.sto ", "Q.sto.", "Q.sto::$DATA", "Q.sto:evil.sto", "NUL.sto", "COM1.sto", "aux .sto", "canary.txt", "..sto", ".sto", "Q\u202eots.sto", "Q\0.sto", "Q.sto\n", "~1.sto", "Q?.sto", "Q*.sto", "VRS_296GT3_Monza_Q.sto", "x.blap", "../Q.sto", "Q.svm", "\u00e9\u0301.sto", new string('y', 300) + ".sto", "Q (1).sto", "%TEMP%.sto", "$(calc).sto"];
        for (; Goes(watch); rounds++)
        {
            var files = Enumerable.Range(0, 1 + _random.Next(4)).Select(_ => (folders[_random.Next(folders.Length)] + folders[_random.Next(folders.Length)] + names[_random.Next(names.Length)], _random.Next(6) switch
            {
                0 => Damage(ShopStage.Sto(_random.Next(50)), 4), 1 => Damage(ShopStage.Svm("Ferrari_296_LMGT3"), 6), 2 => _random.Next(4) == 0 ? ShopStage.Lap(_random.Next(3) switch { 0 => "//server/share", 1 => @"..\..\evil", _ => "ferrari296gt3" }, _random.Next(3) switch { 0 => @"..\..\..", 1 => "a:b", _ => @"monza\full" }) : [], _ => ShopStage.Sto(_random.Next(50)),
            })).ToArray();
            var zip = ShopStage.Zip(files);
            if (_random.Next(3) == 0) zip = Damage(zip, 5);
            var title = _random.Next(4) switch { 0 => "296GT3 Monza.zip", 1 => "pack.zip", 2 => "M4 GT3 Monza \u202e.zip", _ => $"x{rounds}.zip" };
            Try("downloads", () =>
            {
                stage.Download(title, zip, _random.Next(2) == 0 ? ShopStage.Vrs : ShopStage.Unknown);
                if (_random.Next(3) == 0 && files[0].Item1.Split('/', '\\')[^1] is { Length: > 4 and < 100 } alone && !alone.AsSpan().ContainsAny('\0', ':') && Parcel.IsWanted(alone)) stage.Download(alone, files[0].Item2, ShopStage.Unknown);
                stage.Pass(3 + _random.Next(200));
                if (_random.Next(3) == 0)
                    foreach (var question in stage.View.Waiting.Take(2)) stage.Desk.Answer(question.Id, "ferrari296gt3", "MON");
                if (_random.Next(6) == 0 && stage.View.Placed.Count > 0) stage.Desk.TakeBack(stage.View.Placed[_random.Next(stage.View.Placed.Count)].Id);
            }, 20);
            foreach (var (path, content) in his)
                if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) Note("a file of his was touched", Path.GetFileName(path));
            foreach (var file in Directory.EnumerateFiles(stage.Root, "*", SearchOption.AllDirectories))
            {
                var inside = Path.GetRelativePath(stage.Root, file).Replace('\\', '/');
                if (inside == "canary.txt" || inside.StartsWith("own/", StringComparison.Ordinal) || inside.StartsWith("Downloads/", StringComparison.Ordinal)) continue;
                if (!inside.StartsWith("Documents/iRacing/setups/", StringComparison.Ordinal) && !inside.StartsWith("UserData/player/Settings/", StringComparison.Ordinal)) Note("a file outside", inside);
                else if (inside.Split('/').Length is not (6 or 5) || inside.EndsWith(".new", StringComparison.Ordinal)) Note("a file at a strange place", inside);
            }
        }
        Tell($"downloads ({stage.InPlace.Count} in place)", rounds);
    }

    private JsonNode? Twist(JsonNode? node, int depth = 0)
    {
        switch (node)
        {
            case JsonObject all:
                foreach (var (name, value) in all.ToArray())
                {
                    if (_random.Next(30) == 0) all.Remove(name);
                    else if (_random.Next(25) == 0) all[name] = null;
                    else if (value is JsonObject or JsonArray) Twist(value, depth + 1);
                    else if (_random.Next(6) == 0) all[name] = Other(value);
                }
                if (_random.Next(12) == 0 && all.Count > 0 && all.First().Value is { } first) all["\u202e<x>&\0" + new string('n', _random.Next(200))] = first.DeepClone();
                break;
            case JsonArray list:
                for (var i = 0; i < list.Count; i++)
                    if (list[i] is JsonObject or JsonArray) Twist(list[i], depth + 1);
                    else if (_random.Next(6) == 0) list[i] = _random.Next(5) == 0 ? null : Other(list[i]);
                if (_random.Next(10) == 0 && list.Count > 0) for (var i = _random.Next(300); i > 0; i--) list.Add(list[0]?.DeepClone());
                if (_random.Next(20) == 0) list.Clear();
                break;
        }
        return node;
    }

    private JsonNode? SameKind(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject all:
                foreach (var (name, value) in all.ToArray())
                    if (value is JsonObject or JsonArray) SameKind(value);
                    else if (_random.Next(8) == 0) all[name] = Like(value);
                break;
            case JsonArray list:
                for (var i = 0; i < list.Count; i++)
                    if (list[i] is JsonObject or JsonArray) SameKind(list[i]);
                    else if (_random.Next(8) == 0) list[i] = Like(list[i]);
                if (_random.Next(10) == 0 && list.Count > 0) for (var i = _random.Next(300); i > 0; i--) list.Add(list[0]?.DeepClone());
                if (_random.Next(20) == 0) list.Clear();
                break;
        }
        return node;
    }

    private JsonNode? Like(JsonNode? value) => value?.GetValueKind() switch
    {
        JsonValueKind.Number when value.ToJsonString() is var text && text.Contains('.') => _random.Next(8) switch { 0 => 0.0, 1 => -1.5, 2 => 1e9, 3 => 3.4e38, 4 => 1e-30, 5 => _random.NextDouble() * 1000, 6 => -3.4e38, _ => 0.5 },
        JsonValueKind.Number => _random.Next(7) switch { 0 => 0, 1 => -1, 2 => int.MaxValue, 3 => int.MinValue, 4 => _random.Next(1000), 5 => 100_000, _ => 1 },
        // Words with a capital are choices of ours: another word there and nothing of the file is read.
        JsonValueKind.String when value.ToString() is var text && !(text.Length > 0 && char.IsAsciiLetterUpper(text[0]) && text.All(char.IsAsciiLetterOrDigit)) => _random.Next(5) switch { 0 => "", 1 => new string('W', _random.Next(3000)), 2 => "\u202e<script>\0\ud83d\ude00\u0301\u0301\u0301", 3 => "..\\..\\x", _ => "on" },
        JsonValueKind.True or JsonValueKind.False => _random.Next(2) == 0,
        _ => value?.DeepClone(),
    };

    private JsonNode? Other(JsonNode? value) => value?.GetValueKind() switch
    {
        JsonValueKind.Number => _random.Next(9) switch { 0 => 0, 1 => -1, 2 => 1e9, 3 => int.MaxValue, 4 => int.MinValue, 5 => 3.4e38, 6 => 1e-30, 7 => _random.Next(1000), _ => -0.5 },
        JsonValueKind.String => _random.Next(5) switch { 0 => "", 1 => new string('W', _random.Next(3000)), 2 => "\u202e<script>\0\ud83d\ude00\u0301\u0301\u0301", 3 => "..\\..\\x", _ => "NaN" },
        JsonValueKind.True or JsonValueKind.False => _random.Next(2) == 0,
        _ => value?.DeepClone(),
    };

    [Fact]
    public void Settings_that_somebody_has_written_by_hand()
    {
        var (watch, rounds, read) = (Stopwatch.StartNew(), 0, 0);
        var app = new StandInApp();
        WholeApp.Furnish(app, Directory.CreateDirectory(Path.Combine(_folder, "furnished")).FullName);
        app.Settings.General.FirstRunDone = true;
        foreach (var overlay in app.Overlays) app.Settings.EditOverlay(overlay.Spec);
        app.Settings.Meet(Sim.IRacing);
        app.Settings.Meet(Sim.LeMansUltimate);
        app.Settings.Layouts.Add(new LayoutSettings { Name = "Night" });
        var good = JsonSerializer.Serialize(app.Settings, SettingsJson.Default.AppSettings);
        var fields = typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance);
        var context = WebStage.Race();
        var fonts = new Wsr.Core.Drawing.FontSet([new Wsr.Core.Drawing.BuiltInFonts()], Wsr.Core.Drawing.BuiltInFonts.Family);
        for (; Goes(watch); rounds++)
        {
            AppSettings settings;
            var text = SameKind(JsonNode.Parse(good))!.ToJsonString();
            try
            {
                settings = JsonSerializer.Deserialize(text, SettingsJson.Default.AppSettings)!;
            }
            catch (JsonException error)
            {
                Note("settings: not read", $"{error.Path}");
                continue;
            }
            read++;
            Try("settings, copy", () => settings.Copy(), 2);
            foreach (var overlay in app.Overlays)
                Try($"settings, overlay {overlay.Spec.Id}", () =>
                {
                    var own = settings.Overlay(overlay.Spec, null, Sim.LeMansUltimate);
                    var style = new OverlayStyle(overlay.Spec, own, settings.Look, context.Race.Info, fonts, 19);
                    var (width, height) = overlay.Measure(context, style);
                    _ = Placement.Resolve(own, new Wsr.Core.Drawing.Box(0, 0, 1920, 1080), Math.Max(8, width), Math.Clamp(height, 4, 1080));
                    if ((long)width * Math.Clamp(height, 4, 1080) > 40_000_000) throw new InvalidOperationException($"a window of {width} x {height}");
                    if (width is <= 0 or > 8000 || height is <= 0 or > 4000) return;
                    var list = new Wsr.Core.Drawing.DisplayList();
                    list.Begin(width, height, style.Background);
                    overlay.Compose(context, style, list);
                }, 3);
            foreach (var field in fields)
                if (!field.IsInitOnly) field.SetValue(app.Settings, field.GetValue(settings));
            app.Settings.General ??= new();
            app.Settings.General.FirstRunDone = true;
            foreach (var page in WholeApp.Pages().Where((_, i) => i > 1 && (i + rounds) % 4 == 0))
                Try($"settings, page {page.Title}", () => new Stage(app, WholeApp.Pages()).Open(page.Title).Send(default), 10);
        }
        Tell($"settings ({read} could be read)", rounds);
    }

    [Fact]
    public void What_the_app_has_kept_about_races_and_tracks()
    {
        var (watch, rounds) = (Stopwatch.StartNew(), 0);
        var place = Path.Combine(_folder, "kept");
        RaceSimulator New() => new(DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 5)], Player = 6, Formation = 10 });
        using (var memory = new RaceMemory(place, RunAtOnce.Instance))
        {
            memory.Apply(new AppSettings());
            var (race, frame, simulator) = (new RaceState(memory.Knowledge), new Frame(), New());
            simulator.RunUntil(900, 0.25, frame, now =>
            {
                memory.Before(race, now, simulator.Info);
                race.Update(now, simulator.Info);
                memory.After(race);
            });
            race.End();
        }
        var files = Directory.GetFiles(place, "*.json", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllText);
        for (; Goes(watch); rounds++)
        {
            foreach (var (path, text) in files) File.WriteAllText(path, _random.Next(3) == 0 ? text : Twist(JsonNode.Parse(text))!.ToJsonString());
            Try("kept, a race with it", () =>
            {
                using var memory = new RaceMemory(place, RunAtOnce.Instance);
                memory.Apply(new AppSettings());
                var (race, frame, simulator) = (new RaceState(memory.Knowledge), new Frame(), New());
                simulator.RunUntil(60, 0.5, frame, now => race.Update(now, simulator.Info));
                var context = new OverlayContext(race);
                var fonts = new Wsr.Core.Drawing.FontSet([new Wsr.Core.Drawing.BuiltInFonts()], Wsr.Core.Drawing.BuiltInFonts.Family);
                foreach (var overlay in AllOverlays.Create())
                {
                    var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), race.Info, fonts, 19);
                    var (width, height) = overlay.Measure(context, style);
                    var list = new Wsr.Core.Drawing.DisplayList();
                    list.Begin(width, height, style.Background);
                    overlay.Compose(context, style, list);
                }
            }, 30);
            Try("kept, the pages", () =>
            {
                using var memory = new RaceMemory(place, RunAtOnce.Instance);
                var app = new StandInApp();
                app.Settings.General.FirstRunDone = true;
                app.Extras.Insert(0, memory);
                app.Extras.Add(new StandInPreparation(ReviewStage.Practice()));
                foreach (var title in new[] { "Races", "After the race", "Before the race" })
                    Try($"kept, page {title}", () => new Stage(app, [new BeforeRacePage(), new AfterRacePage(), new RacesPage()]).Open(title).Wait().Send(default), 10);
            }, 30);
        }
        Tell("kept", rounds);
    }

    [Fact]
    public async Task The_web_server()
    {
        var (watch, rounds, errors) = (Stopwatch.StartNew(), 0, new List<string>());
        void Hear(string line)
        {
            if (line.Contains("web page", StringComparison.Ordinal)) lock (errors) errors.Add(line);
        }
        Log.Written += Hear;
        using var server = new LocalServer(IPAddress.Loopback, 0, request => LocalAnswer.Text(request.Path));
        string[] pieces = ["GET ", "POST ", "/", "/a?b=c", "?", "&", "=", "%", "%2", "%zz", "%00", "%ff%fe", "+", " HTTP/1.1", "\r\n", "\r\n\r\n", "Host: 127.0.0.1", ":", "\0", "\u00e9", "Content-Length: 99999999999", "Sec-WebSocket-Key: x", "a", " ", "\t", "%u0041", "%c0%ae", "//", "\\", "#", "HTTP/9.9"];
        for (; Goes(watch); rounds++)
        {
            var text = _random.Next(3) == 0 ? "" : "GET /";
            for (var i = _random.Next(30); i > 0; i--) text += pieces[_random.Next(pieces.Length)];
            if (_random.Next(4) != 0) text += "\r\n\r\n";
            using var client = new TcpClient();
            using var patience = new CancellationTokenSource(3000);
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, server.Port);
                await client.GetStream().WriteAsync(Encoding.Latin1.GetBytes(text));
                client.Client.Shutdown(SocketShutdown.Send);
                using var answer = new MemoryStream();
                await client.GetStream().CopyToAsync(answer, patience.Token);
            }
            catch (Exception error) when (error is IOException or SocketException or InvalidOperationException && error is not OperationCanceledException)
            {
            }
            catch (OperationCanceledException)
            {
                Note("web server: no end", text);
            }
        }
        Log.Written -= Hear;
        lock (errors) foreach (var error in errors) Note("web server: an error in the log", error);
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port);
            await client.GetStream().WriteAsync("GET /still-there HTTP/1.1\r\n\r\n"u8.ToArray());
            using var reader = new StreamReader(client.GetStream());
            if (!(await reader.ReadToEndAsync()).Contains("still-there", StringComparison.Ordinal)) Note("web server: it does not answer any more", "");
        }
        Tell("web server", rounds);
    }

    [Fact]
    public void What_strangers_write_into_a_chat()
    {
        var (watch, rounds) = (Stopwatch.StartNew(), 0);
        var texts = new[] { "en", "pt-BR", "es-ES" }.Select(language => new Wsr.Core.Chat.ChatText(["troll*", "gt2", "*x*"], language)).ToArray();
        for (; Goes(watch); rounds++)
        {
            string Some(int most) => string.Concat(Enumerable.Range(0, _random.Next(most)).Select(_ => _random.Next(9) switch
            {
                0 => char.ConvertFromUtf32(_random.Next(0x10000, 0x10FFFF)), 1 => ((char)_random.Next(0xD800, 0xE000)).ToString(), 2 => "\u0301", 3 => ((char)_random.Next(0, 0x3000)).ToString(), 4 => "https://x.tv/", 5 => " ", 6 => "f u c k ", 7 => "00000000", _ => ((char)_random.Next(' ', '~')).ToString(),
            }));
            var raw = new Wsr.Core.Chat.ChatMessage(Wsr.Core.Chat.ChatPlatform.Twitch, "1", "x") { Author = Some(60), Text = Some(700), Spoken = Some(700), Paid = Some(30), Room = Some(40) };
            var text = texts[rounds % 3];
            Try("chat text", () =>
            {
                var clean = text.Clean(raw);
                if (clean.Author.Length > 60 || clean.Text.Length > 1100 || clean.Spoken.Length > 230) throw new InvalidOperationException($"too long: {clean.Author.Length} {clean.Text.Length} {clean.Spoken.Length}");
                if (clean.Spoken.Any(letter => letter is '<' or '>' or '\0' or '\u202e')) throw new InvalidOperationException("a sign that a voice takes for something else");
                _ = (text.HideAgain(clean), text.ForVoice(raw.Text), Wsr.Core.Chat.ChatText.Outgoing(raw.Text, 200, out _));
            }, 0.2);
        }
        Tell("chat text", rounds);
    }

    [Fact]
    public async Task The_page_of_LMU()
    {
        var (watch, rounds) = (Stopwatch.StartNew(), 0);
        const string weather = "http://127.0.0.1:6397/rest/sessions/weather", stops = "http://127.0.0.1:6397/rest/garage/UIScreen/RepairAndRefuel";
        const string sky = """{"PRACTICE":{},"QUALIFY":{},"RACE":{"START":{"WNV_HUMIDITY":{"currentValue":46},"WNV_RAIN_CHANCE":{"currentValue":80,"stringValue":"x"},"WNV_SKY":{"currentValue":5},"WNV_STARTTIME":{"currentValue":0},"WNV_DURATION":{"currentValue":30},"WNV_TEMPERATURE":{"currentValue":20}},"NODE_50":{"WNV_RAIN_CHANCE":{"currentValue":10},"WNV_SKY":{"currentValue":1}}}}""";
        const string crew = """{"pitStopTimes":{"times":{"BrakeChange":120.0,"DriverChange":25.0,"FixAeroDamage":30.0,"FourTireChange":12.0,"TwoTireChange":4.5,"FuelFillRate":3.4,"FuelInsert":1.0,"virtualEnergyFillRate":0.025}},"weatherForecast":{"nodes":{"RainChance":[0,0,0,60,60],"Sky":[0,1,1,8,8],"Temperature":[18,17,16,16,16],"StartTime":[0,0,0,0,0]}}}""";
        for (; Goes(watch); rounds++)
        {
            var game = new FakeGame(Sim.LeMansUltimate) { Driving = false, End = 3700 };
            game.Cars.Add(new FakeCar { Slot = 4, Driver = "Me", Vehicle = "Mine #1:LM", IsPlayer = true, Control = 1, LapStart = 100 });
            game.Page.On = true;
            game.Web.On(weather, 200, Twist(JsonNode.Parse(sky))!.ToJsonString()).On(stops, 200, Twist(JsonNode.Parse(crew))!.ToJsonString());
            try
            {
                for (var i = 0; i < 70; i++)
                {
                    if (game.Page.Question is { } question) await question;
                    game.Step(1);
                }
                foreach (var point in game.Reader.Info.Forecast)
                    if (!(point.Chance is >= 0 and <= 1)) Note("page of LMU: a chance without sense", $"{point.Chance}");
                if (game.Reader.Info.PitTimes is { } times && times.FourTyres is < 0 or > 1000) Note("page of LMU: a pit time without sense", $"{times}");
            }
            catch (Exception error)
            {
                Note($"page of LMU: {error.GetType().Name} {error.StackTrace?.Split('\n').FirstOrDefault(line => line.Contains("Wsr.Core.Games", StringComparison.Ordinal))?.Trim()}", error.Message);
            }
        }
        Tell("page of LMU", rounds);
    }
}
