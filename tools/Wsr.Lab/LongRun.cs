using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests;

namespace Wsr.Lab;

/// <summary>Does the memory grow over the hours of a long race, or over the sessions of an evening?</summary>
internal static class LongRun
{
    public static int Run(int cars, double hours, int sessions, int rate, string sim)
    {
        var script = DemoScript.Busy with { Sim = Enum.Parse<Sim>(sim, true), RaceSeconds = (float)(hours * 3600) };
        var usual = script.Field.Sum(part => part.Cars);
        if (cars > 0) script = script with { Field = [.. script.Field.Select(part => (part.Class, part.Cars * cars / usual))] };
        var folder = Path.Combine(Path.GetTempPath(), "wsr-long");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        var memory = new RaceMemory(folder, RunAtOnce.Instance);
        var settings = new AppSettings();
        (settings.Engineer.TalkLevel, settings.Engineer.WarningAccepted) = (TalkLevel.Talkative, 1);
        memory.Apply(settings);
        var race = new RaceState(memory.Recorder.Listen(memory.Knowledge));
        var frame = new Frame();
        var (line, pits) = (new StageLine(), new StageDesk { Supported = true });
        var director = new Director(line, pits, () => settings) { CanThink = true };
        memory.Calls = () => director.Calls.ForReview();
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var context = new OverlayContext(race);
        var items = AllOverlays.Create().Select(overlay => (Overlay: overlay, List: new DisplayList())).ToList();
        Log.Failed += error => Console.WriteLine($"FAULT {error.GetType().Name}: {error.Message}");
        var clock = 0.0;
        for (var session = 1; session <= sessions; session++)
        {
            var simulator = new RaceSimulator(script with { Seed = 23 + session });
            var info = simulator.Info;
            var next = 3600.0;
            var watch = Stopwatch.StartNew();
            while (simulator.Time < script.Formation + script.RaceSeconds + 120)
            {
                simulator.Step(1.0 / rate, frame);
                clock += 1.0 / rate;
                frame.Clock = clock;
                frame.SessionId = 1000 + session;
                info = simulator.Info with { SessionId = 1000 + session };
                if (!ReferenceEquals(simulator.Info, _last)) (_last, _with) = (simulator.Info, info);
                memory.Before(race, frame, _with);
                race.Update(frame, _with);
                memory.After(race);
                line.Step(race.Now);
                director.Watch(race);
                if ((long)(clock * rate) % rate == 0)
                    foreach (var (overlay, list) in items)
                    {
                        var style = new OverlayStyle(overlay.Spec, _on, settings.Look, race.Info, fonts, 19);
                        var (width, height) = overlay.Measure(context, style);
                        list.Begin(Math.Max(8, width), Math.Max(4, height), style.Background);
                        if (overlay.HasData(context)) overlay.Compose(context, style, list);
                    }
                line.Heard.Clear();
                line.Prepared.Clear();
                if (simulator.Time < next) continue;
                Console.WriteLine($"session {session}, hour {next / 3600:F0}: {GC.GetTotalMemory(true) / 1048576.0:F2} MB, {watch.Elapsed.TotalSeconds:F0} s, lap {(race.Me >= 0 ? race.Frame.PlayerCar.LapsCompleted : -1)}");
                next += 3600;
            }
            Console.WriteLine($"after session {session}: {GC.GetTotalMemory(true) / 1048576.0:F2} MB, {watch.Elapsed.TotalSeconds:F0} s");
        }
        return 0;
    }

    private static readonly OverlaySettings _on = new() { On = true };
    private static RaceInfo? _last;
    private static RaceInfo _with = RaceInfo.Empty;
}
