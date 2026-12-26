using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.Core.Games;

namespace Wsr.App.Games;

/// <summary>
/// Shared memory of LMU and of rFactor 2's plugin. Neither has an alarm for new data that we could use: LMU's own one is always
/// on. So this brings an alarm clock, 60 times a second. Windows' ordinary waiting would come round only 32 to 64 times, and
/// not evenly.
/// </summary>
internal sealed partial class LmuMemory(string name) : IGameMemory
{
    private const uint HighResolution = 2, AllAccess = 0x1F0003;
    private const double Rate = 60;
    private readonly SharedMemory _memory = new(name);
    private nint _alarm;
    private long _next;

    public bool IsOpen => _memory.IsOpen;

    public ReadOnlySpan<byte> Bytes => _memory.Bytes;

    /// <summary>Asking for the alarm sets it for the next turn, so it only ticks while somebody waits. 0 on a Windows 10 from before 2018.</summary>
    public nint NewsEvent
    {
        get
        {
            if (IsOpen && _alarm == 0) _alarm = CreateWaitableTimer(0, 0, HighResolution, AllAccess);
            if (_alarm == 0) return 0;
            var now = Stopwatch.GetTimestamp();
            // The loop also wakes for other reasons and asks again each time: an alarm that is still to come stays where it is.
            if (_next <= now) _next = Math.Max(_next + (long)(Stopwatch.Frequency / Rate), now + (Stopwatch.Frequency / 1000));
            // Negative = from now on, in steps of 100 nanoseconds.
            var due = -(_next - now) * 10_000_000 / Stopwatch.Frequency;
            return SetWaitableTimer(_alarm, in due, 0, 0, 0, 0) != 0 ? _alarm : 0;
        }
    }

    public bool TryOpen() => _memory.TryOpen();

    public void Close()
    {
        _memory.Close();
        if (_alarm != 0) CloseHandle(_alarm);
        _alarm = 0;
    }

    public void Dispose() => Close();

    [LibraryImport("kernel32", EntryPoint = "CreateWaitableTimerExW")]
    private static partial nint CreateWaitableTimer(nint security, nint name, uint flags, uint access);

    [LibraryImport("kernel32")]
    private static partial int SetWaitableTimer(nint timer, in long due, int period, nint routine, nint argument, int wakesPc);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);
}
