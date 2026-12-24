using System.Collections.Concurrent;
using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>The background thread. Windows runs it only when nobody else needs the processor, on the slow, economical cores where there are some.</summary>
internal sealed unsafe class Worker : IWorker, IDisposable
{
    private readonly BlockingCollection<Action> _jobs = [];
    private readonly Thread _thread;

    public Worker()
    {
        _thread = new Thread(Work) { Name = "worker", IsBackground = true, Priority = ThreadPriority.Lowest };
        _thread.Start();
    }

    public void Run(Action job)
    {
        if (!_jobs.IsAddingCompleted) _jobs.Add(job);
    }

    private void Work()
    {
        const int powerThrottling = 3;
        const uint executionSpeed = 1;
        var economical = stackalloc uint[] { 1, executionSpeed, executionSpeed };
        Kernel32.SetThreadInformation(Kernel32.GetCurrentThread(), powerThrottling, economical, 3 * sizeof(uint));
        foreach (var job in _jobs.GetConsumingEnumerable())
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

    /// <summary>Finishes what is waiting, for at most two seconds.</summary>
    public void Dispose()
    {
        _jobs.CompleteAdding();
        _thread.Join(2000);
    }
}
