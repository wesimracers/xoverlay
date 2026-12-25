using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>What the app itself uses, measured once per second with the two cheapest calls Windows has.</summary>
/// <param name="helper">Processor time and memory of a helper program of ours, zero while there is none.</param>
internal sealed class Usage(Func<(TimeSpan Processor, float Memory)> helper)
{
    private const int Window = 10;
    private readonly double[] _recent = new double[Window], _helped = new double[Window];
    private TimeSpan _lastCpu = Environment.CpuUsage.TotalTime, _lastHelper;
    private long _lastTime = Stopwatch.GetTimestamp();
    private int _count, _slower = 1, _calm, _lastCleaning = -60;
    /// <summary>Without the helper: only this part gets less when we do less.</summary>
    private float _ownCpu, _ownMemory;

    /// <summary>Share of the whole processor over the last ten seconds, the same way the Task Manager counts. The helper is in it.</summary>
    public float CpuPercent { get; private set; }
    /// <summary>Private memory in use, the number the Task Manager shows, and the part of it that the helper has.</summary>
    public float MemoryMb => _ownMemory + HelperMb;
    public float HelperMb { get; private set; }

    public void Measure()
    {
        var (cpu, time, (helped, memory)) = (Environment.CpuUsage.TotalTime, Stopwatch.GetTimestamp(), helper());
        var whole = Math.Max(1, Stopwatch.GetElapsedTime(_lastTime, time).TotalMilliseconds) * Environment.ProcessorCount / 100;
        _recent[_count % Window] = (cpu - _lastCpu).TotalMilliseconds / whole;
        // A new one begins at zero again.
        _helped[_count++ % Window] = Math.Max(0, (helped - (helped < _lastHelper ? TimeSpan.Zero : _lastHelper)).TotalMilliseconds) / whole;
        (_lastCpu, _lastTime, _lastHelper) = (cpu, time, helped);
        // Until ten seconds are full, the rest of them is still empty.
        _ownCpu = (float)(_recent.Sum() / Math.Min(_count, Window));
        CpuPercent = _ownCpu + (float)(_helped.Sum() / Math.Min(_count, Window));
        (_ownMemory, HelperMb) = (MemoryOf(Kernel32.GetCurrentProcess()), memory);
    }

    /// <summary>In MB.</summary>
    public static unsafe float MemoryOf(nint process)
    {
        var memory = new ProcessMemory { Size = (uint)sizeof(ProcessMemory) };
        return Kernel32.GetProcessMemoryInfo(process, ref memory, memory.Size) ? memory.PrivateWorkingSet / 1048576f : 0;
    }

    /// <summary>Gives back what is no longer used when the driver's memory limit is broken, at most once per minute.</summary>
    public void KeepMemoryBelow(int limitMb)
    {
        if (_ownMemory <= limitMb || _count - _lastCleaning < 60) return;
        _lastCleaning = _count;
        Log.Warn($"memory {_ownMemory:F0} MB is above the limit of {limitMb} MB");
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>1 = full speed. Goes up one step at once when the processor limit is broken, and down again after a calm minute.</summary>
    public int SlowdownFor(LimitSettings limits)
    {
        var over = _ownCpu > limits.MaxCpuPercent;
        if (over && _count % Window == 0) (_slower, _calm) = (Math.Min(8, _slower * 2), 0);
        else if (_ownCpu < limits.MaxCpuPercent * 0.6f && ++_calm > 60) (_slower, _calm) = (Math.Max(1, _slower / 2), 0);
        return _slower;
    }
}
