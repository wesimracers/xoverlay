using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Net;

/// <param name="Path">Decoded, without the query: "/garage".</param>
/// <param name="From">Who asks. Loopback = this PC.</param>
public sealed record LocalRequest(string Method, string Path, IReadOnlyDictionary<string, string> Query, IReadOnlyDictionary<string, string> Headers, IPAddress From);

/// <summary>What the server sends back: a whole body, or a stream that <see cref="Live"/> writes until the reader leaves. Status 101 hands the connection over to <see cref="Live"/> as a WebSocket.</summary>
public sealed record LocalAnswer(int Status, string ContentType, ReadOnlyMemory<byte> Body)
{
    public IReadOnlyList<WebHeader> Headers { get; init; } = [];
    public Func<Stream, CancellationToken, Task>? Live { get; init; }

    public static LocalAnswer Text(string text, string contentType = "text/html; charset=utf-8", int status = 200) => new(status, contentType, Encoding.UTF8.GetBytes(text));

    public static readonly LocalAnswer NotFound = Text("Not found", "text/plain; charset=utf-8", 404);
}

/// <summary>
/// A very small web server for pages on this PC and in the same home network: garage cover, stream page, phone page,
/// sign-in replies. It only answers GET, knows no files, and gives each reader little time and memory.
/// </summary>
public sealed class LocalServer : IDisposable
{
    private const int MostHeaderBytes = 16384, MostReaders = 100;
    private readonly TcpListener _listener;
    private readonly Func<LocalRequest, LocalAnswer> _answer;
    private readonly CancellationTokenSource _stop = new();
    private int _readers;

    /// <param name="address">Loopback for this PC only; Any for the home network.</param>
    /// <param name="answer">Runs on a pool thread. Must be quick.</param>
    /// <exception cref="SocketException">The port is in use.</exception>
    public LocalServer(IPAddress address, int port, Func<LocalRequest, LocalAnswer> answer)
    {
        _answer = answer;
        _listener = new TcpListener(address, port);
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                if (Volatile.Read(ref _readers) < MostReaders) _ = ServeAsync(client);
                else client.Dispose();
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                if (_stop.IsCancellationRequested) return;
                // The system takes no connection at the moment. Asking without a pause would cost a whole processor core.
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        Interlocked.Increment(ref _readers);
        try
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                // Not ended with the server: the last page of a sign-in is still on its way when the sign-in is over.
                using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                if (await ReadAsync(stream, ((IPEndPoint)client.Client.RemoteEndPoint!).Address, patience.Token).ConfigureAwait(false) is not { } request) return;
                var answer = request.Method == "GET" ? _answer(request) : LocalAnswer.Text("Only GET", "text/plain", 405);
                await stream.WriteAsync(Head(answer), patience.Token).ConfigureAwait(false);
                if (answer.Live is { } live) await live(stream, _stop.Token).ConfigureAwait(false);
                else await stream.WriteAsync(answer.Body, patience.Token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The reader has left. That is how every page view ends.
        }
        catch (Exception error)
        {
            Log.Error("web page", error);
        }
        finally
        {
            Interlocked.Decrement(ref _readers);
        }
    }

    private static byte[] Head(LocalAnswer answer)
    {
        var head = new StringBuilder(256);
        if (answer.Status == 101) head.Append("HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\n");
        else head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {answer.Status} {(answer.Status < 400 ? "OK" : "Error")}\r\nContent-Type: {answer.ContentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n");
        if (answer.Live is null) head.Append(CultureInfo.InvariantCulture, $"Content-Length: {answer.Body.Length}\r\n");
        foreach (var header in answer.Headers) head.Append(CultureInfo.InvariantCulture, $"{header.Name}: {header.Value}\r\n");
        return Encoding.ASCII.GetBytes(head.Append("\r\n").ToString());
    }

    private static async Task<LocalRequest?> ReadAsync(NetworkStream stream, IPAddress from, CancellationToken stop)
    {
        var buffer = new byte[MostHeaderBytes];
        var length = 0;
        int end;
        while ((end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length == buffer.Length) return null;
            var read = await stream.ReadAsync(buffer.AsMemory(length), stop).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
        }
        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon) headers[line[..colon]] = line[(colon + 1)..].Trim();
        var question = first[1].IndexOf('?', StringComparison.Ordinal);
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (question >= 0)
            foreach (var pair in first[1][(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=', StringComparison.Ordinal);
                query[Decode(equals < 0 ? pair : pair[..equals])] = equals < 0 ? "" : Decode(pair[(equals + 1)..]);
            }
        return new LocalRequest(first[0], Decode(question < 0 ? first[1] : first[1][..question]), query, headers, from.IsIPv4MappedToIPv6 ? from.MapToIPv4() : from);
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
        _stop.Dispose();
    }
}
