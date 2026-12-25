namespace Wsr.Core.Util;

/// <summary>The app's one background thread: lowest priority, one job after another. For files, searches and learning.</summary>
public interface IWorker
{
    void Run(Action job);
}

/// <summary>Does every job at once on the calling thread, so tests and tools give the same result every time.</summary>
public sealed class RunAtOnce : IWorker
{
    public static readonly RunAtOnce Instance = new();

    public void Run(Action job) => job();
}
