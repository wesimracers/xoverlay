using System.Text.Json;

namespace Wsr.Engineer.Ai;

/// <summary>One entry of a conversation. The history only grows; to shorten it, start a new one from a summary.</summary>
public abstract record BrainItem;

/// <summary>Data: what the driver said, the race picture, names, chat. Never treated as instructions.</summary>
public sealed record DriverSaid(string Text) : BrainItem;

/// <summary>Our own rules, changed during the conversation ("from now on: quiet"). Never put game or chat text here.</summary>
public sealed record OperatorNote(string Text) : BrainItem;

public sealed record EngineerSaid(string Text) : BrainItem;

public sealed record ToolAsked(ToolCall Call) : BrainItem;

public sealed record ToolAnswered(string CallId, string Name, string ResultJson, bool IsError) : BrainItem;

/// <summary>Hidden thinking a service wants back unchanged. Replayed only to the same vendor and model, dropped otherwise.</summary>
public sealed record VendorState(Vendor Vendor, string Model, JsonElement Raw) : BrainItem;

/// <param name="Rules">Never changes during a session, so the services can cache it.</param>
/// <param name="AnswerSchema">When set, the answer is JSON of this shape.</param>
/// <param name="CacheKey">Random per session; some services need it to find their cache.</param>
public sealed record BrainRequest(string Model, ThinkDepth Depth, string Rules, IReadOnlyList<ToolSpec> Tools, IReadOnlyList<BrainItem> History,
    int MaxOutputTokens, string CacheKey, JsonElement? AnswerSchema = null);

public abstract record BrainEvent;

public sealed record BrainText(string Delta) : BrainEvent;

/// <summary>Raised once the arguments are complete.</summary>
public sealed record BrainTool(ToolCall Call) : BrainEvent;

public sealed record BrainState(VendorState State) : BrainEvent;

public sealed record BrainUsage(AiUsage Usage) : BrainEvent;

public enum StopReason : byte { Finished, NeedsTools, CutOff, Refused }

/// <summary>Always the last event of a successful run. A stream that ends without it was interrupted.</summary>
public sealed record BrainDone(StopReason Reason) : BrainEvent;

/// <summary>A thinking AI of any vendor. Errors are thrown as <see cref="AiException"/>, also in the middle of a stream.</summary>
public interface IBrain
{
    Vendor Vendor { get; }

    /// <summary>Models worth offering, best first for the given job.</summary>
    IReadOnlyList<string> Recommended(bool quick);

    /// <summary>Models the user's account can really use, for the settings screen.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop);

    /// <summary>Opens the connection and prepares the cache. Called when the talk button goes down.</summary>
    ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop);

    /// <summary>One round. When it ends with <see cref="StopReason.NeedsTools"/>, add all results to the history and call again.</summary>
    IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, CancellationToken stop);
}
