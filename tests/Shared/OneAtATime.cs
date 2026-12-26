using Wsr.Core.Util;

namespace Wsr.Tests;

/// <summary>
/// Does every job at once, and one after the other, as the worker of the app does. "Debug" needs that in a test: it takes the lines of the log too, and other tests write some of
/// them at the same moment.
/// </summary>
internal sealed class OneAtATime : IWorker
{
    private readonly Lock _gate = new();

    public void Run(Action job)
    {
        lock (_gate) job();
    }
}
