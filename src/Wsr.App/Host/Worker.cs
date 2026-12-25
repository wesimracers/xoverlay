using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// The background thread. Windows runs it only when nobody else needs the processor, on the slow, economical cores where
/// there are some. Handing it a job takes no lock: the race thread would wait for a thread that Windows lets starve.
/// </summary>
internal sealed unsafe class Worker : IWorker, IDisposable
{
    private readonly ConcurrentQueue<Action> _jobs = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;
    /// <summary>All jobs together. While one runs, the moment when it began is taken off: then it is below zero.</summary>
    private long _busy;

    public Worker()
    {
        _thread = new Thread(Work) { Name = "worker", IsBackground = true, Priority = ThreadPriority.Lowest };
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

    public void Run(Action job)
    {
        if (_stop) return;
        _jobs.Enqueue(job);
        _wake.Set();
    }

    private void Work()
    {
        const int powerThrottling = 3;
        const uint executionSpeed = 1;
        var economical = stackalloc uint[] { 1, executionSpeed, executionSpeed };
        Kernel32.SetThreadInformation(Kernel32.GetCurrentThread(), powerThrottling, economical, 3 * sizeof(uint));
        do
        {
            _wake.WaitOne();
            while (_jobs.TryDequeue(out var job))
            {
                Volatile.Write(ref _busy, _busy - Stopwatch.GetTimestamp());
                var probe = Probe.Begin();
                try
                {
                    job();
                }
                catch (Exception error)
                {
                    Log.Error("background work", error);
                }
                Volatile.Write(ref _busy, _busy + Stopwatch.GetTimestamp());
                Probe.Other("worker " + job.Method.Name + " " + (job.Target?.GetType().Name ?? ""), probe);
            }
        }
        while (!_stop);
    }

    /// <summary>Finishes what is waiting, for at most two seconds.</summary>
    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.Join(2000)) _wake.Dispose();
    }
}
