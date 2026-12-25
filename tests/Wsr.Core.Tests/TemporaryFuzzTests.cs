using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Shops;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class TemporaryFuzzTests : WithFolder
{
    private static readonly Dictionary<string, int> Kinds = [];
    private const string Signs = "QR_- .0123456789SWDNightwetdrysafeE26S4W05261222()[]{}+&%#\u00e9\u00df\u202e\0/\\:";

    private static void Try(string what, Action work, byte[] input, double patience, List<string> found)
    {
        var (watch, before) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
        try
        {
            work();
        }
        catch (Exception error)
        {
            var place = error.StackTrace?.Split('\n').FirstOrDefault(line => line.Contains("Wsr.Core.", StringComparison.Ordinal) && !line.Contains("Tests", StringComparison.Ordinal))?.Trim() ?? "";
            var key = $"{what}: {error.GetType().Name} {place}";
            lock (Kinds)
            {
                Kinds[key] = Kinds.GetValueOrDefault(key) + 1;
                if (Kinds[key] == 1) found.Add($"{key} | {error.Message}");
            }
        }
        var (seconds, bytes) = (watch.Elapsed.TotalSeconds, GC.GetAllocatedBytesForCurrentThread() - before);
        if (seconds > patience) found.Add($"{what}: {seconds:F1} s");
        if (bytes > 300_000_000) found.Add($"{what}: {bytes / 1e6:F0} MB");
        _ = input;
    }

    private static byte[] Damage(byte[] good, Random random, string[] words)
    {
        var bytes = new List<byte>(good);
        var changes = 1 + random.Next(6);
        for (var i = 0; i < changes && bytes.Count > 10; i++)
        {
            var at = random.Next(bytes.Count);
            switch (random.Next(8))
            {
                case 0: bytes[at] = (byte)random.Next(256); break;
                case 1: bytes.RemoveRange(at, Math.Min(bytes.Count - at, 1 + random.Next(40))); break;
                case 2: bytes.InsertRange(at, Encoding.UTF8.GetBytes(words[random.Next(words.Length)])); break;
                case 3: bytes.InsertRange(at, bytes.GetRange(at, Math.Min(bytes.Count - at, 1 + random.Next(400)))); break;
                case 4: bytes.RemoveRange(at, bytes.Count - at); break;
                case 5:
                    // A number becomes another one.
                    var digit = bytes.FindIndex(at, value => value is >= (byte)'0' and <= (byte)'9');
                    if (digit < 0) break;
                    var end = digit;
                    while (end < bytes.Count && bytes[end] is >= (byte)'0' and <= (byte)'9' or (byte)'.') end++;
                    bytes.RemoveRange(digit, end - digit);
                    bytes.InsertRange(digit, Encoding.ASCII.GetBytes(((string[])["-1", "0", "2147483647", "-2147483648", "99999999999999999999", "1e308", "NaN", "Infinity", "63", "64", "65", "-0", "unlimited", ""])[random.Next(14)]));
                    break;
                case 6: bytes[at] = (byte)'\n'; break;
                default: bytes.InsertRange(at, new byte[1 + random.Next(20)]); break;
            }
        }
        return [.. bytes];
    }

    [Fact]
    public void Fuzz_the_readers()
    {
        var found = new List<string>();
        var (rounds, random) = (int.Parse(Environment.GetEnvironmentVariable("ROUNDS") ?? "300"), new Random(int.Parse(Environment.GetEnvironmentVariable("SEED") ?? "1")));
        var (simulator, frame) = (new RaceSimulator(DemoScript.Busy), new Frame());
        simulator.RunUntil(300, 0.25, frame, _ => { });
        var good = Encoding.UTF8.GetBytes(FakeIRacing.Describe(simulator.Info, frame, frame.PlayerIndex));
        string[] words = ["\n - CarIdx: 70\n", "\n - CarIdx: -5\n", "Drivers:", "DriverInfo:\n", " Sessions:\n", "\"", "'", "''", ": ", "UserName: x: y\n", "\n - SessionNum: 50\n", "\n - SessionNum: 51\n", "ResultsPositions:\n", "\r\n", "--", "0x", "0xffffffffff", "\0", "é", "￿", "CarSetup:\n UpdateCount: 9\n A:\n  B:\n   C: 1\n"];
        for (var i = 0; i < rounds * 10; i++)
        {
            var bytes = Damage(good, random, words);
            var text = new SessionText(NoCars.Instance);
            Try("session text", () =>
            {
                text.Read(good, 0);
                text.Read(bytes, random.Next(3));
                text.Read(good, 0);
            }, bytes, 1, found);
            Try("session text alone", () => new SessionText(NoCars.Instance).Read(bytes, 0), bytes, 1, found);
        }

        // Telemetry files.
        var path = Path.Combine(_folder, "good.ibt");
        OldDrive.Write(path, 1, DateTimeOffset.Now);
        var file = File.ReadAllBytes(path);
        for (var i = 0; i < rounds * 2; i++)
        {
            var bytes = (byte[])file.Clone();
            for (var k = random.Next(4); k >= 0; k--)
            {
                var at = random.Next(3) switch { 0 => random.Next(144 / 4) * 4, 1 => 144 + (random.Next(200) * 144) + (random.Next(4) * 4), _ => random.Next(60_000) };
                if (at + 4 > bytes.Length) continue;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), random.Next(8) switch { 0 => -1, 1 => int.MaxValue, 2 => int.MinValue, 3 => 0, 4 => 1, 5 => random.Next(5000), 6 => random.Next(), _ => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at)) + random.Next(-3, 4) });
            }
            if (random.Next(6) == 0) bytes = bytes[..random.Next(bytes.Length)];
            var bad = Path.Combine(_folder, "bad.ibt");
            File.WriteAllBytes(bad, bytes);
            Try("telemetry file", () =>
            {
                using var open = IbtFile.Open(bad, NoCars.Instance);
                if (open is null) return;
                var rows = 0L;
                open.Read(["LapDistPct", "Speed", "FuelLevel", "SessionTime", "nothing"], (_, _) => rows++);
            }, bytes, 5, found);
            Try("telemetry laps", () =>
            {
                var files = new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance);
                foreach (var session in files.NewestAsync(10, default).GetAwaiter().GetResult())
                {
                    if (session.At.Year < 0) return;
                    files.LapsAsync(session, default).GetAwaiter().GetResult();
                    files.RunsAsync(session, default).GetAwaiter().GetResult();
                }
            }, bytes, 10, found);
        }

        // Setups of LMU, results, and names of files.
        var svm = Encoding.Latin1.GetBytes("VehicleClassSetting=\"GT3 McLaren_720S_LMGT3_Evo WEC2025\"\r\n[GENERAL]\r\nNotes=\"\"\r\nFuelSetting=20//100L\r\n[SUSPENSION]\r\nFrontAntiSwaySetting=3//P3\r\n[FRONTLEFT]\r\nCamberSetting=10//-2.0 deg\r\n//x=1\r\n[BASIC]\r\nA=0.5\r\n");
        for (var i = 0; i < rounds * 20; i++)
        {
            var bytes = Damage(svm, random, ["[", "]", "=", "//", "\"", "[[", "]]", "Setting=", "\r", "_"]);
            Try("svm", () => SvmFile.Read(bytes, "x"), bytes, 0.5, found);
            var json = Encoding.UTF8.GetString(Damage(Encoding.UTF8.GetBytes("""{"VM_FRONT_WING":{"available":true,"value":3,"stringValue":"P3","minValue":0,"maxValue":10,"isFreeSetting":true},"WM_CAMBER-W_FL":{"value":10,"stringValue":"-2.0 deg"}}"""), random, ["{", "}", "null", "WM_-W_", "[1]", "1e99", "\"\\ud800\""]));
            Try("recorded setup", () =>
            {
                try { SvmFile.ReadRecorded(json, "car", "x"); }
                catch (System.Text.Json.JsonException) { }
            }, [], 0.5, found);
            var name = new string([.. Enumerable.Range(0, random.Next(60)).Select(_ => Signs[random.Next(Signs.Length)])]);
            Try("setup name", () => SetupName.Of(name + (random.Next(3) switch { 0 => ".sto", 1 => ".svm", _ => "" })), [], 0.5, found);
            var html = Encoding.UTF8.GetString(Damage("<html><a href=\"https://s100.iracing.com/wp-content/uploads/2024/01/Porsche-911.pdf\"><h3>Porsche 911</h3></a><a href='/x.pdf'>y</a></html>"u8.ToArray(), random, ["<a ", "href=", "\"", "'", ">", "<", "&#", ";", "&amp;", "https://[::1", ".pdf"]));
            Try("page with manuals", () => ManualPage.Links(html), [], 0.5, found);
        }
        var report = Environment.GetEnvironmentVariable("REPORT");
        if (report is not null) File.AppendAllLines(report, [$"rounds {rounds}", .. found, .. Kinds.Select(kind => $"{kind.Value} x {kind.Key}")]);
        Assert.Empty(found);
    }
}
