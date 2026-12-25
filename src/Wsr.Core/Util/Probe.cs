using System.Diagnostics;
using System.Text;

namespace Wsr.Core.Util;

/// <summary>Only in the laboratory of the performance audit.</summary>
public static class Probe
{
    private const int Most = 400;
    private static readonly string[] Names = new string[Most];
    private static readonly long[] Total = new long[Most], Worst = new long[Most], Count = new long[Most], Bytes = new long[Most], Over = new long[Most];
    private static readonly Dictionary<string, int> Ids = [];
    private static readonly (int Id, long Ticks, long Bytes)[] Now = new (int, long, long)[4000];
    private static readonly long[] Steps = new long[12];
    private static readonly double[] Edges = [0.05, 0.1, 0.25, 0.5, 1, 2, 4, 8, 16, 50, 200, 1e9];
    private static readonly StringBuilder Slow = new(1 << 20);
    private static int _used, _now, _slow;
    private static long _began, _start, _beganBytes, _stepBytes, _framesWithGarbage, _steps, _worst;
    private static int _gcs;
    private static TimeSpan _pause;
    public static string File = "";
    public static double Threshold = 1.0;
    public static bool HasFrame;
    private static ulong _cycles;

    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern int QueryThreadCycleTime(nint thread, out ulong cycles);
    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern nint GetCurrentThread();
    private static ulong Cycles() => OperatingSystem.IsWindows() && QueryThreadCycleTime(GetCurrentThread(), out var cycles) != 0 ? cycles : 0;

    public static int Id(string name)
    {
        if (Ids.TryGetValue(name, out var id)) return id;
        Names[_used] = name;
        return Ids[name] = _used++;
    }

    private static readonly Dictionary<(string, string), int> Pairs = [];

    public static int Id(string kind, string name) => Pairs.TryGetValue((kind, name), out var id) ? id : Pairs[(kind, name)] = Id($"{kind} {name}");

    private static readonly Dictionary<(string, string), long> Sums = [];
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Times, long Bytes, long Ticks, long Worst)> Others = new();

    /// <summary>Work of other threads.</summary>
    public static void Other(string name, (long Ticks, long Bytes) since)
    {
        var (ticks, bytes) = (Clock() - since.Ticks, GC.GetAllocatedBytesForCurrentThread() - since.Bytes);
        Others.AddOrUpdate(name, (1, bytes, ticks, ticks), (_, known) => (known.Times + 1, known.Bytes + bytes, known.Ticks + ticks, Math.Max(known.Worst, ticks)));
    }

    public static void Sum(string kind, string name, long amount) => Sums[(kind, name)] = Sums.GetValueOrDefault((kind, name)) + amount;

    private static readonly bool ByCpu = OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("PROBE_CPU") == "1";
    [System.Runtime.InteropServices.DllImport("libc")] private static extern int clock_gettime(int clock, out Moment time);
    private struct Moment { public long Seconds, Nanoseconds; }
    private static long Clock()
    {
        if (!ByCpu) return Stopwatch.GetTimestamp();
        clock_gettime(3, out var time);
        return (time.Seconds * 1_000_000_000) + time.Nanoseconds;
    }

    public static (long Ticks, long Bytes) Begin() => (Clock(), GC.GetAllocatedBytesForCurrentThread());

    public static void End(int id, (long Ticks, long Bytes) since)
    {
        var ticks = Clock() - since.Ticks;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - since.Bytes;
        Total[id] += ticks;
        Count[id]++;
        Bytes[id] += bytes;
        if (bytes > 0) Over[id]++;
        if (ticks > Worst[id]) Worst[id] = ticks;
        if (_now < Now.Length) Now[_now++] = (id, ticks, bytes);
    }

    public static void StepBegins()
    {
        _now = 0;
        HasFrame = false;
        _gcs = GC.CollectionCount(0);
        _pause = GC.GetTotalPauseDuration();
        _beganBytes = GC.GetAllocatedBytesForCurrentThread();
        _cycles = Cycles();
        _began = Clock();
        if (_start == 0) _start = _began;
    }

    public static void StepEnds()
    {
        var ticks = Clock() - _began;
        var ms = ticks * 1000.0 / Stopwatch.Frequency;
        var cycles = Cycles() - _cycles;
        _steps++;
        if (ticks > _worst) _worst = ticks;
        var edge = 0;
        while (ms > Edges[edge]) edge++;
        Steps[edge]++;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - _beganBytes;
        _stepBytes += bytes;
        if (bytes > 0) _framesWithGarbage++;
        if (ms < Threshold || _slow >= 3000) return;
        _slow++;
        Slow.Append($"{(_began - _start) / (double)Stopwatch.Frequency,8:F2}s {ms,7:F2} ms, {cycles / 1e6,6:F2} Mcycles, {bytes} bytes, {GC.CollectionCount(0) - _gcs} gcs {(GC.GetTotalPauseDuration() - _pause).TotalMilliseconds:F2} ms:");
        Array.Sort(Now, 0, _now, Comparer<(int Id, long Ticks, long Bytes)>.Create((a, b) => b.Ticks.CompareTo(a.Ticks)));
        for (var i = 0; i < Math.Min(7, _now); i++) Slow.Append($" {Names[Now[i].Id]} {Now[i].Ticks * 1000.0 / Stopwatch.Frequency:F2}{(Now[i].Bytes > 0 ? $" ({Now[i].Bytes} B)" : "")};");
        Slow.Append('\n');
    }

    /// <summary>On the race thread, or when it has ended.</summary>
    public static void Report(bool clear = false)
    {
        if (File.Length == 0) return;
        var seconds = (Clock() - _start) / (double)Stopwatch.Frequency;
        var text = new StringBuilder();
        text.Append($"==== {seconds:F0} s, {_steps} steps, worst {_worst * 1000.0 / Stopwatch.Frequency:F2} ms, {_stepBytes / 1024.0 / seconds:F2} KB/s garbage on this thread, {_framesWithGarbage} steps with garbage, gc0 {GC.CollectionCount(0)} gc1 {GC.CollectionCount(1)} gc2 {GC.CollectionCount(2)} pause {GC.GetTotalPauseDuration().TotalMilliseconds:F1} ms, heap {GC.GetTotalMemory(false) / 1048576.0:F1} MB, allocated by all {GC.GetTotalAllocatedBytes() / 1048576.0:F1} MB\n");
        text.Append("steps up to ms: ");
        for (var i = 0; i < Steps.Length; i++) text.Append($"{Edges[i]:G3}: {Steps[i]}  ");
        text.Append('\n');
        foreach (var id in Enumerable.Range(0, _used).OrderByDescending(i => Total[i]))
            if (Count[id] > 0) text.Append($"{Names[id],-34} {Total[id] * 1000.0 / Stopwatch.Frequency / seconds,8:F3} ms/s  {Total[id] * 1e6 / Stopwatch.Frequency / Count[id],8:F1} us each  worst {Worst[id] * 1000.0 / Stopwatch.Frequency,8:F2} ms  {Count[id] / seconds,7:F1}/s  {Bytes[id] / seconds,9:F0} B/s in {Over[id]}\n");
        foreach (var ((kind, name), sum) in Sums.OrderByDescending(p => p.Value)) text.Append($"{kind} {name,-14} {sum / seconds,10:F0}/s\n");
        Sums.Clear();
        foreach (var (name, (times, bytes, spent, worst)) in Others.OrderByDescending(p => p.Value.Bytes)) text.Append($"other {name,-60} {times,6} times  {bytes / 1024.0 / seconds,8:F2} KB/s  {spent * 1000.0 / Stopwatch.Frequency / seconds,8:F3} ms/s  worst {worst * 1000.0 / Stopwatch.Frequency,8:F2} ms\n");
        Others.Clear();
        text.Append(Slow);
        Slow.Clear();
        System.IO.File.AppendAllText(File, text.ToString());
        if (!clear) return;
        Array.Clear(Total); Array.Clear(Worst); Array.Clear(Count); Array.Clear(Bytes); Array.Clear(Over); Array.Clear(Steps);
        (_start, _worst, _steps, _stepBytes, _framesWithGarbage, _slow) = (0, 0, 0, 0, 0, 0);
    }
}
