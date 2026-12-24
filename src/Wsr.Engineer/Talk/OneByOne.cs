using System.Collections.Concurrent;
using Wsr.Core.Util;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Runs one thing after the other on the thread pool: like a thread of its own that costs nothing while nothing happens. Code
/// goes on here after every await too, so whatever lives here needs no lock, and nobody who posts ever waits.
/// </summary>
internal sealed class OneByOne : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback Work, object? State)> _waiting = new();
    private int _count;

    public override void Post(SendOrPostCallback d, object? state)
    {
        _waiting.Enqueue((d, state));
        if (Interlocked.Increment(ref _count) == 1) ThreadPool.UnsafeQueueUserWorkItem(static all => all.Run(), this, preferLocal: false);
    }

    private void Run()
    {
        var before = Current;
        SetSynchronizationContext(this);
        do
        {
            _waiting.TryDequeue(out var next);
            try
            {
                next.Work(next.State);
            }
            catch (Exception error)
            {
                Log.Error("engineer", error);
            }
        }
        while (Interlocked.Decrement(ref _count) > 0);
        SetSynchronizationContext(before);
    }
}
