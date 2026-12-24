namespace Wsr.Core.Net;

/// <param name="Data">Only valid until the next piece is asked for.</param>
/// <param name="Last">The message is complete with this piece.</param>
public readonly record struct LivePiece(LiveMessageKind Kind, ReadOnlyMemory<byte> Data, bool Last);

/// <summary>
/// The manners of every live connection, whatever carries it: it is open after a moment or not at all, messages leave in
/// the order of the calls, pieces are joined, a stop ends only the waiting, and hanging up is said aloud but never takes long.
/// </summary>
public abstract class LiveSocket : ILiveSocket
{
    /// <summary>For one try to open it. Two of them are over before the 15 seconds of the chat services are.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(7);
    private const int MostBytes = 64 << 20;
    private static readonly TimeSpan Farewell = TimeSpan.FromSeconds(1);
    private readonly Lock _order = new();
    private Task _lastSent = Task.CompletedTask;
    private Task<LivePiece>? _piece;
    private byte[] _message = new byte[8192];
    private int _length;
    private bool _closed;

    public int CloseCode { get; protected set; }
    public string CloseReason { get; protected set; } = "";

    /// <summary>A try that gets no answer is repeated once, because its connection may have been dead from the start: after the PC slept, or when the first packets were lost.</summary>
    public static async Task<ILiveSocket> OpenAsync(Func<Task<ILiveSocket>> attempt)
    {
        try
        {
            return await attempt().ConfigureAwait(false);
        }
        catch (WebFault fault) when (fault.Kind == WebFaultKind.Timeout)
        {
            return await attempt().ConfigureAwait(false);
        }
    }

    /// <summary>Sends one whole message. Never called again before the last call has ended.</summary>
    protected abstract Task SendNowAsync(ReadOnlyMemory<byte> data, bool binary);

    /// <summary>Waits for the next piece. Sets <see cref="CloseCode"/> and <see cref="CloseReason"/> when it says goodbye; throws <see cref="WebFault"/> when the connection is lost.</summary>
    protected abstract Task<LivePiece> NextPieceAsync();

    /// <summary>Says goodbye. Never called while something is being sent.</summary>
    protected abstract Task CloseNowAsync();

    /// <summary>Lets go of everything at once; whoever still waits gets a fault.</summary>
    protected abstract void HangUp();

    /// <summary>After a stop the message still leaves: half of one would break the connection.</summary>
    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var copy = data.ToArray();
        await InOrder(() => SendNowAsync(copy, binary)).WaitAsync(stop).ConfigureAwait(false);
    }

    /// <summary>After a stop the next call gets what arrived in between.</summary>
    public async ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop)
    {
        while (!_closed)
        {
            LivePiece piece;
            try
            {
                piece = await (_piece ??= NextPieceAsync()).WaitAsync(stop).ConfigureAwait(false);
            }
            catch (WebFault)
            {
                break;
            }
            _piece = null;
            if (piece.Kind == LiveMessageKind.Closed) break;
            var length = _length + piece.Data.Length;
            if (length > MostBytes)
            {
                HangUp();
                throw new WebFault(WebFaultKind.TooLarge, $"A message is larger than {MostBytes >> 20} MB.");
            }
            if (length > _message.Length) Array.Resize(ref _message, Math.Max(_message.Length * 2, length));
            piece.Data.CopyTo(_message.AsMemory(_length));
            _length = piece.Last ? 0 : length;
            if (piece.Last) return new LiveMessage(piece.Kind, _message.AsMemory(0, length));
        }
        _closed = true;
        return new LiveMessage(LiveMessageKind.Closed, default);
    }

    /// <summary>Lets waiting messages leave first, but not for longer than a moment.</summary>
    public async ValueTask DisposeAsync()
    {
        await InOrder(CloseNowAsync).WaitAsync(Farewell).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        HangUp();
        GC.SuppressFinalize(this);
    }

    public ValueTask DropAsync()
    {
        HangUp();
        return ValueTask.CompletedTask;
    }

    private Task InOrder(Func<Task> next)
    {
        lock (_order) return _lastSent = After(_lastSent, next);

        static async Task After(Task earlier, Func<Task> next)
        {
            await earlier.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await next().ConfigureAwait(false);
        }
    }
}
