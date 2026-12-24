using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai;

/// <summary>The way to one service with the driver's own key. Whatever goes wrong comes out as an <see cref="AiException"/>.</summary>
internal sealed class AiAccount(string provider, IWeb web, ICredentials credentials, ISpending spending)
{
    public string Provider => provider;

    /// <summary>The key, unless nothing may be started now.</summary>
    /// <param name="free">The call costs nothing, so the driver's spending limit does not matter.</param>
    public async ValueTask<string> KeyAsync(CancellationToken stop, bool free = false)
    {
        if (!free && !spending.MaySpend) throw AiFaults.OwnLimit();
        if (!credentials.Has(provider)) throw AiFaults.New(AiErrorKind.BadKey, provider, "no_key");
        return (await credentials.GetAsync(provider, stop)).Trim();
    }

    /// <summary>Returns only good answers.</summary>
    public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        try
        {
            var answer = await web.SendAsync(call, stop);
            return answer.Good ? answer : throw await AiFaults.FromAsync(answer, provider, stop);
        }
        catch (WebFault fault)
        {
            throw AiFaults.From(fault, provider);
        }
    }

    /// <summary>For short answers that come in one piece.</summary>
    public async Task<JsonElement> ReadAsync(WebCall call, CancellationToken stop)
    {
        using var answer = await SendAsync(call, stop);
        try
        {
            return AiJson.TryParse((await answer.ReadAllAsync(stop)).Span, out var root) ? root : throw AiFaults.New(AiErrorKind.Unknown, provider, "not_json");
        }
        catch (WebFault fault)
        {
            throw AiFaults.From(fault, provider);
        }
    }

    /// <summary>The entries of a streamed answer as they arrive. What is not JSON is left out, for example the closing "[DONE]".</summary>
    public async IAsyncEnumerable<JsonElement> EntriesAsync(WebAnswer answer, [EnumeratorCancellation] CancellationToken stop)
    {
        await using var entries = EventStream.ReadAsync(answer.Body, stop).GetAsyncEnumerator(stop);
        while (await NextAsync(entries))
            if (AiJson.TryParse(Encoding.UTF8.GetBytes(entries.Current.Data), out var entry)) yield return entry;
    }

    /// <summary>A live connection. The driver is talking or waiting meanwhile, so it opens quickly or not at all.</summary>
    public async Task<ILiveSocket> ConnectAsync(string address, WebHeader[] headers, CancellationToken stop)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            return await web.ConnectAsync(address, headers, patience.Token);
        }
        catch (WebFault fault)
        {
            throw AiFaults.From(fault, provider);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw AiFaults.New(AiErrorKind.Timeout, provider, "connect");
        }
    }

    public async ValueTask SendAsync(ILiveSocket socket, ReadOnlyMemory<byte> data, CancellationToken stop, bool binary = false)
    {
        try
        {
            await socket.SendAsync(data, binary, stop);
        }
        catch (WebFault fault)
        {
            throw AiFaults.From(fault, provider);
        }
    }

    /// <summary>The next message, empty when it is not JSON. Google sends its JSON as binary messages.</summary>
    /// <param name="patience">In seconds. Without it silence is fine, for example while the driver is still talking.</param>
    public async ValueTask<JsonElement> NextAsync(ILiveSocket socket, CancellationToken stop, int patience = -1)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        if (patience > 0) limit.CancelAfter(TimeSpan.FromSeconds(patience));
        try
        {
            var message = await socket.ReceiveAsync(limit.Token);
            if (message.Kind == LiveMessageKind.Closed) throw AiFaults.Closed(socket, provider);
            return AiJson.TryParse(message.Data.Span, out var json) ? json : default;
        }
        catch (WebFault fault)
        {
            throw AiFaults.From(fault, provider);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw AiFaults.New(AiErrorKind.Timeout, provider, "silence");
        }
    }

    public void Bill(AiUsage usage) => spending.Add(usage);

    private async ValueTask<bool> NextAsync(IAsyncEnumerator<StreamedEvent> entries)
    {
        try
        {
            return await entries.MoveNextAsync();
        }
        catch (WebFault fault)
        {
            throw AiFaults.From(fault, provider);
        }
        catch (IOException)
        {
            throw AiFaults.New(AiErrorKind.Network, provider, "cut_off");
        }
    }
}
