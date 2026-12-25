using System.Runtime.CompilerServices;
using System.Text.Json;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Tests;

/// <summary>Gives the answers that a test has written down.</summary>
internal sealed class ScriptedBrain : IBrain
{
    private readonly Queue<(StopReason Reason, string Text, ToolCall[] Calls, AiException? Fault)> _answers = [];
    public List<BrainRequest> Asked { get; } = [];
    public string Provider => "anthropic";
    public void Says(params ToolCall[] calls) => _answers.Enqueue((StopReason.NeedsTools, "", calls, null));
    public void Says(StopReason reason, string text) => _answers.Enqueue((reason, text, [], null));
    public void Fails(AiException fault) => _answers.Enqueue((default, "", [], fault));
    public IReadOnlyList<string> Recommended(bool quick) => ["model"];
    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult(Recommended(false));
    public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

    public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
    {
        await Task.Yield();
        Asked.Add(request with { History = [.. request.History] });
        var (reason, text, calls, fault) = _answers.Dequeue();
        if (fault is not null) throw fault;
        if (text.Length > 0) yield return new BrainText(text);
        yield return new BrainDone(reason, new BrainTurn(request.CacheKey, request.Model, text, calls, default(JsonElement)));
    }
}
