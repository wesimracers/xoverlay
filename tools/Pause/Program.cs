// Throw-away: how long does everything stand still when a thread of low priority cleans up beside a full processor?
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

internal static unsafe class Program
{
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("kernel32")] static extern nint GetCurrentThread();
    [DllImport("kernel32")] static extern int SetThreadInformation(nint thread, int kind, void* data, uint size);

    [DllImport("user32")] static extern uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint ms, uint mask, uint flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint CreateEventW(nint security, int manual, int set, string? name);
    [DllImport("kernel32")] static extern int PulseEvent(nint handle);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint rights);
    [DllImport("kernel32")] static extern int SetWaitableTimer(nint timer, in long due, int period, nint callback, nint state, int resume);

    /// <summary>How often a thread wakes that wants to look at a game sixty times per second, and how late.</summary>
    static int Ticks(string how, string priority, string other, int burners)
    {
        // other: nobody | asks (another program has asked Windows for a millisecond) | events (it sets an event sixty times per second)
        using var helper = other == "nobody" ? null : Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [other == "asks" ? "hold" : "pulse", "14"]) { UseShellExecute = false });
        using var burn = burners > 0 ? Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["burn", burners.ToString(), "14"]) { UseShellExecute = false }) : null;
        Thread.Sleep(1500);
        Thread.CurrentThread.Priority = Enum.Parse<ThreadPriority>(priority);
        var handles = stackalloc nint[1];
        handles[0] = how == "event" ? CreateEventW(0, 1, 0, "Local\\PauseTrial") : how == "timer" ? CreateWaitableTimerExW(0, 0, 2, 0x1F0003) : 0;
        List<double> gaps = [];
        var watch = Stopwatch.StartNew();
        var (last, next) = (0.0, 0.0);
        while (watch.Elapsed.TotalSeconds < 10)
        {
            if (how == "timer")
            {
                next = Math.Max(next + 16.667, watch.Elapsed.TotalMilliseconds);
                SetWaitableTimer(handles[0], -(long)Math.Max(1, (next - watch.Elapsed.TotalMilliseconds) * 1e4), 0, 0, 0, 0);
            }
            MsgWaitForMultipleObjectsEx(how == "wait" ? 0u : 1u, handles, how == "wait" ? 16u : how == "event" ? 20u : 100u, 0x4FF, 4);
            var now = watch.Elapsed.TotalMilliseconds;
            gaps.Add(now - last);
            last = now;
            var x = 1.0;
            for (var i = 0; i < 60000; i++) x = Math.Sqrt(x + i);
        }
        try { helper?.Kill(); burn?.Kill(); } catch (Exception) { }
        Console.WriteLine($"{how,-6} {priority,-12} other program: {other,-7} burners {burners}: {gaps.Count / 10.0,5:F1} times per second, gap {Of(gaps)}, over 25 ms: {gaps.Count(g => g > 25)}, over 50 ms: {gaps.Count(g => g > 50)}");
        return 0;
    }

    [DllImport("kernel32")] static extern int SetThreadPriority(nint thread, int priority);
    [DllImport("kernel32")] static extern int GetThreadPriority(nint thread);
    [DllImport("ntdll")] static extern int NtQueryInformationThread(nint thread, int kind, void* data, uint size, uint* needed);

    /// <summary>What Windows makes of a thread in background mode, and of one that asks for its processor back.</summary>
    static int Background()
    {
        void Say(string when)
        {
            int io = -1, page = -1;
            var basic = stackalloc byte[48];
            NtQueryInformationThread(GetCurrentThread(), 22, &io, 4, null);
            NtQueryInformationThread(GetCurrentThread(), 24, &page, 4, null);
            NtQueryInformationThread(GetCurrentThread(), 0, basic, 48, null);
            Console.WriteLine($"{when,-46} priority {GetThreadPriority(GetCurrentThread())}, now {*(int*)(basic + 40)}, base {*(int*)(basic + 44)}, disk {io}, memory {page}");
        }
        Say("at the start");
        Console.WriteLine(SetThreadPriority(GetCurrentThread(), 0x10000)); Say("background mode");
        Console.WriteLine(SetThreadPriority(GetCurrentThread(), 0)); Say("then normal priority");
        Console.WriteLine(SetThreadPriority(GetCurrentThread(), 1)); Say("then above normal");
        Console.WriteLine(SetThreadPriority(GetCurrentThread(), 0x20000)); Say("background mode over");
        return 0;
    }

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
        if (args[0] == "background") return Background();
        if (args[0] == "ticks") return Ticks(args[1], args[2], args[3], int.Parse(args[4]));
        if (args[0] == "hold") { timeBeginPeriod(1); Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1]))); return 0; }
        if (args[0] == "pulse")
        {
            timeBeginPeriod(1);
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            var news = CreateEventW(0, 1, 0, "Local\\PauseTrial");
            var clock = Stopwatch.StartNew();
            for (var i = 0; clock.Elapsed.TotalSeconds < double.Parse(args[1]); i++)
            {
                while (clock.Elapsed.TotalSeconds * 60 < i) Thread.Sleep(1);
                PulseEvent(news);
            }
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
