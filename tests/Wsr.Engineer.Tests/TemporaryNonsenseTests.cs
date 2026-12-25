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
public sealed class TemporaryNonsenseTests
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance, Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private sealed record Twist(string Name, object Value, Action<Frame> Set);

    private static object[] Odd(Type type)
    {
        if (type == typeof(float)) return [0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e9f, -1e9f, 1e30f, 1e-30f, 0.5f, 1f];
        if (type == typeof(double)) return [0d, -1d, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e9, -1e9, 1e30, 0.5];
        if (type == typeof(int)) return [0, -1, int.MaxValue, int.MinValue, 1000, 100_000, 127, 128];
        if (type == typeof(long)) return [0L, -1L, long.MaxValue, long.MinValue];
        if (type == typeof(byte)) return [(byte)0, (byte)255, (byte)8];
        if (type == typeof(sbyte)) return [(sbyte)0, sbyte.MaxValue, sbyte.MinValue, (sbyte)-1];
        if (type == typeof(char)) return ['\0', '?', '\uffff'];
        if (type == typeof(bool)) return [true, false];
        if (type.IsEnum) return Enum.GetUnderlyingType(type) == typeof(byte) ? [Enum.ToObject(type, (byte)0), Enum.ToObject(type, (byte)255), Enum.ToObject(type, (byte)17)] : [Enum.ToObject(type, 0), Enum.ToObject(type, -1), Enum.ToObject(type, 12345)];
        return [];
    }

    private static IEnumerable<Twist> All()
    {
        string[] ours = ["SessionId", "Clock", "Tick", "Sim", "CarCount", "ReportCount"];
        foreach (var field in typeof(Frame).GetFields(Public).Where(field => !ours.Contains(field.Name) && !field.IsInitOnly))
            foreach (var value in Odd(field.FieldType)) yield return new($"Frame.{field.Name}", value, frame => field.SetValue(frame, value));
        foreach (var field in typeof(PlayerSample).GetFields(Public))
        {
            if (field.FieldType == typeof(float[]))
                foreach (var value in Odd(typeof(float)).Cast<float>()) yield return new($"Player.{field.Name}[]", value, frame => Array.Fill((float[])field.GetValue(frame.Player)!, value));
            foreach (var value in Odd(field.FieldType)) yield return new($"Player.{field.Name}", value, frame => field.SetValue(frame.Player, value));
        }
        foreach (var field in typeof(WeatherSample).GetFields(Public))
            foreach (var value in Odd(field.FieldType)) yield return new($"Weather.{field.Name}", value, frame =>
            {
                object box = frame.Weather;
                field.SetValue(box, value);
                frame.Weather = (WeatherSample)box;
            });
        foreach (var field in typeof(CarSample).GetFields(Public))
            foreach (var value in Odd(field.FieldType))
                foreach (var who in new[] { "me", "next", "all" }) yield return new($"Car({who}).{field.Name}", value, frame =>
                {
                    for (var car = 0; car < frame.CarCount && car < Frame.MaxCars; car++)
                    {
                        if (who == "me" ? car != frame.PlayerIndex : who == "next" && car != (frame.PlayerIndex + 1) % Math.Max(1, frame.CarCount)) continue;
                        object box = frame.Cars[car];
                        field.SetValue(box, value);
                        frame.Cars[car] = (CarSample)box;
                    }
                });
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
            foreach (var (twist, number) in All().Select((twist, number) => (twist, number)).Where(one => one.number % parts == part).Prepend((new Twist("nothing", "", _ => { }), -1)))
            {
                now = $"{sim} {twist.Name}={twist.Value}";
                last.Clear();
                var (simulator, frame, race) = (new RaceSimulator(script), new Frame(), new RaceState(new KeptKnowledge()));
                var (line, settings) = (new StageLine(), new AppSettings());
                var director = new Director(line, new StageDesk(), () => settings);
                var overlays = AllOverlays.Create();
                var (longest, when, total) = (0.0, "", 0.0);
                try
                {
                    simulator.RunUntil(210, 0.1, frame, shown =>
                    {
                        if (shown.SessionTime is > 125 and < 165) twist.Set(shown);
                        var watch = Stopwatch.StartNew();
                        race.Update(shown, simulator.Info);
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
        File.WriteAllLines(Environment.GetEnvironmentVariable("REPORT")! + part, lines);
    }
}
