using System.Buffers;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Net;

namespace Wsr.App.Net;

/// <param name="Bytes">Read, or ready to be read.</param>
/// <param name="Kind">What arrived on a live connection, in WinHTTP's own numbers.</param>
internal readonly record struct WebStep(int Bytes, int Kind = 0);

/// <summary>
/// One WinHTTP handle. A step is started, WinHTTP works on it without holding a thread of ours, and reports the end to
/// <see cref="Arrived"/> on any thread. Closing the handle ends every step at any moment; the memory WinHTTP may still
/// write to stays where it is until its very last report.
/// </summary>
internal sealed class WinHttpHandle : IDisposable
{
    public static int Open, LiveOpen;
    private readonly Lock _gate = new();
    private readonly bool _live;
    private readonly nint _self;
    private PinnedGCHandle<byte[]> _pinned;
    private MemoryHandle _body;
    private nint _handle, _connection;
    private TaskCompletionSource<WebStep>? _incoming, _outgoing;
    private uint _certificate;

    /// <param name="connection">Closed together with the handle.</param>
    public unsafe WinHttpHandle(nint handle, nint connection, bool live)
    {
        (_handle, _connection, _live) = (handle, connection, live);
        Interlocked.Increment(ref live ? ref LiveOpen : ref Open);
        _pinned = new PinnedGCHandle<byte[]>(Buffer);
        _self = GCHandle<WinHttpHandle>.ToIntPtr(new GCHandle<WinHttpHandle>(this));
        var self = _self;
        WinHttp.SetOption(handle, WinHttp.Context, &self, (uint)sizeof(nint));
        WinHttp.SetStatusCallback(handle, &Report, WinHttp.Reports, 0);
    }

    /// <summary>Where WinHTTP puts what it reads. As large as its own buffer, so a piece rarely needs a second step.</summary>
    public byte[] Buffer { get; } = new byte[8192];

    /// <summary>The answer has begun: from now on a lost connection is an answer that broke off.</summary>
    public bool Answered { get; set; }

    public Task<WebStep> SendAsync(ReadOnlyMemory<byte> body)
    {
        _body = body.Pin();
        nint address;
        unsafe { address = (nint)_body.Pointer; }
        return Start(handle => Error(WinHttp.SendRequest(handle, 0, 0, address, (uint)body.Length, (uint)body.Length, _self)));
    }

    public Task<WebStep> ReceiveHeadersAsync() => Start(handle => Error(WinHttp.ReceiveResponse(handle, 0)));

    public Task<WebStep> WaitForDataAsync() => Start(handle => Error(WinHttp.QueryDataAvailable(handle, 0)));

    public Task<WebStep> ReadAsync(int most) => Start(handle => Error(WinHttp.ReadData(handle, BufferAddress, (uint)most, 0)));

    public Task<WebStep> LiveReceiveAsync() => Start(handle => WinHttp.LiveReceive(handle, BufferAddress, (uint)Buffer.Length, out _, out _));

    /// <param name="data">Must not move or change until the step has ended.</param>
    public Task<WebStep> LiveSendAsync(MemoryHandle data, int length, bool binary)
    {
        const int binaryMessage = 0, textMessage = 2;
        nint address;
        unsafe { address = (nint)data.Pointer; }
        return Start(handle => WinHttp.LiveSend(handle, binary ? binaryMessage : textMessage, address, (uint)length), outgoing: true);
    }

    public Task<WebStep> LiveCloseAsync() => Start(handle => WinHttp.LiveClose(handle, 1000, 0, 0), outgoing: true);

    /// <summary>Asks something that WinHTTP answers at once.</summary>
    public T Ask<T>(Func<nint, T> question)
    {
        lock (_gate) return _handle != 0 ? question(_handle) : throw Ended();
    }

    /// <summary>Waits for work on this handle. Too long a silence or a stop ends the whole call.</summary>
    public async Task<T> Within<T>(Task<T> work, TimeSpan patience, CancellationToken stop)
    {
        try
        {
            return await work.WaitAsync(patience, stop).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Close(connectionIsDead: true);
            throw new WebFault(WebFaultKind.Timeout, "No answer in time.");
        }
        catch (OperationCanceledException)
        {
            Close();
            throw;
        }
    }

    /// <summary>Makes a live connection out of a request that was accepted.</summary>
    public WinHttpHandle Upgrade() => Ask(handle =>
    {
        var socket = WinHttp.CompleteUpgrade(handle, 0);
        if (socket == 0) throw FaultOf(LastError);
        var connection = _connection;
        _connection = 0;
        return new WinHttpHandle(socket, connection, live: true);
    });

    /// <summary>WinHTTP's error numbers, and the two of a connection that was cut, in words for the user. Whatever ends a live connection or an answer that has begun, it is over.</summary>
    public WebFault FaultOf(uint error) => error switch
    {
        _ when _live || error == 12017 => Ended(),
        12002 => new(WebFaultKind.Timeout, "No answer in time."),
        _ when Answered => new(WebFaultKind.Closed, "The answer broke off."),
        12007 => new(WebFaultKind.NoConnection, "There is no internet connection, or this address does not exist."),
        12029 => new(WebFaultKind.NoConnection, "The other side cannot be reached."),
        12030 or 12152 or 10053 or 10054 => new(WebFaultKind.NoConnection, "The connection was lost."),
        12037 or 12038 or 12044 or 12045 or 12057 or 12157 or 12169 or 12170 or 12175 or 12179 or 12188 => new(WebFaultKind.Certificate, (_certificate & WinHttp.DateInvalid) != 0
            ? "The secure connection was refused. Check the date and time of this PC."
            : "The secure connection could not be trusted. A virus scanner or a filter in the network may be in the way."),
        _ => new(WebFaultKind.Other, $"Windows reports network error {error}."),
    };

    public static uint LastError => (uint)Marshal.GetLastPInvokeError();

    public void Dispose() => Close();

    private unsafe nint BufferAddress => (nint)_pinned.GetAddressOfArrayData();

    private static WebFault Ended() => new(WebFaultKind.Closed, "The connection is closed.");

    private static uint Error(bool started) => started ? 0 : LastError;

    /// <summary>Sends and close belong to the outgoing side of a live connection; everything else waits on the incoming one.</summary>
    private Task<WebStep> Start(Func<nint, uint> begin, bool outgoing = false)
    {
        const uint pending = 997;
        var step = new TaskCompletionSource<WebStep>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_handle == 0) return Task.FromException<WebStep>(Ended());
            if (outgoing) _outgoing = step;
            else _incoming = step;
            if (begin(_handle) is var error and not 0 and not pending) step.TrySetException(FaultOf(error));
        }
        return step.Task;
    }

    private unsafe void Close(bool connectionIsDead = false)
    {
        lock (_gate)
        {
            if (_handle == 0) return;
            // Otherwise the next call would be put on the same silent connection.
            if (connectionIsDead) WinHttp.SetOption(_handle, WinHttp.ExpireConnection, null, 0);
            WinHttp.CloseHandle(_handle);
            _handle = 0;
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe void Report(nint handle, nint context, uint what, void* info, uint length)
    {
        if (context == 0) return;
        var self = GCHandle<WinHttpHandle>.FromIntPtr(context);
        self.Target.Arrived(what, info, length);
        if (what == WinHttp.HandleClosing) self.Dispose();
    }

    /// <summary>Only hands results over: WinHTTP waits for this to return, and it may run inside one of our own calls.</summary>
    private unsafe void Arrived(uint what, void* info, uint length)
    {
        const int receiving = 1;
        switch (what)
        {
            case WinHttp.SendComplete or WinHttp.HeadersAvailable: _incoming?.TrySetResult(default); break;
            case WinHttp.DataAvailable: _incoming?.TrySetResult(new WebStep(*(int*)info)); break;
            case WinHttp.ReadComplete: _incoming?.TrySetResult(_live ? new WebStep(((int*)info)[0], ((int*)info)[1]) : new WebStep((int)length)); break;
            case WinHttp.WriteComplete or WinHttp.CloseComplete: _outgoing?.TrySetResult(default); break;
            case WinHttp.SecureFailure: _certificate = *(uint*)info; break;
            case WinHttp.RequestError:
                var result = (AsyncResult*)info;
                (_live && result->Operation != receiving ? _outgoing : _incoming)?.TrySetException(FaultOf(result->Error));
                break;
            case WinHttp.HandleClosing:
                Interlocked.Decrement(ref _live ? ref LiveOpen : ref Open);
                _incoming?.TrySetException(Ended());
                _outgoing?.TrySetException(Ended());
                _pinned.Dispose();
                _body.Dispose();
                if (_connection != 0) WinHttp.CloseHandle(_connection);
                break;
        }
    }

    /// <summary>The last field exists only in reports about live connections.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AsyncResult { public nint Call; public uint Error; private readonly uint _gap; public int Operation; }
}
