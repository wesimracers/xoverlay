using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Authentication;

namespace Wsr.Core.Net;

/// <summary>The web through .NET's own classes, for tests and tools on any system. The app does not use it: WinHTTP makes it 2.6 MB smaller.</summary>
public sealed class DotNetWeb : IWeb, IDisposable
{
    private readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(new HttpMethod(call.Method), call.Address);
        if (call.Body.Length > 0)
        {
            request.Content = new ReadOnlyMemoryContent(call.Body);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(call.ContentType);
        }
        foreach (var header in call.Headers) request.Headers.TryAddWithoutValidation(header.Name, header.Value);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(call.Patience);
        try
        {
            var answer = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, patience.Token).ConfigureAwait(false);
            var headers = answer.Headers.Concat(answer.Content.Headers).Select(header => new WebHeader(header.Key, string.Join(", ", header.Value))).ToList();
            return new WebAnswer((int)answer.StatusCode, headers, await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new WebFault(WebFaultKind.Timeout, "No answer in time.");
        }
        catch (HttpRequestException error)
        {
            throw new WebFault(error.InnerException is AuthenticationException ? WebFaultKind.Certificate : WebFaultKind.NoConnection, error.Message, inner: error);
        }
    }

    public async Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop)
    {
        var socket = new ClientWebSocket();
        foreach (var header in headers) socket.Options.SetRequestHeader(header.Name, header.Value);
        socket.Options.CollectHttpResponseDetails = true;
        try
        {
            await socket.ConnectAsync(new Uri(address), stop).ConfigureAwait(false);
            return new Live(socket);
        }
        catch (WebSocketException error)
        {
            var status = (int)socket.HttpStatusCode;
            socket.Dispose();
            throw new WebFault(status is > 0 and not 101 ? WebFaultKind.Refused : WebFaultKind.NoConnection, error.Message, status, error);
        }
    }

    public void Dispose() => _client.Dispose();

    private sealed class Live(ClientWebSocket socket) : ILiveSocket
    {
        private readonly SemaphoreSlim _sending = new(1);
        private byte[] _buffer = new byte[16384];

        public int CloseCode => (int?)socket.CloseStatus ?? 0;
        public string CloseReason => socket.CloseStatusDescription ?? "";

        public async ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop)
        {
            await _sending.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                await socket.SendAsync(data, binary ? WebSocketMessageType.Binary : WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
            }
            catch (WebSocketException error)
            {
                throw new WebFault(WebFaultKind.Closed, error.Message, inner: error);
            }
            finally
            {
                _sending.Release();
            }
        }

        public async ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop)
        {
            var length = 0;
            while (true)
            {
                if (length == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
                ValueWebSocketReceiveResult part;
                try
                {
                    part = await socket.ReceiveAsync(_buffer.AsMemory(length), stop).ConfigureAwait(false);
                }
                catch (WebSocketException)
                {
                    return new LiveMessage(LiveMessageKind.Closed, default);
                }
                if (part.MessageType == WebSocketMessageType.Close) return new LiveMessage(LiveMessageKind.Closed, default);
                length += part.Count;
                if (part.EndOfMessage) return new LiveMessage(part.MessageType == WebSocketMessageType.Binary ? LiveMessageKind.Binary : LiveMessageKind.Text, _buffer.AsMemory(0, length));
            }
        }

        public ValueTask DisposeAsync()
        {
            socket.Dispose();
            _sending.Dispose();
            return default;
        }
    }
}
