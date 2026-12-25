using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>What the app itself uses, measured once per second with the two cheapest calls Windows has, and what follows from the driver's limits.</summary>
internal sealed class Usage
{
    private readonly Slowdown _slowdown = new();
    private TimeSpan _lastCpu = Environment.CpuUsage.TotalTime;
    private long _lastTime = Stopwatch.GetTimestamp();
    private int _seconds, _lastCleaning = -60;

    /// <summary>Share of the whole processor over the last ten seconds, the same way the Task Manager counts.</summary>
    public float CpuPercent => _slowdown.Percent;
    /// <summary>Private memory in use, the number the Task Manager shows. An older Windows 10 only says what is reserved, which is a little more.</summary>
    public float MemoryMb { get; private set; }
    /// <summary>See <see cref="OverlayHost.Slower"/>.</summary>
    public int Slower => _slowdown.Times;

    /// <param name="catchesUp">See <see cref="RaceLoop.CatchesUp"/>.</param>
    /// <param name="drives">He is on the track.</param>
    public unsafe void Measure(LimitSettings limits, bool catchesUp, bool drives)
    {
        var cpu = Environment.CpuUsage.TotalTime;
        var time = Stopwatch.GetTimestamp();
        var wall = Stopwatch.GetElapsedTime(_lastTime, time).TotalMilliseconds;
        _slowdown.Take((float)((cpu - _lastCpu).TotalMilliseconds / Math.Max(1, wall) / Environment.ProcessorCount * 100), limits.MaxCpuPercent, mayGrow: !catchesUp);
        (_lastCpu, _lastTime) = (cpu, time);
        var memory = new ProcessMemory { Size = (uint)sizeof(ProcessMemory) };
        if (Kernel32.GetProcessMemoryInfo(Kernel32.GetCurrentProcess(), ref memory, memory.Size)) MemoryMb = (memory.PrivateWorkingSet > 0 ? memory.PrivateWorkingSet : memory.PrivateUsage) / 1048576f;
        // Everything here stands still meanwhile, also the thread that passes on keys and mouse. On the track that waits, unless it is far too much.
        KeepMemoryBelow(drives ? limits.MaxMemoryMb * 2 : limits.MaxMemoryMb);
    }

    /// <summary>Gives back what is no longer used, at most once per minute.</summary>
    private void KeepMemoryBelow(int limitMb)
    {
        _seconds++;
        if (MemoryMb <= limitMb || _seconds - _lastCleaning < 60) return;
        _lastCleaning = _seconds;
        Log.Warn($"memory {MemoryMb:F0} MB is above the limit of {limitMb} MB");
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
