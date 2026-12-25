using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wsr.BadEvening;

// The finished program started again and again on a folder in which something is broken: it must always start, live, and end as it should.
// app=wesimracers.exe game=folder of Wsr.Pretender.exe data=folder out=folder sim=iracing|lmu|rf2 seed=1 minutes=60
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Option(string name, string usual) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? usual;
var (exe, games, root, output, sim) = (Path.GetFullPath(Option("app", "")), Path.GetFullPath(Option("game", "")), Path.GetFullPath(Option("data", "")), Path.GetFullPath(Option("out", "out")), Option("sim", "iracing"));
var (seed, minutes) = (int.Parse(Option("seed", "1")), double.Parse(Option("minutes", "60")));
const uint quit = 0x8004;
string[] overlays = ["relative", "standings", "rpm", "fuel", "tyres", "weather", "sectors", "info", "delta", "inputs", "now", "strategy", "map", "alerts", "engineer", "radar", "wind", "chat", "heart"];
Directory.CreateDirectory(output);
Directory.CreateDirectory(root);
var clock = Stopwatch.StartNew();
var diary = new StreamWriter(Path.Combine(output, "starts.txt")) { AutoFlush = true };
var faults = new Dictionary<string, (int Times, string Example)>();
var program = Path.Combine(games, sim switch { "lmu" => "Le Mans Ultimate.exe", "rf2" => "rFactor2.exe", _ => "iRacingSim64DX11.exe" });
File.Copy(Path.Combine(games, "Wsr.Pretender.exe"), program, overwrite: true);
var golden = Path.Combine(root, "golden");
Directory.CreateDirectory(golden);
File.WriteAllText(Path.Combine(golden, "settings.json"), Settings());

// An ordinary evening first: a race, some buttons, a second start.
using var game = Process.Start(new ProcessStartInfo(program, [sim, "scene=busy", "seed=41", "race=1800", "event=7001", "at=200", "minutes=600"]) { UseShellExecute = false })!;
Thread.Sleep(3000);
for (var part = 0; part < 2; part++)
{
    var (app, host) = Start(golden);
    Thread.Sleep(part == 0 ? 100_000 : 30_000);
    foreach (var key in (int[])[0x70, 0x71, 0x73]) Press(key);
    Thread.Sleep(part == 0 ? 60_000 : 5000);
    foreach (var key in (int[])[0x71, 0x70]) Press(key);
    Thread.Sleep(3000);
    End(app, host, "the first evening");
}
// What only comes with time.
File.WriteAllText(Path.Combine(golden, "drivers.json"), """[{"Sim":"IRacing","DriverId":1003,"Name":"Somebody","Note":"brakes late","At":"2026-12-24T20:00:00+00:00"},{"Sim":"LeMansUltimate","DriverId":0,"Name":"Another","Note":"","At":"2026-12-24T20:00:00+00:00"}]""");
File.WriteAllText(Path.Combine(golden, "my-cars.json"), """{ "demogtp": { "tank": 75, "name": "My car" } }""");
File.WriteAllText(Path.Combine(golden, "crash.json"), """{"Kind":"NullReferenceException 0x80004003","Where":["Wsr.App.Host.AppHost.Save"],"At":"2026-12-24T20:00:00+00:00","Version":"1.0.0"}""");
File.WriteAllText(Path.Combine(golden, "versions.json"), """{ "looked": "2026-12-24T20:00:00+00:00", "newest": "2026-12-20T20:00:00+00:00", "list": "AAEC", "trying": null, "starts": 0, "unwanted": "0.9.0", "didNotStart": false }""");
File.WriteAllText(Path.Combine(golden, "quiet.json"), """{"FocusTimeout":200000,"Moved":[{"Window":1234,"Process":99999,"X":1,"Y":2,"Width":300,"Height":200,"WasHidden":true}]}""");
var files = Directory.EnumerateFiles(golden, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(golden, file)).Where(file => !file.StartsWith("logs", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
Say($"{files.Count} files: {string.Join(", ", files)}");
Directory.Delete(Path.Combine(golden, "logs"), recursive: true);

var starts = 0;
for (; clock.Elapsed.TotalMinutes < minutes && !File.Exists(Path.Combine(output, "stop")); seed++, starts++)
{
    var random = new Random(seed);
    var folder = Path.Combine(root, "run");
    if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    Copy(golden, folder);
    var what = new StringBuilder($"seed {seed}: ");
    for (var i = random.Next(1, 4); i > 0; i--)
    {
        // The small files that the start reads are more interesting than one of a hundred learned ones.
        var some = random.Next(2) == 0 ? files.FindAll(file => !file.Contains('\\')) : files;
        var file = some[random.Next(some.Count)];
        what.Append(Damage(Path.Combine(folder, file), random)).Append(" in ").Append(file).Append("; ");
        if (random.Next(2) == 0) File.Delete(Path.Combine(folder, file + ".bak"));
    }
    var (app, host) = Start(folder);
    if (host == 0) Fault(app.HasExited ? $"it ended at the start with 0x{app.ExitCode:x8}" : "no window after 20 s", what.ToString());
    else
    {
        Thread.Sleep(random.Next(300, 4000));
        if (app.HasExited) Fault($"it fell over after the start with 0x{app.ExitCode:x8}", what.ToString());
        else if (Win.Answers(host, 5000) < 0) Fault("its window does not answer for 5 s", what.ToString());
    }
    if (!app.HasExited) End(app, host, what.ToString());
    ReadLog(folder, what.ToString());
    if (starts % 200 == 199) Say($"{starts + 1} starts, {faults.Count} kinds of faults");
}
Say($"{starts} starts, {faults.Count} kinds of faults");
foreach (var (fault, (times, example)) in faults.OrderByDescending(fault => fault.Value.Times)) Say($"{times} x {fault}\n    e.g. {example}");
game.Kill();
return faults.Count == 0 ? 0 : 1;

void Say(string text)
{
    var line = $"{clock.Elapsed.TotalMinutes:F1} {text}";
    diary.WriteLine(line);
    Console.WriteLine(line);
}

void Fault(string what, string example) => faults[what] = faults.TryGetValue(what, out var known) ? (known.Times + 1, known.Example) : (1, example);

(Process App, nint Host) Start(string folder)
{
    var app = Process.Start(new ProcessStartInfo(exe, ["--data", folder, "--background", "--no-sound"]) { UseShellExecute = false })!;
    for (var began = Stopwatch.StartNew(); began.Elapsed.TotalSeconds < 20 && !app.HasExited; Thread.Sleep(20))
        if (Win.WindowsOf((uint)app.Id, "wesimracers.host").FirstOrDefault() is not 0 and var host && Win.Answers(host, 5000) >= 0) return (app, host);
    return (app, 0);
}

void End(Process app, nint host, string example)
{
    Win.PostMessage(host, quit, 0, 0);
    if (!app.WaitForExit(20_000))
    {
        Fault("it does not end", example);
        app.Kill();
        app.WaitForExit();
    }
    else if (app.ExitCode != 0) Fault($"it ended with 0x{app.ExitCode:x8} after Quit", example);
}

void ReadLog(string folder, string example)
{
    var path = Path.Combine(folder, "logs", "wesimracers.log");
    if (!File.Exists(path)) return;
    var lines = File.ReadAllLines(path);
    for (var i = 0; i < lines.Length; i++)
    {
        if (!lines[i].Contains(" error ", StringComparison.Ordinal) || lines[i].Length < 30) continue;
        var text = lines[i][24..];
        // To say that a file cannot be read is right.
        if (text.StartsWith("error reading ", StringComparison.Ordinal) || text.StartsWith("error looking at a recording", StringComparison.Ordinal) || text.StartsWith("error opening port", StringComparison.Ordinal)) continue;
        var stack = lines.Skip(i + 1).TakeWhile(line => line.StartsWith("   at ", StringComparison.Ordinal)).Take(6);
        Fault($"LOG {text}\n        {string.Join("\n        ", stack.Select(line => line.Trim()))}", example);
    }
}

void Press(int key)
{
    Win.Key(0x11, true);
    Win.Key(0x12, true);
    Win.Key(key, true);
    Thread.Sleep(80);
    Win.Key(key, false);
    Win.Key(0x12, false);
    Win.Key(0x11, false);
    Thread.Sleep(800);
}

static void Copy(string from, string to)
{
    foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, overwrite: true);
    }
}

static string Damage(string path, Random random)
{
    if (!File.Exists(path)) return "gone already";
    var bytes = File.ReadAllBytes(path);
    if (random.Next(3) == 0 && path.EndsWith(".json", StringComparison.Ordinal) && Twisted(bytes, random) is var (twisted, how))
    {
        File.WriteAllBytes(path, twisted);
        return how;
    }
    switch (random.Next(8))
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
        case 6 when path.EndsWith(".json", StringComparison.Ordinal) && bytes.Length > 10:
            // One letter of a name is another one: the file can still be read.
            for (var tries = 0; tries < 200; tries++)
                if (random.Next(bytes.Length) is var place && char.IsAsciiLetter((char)bytes[place])) { bytes[place] = (byte)('a' + random.Next(26)); break; }
            File.WriteAllBytes(path, bytes);
            return "another letter";
        default:
            for (var n = random.Next(1, 9); n > 0 && bytes.Length > 0; n--) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            File.WriteAllBytes(path, bytes);
            return "odd bytes";
    }
}

static (byte[], string)? Twisted(byte[] json, Random random)
{
    try
    {
        var root = JsonNode.Parse(json);
        var all = new List<JsonNode>();
        Collect(root!, all);
        var node = all[random.Next(all.Count)];
        if (node.Parent is not { } parent) return null;
        var path = node.GetPath();
        JsonNode? other = random.Next(12) switch { 0 or 1 or 2 => null, 3 => new JsonArray(), 4 => new JsonObject(), 5 => "", 6 => 0, 7 => -1, 8 => 1e30, 9 => int.MaxValue, 10 => "text", _ => true };
        var what = other?.ToJsonString() ?? "null";
        if (random.Next(4) == 0 && parent is JsonObject some)
        {
            some.Remove(node.GetPropertyName());
            what = "gone";
        }
        else if (parent is JsonObject one) one[node.GetPropertyName()] = other;
        else ((JsonArray)parent)[node.GetElementIndex()] = other;
        return (Encoding.UTF8.GetBytes(root!.ToJsonString()), $"{path} = {what}");
    }
    catch (Exception error) when (error is JsonException or InvalidOperationException)
    {
        return null;
    }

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

string Settings() => $$"""
    {
      "general": { "firstRunDone": true, "startHidden": true, "checkForUpdates": false },
      "overlays": { {{string.Join(", ", overlays.Select(id => $$"""
        "{{id}}": { "on": true }
        """))}} },
      "engineer": { "on": true, "warningAccepted": 1, "talkLevel": "Talkative" },
      "layouts": [ { "name": "Night", "when": { "sessions": ["Race"] }, "overlays": { "fuel": { "on": true } } } ],
      "places": { "RFactor2": { "fuel": { } } },
      "stream": { "garageCover": true, "page": { "on": true, "overlays": { "standings": { "on": true }, "fuel": { "on": true } } }, "port": 8765 },
      "buttons": { "on": true, "activeProfile": "Default", "devices": [ { "id": "C1", "name": "Wheel", "vendor": 1, "product": 2 } ], "profiles": [ { "name": "Default", "mappings": [
        { "input": "Key:F13", "action": { "kind": "SendKeys", "keys": "F14" } }, { "input": "Joy:C1:Button 3", "action": { "kind": "SendKeys", "keys": "Ctrl+Shift+F16" } } ] } ],
        "always": [ { "input": "Key:Ctrl+Alt+F1", "action": { "kind": "App", "command": "mark" } }, { "input": "Key:Ctrl+Alt+F2", "action": { "kind": "App", "command": "save-evidence" } },
          { "input": "Key:Ctrl+Alt+F4", "action": { "kind": "App", "command": "quick-ask:fuel" } } ] }
    }
    """;
