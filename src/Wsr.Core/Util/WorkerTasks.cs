namespace Wsr.Core.Util;

public static class WorkerTasks
{
    /// <summary>Does something on the background thread and hands its result, or its error, to whoever waits for it.</summary>
    public static Task<T> RunAsync<T>(this IWorker worker, Func<T> job, CancellationToken stop)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.Run(() =>
        {
            try
            {
                stop.ThrowIfCancellationRequested();
                done.TrySetResult(job());
            }
            catch (OperationCanceledException)
            {
                done.TrySetCanceled(stop);
            }
            catch (Exception error)
            {
                done.TrySetException(error);
            }
        });
        return done.Task;
    }
}
