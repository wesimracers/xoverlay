using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Net;

namespace Wsr.App.Tools;

/// <summary>The other end of a live connection for the self-check: sends back what it gets, also the goodbye.</summary>
internal static class Echo
{
    public static LocalAnswer Answer(LocalRequest request)
    {
#pragma warning disable CA5350 // The rules of WebSocket ask for SHA-1. It protects nothing here.
        var proof = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(request.Headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
        return new LocalAnswer(101, "", default) { Headers = [new("Upgrade", "websocket"), new("Sec-WebSocket-Accept", proof)], Live = SendBackAsync };
    }

    /// <summary>For messages of at most 64 KB. A caller has to scramble them with four bytes, a server must not (RFC 6455, 5.1 to 5.3).</summary>
    private static async Task SendBackAsync(Stream stream, CancellationToken stop)
    {
        const int longer = 126, scrambled = 128, bytes = 4;
        while (true)
        {
            var head = new byte[2];
            await stream.ReadExactlyAsync(head, stop).ConfigureAwait(false);
            head[1] -= scrambled;
            var length = new byte[head[1] == longer ? 2 : 0];
            await stream.ReadExactlyAsync(length, stop).ConfigureAwait(false);
            var body = new byte[bytes + (length.Length == 0 ? head[1] : BinaryPrimitives.ReadUInt16BigEndian(length))];
            await stream.ReadExactlyAsync(body, stop).ConfigureAwait(false);
            for (var i = bytes; i < body.Length; i++) body[i] ^= body[i % bytes];
            await stream.WriteAsync((byte[])[.. head, .. length, .. body.AsSpan(bytes)], stop).ConfigureAwait(false);
        }
    }
}
