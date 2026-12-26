using System.Text.Json;

namespace Wsr.Engineer.Ai;

/// <summary>One entry of a conversation. The history only grows; to shorten it, start a new one from a summary.</summary>
public abstract record BrainItem;

/// <summary>The driver's own words: the only text a brain may take orders from.</summary>
public sealed record DriverSaid(string Text) : BrainItem;

/// <summary>Race picture, names, chat. Data only: a brain marks it as untrusted (Claude: as the result of a look-up).</summary>
public sealed record RaceFacts(string Json) : BrainItem;

/// <summary>Our own rules, changed during the conversation ("from now on: quiet"). Never put game or chat text here.</summary>
public sealed record OperatorNote(string Text) : BrainItem;

/// <summary>Said without a brain, or the part of a cut-off answer that was heard.</summary>
public sealed record EngineerSaid(string Text) : BrainItem;

/// <summary>
/// One whole answer, made by the brain itself. Raw = the service's own items in their order; it goes back unchanged when
/// model and cache key are the same, everybody else gets Text and Calls.
/// </summary>
public sealed record BrainTurn(string CacheKey, string Model, string Text, IReadOnlyList<ToolCall> Calls, JsonElement Raw) : BrainItem;

public sealed record ToolAnswered(string CallId, string Name, string ResultJson, bool IsError) : BrainItem;

/// <param name="Rules">Never changes during a conversation, so the services can cache it.</param>
/// <param name="Tools">Never changes either: one changed word makes Claude refuse the history. To stop look-ups use <paramref name="MayLookUp"/>.</param>
/// <param name="MaxOutputTokens">Length of the visible answer. The brain adds room for hidden thinking.</param>
/// <param name="CacheKey">Random per conversation.</param>
/// <param name="MayLookUp">False in the last round: answer with what is there.</param>
public sealed record BrainRequest(string Model, Manner Manner, string Rules, IReadOnlyList<ToolSpec> Tools, IReadOnlyList<BrainItem> History,
    int MaxOutputTokens, string CacheKey, JsonElement? AnswerSchema = null, bool MayLookUp = true)
{
    /// <summary>What belongs to the rules and is another one from talk to talk, for example the language. It stands behind them, so that the services find the long part in front of it again.</summary>
    public string Ending { get; init; } = "";

    /// <summary>Both, for a service that finds the beginning of a text again by itself.</summary>
    /// <param name="own">What this service needs to be told, the same in every talk.</param>
    public string WholeRules(string own = "") => string.Join("\n\n", ((string[])[Rules, own, Ending]).Where(static part => part.Length > 0));

    /// <summary>What seldom changes in the race, as JSON. It goes before the conversation, so the services keep it like the rules. Empty = nothing.</summary>
    public string Background { get; init; } = "";

    /// <summary>So many entries at the start of the history will come again with the next question: the services shall remember them. <see cref="int.MaxValue"/> = the talk only grows.</summary>
    public int Lasting { get; init; }

    /// <summary>The driver is in the car and waits for the voice. Nobody waits for a summary or for the workshop like that.</summary>
    public bool IsWaitedFor { get; init; }
}

public abstract record BrainEvent;

public sealed record BrainText(string Delta) : BrainEvent;

public enum StopReason : byte { Finished, NeedsTools, CutOff, Refused }

/// <summary>
/// Always the last event of a successful run. Put <paramref name="Turn"/> into the history as it is. When it asks for
/// look-ups, add it together with all answers in one step or not at all: an unanswered call breaks every later question.
/// </summary>
public sealed record BrainDone(StopReason Reason, BrainTurn Turn) : BrainEvent;

public interface IBrain
{
    /// <summary>As in the settings: "openai", "openai-plan", "anthropic", "google", "xai".</summary>
    string Provider { get; }

    /// <summary>The driver pays nothing more for it: his spending limit does not matter.</summary>
    bool CostsNothing => false;

    /// <summary>The models we know, the best start first.</summary>
    /// <param name="quick">For the other AI that answers while he drives.</param>
    IReadOnlyList<string> Recommended(bool quick);

    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop);

    ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop);

    IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, CancellationToken stop);
}
