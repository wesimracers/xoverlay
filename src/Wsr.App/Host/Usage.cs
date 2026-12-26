using System.Diagnostics;
using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>What the app itself uses, measured once per second with the two cheapest calls Windows has, and what follows from the driver's limits.</summary>
/// <param name="helper">Processor time and memory of a helper program of ours, zero while there is none. It counts as ours.</param>
/// <param name="clip">The same of the helper that films.</param>
// internal sealed class Usage(Func<(TimeSpan Processor, float Memory)> helper)  // 261226-110601 CLA
internal sealed class Usage(Func<(TimeSpan Processor, float Memory)> helper, Func<(TimeSpan Processor, float Memory)>? clip = null)  // 261226-110601 CLA
{
    /// <summary>Beats of the processor per second, the same on all its cores and however fast they run just now.</summary>
    private static readonly double Beat = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null) is int and > 0 and var millions ? millions * 1e6 : 3e9;
    private readonly Slowdown _slowdown = new();
    /// <summary>Percent of the last ten seconds. Not for <see cref="_slowdown"/>: when the overlays do less, the helper does not.</summary>
    private readonly float[] _helped = new float[10];
    private TimeSpan _lastWorked = Worked, _lastHelper;
    private long _lastTime = Stopwatch.GetTimestamp();
    /// <summary>At most one clean-up per minute, the first one when the start is over. And so much must have been used since for one without need.</summary>
    private const int CleanEvery = 60, StartTakes = 30, Leftovers = 16 << 20;
    private int _seconds, _cleanedAt = StartTakes - CleanEvery;
    private long _usedBefore;

    /// <summary>
    /// How long our threads have worked so far, counted in beats. The usual number of Windows comes from a look, 64 times a second, at who works just then.
    /// A game wakes with that same clock and our race thread behind it: done before the next look, it seemed to need nothing at all.
    /// </summary>
    public static TimeSpan Worked => WorkedBy(Kernel32.GetCurrentProcess()) ?? Environment.CpuUsage.TotalTime;

    /// <summary>The same of a helper. Null when Windows does not say it.</summary>
    public static TimeSpan? WorkedBy(nint process) => Kernel32.QueryProcessCycleTime(process, out var beats) != 0 ? TimeSpan.FromSeconds(beats / Beat) : null;

    /// <summary>Share of the whole processor over the last ten seconds.</summary>
    public float CpuPercent => _slowdown.Percent + (_helped.Sum() / _helped.Length);
    /// <summary>Private memory in use, the number the Task Manager shows. An older Windows 10 only says what is reserved, which is a little more.</summary>
    public float MemoryMb { get; private set; }
    /// <summary>The part of it that the helper has.</summary>
    public float HelperMb { get; private set; }
    /// <summary>The part of it that the one that films has.</summary>
    public float ClipMb { get; private set; }
    /// <summary>See <see cref="OverlayHost.Slower"/>.</summary>
    public int Slower => _slowdown.Times;

    /// <param name="catchesUp">See <see cref="RaceLoop.CatchesUp"/>.</param>
    /// <param name="drives">He sits in the car.</param>
    public void Measure(LimitSettings limits, bool catchesUp, bool drives)
    {
        // var (worked, time, (helped, memory)) = (Worked, Stopwatch.GetTimestamp(), helper());  // 261226-110601 CLA
        var (worked, time, (helped, memory), (filmed, film)) = (Worked, Stopwatch.GetTimestamp(), helper(), clip?.Invoke() ?? default);  // 261226-110601 CLA
        helped += filmed;
        var percent = Math.Max(1, Stopwatch.GetElapsedTime(_lastTime, time).TotalMilliseconds) * Environment.ProcessorCount / 100;
        _slowdown.Take((float)((worked - _lastWorked).TotalMilliseconds / percent), limits.MaxCpuPercent, mayGrow: !catchesUp);
        // One that has ended takes its time with it.
        _helped[_seconds % _helped.Length] = (float)(Math.Max(0, (helped - _lastHelper).TotalMilliseconds) / percent);
        (_lastWorked, _lastTime, _lastHelper) = (worked, time, helped);
        // (MemoryMb, HelperMb) = (MemoryOf(Kernel32.GetCurrentProcess()) + memory, memory);  // 261226-110601 CLA
        (MemoryMb, HelperMb, ClipMb) = (MemoryOf(Kernel32.GetCurrentProcess()) + memory + film, memory, film);  // 261226-110601 CLA
        _seconds++;
        if (_seconds - _cleanedAt >= CleanEvery) CleanUp(limits.MaxMemoryMb, drives);
    }

    /// <summary>In MB.</summary>
    public static unsafe float MemoryOf(nint process)
    {
        var memory = new ProcessMemory { Size = (uint)sizeof(ProcessMemory) };
        return Kernel32.GetProcessMemoryInfo(process, ref memory, memory.Size) ? (memory.PrivateWorkingSet > 0 ? memory.PrivateWorkingSet : memory.PrivateUsage) / 1048576f : 0;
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
