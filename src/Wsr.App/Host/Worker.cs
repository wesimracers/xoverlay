using System.Collections.Concurrent;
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

    public Worker()
    {
        _thread = new Thread(Work) { Name = "worker", IsBackground = true, Priority = ThreadPriority.Lowest };
        _thread.Start();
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
                try
                {
                    job();
                }
                catch (Exception error)
                {
                    Log.Error("background work", error);
                }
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
