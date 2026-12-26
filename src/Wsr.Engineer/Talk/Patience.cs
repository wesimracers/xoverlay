namespace Wsr.Engineer.Talk;

/// <summary>A stop sign that also rises by itself after a while.</summary>
internal sealed class Patience : IDisposable
{
    private readonly CancellationTokenSource _time, _either;

    public Patience(double seconds, TimeProvider clock, CancellationToken stop)
    {
        _time = new CancellationTokenSource(TimeSpan.FromSeconds(seconds), clock);
        _either = CancellationTokenSource.CreateLinkedTokenSource(_time.Token, stop);
    }

    public CancellationToken Token => _either.Token;

    /// <summary>So long from now on.</summary>
    public void Extend(double seconds) => _time.CancelAfter(TimeSpan.FromSeconds(seconds));

    public void Dispose()
    {
        _either.Dispose();
        _time.Dispose();
    }
}
