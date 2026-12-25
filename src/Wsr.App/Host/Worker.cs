using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// The background thread, on the slow, economical cores where there are some. It waits until a core is free and takes none away from the game. But
/// its priority is no lower than that of others: while .NET cleans up memory everything of ours stands still, also the thread that Windows asks about
/// every key, and beside a game that takes every core a low priority gets no turn. Then all of them stood still for up to four seconds.
/// </summary>
internal sealed unsafe class Worker : IWorker, IDisposable
{
    /// <summary>A job that hangs, for example on a network that is gone, must not keep the app for ever.</summary>
    private static readonly TimeSpan LongestEnd = TimeSpan.FromSeconds(10);
    private readonly ConcurrentQueue<Action> _jobs = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop, _hurries;
    /// <summary>All jobs together. While one runs, the moment when it began is taken off: then it is below zero.</summary>
    private long _busy;

    public Worker()
    {
        _thread = new Thread(Work) { Name = "worker", IsBackground = true };
        _thread.Start();
    }

    /// <summary>How long jobs have taken so far, the running one included, waiting for the processor included too. Any thread.</summary>
    public TimeSpan Busy
    {
        get
        {
            var busy = Volatile.Read(ref _busy);
            return Stopwatch.GetElapsedTime(0, busy < 0 ? busy + Stopwatch.GetTimestamp() : busy);
        }
    }

    public bool IsBusyNow => Volatile.Read(ref _busy) < 0;

    public void Run(Action job)
    {
        if (_stop) return;
        _jobs.Enqueue(job);
        _wake.Set();
    }

    public void Hurry(bool on) => _hurries = on;

    private void Work()
    {
        Kernel32.SetThreadPriorityBoost(Kernel32.GetCurrentThread(), never: 1);
        var saves = false;
        do
        {
            _wake.WaitOne();
            while (_jobs.TryDequeue(out var job))
            {
                if (saves == _hurries) SaveEnergy(saves = !_hurries);
                Volatile.Write(ref _busy, _busy - Stopwatch.GetTimestamp());
                try
                {
                    job();
                }
                catch (Exception error)
                {
                    Log.Error("background work", error);
                }
                Volatile.Write(ref _busy, _busy + Stopwatch.GetTimestamp());
            }
        }
        while (!_stop);
    }

    private static void SaveEnergy(bool on)
    {
        const int powerThrottling = 3;
        const uint executionSpeed = 1;
        var wish = stackalloc uint[] { 1, executionSpeed, on ? executionSpeed : 0 };
        Kernel32.SetThreadInformation(Kernel32.GetCurrentThread(), powerThrottling, wish, 3 * sizeof(uint));
    }

    /// <summary>Finishes what is waiting: the last jobs hold what the whole session has taught. Now somebody waits for them.</summary>
    public void Dispose()
    {
        Hurry(true);
        _stop = true;
        _wake.Set();
        if (_thread.Join(LongestEnd)) _wake.Dispose();
    }
}
