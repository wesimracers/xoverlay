using System.Buffers;

namespace Wsr.Core.Net;

/// <summary>
/// The only way to the internet, so that one place knows proxy, encryption and time limits. The app uses Windows' own
/// WinHTTP; tests and tools use <see cref="DotNetWeb"/>. Never log addresses with keys in them, headers or bodies.
/// </summary>
public interface IWeb
{
    /// <summary>Sends a call. Returns when the answer begins; its body can be read while it arrives. Failures throw <see cref="WebFault"/>, an error status does not.</summary>
    Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop);

    /// <summary>Opens a live connection ("wss://" or "ws://"). A refused one throws <see cref="WebFault"/> with the status, one that nobody answers after twice <see cref="LiveSocket.Patience"/>.</summary>
    Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop);
}

public readonly record struct WebHeader(string Name, string Value);

public sealed record WebCall(string Method, string Address)
{
    public IReadOnlyList<WebHeader> Headers { get; init; } = [];
    public ReadOnlyMemory<byte> Body { get; init; }
    public string ContentType { get; init; } = "application/json";
    /// <summary>Longest silence before the call counts as failed: until the answer begins, and between two pieces of it.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(30);

    public static WebCall Get(string address, params ReadOnlySpan<WebHeader> headers) => new("GET", address) { Headers = headers.ToArray() };
}

public sealed class WebAnswer(int status, IReadOnlyList<WebHeader> headers, Stream body) : IDisposable
{
    public int Status { get; } = status;
    public bool Good => Status is >= 200 and < 300;
    /// <summary>Can be read piece by piece while it arrives.</summary>
    public Stream Body { get; } = body;

    /// <summary>Empty when the header is missing.</summary>
    public string Header(string name)
    {
        foreach (var header in headers)
            if (header.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return header.Value;
        return "";
    }

    /// <param name="most">A longer answer is a fault: nobody may fill our memory.</param>
    public async Task<ReadOnlyMemory<byte>> ReadAllAsync(CancellationToken stop, int most = 8 << 20)
    {
        var all = new ArrayBufferWriter<byte>(4096);
        while (true)
        {
            var read = await Body.ReadAsync(all.GetMemory(4096), stop).ConfigureAwait(false);
            if (read == 0) return all.WrittenMemory;
            all.Advance(read);
            if (all.WrittenCount > most) throw new WebFault(WebFaultKind.TooLarge, $"The answer is larger than {most / 1024} KB.");
        }
    }

    public void Dispose() => Body.Dispose();
}

public enum WebFaultKind : byte { NoConnection, Timeout, Certificate, Refused, Closed, TooLarge, Other }

/// <param name="status">HTTP status when a live connection was refused, otherwise 0.</param>
public sealed class WebFault(WebFaultKind kind, string message, int status = 0, Exception? inner = null) : IOException(message, inner)
{
    public WebFaultKind Kind { get; } = kind;
    public int Status { get; } = status;
    /// <summary>What the service wrote when it refused a live connection, its first few KB. Only this tells "no credit left" from "too fast". Empty when unknown.</summary>
    public string Answer { get; init; } = "";
}

/// <summary>What every <see cref="IWeb"/> checks before anything leaves this PC, and how all of them follow a file that has moved.</summary>
public static class WebRules
{
    /// <summary>Downloads are often sent on to another address, once or twice. Never followed to one without encryption: then the answer is the one that wanted it.</summary>
    public static async Task<WebAnswer> FollowAsync(this IWeb web, WebCall call, CancellationToken stop)
    {
        const int most = 5;
        for (var steps = 0; ; steps++)
        {
            var answer = await web.SendAsync(call, stop).ConfigureAwait(false);
            var hasMoved = steps < most && answer.Status is 301 or 302 or 303 or 307 or 308;
            if (!hasMoved || !Uri.TryCreate(new Uri(call.Address), answer.Header("Location"), out var next) || next.Scheme != Uri.UriSchemeHttps) return answer;
            answer.Dispose();
            call = call with { Address = next.AbsoluteUri };
        }
    }

    public static Uri Address(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var target) && target.Scheme is "https" or "http" or "wss" or "ws" ? target : throw new WebFault(WebFaultKind.Other, "This is not a web address.");

    /// <summary>Keys come from the user's clipboard, and a line break in one would smuggle in further headers.</summary>
    public static void Check(IReadOnlyList<WebHeader> headers)
    {
        foreach (var header in headers)
            if (header.Value.AsSpan().ContainsAnyExceptInRange(' ', '~')) throw new WebFault(WebFaultKind.Other, $"\"{header.Name}\" holds a letter that is not allowed there. If it is a key, copy it again.");
    }
}

public enum LiveMessageKind : byte { Text, Binary, Closed }

/// <param name="Data">The whole message, pieces already joined. Only valid until the next one is received.</param>
public readonly record struct LiveMessage(LiveMessageKind Kind, ReadOnlyMemory<byte> Data);

public interface ILiveSocket : IAsyncDisposable
{
    /// <summary>From any thread; messages leave in the order of the calls. The data is copied or sent before it returns.</summary>
    ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop);

    /// <summary>One reader at a time. After <see cref="LiveMessageKind.Closed"/> nothing comes any more.</summary>
    ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop);

    /// <summary>Why the other side closed; 0 and empty when it did not say.</summary>
    int CloseCode { get; }
    string CloseReason { get; }

    /// <summary>Hangs up without a goodbye. Some services take a goodbye as the end of the session and then repeat nothing of what was missed.</summary>
    ValueTask DropAsync() => DisposeAsync();
}
