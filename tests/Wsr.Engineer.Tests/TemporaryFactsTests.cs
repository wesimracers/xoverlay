using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>One number of the game after the other makes no sense for a while. Nothing may stand still, and afterwards everything works again.</summary>
public sealed class TemporaryFactsTests
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance, Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private sealed record Twist(string Name, object Value, Func<RaceInfo, RaceInfo> Set);

    private static object[] Odd(Type type)
    {
        if (type == typeof(float)) return [0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e9f, -1e9f, 1e-30f, 0.5f];
        if (type == typeof(double)) return [0d, -1d, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e12, 0.5];
        if (type == typeof(int)) return [0, -1, int.MaxValue, int.MinValue, 1000, 1];
        if (type == typeof(long)) return [0L, -1L, long.MaxValue, long.MinValue];
        if (type == typeof(bool)) return [true, false];
        if (type == typeof(string)) return ["", " ", new string('W', 5000), "\ud800 \u202e {0} <b> \\\\x\\y %s", "-1", "0"];
        if (type.IsEnum) return [Enum.ToObject(type, 0), Enum.ToObject(type, 200)];
        if (type == typeof(IReadOnlyList<float>)) return [Array.Empty<float>(), new[] { 0f, float.NaN }, new[] { 0f, 5f, -1f }, Enumerable.Range(0, 1000).Select(i => i / 1000f).ToArray(), new[] { 0.9f, 0.5f, 0.1f }, new[] { 0f, 0f, 0f, 0f }, new[] { 0f, 1f, 1f }, new[] { 0f, float.PositiveInfinity }];
        if (type == typeof(IReadOnlyList<char>)) return [Array.Empty<char>(), new[] { 'x' }, new[] { '\0', '\uffff' }];
        if (type == typeof(IReadOnlyDictionary<int, int>)) return [new Dictionary<int, int> { [-1] = -1, [int.MaxValue] = int.MaxValue, [0] = 0, [5] = int.MinValue }, new Dictionary<int, int> { [5] = 100000 }];
        if (type == typeof(IReadOnlyDictionary<int, string>)) return [new Dictionary<int, string> { [int.MaxValue] = "x", [0] = "carry over", [-1] = "" }];
        if (type == typeof(IReadOnlyList<RainPoint>)) return [Points(0f), Points(float.NaN), Points(-1f), Points(1e9f), Points(float.PositiveInfinity)];
        return [];

        static RainPoint[] Points(float odd) => [.. Enumerable.Range(0, 3).Select(i => (RainPoint)Fill(typeof(RainPoint), i, odd))];
    }

    private static object Fill(Type type, int number, float odd) => Activator.CreateInstance(type, type.GetConstructors().OrderByDescending(one => one.GetParameters().Length).First().GetParameters()
        .Select(one => one.ParameterType == typeof(float) ? odd : one.ParameterType == typeof(double) ? (object)(double)odd : one.ParameterType == typeof(int) ? number : one.ParameterType.IsValueType ? Activator.CreateInstance(one.ParameterType)! : "")
        .ToArray())!;

    private static object Copy(object record) => record.GetType().GetMethod("<Clone>$")!.Invoke(record, null)!;

    private static T With<T>(T record, PropertyInfo property, object? value) where T : class
    {
        var copy = Copy(record);
        property.SetValue(copy, value);
        return (T)copy;
    }

    private static IEnumerable<PropertyInfo> Settable(Type type) => type.GetProperties(Public).Where(one => one.SetMethod is not null);

    private static IEnumerable<Twist> All()
    {
        string[] ours = ["Version", "SessionId", "Sim", "Track", "Sessions", "Drivers", "PlayerCar", "Rules", "Setup", "PitTimes"];
        foreach (var one in Settable(typeof(RaceInfo)).Where(one => !ours.Contains(one.Name)))
            foreach (var value in Odd(one.PropertyType)) yield return new($"Info.{one.Name}", value, info => With(info, one, value));
        foreach (var one in Settable(typeof(TrackInfo)))
            foreach (var value in Odd(one.PropertyType)) yield return new($"Track.{one.Name}", value, info => info with { Track = With(info.Track, one, value) });
        foreach (var one in Settable(typeof(PlayerCarInfo)))
            foreach (var value in Odd(one.PropertyType)) yield return new($"PlayerCar.{one.Name}", value, info => info with { PlayerCar = With(info.PlayerCar, one, value) });
        foreach (var one in Settable(typeof(EventRules)))
            foreach (var value in Odd(one.PropertyType)) yield return new($"Rules.{one.Name}", value, info => info with { Rules = With(info.Rules, one, value) });
        foreach (var one in Settable(typeof(SessionItem)))
            foreach (var value in Odd(one.PropertyType)) yield return new($"Session.{one.Name}", value, info => info with { Sessions = [.. info.Sessions.Select(session => With(session, one, value))] });
        foreach (var one in Settable(typeof(DriverEntry)))
            foreach (var value in Odd(one.PropertyType))
                foreach (var who in new[] { 5, 6, -1 })
                    yield return new($"Driver({who}).{one.Name}", value, info => info with { Drivers = [.. info.Drivers.Select((driver, car) => driver is null || (who >= 0 && car != who) ? driver : With(driver, one, value))] });
        foreach (var one in Settable(typeof(PitTimes)))
            foreach (var value in Odd(one.PropertyType)) yield return new($"PitTimes.{one.Name}", value, info => info with { PitTimes = With(info.PitTimes ?? (PitTimes)Fill(typeof(PitTimes), 1, 2f), one, value) });
        yield return new("no sessions", "", info => info with { Sessions = [] });
        yield return new("no drivers", "", info => info with { Drivers = [] });
        yield return new("three drivers", "", info => info with { Drivers = [.. info.Drivers.Take(3)] });
        yield return new("a thousand drivers", "", info => info with { Drivers = [.. Enumerable.Range(0, 1000).Select(car => info.Drivers[car % info.Drivers.Count] is { } driver ? driver with { CarIndex = car } : null)] });
        yield return new("nobody", "", info => info with { Drivers = [.. info.Drivers.Select(_ => (DriverEntry?)null)] });
        yield return new("every car its own class", "", info => info with { Drivers = [.. info.Drivers.Select((driver, car) => driver is null ? null : driver with { ClassId = car + 100, ClassName = $"C{car}", ClassSpeed = car })] });
        yield return new("a thousand sessions", "", info => info with { Sessions = [.. Enumerable.Range(0, 1000).Select(i => info.Sessions[0] with { Index = i })] });
    }

    [Fact]
    public void One_number_after_the_other()
    {
        var (part, parts) = (int.Parse(Environment.GetEnvironmentVariable("PART") ?? "0"), int.Parse(Environment.GetEnvironmentVariable("PARTS") ?? "1"));
        var last = (ConcurrentDictionary<string, long>)typeof(Log).GetField("LastTime", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var modulesOf = typeof(RaceState).GetField("_modules", Hidden)!;
        var failuresOf = typeof(RaceState).GetField("_failures", Hidden)!;
        var noticesOf = typeof(Director).GetField("_notices", Hidden)!;
        var errors = new ConcurrentDictionary<string, List<string>>();
        var now = "";
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        void Hear(string line)
        {
            if (!line.Contains(" error ", StringComparison.Ordinal)) return;
            var lines = line.Split('\n');
            var where = string.Join(" < ", lines.Skip(1).Where(one => one.Contains("Wsr.", StringComparison.Ordinal)).Take(2).Select(one => one.Trim()[3..]).Select(one => one.Split('(')[0] + (one.LastIndexOf(":line", StringComparison.Ordinal) is > 0 and var at ? one[at..] : "")));
            errors.GetOrAdd($"{lines[0][24..Math.Min(lines[0].Length, 130)]} @ {where}", _ => []).Add(now);
        }
        Log.Written += Hear;
        var (slow, dead, done, watchAll) = (new List<string>(), new List<string>(), 0, Stopwatch.StartNew());
        foreach (var sim in new[] { Sim.IRacing, Sim.LeMansUltimate, Sim.RFactor2 })
        {
            var script = DemoScript.Busy with { Sim = sim, Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 6)], Player = 5, Formation = 10, FuelAtStart = 0.3f };
            foreach (var early in new[] { false, true })
            foreach (var (twist, number) in All().Select((twist, number) => (twist, number)).Where(one => one.number % parts == part).Prepend((new Twist("nothing", "", info => info), -1)))
            {
                now = $"{sim} {(early ? "from the start " : "")}{twist.Name}={(twist.Value is string word && word.Length > 20 ? word[..20] : twist.Value is System.Collections.ICollection some and not string ? string.Join(",", some.Cast<object>().Take(4)) : twist.Value)}";
                last.Clear();
                var (simulator, frame, race) = (new RaceSimulator(script), new Frame(), new RaceState(new KeptKnowledge()));
                var (line, settings) = (new StageLine(), new AppSettings());
                var director = new Director(line, new StageDesk(), () => settings);
                var overlays = AllOverlays.Create();
                var (longest, when, total) = (0.0, "", 0.0);
                RaceInfo twisted = simulator.Info, seen = simulator.Info, back = simulator.Info;
                long version = 1000;
                try
                {
                    simulator.RunUntil(210, 0.1, frame, shown =>
                    {
                        if (!ReferenceEquals(seen, simulator.Info) || version == 1000)
                        {
                            seen = simulator.Info;
                            twisted = twist.Set(seen) with { Version = ++version };
                            back = seen with { Version = 100000 + version };
                        }
                        var info = (early || shown.SessionTime > 125) && shown.SessionTime < 165 ? twisted : shown.SessionTime >= 165 ? back : seen;
                        var watch = Stopwatch.StartNew();
                        race.Update(shown, info);
                        var first = watch.Elapsed.TotalMilliseconds;
                        line.Step(race.Now);
                        director.Watch(race);
                        var both = watch.Elapsed.TotalMilliseconds;
                        if (both > longest) (longest, when) = (both, $"at {simulator.Time:F1}, race {first:F0} ms, engineer {both - first:F0} ms");
                        total += both;
                        if (simulator.Time is < 126 or > 209 || (int)(simulator.Time * 10) % 130 != 0) return;
                        var context = new OverlayContext(race);
                        foreach (var overlay in overlays)
                        {
                            try
                            {
                                watch.Restart();
                                var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), race.Info, fonts, 19);
                                var (width, height) = overlay.Measure(context, style);
                                if (width is < 0 or > 4000 || height is < 0 or > 4000) throw new InvalidOperationException($"{overlay.Spec.Id} wants {width} x {height}");
                                var list = new DisplayList();
                                list.Begin(width, height, style.Background);
                                overlay.Compose(context, style, list);
                                if (watch.Elapsed.TotalMilliseconds > 150) slow.Add($"{now}: {overlay.Spec.Id} {watch.Elapsed.TotalMilliseconds:F0} ms");
                            }
                            catch (Exception error)
                            {
                                Log.Error($"overlay {overlay.Spec.Id}", error);
                            }
                        }
                        try
                        {
                            watch.Restart();
                            var rules = new PictureRules(new Units(true, true), Names: false, BoughtSetups: false);
                            _ = RacePicture.Whole(race, rules).ToJson();
                            if (watch.Elapsed.TotalMilliseconds > 300) slow.Add($"{now}: picture for the brain {watch.Elapsed.TotalMilliseconds:F0} ms");
                        }
                        catch (Exception error)
                        {
                            Log.Error("picture", error);
                        }
                    });
                }
                catch (Exception error)
                {
                    Log.Error("race", error);
                }
                if (longest > 250) slow.Add($"{now}: {longest:F0} ms {when}");
                var (modules, failures) = ((RaceModule[])modulesOf.GetValue(race)!, (int[])failuresOf.GetValue(race)!);
                var resting = Enumerable.Range(0, modules.Length).Where(i => failures[i] >= 20).Select(i => modules[i].GetType().Name).ToList();
                var tired = ((Wsr.Engineer.Talk.Notice[])noticesOf.GetValue(director)!).Where(notice => notice.Faults > 0).Select(notice => $"{notice.Kind} {notice.Faults}").ToList();
                if (resting.Count + tired.Count > 0) dead.Add($"{now}: {string.Join(", ", resting)} {string.Join(", ", tired)}");
                if (race.Me >= 0 && race.Relative.Ahead.Length + race.Relative.Behind.Length == 0) dead.Add($"{now}: no rows in the relative afterwards");
                done++;
            }
        }
        Log.Written -= Hear;
        List<string> lines = [$"== part {part}: {done} races in {watchAll.Elapsed.TotalSeconds:F0} s"];
        lines.AddRange(errors.OrderByDescending(one => one.Value.Count).Select(one => $"ERROR {one.Value.Count} x {one.Key} | {string.Join("; ", one.Value.Distinct().Take(4))}"));
        lines.AddRange(slow.Take(60).Select(one => $"SLOW {one}"));
        lines.AddRange(dead.Take(80).Select(one => $"DEAD {one}"));
        File.WriteAllLines(Environment.GetEnvironmentVariable("REPORT")! + "facts" + part, lines);
    }
}
