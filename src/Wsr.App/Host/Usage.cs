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
    /// <summary>At most one clean-up per minute, the first one when the start is over. And so much must have been used since for one without need.</summary>
    private const int CleanEvery = 60, StartTakes = 30, Leftovers = 16 << 20;
    private int _seconds, _cleanedAt = StartTakes - CleanEvery;
    private long _usedBefore;

    /// <summary>Share of the whole processor over the last ten seconds, the same way the Task Manager counts.</summary>
    public float CpuPercent => _slowdown.Percent;
    /// <summary>Private memory in use, the number the Task Manager shows. An older Windows 10 only says what is reserved, which is a little more.</summary>
    public float MemoryMb { get; private set; }
    /// <summary>See <see cref="OverlayHost.Slower"/>.</summary>
    public int Slower => _slowdown.Times;

    /// <param name="catchesUp">See <see cref="RaceLoop.CatchesUp"/>.</param>
    /// <param name="drives">He sits in the car.</param>
    public unsafe void Measure(LimitSettings limits, bool catchesUp, bool drives)
    {
        var cpu = Environment.CpuUsage.TotalTime;
        var time = Stopwatch.GetTimestamp();
        var wall = Stopwatch.GetElapsedTime(_lastTime, time).TotalMilliseconds;
        _slowdown.Take((float)((cpu - _lastCpu).TotalMilliseconds / Math.Max(1, wall) / Environment.ProcessorCount * 100), limits.MaxCpuPercent, mayGrow: !catchesUp);
        (_lastCpu, _lastTime) = (cpu, time);
        var memory = new ProcessMemory { Size = (uint)sizeof(ProcessMemory) };
        if (Kernel32.GetProcessMemoryInfo(Kernel32.GetCurrentProcess(), ref memory, memory.Size)) MemoryMb = (memory.PrivateWorkingSet > 0 ? memory.PrivateWorkingSet : memory.PrivateUsage) / 1048576f;
        _seconds++;
        if (_seconds - _cleanedAt >= CleanEvery) CleanUp(limits.MaxMemoryMb, drives);
    }

    /// <summary>
    /// Gives back to Windows what is no longer used: when the driver's limit is broken, and after the start, the window or a session have left
    /// a lot behind. Everything here stands still for some ten milliseconds, also the thread that passes on keys and mouse, so in the car
    /// it waits, unless it is far too much.
    /// </summary>
    private void CleanUp(int limitMb, bool drives)
    {
        var (used, isTooMuch) = (GC.GetTotalAllocatedBytes(), MemoryMb > (drives ? limitMb * 2 : limitMb));
        if (!isTooMuch && (drives || used - _usedBefore < Leftovers)) return;
        if (isTooMuch) Log.Warn($"memory {MemoryMb:F0} MB is above the limit of {limitMb} MB");
        (_cleanedAt, _usedBefore) = (_seconds, used);
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
