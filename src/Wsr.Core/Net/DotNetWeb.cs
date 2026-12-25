using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Authentication;

namespace Wsr.Core.Net;

/// <summary>The web through .NET's own classes, for tests and tools on any system. The app does not use it: WinHTTP makes it 2.6 MB smaller. Both pass the same tests.</summary>
public sealed class DotNetWeb : IWeb, IDisposable
{
    private readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(new HttpMethod(call.Method), WebRules.Address(call.Address));
        if (call.Body.Length > 0)
        {
            request.Content = new ReadOnlyMemoryContent(call.Body);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(call.ContentType);
        }
        WebRules.Check(call.Headers);
        foreach (var header in call.Headers) request.Headers.TryAddWithoutValidation(header.Name, header.Value);
        return await Within(call.Patience, WebFaultKind.NoConnection, async limit =>
        {
            var answer = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit).ConfigureAwait(false);
            var headers = answer.Headers.Concat(answer.Content.Headers).Select(header => new WebHeader(header.Key, string.Join(", ", header.Value))).ToList();
            return new WebAnswer((int)answer.StatusCode, headers, new Body(answer, await answer.Content.ReadAsStreamAsync(limit).ConfigureAwait(false), call.Patience));
        }, stop).ConfigureAwait(false);
    }

    public TimeSpan LivePatience { get; init; } = LiveSocket.Patience;

    public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) => LiveSocket.OpenAsync(() => OpenLiveAsync(address, headers, stop));

    private async Task<ILiveSocket> OpenLiveAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop)
    {
        WebRules.Check(headers);
        var target = WebRules.Address(address);
        var socket = new ClientWebSocket();
        foreach (var header in headers) socket.Options.SetRequestHeader(header.Name, header.Value);
        socket.Options.CollectHttpResponseDetails = true;
        try
        {
            return await Within(LivePatience, WebFaultKind.NoConnection, async limit =>
            {
                await socket.ConnectAsync(target, limit).ConfigureAwait(false);
                return new Live(socket);
            }, stop).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            var status = (int)socket.HttpStatusCode;
            socket.Dispose();
            if (error is WebFault { Kind: WebFaultKind.NoConnection } && status is > 0 and not 101) throw new WebFault(WebFaultKind.Refused, $"The live connection was refused (status {status}).", status, error);
            throw;
        }
    }

    /// <summary>Turns .NET's exceptions into ours, and too long a silence into a timeout.</summary>
    private static async Task<T> Within<T>(TimeSpan patience, WebFaultKind lost, Func<CancellationToken, Task<T>> work, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(patience);
        try
        {
            return await work(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new WebFault(WebFaultKind.Timeout, "No answer in time.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or WebSocketException)
        {
            throw new WebFault(IsUntrusted(error) ? WebFaultKind.Certificate : lost, error.Message, inner: error);
        }
    }

    private static bool IsUntrusted(Exception? error) => error is AuthenticationException || (error is not null && IsUntrusted(error.InnerException));

    public void Dispose() => _client.Dispose();

    private sealed class Body(HttpResponseMessage answer, Stream inner, TimeSpan patience) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            await Within(patience, WebFaultKind.Closed, limit => inner.ReadAsync(buffer, limit).AsTask(), cancellationToken).ConfigureAwait(false);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            answer.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class Live(ClientWebSocket socket) : LiveSocket
    {
        private readonly byte[] _buffer = new byte[16384];

        protected override Task SendNowAsync(ReadOnlyMemory<byte> data, bool binary) =>
            OrClosed(async () =>
            {
                await socket.SendAsync(data, binary ? WebSocketMessageType.Binary : WebSocketMessageType.Text, true, default).ConfigureAwait(false);
                return 0;
            });

        protected override Task<LivePiece> NextPieceAsync() =>
            OrClosed(async () =>
            {
                var part = await socket.ReceiveAsync(_buffer.AsMemory(), default).ConfigureAwait(false);
                if (part.MessageType != WebSocketMessageType.Close) return new LivePiece(part.MessageType == WebSocketMessageType.Binary ? LiveMessageKind.Binary : LiveMessageKind.Text, _buffer.AsMemory(0, part.Count), part.EndOfMessage);
                (CloseCode, CloseReason) = ((int?)socket.CloseStatus ?? 0, socket.CloseStatusDescription ?? "");
                return new LivePiece(LiveMessageKind.Closed, default, Last: true);
            });

        protected override Task CloseNowAsync() => socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", default);

        protected override void HangUp() => socket.Dispose();

        private static async Task<T> OrClosed<T>(Func<Task<T>> work)
        {
            try
            {
                return await work().ConfigureAwait(false);
            }
            catch (Exception error) when (error is WebSocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                throw new WebFault(WebFaultKind.Closed, "The connection is closed.", inner: error);
            }
        }
    }
}
