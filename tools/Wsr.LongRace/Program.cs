using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;

string Option(string name, string usual) => args.FirstOrDefault(arg => arg.StartsWith(name + "="))?[(name.Length + 1)..] ?? usual;
var (hours, cars, hertz) = (double.Parse(Option("hours", "24")), int.Parse(Option("cars", "64")), int.Parse(Option("hz", "60")));
var sim = Option("sim", "iracing") switch { "lmu" => Sim.LeMansUltimate, "rf2" => Sim.RFactor2, _ => Sim.IRacing };
var folder = Option("folder", Path.Combine(Path.GetTempPath(), $"wsr-long-{Guid.NewGuid():N}"));
Log.Failed += error => Console.WriteLine("ERROR " + error);
var script = DemoScript.Busy with { Sim = sim, Seed = 5, RaceSeconds = (float)(hours * 3600), Field = [(DemoScript.Gtp, cars / 4), (DemoScript.Lmp2, cars / 4), (DemoScript.Gt3, cars - (cars / 4 * 2))], Player = cars / 8 };
var simulator = new RaceSimulator(script);
var worker = new OtherThread();
using var memory = new RaceMemory(folder, worker);
memory.Apply(new AppSettings());
var race = new RaceState(memory.Recorder.Listen(memory.Knowledge), worker);
var overlays = AllOverlays.Create();
var context = new OverlayContext(race);
var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
var lists = overlays.Select(_ => new DisplayList()).ToArray();
var frame = new Frame();
var (times, slow) = (new List<double>(1 << 22), new List<(double At, double Ms, string What)>());
var (nextHour, frames, allocated, drawing) = (3600.0, 0L, 0L, 0.0);
var (gen0, gen1, gen2, pause, wall) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration(), Stopwatch.StartNew());
Console.WriteLine($"{sim}, {cars} cars, {hours} h, {hertz} Hz");
Console.WriteLine("hour;us middle;us 99.9%;ms most;bytes/frame;heap MB;private MB;gen0;gen1;gen2;pauses ms;draw us;recording MB;entry KB;laps;worker s;wall min");
while (simulator.Time < (hours * 3600) + 400)
{
    simulator.Step(1.0 / hertz, frame);
    var before = GC.GetAllocatedBytesForCurrentThread();
    var began = Stopwatch.GetTimestamp();
    memory.Before(race, frame, simulator.Info);
    var middle = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    race.Update(frame, simulator.Info);
    var updated = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    memory.After(race);
    var took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    allocated += GC.GetAllocatedBytesForCurrentThread() - before;
    times.Add(took);
    frames++;
    if (took > 8) slow.Add((simulator.Time, took, $"recorder {middle:F1}, race state {updated - middle:F1}, memory {took - updated:F1}"));
    // Every overlay once a second.
    if (frames % hertz == 0 && race.Live)
    {
        began = Stopwatch.GetTimestamp();
        for (var i = 0; i < overlays.Count; i++)
        {
            var style = new OverlayStyle(overlays[i].Spec, new OverlaySettings(), new LookSettings(), race.Info, fonts, 15);
            var (width, height) = overlays[i].Measure(context, style);
            lists[i].Begin(width, height, style.Background);
            overlays[i].Compose(context, style, lists[i]);
        }
        drawing += Stopwatch.GetElapsedTime(began).TotalMicroseconds;
    }
    if (simulator.Time < nextHour) continue;
    nextHour += 3600;
    Report();
}
race.End();
worker.Finish();
Report();
foreach (var (at, ms, what) in slow.OrderByDescending(one => one.Ms).Take(40)) Console.WriteLine($"  {at / 3600:F2} h: {ms:F1} ms ({what})");
Console.WriteLine($"{slow.Count} steps above 8 ms");
foreach (var (name, most) in worker.Most.OrderByDescending(one => one.Value).Take(10)) Console.WriteLine($"  worker: {most:F0} ms {name}");

void Report()
{
    times.Sort();
    var heap = GC.GetTotalMemory(false) / 1048576.0;
    using var me = Process.GetCurrentProcess();
    var record = Directory.Exists(memory.Recorder.Folder) ? Directory.GetFiles(memory.Recorder.Folder).Sum(file => new FileInfo(file).Length) / 1048576.0 : 0;
    var history = Path.Combine(folder, "history");
    var entry = Directory.Exists(history) ? Directory.GetFiles(history).Sum(file => new FileInfo(file).Length) / 1024.0 : 0;
    Console.WriteLine($"{simulator.Time / 3600:F1};{times[times.Count / 2] * 1000:F0};{times[(int)(times.Count * 0.999)] * 1000:F0};{times[^1]:F1};{allocated / (double)times.Count:F0};{heap:F0};{me.PrivateMemorySize64 / 1048576.0:F0};{GC.CollectionCount(0) - gen0};{GC.CollectionCount(1) - gen1};{GC.CollectionCount(2) - gen2};{(GC.GetTotalPauseDuration() - pause).TotalMilliseconds:F0};{drawing / Math.Max(1, times.Count / hertz):F0};{record:F0};{entry:F0};{race.Laps[race.Me].All.Length};{worker.Busy.TotalSeconds:F0};{wall.Elapsed.TotalMinutes:F1}");
    (gen0, gen1, gen2, pause) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());
    times.Clear();
    (allocated, drawing) = (0, 0);
}

internal sealed class OtherThread : IWorker
{
    private readonly BlockingCollection<Action> _jobs = new(64);
    private readonly Thread _thread;

    public OtherThread()
    {
        _thread = new Thread(Work) { IsBackground = true };
        _thread.Start();
    }

    public TimeSpan Busy { get; private set; }
    public Dictionary<string, double> Most { get; } = [];

    public void Run(Action job)
    {
        if (Thread.CurrentThread == _thread) Task.Run(() => _jobs.Add(job));
        else _jobs.Add(job);
    }

    private void Work()
    {
        foreach (var job in _jobs.GetConsumingEnumerable())
        {
            var began = Stopwatch.GetTimestamp();
            try
            {
                job();
            }
            catch (Exception error)
            {
                Console.WriteLine("ERROR " + error);
            }
            var took = Stopwatch.GetElapsedTime(began);
            Busy += took;
            var name = $"{job.Method.DeclaringType?.Name}.{job.Method.Name}";
            Most[name] = Math.Max(Most.GetValueOrDefault(name), took.TotalMilliseconds);
        }
    }

    public void Finish()
    {
        _jobs.CompleteAdding();
        _thread.Join();
    }
}
