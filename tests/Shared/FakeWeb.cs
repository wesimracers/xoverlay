using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Wsr.Core.Net;

namespace Wsr.Tests;

/// <summary>The internet for tests: every call gets the next prepared answer for its address, and is kept so that a test can look at it.</summary>
internal sealed class FakeWeb : IWeb
{
    private readonly List<(string Address, Func<WebCall, WebAnswer> Answer)> _answers = [];
    private readonly List<(string Address, FakeSocket Socket)> _sockets = [];

    public ConcurrentQueue<WebCall> Calls { get; } = new();

    public static string BodyOf(WebCall call) => Encoding.UTF8.GetString(call.Body.Span);

    public static WebAnswer Reply(int status, string body, params WebHeader[] headers) => new(status, headers, new MemoryStream(Encoding.UTF8.GetBytes(body)));

    /// <summary>The next call whose address starts like this gets this answer, once.</summary>
    public FakeWeb On(string address, int status, string body, params WebHeader[] headers) => On(address, _ => Reply(status, body, headers));

    public FakeWeb On(string address, Func<WebCall, WebAnswer> answer)
    {
        lock (_answers) _answers.Add((address, answer));
        return this;
    }

    /// <summary>The next live connection to an address that starts like this.</summary>
    public FakeSocket Live(string address)
    {
        var socket = new FakeSocket();
        lock (_sockets) _sockets.Add((address, socket));
        return socket;
    }

    public Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        Calls.Enqueue(call);
        lock (_answers)
        {
            var next = _answers.FindIndex(answer => call.Address.StartsWith(answer.Address, StringComparison.Ordinal));
            if (next < 0) throw new InvalidOperationException($"The test has no answer for {call.Method} {call.Address}");
            var answer = _answers[next].Answer;
            _answers.RemoveAt(next);
            return Task.FromResult(answer(call));
        }
    }

    public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop)
    {
        lock (_sockets)
        {
            var next = _sockets.FindIndex(socket => address.StartsWith(socket.Address, StringComparison.Ordinal));
            if (next < 0) throw new WebFault(WebFaultKind.NoConnection, $"The test has no connection for {address}");
            var socket = _sockets[next].Socket;
            _sockets.RemoveAt(next);
            (socket.Address, socket.Headers) = (address, headers);
            return Task.FromResult<ILiveSocket>(socket);
        }
    }
}

/// <summary>A live connection for tests: <see cref="Arrive(string)"/> is the service speaking, <see cref="Sent"/> what we said.</summary>
internal sealed class FakeSocket : ILiveSocket
{
    private readonly Channel<LiveMessage> _arriving = Channel.CreateUnbounded<LiveMessage>();
    private readonly Channel<string> _sent = Channel.CreateUnbounded<string>();

    public string Address { get; set; } = "";
    public IReadOnlyList<WebHeader> Headers { get; set; } = [];
    public int CloseCode { get; private set; }
    public string CloseReason { get; private set; } = "";
    public bool Disposed { get; private set; }
    /// <summary>Hung up without a goodbye.</summary>
    public bool Dropped { get; private set; }

    public void Arrive(string text) => _arriving.Writer.TryWrite(new LiveMessage(LiveMessageKind.Text, Encoding.UTF8.GetBytes(text)));

    public void Arrive(ReadOnlyMemory<byte> data) => _arriving.Writer.TryWrite(new LiveMessage(LiveMessageKind.Binary, data));

    public void Close(int code = 1000, string reason = "")
    {
        (CloseCode, CloseReason) = (code, reason);
        _arriving.Writer.TryWrite(new LiveMessage(LiveMessageKind.Closed, default));
    }

    /// <summary>The next message we sent, as text; binary messages appear as "[n bytes]".</summary>
    public async Task<string> Sent(int patienceMs = 3000)
    {
        using var stop = new CancellationTokenSource(patienceMs);
        return await _sent.Reader.ReadAsync(stop.Token);
    }

    public bool TrySent(out string text) => _sent.Reader.TryRead(out text!);

    public ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        return _sent.Writer.WriteAsync(binary ? $"[{data.Length} bytes]" : Encoding.UTF8.GetString(data.Span), stop);
    }

    public ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop) => _arriving.Reader.ReadAsync(stop);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _arriving.Writer.TryWrite(new LiveMessage(LiveMessageKind.Closed, default));
        return default;
    }

    public ValueTask DropAsync()
    {
        Dropped = true;
        return DisposeAsync();
    }
}
