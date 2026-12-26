using System.Text;
using Wsr.App.Native;
using Wsr.Core.Net;

namespace Wsr.App.Net;

/// <summary>A live connection carried by WinHTTP.</summary>
internal sealed class WinHttpSocket(WinHttpHandle handle) : LiveSocket
{
    protected override async Task SendNowAsync(ReadOnlyMemory<byte> data, bool binary)
    {
        using var pinned = data.Pin();
        await handle.LiveSendAsync(pinned, data.Length, binary).ConfigureAwait(false);
    }

    protected override async Task<LivePiece> NextPieceAsync()
    {
        const int binary = 0, binaryPart = 1, text = 2, close = 4;
        var piece = await handle.LiveReceiveAsync().ConfigureAwait(false);
        if (piece.Kind == close)
        {
            (CloseCode, CloseReason) = handle.Ask(WhyClosed);
            return new LivePiece(LiveMessageKind.Closed, default, Last: true);
        }
        return new LivePiece(piece.Kind is binary or binaryPart ? LiveMessageKind.Binary : LiveMessageKind.Text, handle.Buffer.AsMemory(0, piece.Bytes), Last: piece.Kind is binary or text);
    }

    protected override Task CloseNowAsync() => handle.LiveCloseAsync();

    protected override void HangUp() => handle.Dispose();

    private static unsafe (int Code, string Reason) WhyClosed(nint socket)
    {
        const int longestReason = 123, saidNothing = 1005;
        var reason = stackalloc byte[longestReason];
        if (WinHttp.LiveCloseStatus(socket, out var code, reason, longestReason, out var length) != 0 || code == saidNothing) return (0, "");
        return (code, Encoding.UTF8.GetString(reason, (int)length));
    }
}
