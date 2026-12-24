using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Wsr.App.Tools;

/// <summary>The other end of a live connection for the self-check, on this PC only: sends back what it gets, and says goodbye when it is told so.</summary>
internal sealed class EchoServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public EchoServer()
    {
        _listener.Start();
        _ = ServeAsync();
    }

    public string Address => $"ws://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    private async Task ServeAsync()
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
            client.NoDelay = true;
            var stream = client.GetStream();
            await stream.WriteAsync(Accept(await HeadAsync(stream).ConfigureAwait(false))).ConfigureAwait(false);
            while (await FrameAsync(stream).ConfigureAwait(false) is { } frame) await stream.WriteAsync(frame).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            // The caller has left. That is how a check ends.
        }
    }

    private static async Task<string> HeadAsync(NetworkStream stream)
    {
        var head = new StringBuilder();
        var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one).ConfigureAwait(false);
            head.Append((char)one[0]);
        }
        return head.ToString();
    }

    private static byte[] Accept(string head)
    {
        const string name = "Sec-WebSocket-Key:";
        var from = head.IndexOf(name, StringComparison.OrdinalIgnoreCase) + name.Length;
        var key = head[from..head.IndexOf('\r', from)].Trim();
#pragma warning disable CA5350 // The rules of WebSocket ask for SHA-1. It protects nothing here.
        var proof = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
        return Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {proof}\r\n\r\n");
    }

    /// <summary>Reads one frame of at most 64 KB and gives it back as a server must send it: without the mask of the caller.</summary>
    private static async Task<byte[]?> FrameAsync(NetworkStream stream)
    {
        const int longer = 126, headAndLength = 4, mask = 4;
        var head = new byte[2];
        await stream.ReadExactlyAsync(head).ConfigureAwait(false);
        var length = head[1] & 127;
        if (length > longer) return null;
        var extended = new byte[2];
        if (length == longer)
        {
            await stream.ReadExactlyAsync(extended).ConfigureAwait(false);
            length = BinaryPrimitives.ReadUInt16BigEndian(extended);
        }
        var body = new byte[mask + length];
        await stream.ReadExactlyAsync(body).ConfigureAwait(false);
        var start = length < longer ? head.Length : headAndLength;
        var answer = new byte[start + length];
        answer[0] = head[0];
        answer[1] = (byte)Math.Min(length, longer);
        if (length >= longer) BinaryPrimitives.WriteUInt16BigEndian(answer.AsSpan(2), (ushort)length);
        for (var i = 0; i < length; i++) answer[start + i] = (byte)(body[mask + i] ^ body[i % mask]);
        return answer;
    }

    public void Dispose() => _listener.Dispose();
}
