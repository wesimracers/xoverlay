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

/// <summary>Only in the laboratory: what every part of the race thread costs, with everything on, frame by frame.</summary>
internal static class PerfReport
{
    private sealed class Later : IWorker
    {
        public readonly Queue<Action> Jobs = new();
        public void Run(Action job) => Jobs.Enqueue(job);
    }

    public static int Run(int cars, double from, double minutes, string sim, string scene, bool engineer, bool overlays, string folder, int rate, double threshold, bool late = false)
    {
        var script = OverlaySheet.Script(scene) with { Sim = Enum.Parse<Sim>(sim, true), RaceSeconds = (float)Math.Max(3600, from + (minutes * 60) + 600) };
        var usual = script.Field.Sum(part => part.Cars);
        if (cars > 0) script = script with { Field = [.. script.Field.Select(part => (part.Class, part.Cars * cars / usual))] };
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        var worker = new Later();
        var memory = new RaceMemory(folder, worker);
        var settings = new AppSettings();
        settings.Engineer.TalkLevel = TalkLevel.Talkative;
        settings.Engineer.WarningAccepted = 1;
        memory.Apply(settings);
        var race = new RaceState(memory.Recorder.Listen(memory.Knowledge), worker);
        var frame = new Frame();
        var simulator = new RaceSimulator(script);
        var (line, pits) = (new StageLine(), new StageDesk { Supported = true });
        var director = new Director(line, pits, () => settings) { CanThink = true };
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var context = new OverlayContext(race);
        var items = AllOverlays.Create().Select(overlay => new Item(overlay)).ToList();
        var dirty = new DirtyRegion();
        long info = -1;
        var jobs = new Dictionary<string, (int Count, double Total, double Worst, long Bytes)>();
        Probe.File = Path.Combine(folder, "probe.txt");
        Probe.Threshold = threshold;
        Log.Failed += error => Console.WriteLine($"FAULT {error}");
        var step = 0L;
        void Frames(double until, double seconds, bool measured)
        {
            while (simulator.Time < until)
            {
                simulator.Step(seconds, frame);
                frame.Clock = simulator.Time;
                if (measured) Probe.StepBegins();
                var probe = Probe.Begin();
                memory.Before(race, frame, simulator.Info);
                Probe.End(Probe.Id("recorder first"), probe);
                race.Update(frame, simulator.Info);
                probe = Probe.Begin();
                memory.After(race);
                Probe.End(Probe.Id("memory after"), probe);
                line.Step(race.Now);
                if (engineer)
                {
                    probe = Probe.Begin();
                    director.Watch(race);
                    Probe.End(Probe.Id("director"), probe);
                }
                if (overlays && measured && ++step % (rate / 30) == 0) Draw(step / (rate / 30));
                if (measured) Probe.StepEnds();
                while (worker.Jobs.TryDequeue(out var job))
                {
                    var name = Origin(job);
                    var (at, bytes) = (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
                    job();
                    var ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                    if (!measured) continue;
                    var known = jobs.GetValueOrDefault(name);
                    jobs[name] = (known.Count + 1, known.Total + ms, Math.Max(known.Worst, ms), known.Bytes + GC.GetAllocatedBytesForCurrentThread() - bytes);
                }
            }
        }
        void Draw(long tick)
        {
            if (race.Info.Version != info)
            {
                info = race.Info.Version;
                foreach (var item in items) item.LayOut(context, fonts, race.Info);
            }
            foreach (var item in items)
            {
                var every = Math.Max(1, 30 / item.Overlay.Spec.Rate);
                if (tick % every != 0 || !item.Overlay.HasData(context)) continue;
                if (item.Overlay.Spec.HoldsWhenBusy && race.Track.Busy && tick - item.Last < 120) continue;
                item.Last = tick;
                var id = item.Overlay.Spec.Id;
                var all = Probe.Begin();
                (item.Now, item.Before) = (item.Before, item.Now);
                item.Now.Begin(item.Width, item.Height, item.Style.Background);
                var probe = Probe.Begin();
                item.Overlay.Compose(context, item.Style, item.Now);
                Probe.End(Probe.Id("compose", id), probe);
                probe = Probe.Begin();
                dirty.Compare(item.Before, item.Now);
                Probe.End(Probe.Id("compare", id), probe);
                probe = Probe.Begin();
                Painter.Paint(item.Surface, item.Now, fonts, dirty.Boxes);
                Probe.End(Probe.Id("paint", id), probe);
                Probe.Sum("pixels", id, dirty.Area);
                Probe.Sum("boxes", id, dirty.Count);
                Probe.Sum("paints", id, dirty.IsEmpty ? 0 : 1);
                Probe.End(Probe.Id("overlay", id), all);
            }
        }
        if (late) simulator.RunUntil(from, 0.1, frame, _ => { });
        else Frames(from, 0.1, measured: false);
        Frames(from + 20, 1.0 / rate, measured: true);        // warm-up
        Probe.Report(clear: true);
        jobs.Clear();
        File.Delete(Probe.File);
        var (gc, heap) = (GC.CollectionCount(0), GC.GetTotalMemory(true));
        Frames(from + 20 + (minutes * 60), 1.0 / rate, measured: true);
        Probe.Report();
        Console.WriteLine(File.ReadAllText(Probe.File));
        Console.WriteLine($"race seconds {minutes * 60:F0}; heap {heap / 1048576.0:F1} -> {GC.GetTotalMemory(true) / 1048576.0:F1} MB");
        Console.WriteLine("--- jobs of the worker");
        foreach (var (name, (count, total, worst, bytes)) in jobs.OrderByDescending(p => p.Value.Total)) Console.WriteLine($"{total / minutes / 60,8:F3} ms/s  {count,6} times  worst {worst,8:F2} ms  {bytes / 1024.0 / minutes / 60,8:F1} KB/s  {name}");
        return 0;
    }

    private static string Origin(Action job)
    {
        var target = job.Target;
        // What InBackground was called with says more than InBackground itself.
        foreach (var field in target?.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) ?? [])
            if (field.GetValue(target) is Delegate { Target: { } inner } work && field.Name == "work") return $"{inner.GetType().FullName}.{work.Method.Name}";
        return $"{target?.GetType().FullName}.{job.Method.Name}";
    }

    private sealed class Item(Overlay overlay)
    {
        public Overlay Overlay { get; } = overlay;
        public DisplayList Now = new(), Before = new();
        public OverlayStyle Style = null!;
        public Surface Surface = new(8, 8);
        public int Width, Height;
        public long Last;

        public void LayOut(OverlayContext context, FontSet fonts, RaceInfo info)
        {
            // On a 4K screen everything has twice the pixels in both directions.
            var pixels = float.Parse(Environment.GetEnvironmentVariable("PERF_PIXELS") ?? "19");
            var settings = new OverlaySettings { On = true, SeeThrough = Environment.GetEnvironmentVariable("PERF_GLASS") == "1" ? true : null };
            if (pixels > 30 && Overlay.Spec.FreeSize is { } free) (settings.Width, settings.Height) = (free.Width * 2, free.Height * 2);
            Style = new OverlayStyle(Overlay.Spec, settings, new LookSettings(), info, fonts, pixels);
            var (width, height) = Overlay.Measure(context, Style);
            if ((width, height) == (Width, Height)) return;
            (Width, Height) = (Math.Max(8, width), Math.Max(4, height));
            Surface.Dispose();
            Surface = new Surface(Width, Height);
        }
    }
}
