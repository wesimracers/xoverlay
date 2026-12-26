using System.Text.Json;

namespace Wsr.Engineer.Ai;

/// <summary>How long a model may think before it answers. Off or Low while driving.</summary>
public enum ThinkDepth : byte { Off, Low, Medium, High }

public enum AiErrorKind : byte
{
    BadKey, SignInNeeded, NoCredit, LimitReached, RateLimited, Overloaded, BadRequest, Refused, Timeout, Network, Unknown,
}

public sealed record AiError(AiErrorKind Kind, string Code, string Message, TimeSpan? RetryAfter, bool Retryable);

public sealed class AiException(AiError error) : Exception(error.Message)
{
    public AiError Error { get; } = error;
}

public sealed record ToolSpec(string Name, string Description, JsonElement Schema);

public sealed record ToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>
/// What was used since the last report, never a running total. Nothing is counted twice: fresh, cached and newly cached
/// input are three separate numbers, and audio tokens are in none of them. Output includes hidden thinking.
/// </summary>
/// <param name="Provider">As in the settings: "openai" costs money per token, "openai-plan" does not.</param>
/// <param name="Guessed">Not counted by the service, for example because the answer was cut off: the cost is then an estimate too.</param>
public sealed record AiUsage(string Provider, string Model, long FreshTokens = 0, long CachedTokens = 0, long CacheWriteTokens = 0, long OutputTokens = 0,
    long AudioInTokens = 0, long CachedAudioTokens = 0, long AudioOutTokens = 0, double Seconds = 0, long Characters = 0, decimal? CostUsd = null, bool Guessed = false);

/// <summary>
/// Every service reports here what it used: answers, warm-ups, hearing, speaking, and also what was cut off half-way
/// (report it in a finally block).
/// </summary>
public interface ISpending
{
    void Add(AiUsage usage);

    /// <summary>False when the driver's own limit is reached: start nothing that costs money.</summary>
    bool MaySpend { get; }
}

/// <summary>The engineer's read-only view of the secret store. A sign-in is renewed inside when it is about to end.</summary>
public interface ICredentials
{
    bool Has(string provider);

    ValueTask<string> GetAsync(string provider, CancellationToken stop);

    /// <summary>The service did not accept this one although it looked good. A sign-in renews itself at the next call; a key stays as it is.</summary>
    void Refused(string provider, string secret) { }
}
