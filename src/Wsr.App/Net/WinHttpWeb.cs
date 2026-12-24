using System.Runtime.InteropServices;
using System.Text;
using Wsr.App.Native;
using Wsr.Core.Net;

namespace Wsr.App.Net;

/// <summary>
/// The internet through Windows itself: its proxy settings, its certificates, HTTP/2 and compression where the other side
/// offers them. No thread of ours waits for anything, so without a call or a live connection nothing is running. One for
/// the whole app, because calls to the same address then share a connection. Dispose it last: Windows does not end the
/// calls that are still running then.
/// </summary>
internal sealed class WinHttpWeb : IWeb, IDisposable
{
    private readonly Lock _gate = new();
    private nint _session, _liveSession;
    private bool _disposed;

    public TimeSpan LivePatience { get; init; } = LiveSocket.Patience;

    /// <summary>Starts on another thread: looking up proxy and address can take a moment, and the caller may be a window.</summary>
    public Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop) => Task.Run(() => AskAsync(call, stop), stop);

    public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) => Task.Run(() => LiveSocket.OpenAsync(() => OpenLiveAsync(address, headers, stop)), stop);

    private async Task<WebAnswer> AskAsync(WebCall call, CancellationToken stop)
    {
        var request = Open(call.Method, call.Address, call.Headers, call.Body.Length > 0 ? call.ContentType : "", live: false);
        try
        {
            await request.Within(BeginAsync(request, call.Body), call.Patience, stop).ConfigureAwait(false);
            request.Answered = true;
            var (status, headers) = request.Ask(HeadersOf);
            return new WebAnswer(status, headers, new AnswerBody(request, call.Patience, call.Method == "HEAD" || status == 304 ? 0 : PromisedLength(headers)));
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    private async Task<ILiveSocket> OpenLiveAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop)
    {
        using var request = Open("GET", address, headers, "", live: true);
        await request.Within(BeginAsync(request, default), LivePatience, stop).ConfigureAwait(false);
        var (status, _) = request.Ask(HeadersOf);
        const int accepted = 101;
        if (status == accepted) return new WinHttpSocket(request.Upgrade());
        throw new WebFault(WebFaultKind.Refused, $"The live connection was refused (status {status}).", status) { Answer = await ReasonAsync(request, stop).ConfigureAwait(false) };
    }

    /// <summary>Why the other side refused, if it says so within a moment.</summary>
    private static async Task<string> ReasonAsync(WinHttpHandle request, CancellationToken stop)
    {
        try
        {
            var read = await request.Within(request.ReadAsync(request.Buffer.Length), TimeSpan.FromSeconds(2), stop).ConfigureAwait(false);
            return Encoding.UTF8.GetString(request.Buffer, 0, read.Bytes);
        }
        catch (WebFault)
        {
            return "";
        }
    }

    private static async Task<WebStep> BeginAsync(WinHttpHandle request, ReadOnlyMemory<byte> body)
    {
        await request.SendAsync(body).ConfigureAwait(false);
        return await request.ReceiveHeadersAsync().ConfigureAwait(false);
    }

    private WinHttpHandle Open(string method, string address, IReadOnlyList<WebHeader> headers, string contentType, bool live)
    {
        WebRules.Check(headers);
        var target = WebRules.Address(address);
        // Live connections have a session of their own: there they never get a connection that an earlier call left behind and that may be dead by now.
        var connection = WinHttp.Connect(live ? Session(ref _liveSession) : Session(ref _session), target.IdnHost, (ushort)target.Port, 0);
        var flags = WinHttp.LeaveAddressAlone | (target.Scheme is "https" or "wss" ? WinHttp.Secure : 0);
        var opened = connection == 0 ? 0 : WinHttp.OpenRequest(connection, method, target.PathAndQuery, 0, 0, 0, flags);
        if (opened == 0)
        {
            var error = WinHttpHandle.LastError;
            if (connection != 0) WinHttp.CloseHandle(connection);
            throw new WebFault(WebFaultKind.Other, $"Windows cannot open this address (error {error}).");
        }
        var request = new WinHttpHandle(opened, connection, live: false);
        try
        {
            var text = HeaderText(headers, contentType);
            request.Ask(handle => Prepare(handle, live, target.IsLoopback) && (text.Length == 0 || WinHttp.AddHeaders(handle, text, uint.MaxValue, WinHttp.AddHeader)) ? true : throw request.FaultOf(WinHttpHandle.LastError));
            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    private static string HeaderText(IReadOnlyList<WebHeader> headers, string contentType)
    {
        var text = new StringBuilder();
        if (contentType.Length > 0) text.Append("Content-Type: ").Append(contentType).Append("\r\n");
        foreach (var header in headers) text.Append(header.Name).Append(": ").Append(header.Value).Append("\r\n");
        return text.ToString();
    }

    /// <summary>Time limits are ours alone: WinHTTP's own would cut off long thinking after 30 seconds. Redirects and cookies stay with the caller, as in <see cref="DotNetWeb"/>.</summary>
    private static unsafe bool Prepare(nint request, bool live, bool thisPc)
    {
        uint noCookiesNoRedirects = 1 | 2, forever = uint.MaxValue, nothing = 0, gzipAndDeflate = 1 | 2, http2 = 1;
        WinHttp.SetTimeouts(request, 0, 0, 0, 0);
        WinHttp.SetOption(request, WinHttp.ReceiveResponseTimeout, &forever, sizeof(uint));
        WinHttp.SetOption(request, WinHttp.DisableFeature, &noCookiesNoRedirects, sizeof(uint));
        // Hanging up must really hang up. Otherwise the rest of a stopped answer is still fetched, and an AI goes on writing it for our money.
        WinHttp.SetOption(request, WinHttp.MaxDrain, &nothing, sizeof(uint));
        if (thisPc)
        {
            // Not every proxy setting leaves out this PC, where the game and OBS answer.
            var direct = new ProxyInfo { Kind = 1 };
            WinHttp.SetOption(request, WinHttp.Proxy, &direct, (uint)sizeof(ProxyInfo));
        }
        if (live) return WinHttp.SetOption(request, WinHttp.UpgradeToLive, null, 0);
        WinHttp.SetOption(request, WinHttp.Decompression, &gzipAndDeflate, sizeof(uint));
        WinHttp.SetOption(request, WinHttp.EnableProtocol, &http2, sizeof(uint));
        return true;
    }

    private static unsafe (int Status, List<WebHeader> Headers) HeadersOf(nint request)
    {
        uint status = 0, size = sizeof(uint);
        WinHttp.QueryHeaders(request, WinHttp.StatusCode, 0, &status, ref size, 0);
        size = 0;
        WinHttp.QueryHeaders(request, WinHttp.AllHeaders, 0, null, ref size, 0);
        var text = new char[(size / sizeof(char)) + 1];
        fixed (char* start = text)
            if (!WinHttp.QueryHeaders(request, WinHttp.AllHeaders, 0, start, ref size, 0)) size = 0;
        var headers = new List<WebHeader>();
        foreach (var line in text.AsSpan(0, (int)size / sizeof(char)).EnumerateLines())
            if (line.IndexOf(':') is > 0 and var colon) headers.Add(new WebHeader(line[..colon].ToString(), line[(colon + 1)..].Trim().ToString()));
        return ((int)status, headers);
    }

    /// <summary>0 when the other side did not say, or when the number counts the compressed bytes.</summary>
    private static long PromisedLength(List<WebHeader> headers)
    {
        var length = 0L;
        foreach (var (name, value) in headers)
        {
            if (name.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) long.TryParse(value, out length);
        }
        return length;
    }

    private unsafe nint Session(ref nint session)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (session != 0) return session;
            session = WinHttp.Open("wesimracers", WinHttp.AutomaticProxy, 0, 0, WinHttp.Asynchronous);
            if (session == 0) throw new WebFault(WebFaultKind.Other, $"Windows does not let this app use the internet (error {WinHttpHandle.LastError}).");
            // Many homes have an IPv6 that does not work; without this every call there would first wait for it.
            var on = 1;
            WinHttp.SetOption(session, WinHttp.Ipv6FastFallback, &on, sizeof(int));
            return session;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            if (_session != 0) WinHttp.CloseHandle(_session);
            if (_liveSession != 0) WinHttp.CloseHandle(_liveSession);
            _session = _liveSession = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProxyInfo { public uint Kind; public nint Proxy, Bypass; }

    /// <summary>The answer while it arrives. Every piece can be read as soon as it is there.</summary>
    private sealed class AnswerBody(WinHttpHandle request, TimeSpan patience, long promised) : Stream
    {
        private int _at, _ready;
        private long _received;
        private bool _ended;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty) return 0;
            if (_ready == 0 && !_ended) await FillAsync(cancellationToken).ConfigureAwait(false);
            var count = Math.Min(_ready, buffer.Length);
            request.Buffer.AsSpan(_at, count).CopyTo(buffer.Span);
            _at += count;
            _ready -= count;
            return count;
        }

        private async Task FillAsync(CancellationToken stop)
        {
            _at = 0;
            _ready = await request.Within(NextPieceAsync(), patience, stop).ConfigureAwait(false);
            _received += _ready;
            if (_ready > 0) return;
            _ended = true;
            // Gives the connection back at once, so that the next call can use it.
            request.Dispose();
            if (_received < promised) throw new WebFault(WebFaultKind.Closed, "The answer broke off.");
        }

        /// <summary>Asking first is what makes streaming work: reading alone would wait until the buffer is full.</summary>
        private async Task<int> NextPieceAsync()
        {
            var waiting = (await request.WaitForDataAsync().ConfigureAwait(false)).Bytes;
            return (await request.ReadAsync(waiting == 0 ? request.Buffer.Length : Math.Min(waiting, request.Buffer.Length)).ConfigureAwait(false)).Bytes;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count), default).AsTask().GetAwaiter().GetResult();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            request.Dispose();
            base.Dispose(disposing);
        }
    }
}
