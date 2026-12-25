using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class TemporarySlow2Tests : WithFolder
{
    private readonly Random _random = new(int.Parse(Environment.GetEnvironmentVariable("SEED") ?? "1"));
    private static readonly MethodInfo Update = typeof(RaceModule).GetMethod("Update", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

    private byte[] Damage(byte[] good, int most)
    {
        var bytes = (byte[])good.Clone();
        for (var i = 1 + _random.Next(most); i > 0; i--)
        {
            var at = _random.Next(bytes.Length);
            if (_random.Next(3) == 0 && at + 4 <= bytes.Length) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), _random.Next(9) switch { 0 => -1, 1 => int.MaxValue, 2 => int.MinValue, 3 => 0, 4 => 0x7FC00000, 5 => 0x7F800000, 6 => _random.Next(100_000), 7 => 1, _ => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at)) + _random.Next(-3, 4) });
            else bytes[at] = (byte)_random.Next(256);
        }
        return bytes;
    }

    private static (double Seconds, List<string> About) Play(string path, bool byPart)
    {
        using var replay = new ReplayReader(path);
        var (race, frame, number) = (new RaceState(replay.Knowledge), new Frame(), 0);
        var modules = (RaceModule[])typeof(RaceState).GetField("_modules", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(race)!;
        var (spent, worst, about) = (new double[modules.Length], new (double Ms, int Frame)[modules.Length], new List<string>());
        var slow = new List<(double Ms, int Frame, string What)>();
        var total = Stopwatch.StartNew();
        while (replay.Read(frame) == ReadResult.Fresh)
        {
            number++;
            var watch = Stopwatch.StartNew();
            race.Update(frame, replay.Info);
            var ms = watch.Elapsed.TotalMilliseconds;
            if (ms <= 4 || !byPart) continue;
            var me = frame.PlayerCar;
            slow.Add((ms, number, $"t {frame.SessionTime:F2} clock {frame.Clock:F2} {frame.Phase} cars {frame.CarCount} me {frame.PlayerIndex} lap {me.Lap} done {me.LapsCompleted} at {me.LapFraction:F3} left {frame.TimeRemaining:F0} fuel {frame.Player.FuelLitres:F1} | others {string.Join(' ', Enumerable.Range(0, Math.Min(12, frame.CarCount)).Select(car => $"{frame.Cars[car].LapsCompleted}+{frame.Cars[car].LapFraction:F2}"))}"));
            for (var i = 1; i < modules.Length; i++)
            {
                watch.Restart();
                try { Update.Invoke(modules[i], null); } catch (TargetInvocationException) { }
                var one = watch.Elapsed.TotalMilliseconds;
                spent[i] += one;
                if (one > worst[i].Ms) worst[i] = (one, number);
            }
        }
        about.Add($"{number} frames in {total.Elapsed.TotalSeconds:F1} s, {slow.Count} over 4 ms, {slow.Sum(one => one.Ms) / 1000:F1} s in them");
        foreach (var (ms, at, what) in slow.Take(2).Concat(slow.OrderByDescending(one => one.Ms).Take(4))) about.Add($"   frame {at}: {ms:F0} ms  {what}");
        foreach (var i in Enumerable.Range(0, modules.Length).OrderByDescending(i => spent[i]).Take(5).Where(i => spent[i] > 5)) about.Add($"   {modules[i].GetType().Name}: {spent[i]:F0} ms, worst {worst[i].Ms:F0} ms at frame {worst[i].Frame}");
        return (total.Elapsed.TotalSeconds, about);
    }

    private sealed class Timed(RaceState race, RaceModule inner, double[] spent, int number) : RaceModule(race)
    {
        public override void Reset() => inner.Reset();
        public override void Begin() => inner.Begin();
        public override void Store() => inner.Store();
        public override void Forget(int car) => inner.Forget(car);
        public override void Update()
        {
            var watch = Stopwatch.StartNew();
            inner.Update();
            spent[number] = watch.Elapsed.TotalMilliseconds;
        }
    }

    /// <summary>Which part takes the seconds, and what the frame says that the one before it did not.</summary>
    private static List<string> Where(string path)
    {
        using var replay = new ReplayReader(path);
        var (race, frame, number) = (new RaceState(replay.Knowledge), new Frame(), 0);
        var modules = (RaceModule[])typeof(RaceState).GetField("_modules", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(race)!;
        var names = modules.Select(module => module.GetType().Name).ToArray();
        var spent = new double[modules.Length];
        for (var i = 1; i < modules.Length; i++) modules[i] = new Timed(race, modules[i], spent, i);
        var said = new List<string>();
        var before = "";
        while (replay.Read(frame) == ReadResult.Fresh && said.Count < 12)
        {
            number++;
            Array.Clear(spent);
            var watch = Stopwatch.StartNew();
            race.Update(frame, replay.Info);
            var weather = frame.Weather;
            var now = string.Join(' ', typeof(Frame).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(field => field.FieldType.IsPrimitive || field.FieldType.IsEnum).Select(field => $"{field.Name}={field.GetValue(frame)}"))
                + " | " + string.Join(' ', weather.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Select(field => $"{field.Name}={field.GetValue(weather)}"))
                + " | " + string.Join(' ', frame.Player.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Where(field => field.FieldType.IsPrimitive).Select(field => $"{field.Name}={field.GetValue(frame.Player)}"));
            if (watch.Elapsed.TotalMilliseconds > 500)
            {
                said.Add($"   frame {number}: {watch.Elapsed.TotalMilliseconds:F0} ms, {string.Join(", ", Enumerable.Range(1, modules.Length - 1).Where(i => spent[i] > 50).Select(i => $"{names[i]} {spent[i]:F0} ms"))}");
                if (said.Count == 1) said.Add("   " + now);
                if (said.Count > 4) break;
            }
            before = now;
        }
        return said;
    }

    [Fact]
    public void Which_part_is_slow()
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
        var good = File.ReadAllBytes(file);
        List<PartPlace> parts;
        using (var stream = File.OpenRead(file)) parts = [.. RecordingFile.Parts(stream).Where(part => part.Kind == PartKind.Frames)];
        var lines = new List<string>();
        for (var i = 0; i < 3; i++) Play(file, false);
        var usual = Play(file, false).Seconds;
        lines.Add($"== seed {Environment.GetEnvironmentVariable("SEED")}: the good one takes {usual:F2} s");
        lines.AddRange(Play(file, true).About);
        var (watch, rounds, found) = (Stopwatch.StartNew(), 0, 0);
        for (; watch.Elapsed.TotalSeconds < 240 && found < 3; rounds++)
        {
            var part = parts[_random.Next(parts.Count)];
            byte[] inside;
            using (var stream = File.OpenRead(file)) inside = RecordingFile.TextOf(RecordingFile.Read(stream, part));
            inside = Damage(inside, 5);
            var packed = new MemoryStream();
            using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(inside);
            var (whole, body) = (new MemoryStream(), packed.ToArray());
            whole.Write(good, 0, (int)part.At);
            whole.Write(body);
            whole.Write(good, (int)part.End, good.Length - (int)part.End);
            var bytes = whole.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan((int)part.At - 4), body.Length);
            var path = Path.Combine(_folder, "bad.wsr");
            File.WriteAllBytes(path, bytes);
            try
            {
                if (Play(path, false).Seconds < (usual * 3) + 0.5) continue;
                found++;
                lines.Add($"-- round {rounds}");
                var about = Play(path, true).About;
                lines.AddRange(about.Take(3));
                lines.AddRange(Where(path));
            }
            catch (Exception error) when (error is IndexOutOfRangeException or InvalidDataException)
            {
            }
        }
        lines.Add($"{rounds} rounds, {found} slow");
        lock (typeof(TemporarySlow2Tests)) File.AppendAllLines(Environment.GetEnvironmentVariable("REPORT")!, lines);
    }
}
