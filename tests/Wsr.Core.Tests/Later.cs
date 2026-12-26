using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>A worker that holds every job until the test tells it to go on: for everything that must not depend on when the disk is ready.</summary>
internal sealed class Later : IWorker
{
    private readonly Queue<Action> _jobs = new();

    public int Count => _jobs.Count;

    public void Run(Action job) => _jobs.Enqueue(job);

    /// <summary>Does the next job. False when there is none.</summary>
    public bool One()
    {
        if (!_jobs.TryDequeue(out var job)) return false;
        job();
        return true;
    }

    public void Finish()
    {
        while (One())
        {
        }
    }
}
