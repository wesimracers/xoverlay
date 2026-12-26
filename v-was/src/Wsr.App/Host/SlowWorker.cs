using System.Collections.Concurrent;
using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// A thread for hours of reading that nobody waits for: it gets disk and memory only when nobody else wants them, but the processor like others,
/// for the reason that stands above <see cref="Worker"/>. It exists only while there is something to do.
/// </summary>
internal sealed class SlowWorker : IWorker, IDisposable
{
    private const int StaysFor = 2000;
    private readonly ConcurrentQueue<Action> _jobs = new();
    private readonly AutoResetEvent _more = new(false);
    private readonly Lock _gate = new();
    private Thread? _thread;
    private volatile bool _stop;

    public void Run(Action job)
    {
        if (_stop) return;
        _jobs.Enqueue(job);
        _more.Set();
        lock (_gate)
        {
            if (_thread is not null) return;
            _thread = new Thread(Work) { Name = "old telemetry", IsBackground = true };
            _thread.Start();
        }
    }

    private void Work()
    {
        const int backgroundBegins = 0x10000, ordinary = 0;
        Kernel32.SetThreadPriority(Kernel32.GetCurrentThread(), backgroundBegins);
        Kernel32.SetThreadPriority(Kernel32.GetCurrentThread(), ordinary);
        while (true)
        {
            while (_jobs.TryDequeue(out var job))
            {
                try
                {
                    job();
                }
                catch (Exception error)
                {
                    Log.Error("reading in the background", error);
                }
            }
            if (!_stop && _more.WaitOne(StaysFor)) continue;
            lock (_gate)
            {
                if (!_jobs.IsEmpty) continue;
                _thread = null;
                return;
            }
        }
    }

    /// <summary>Whoever has given it work has stopped that before.</summary>
    public void Dispose()
    {
        _stop = true;
        _more.Set();
        if (_thread is { } thread) thread.Join(1000);
    }
}
