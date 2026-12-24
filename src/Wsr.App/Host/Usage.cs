using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>What the app itself uses, measured once per second with the two cheapest calls Windows has.</summary>
internal sealed class Usage
{
    private const int Window = 10;
    private readonly double[] _recent = new double[Window];
    private TimeSpan _lastCpu = Environment.CpuUsage.TotalTime;
    private long _lastTime = Stopwatch.GetTimestamp();
    private int _count, _slower = 1, _calm, _lastCleaning = -60;

    /// <summary>Share of the whole processor over the last ten seconds, the same way the Task Manager counts.</summary>
    public float CpuPercent { get; private set; }
    /// <summary>Private memory in use, the number the Task Manager shows.</summary>
    public float MemoryMb { get; private set; }

    public unsafe void Measure()
    {
        var cpu = Environment.CpuUsage.TotalTime;
        var time = Stopwatch.GetTimestamp();
        var wall = Stopwatch.GetElapsedTime(_lastTime, time).TotalMilliseconds;
        _recent[_count++ % Window] = (cpu - _lastCpu).TotalMilliseconds / Math.Max(1, wall) / Environment.ProcessorCount * 100;
        (_lastCpu, _lastTime) = (cpu, time);
        var sum = 0.0;
        var seen = Math.Min(_count, Window);
        for (var i = 0; i < seen; i++) sum += _recent[i];
        CpuPercent = (float)(sum / seen);
        var memory = new ProcessMemory { Size = (uint)sizeof(ProcessMemory) };
        if (Kernel32.GetProcessMemoryInfo(Kernel32.GetCurrentProcess(), ref memory, memory.Size)) MemoryMb = memory.PrivateWorkingSet / 1048576f;
    }

    /// <summary>Gives back what is no longer used when the driver's memory limit is broken, at most once per minute.</summary>
    public void KeepMemoryBelow(int limitMb)
    {
        if (MemoryMb <= limitMb || _count - _lastCleaning < 60) return;
        _lastCleaning = _count;
        Log.Warn($"memory {MemoryMb:F0} MB is above the limit of {limitMb} MB");
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>1 = full speed. Goes up one step at once when the processor limit is broken, and down again after a calm minute.</summary>
    public int SlowdownFor(LimitSettings limits)
    {
        var over = CpuPercent > limits.MaxCpuPercent;
        if (over && _count % Window == 0) (_slower, _calm) = (Math.Min(8, _slower * 2), 0);
        else if (CpuPercent < limits.MaxCpuPercent * 0.6f && ++_calm > 60) (_slower, _calm) = (Math.Max(1, _slower / 2), 0);
        return _slower;
    }
}
