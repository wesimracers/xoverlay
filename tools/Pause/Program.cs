// Throw-away: how long does everything stand still when a thread of low priority cleans up beside a full processor?
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

internal static unsafe class Program
{
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("kernel32")] static extern nint GetCurrentThread();
    [DllImport("kernel32")] static extern int SetThreadInformation(nint thread, int kind, void* data, uint size);

    static object? _keep;
    static readonly List<object> Old = [];
    static volatile bool _stop, _busy;
    static long _lastGc;

    static void Eco()
    {
        var wish = stackalloc uint[] { 1, 1, 1 };
        SetThreadInformation(GetCurrentThread(), 3, wish, 12);
    }

    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args[0] == "burn")
        {
            var watchIt = Stopwatch.StartNew();
            var end = double.Parse(args[2]);
            var all = Enumerable.Range(0, int.Parse(args[1])).Select(_ => new Thread(() => { var x = 1.0; while (watchIt.Elapsed.TotalSeconds < end) for (var i = 0; i < 200000; i++) x = Math.Sqrt(x + i); })).ToList();
            all.ForEach(t => t.Start());
            all.ForEach(t => t.Join());
            return 0;
        }
        // pause <mode> <seconds> <burners>
        var (mode, seconds, burners) = (args[0], double.Parse(args[1]), int.Parse(args[2]));
        timeBeginPeriod(1);
        // Something like our heap: some megabytes that stay.
        for (var i = 0; i < 40000; i++) Old.Add(i % 3 == 0 ? new byte[200] : new object[8]);
        GC.Collect();
        using var burn = burners > 0 ? Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["burn", burners.ToString(), (seconds + 5).ToString()]) { UseShellExecute = false }) : null;
        Thread.Sleep(1500);
        var priority = mode.Contains("normal") ? ThreadPriority.Normal : mode.Contains("below") ? ThreadPriority.BelowNormal : ThreadPriority.Lowest;
        var worker = new Thread(() =>
        {
            if (!mode.Contains("noeco")) Eco();
            var random = new Random(1);
            while (!_stop)
            {
                _busy = true;
                // Two to six milliseconds of work with garbage: about a megabyte.
                for (var i = 0; i < 600 && !_stop; i++)
                {
                    var list = new List<string>();
                    for (var j = 0; j < 12; j++) list.Add((random.Next() * j).ToString());
                    _keep = list;
                }
                _busy = false;
                Thread.Sleep(60);
            }
        }) { IsBackground = true, Priority = priority };
        List<double> hookGaps = [], raceGaps = [], pauses = [];
        var hook = new Thread(() =>
        {
            var last = Stopwatch.GetTimestamp();
            while (!_stop)
            {
                Thread.Sleep(1);
                var now = Stopwatch.GetTimestamp();
                var gap = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                if (gap > 4) hookGaps.Add(gap);
                last = now;
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        var (gcs, seen, steps) = (GC.CollectionCount(0), GC.CollectionCount(0), 0);
        var totalPause = GC.GetTotalPauseDuration();
        worker.Start();
        hook.Start();
        var watch = Stopwatch.StartNew();
        var before = GC.GetTotalPauseDuration();
        var allocated = GC.GetTotalAllocatedBytes();
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            var from = Stopwatch.GetTimestamp();
            Thread.Sleep(15);
            raceGaps.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            steps++;
            if (mode.Contains("intime") && !_busy && GC.GetTotalAllocatedBytes() - allocated > (1 << 21))
            {
                GC.Collect(0, GCCollectionMode.Forced, blocking: true);
                allocated = GC.GetTotalAllocatedBytes();
            }
            var count = GC.CollectionCount(0);
            if (count == seen) continue;
            if (!mode.Contains("intime")) allocated = GC.GetTotalAllocatedBytes();
            var pause = GC.GetTotalPauseDuration();
            pauses.Add((pause - before).TotalMilliseconds / (count - seen));
            (before, seen) = (pause, count);
        }
        _stop = true;
        Thread.Sleep(100);
        if (burn is not null) { burn.Kill(); burn.WaitForExit(); }
        Console.WriteLine($"{mode,-22} burners {burners,2}: {seen - gcs,4} clean-ups, together {(GC.GetTotalPauseDuration() - totalPause).TotalMilliseconds,8:F1} ms; each {Of(pauses)}; keys waited {Of(hookGaps)}, over 50 ms: {hookGaps.Count(g => g > 50)}, over 300 ms: {hookGaps.Count(g => g > 300)}; race step late {Of(raceGaps)}; private {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576.0:F1} MB");
        return 0;
    }

    static string Of(List<double> all)
    {
        if (all.Count == 0) return "none";
        var sorted = all.Order().ToArray();
        return $"middle {sorted[sorted.Length / 2]:F2}, 90 % {sorted[sorted.Length * 9 / 10]:F2}, worst {sorted[^1]:F1} ms";
    }
}
