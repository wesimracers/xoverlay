using System.Text.Json;

namespace Wsr.Engineer.Ai;

public enum Vendor : byte { OpenAi, Anthropic, Google, XAi, Windows }

/// <summary>How long a model may think before it answers. Off or Low while driving.</summary>
public enum ThinkDepth : byte { Off, Low, Medium, High }

public enum AiErrorKind : byte
{
    BadKey, SignInNeeded, NoCredit, LimitReached, RateLimited, Overloaded, BadRequest, Refused, Timeout, Network, Unknown,
}

/// <summary>
/// Why a service did not answer. <paramref name="Message"/> is written for the driver: short, no codes, no keys, no
/// request content.
/// </summary>
/// <param name="Retryable">False = stop asking until the user has done something.</param>
public sealed record AiError(AiErrorKind Kind, string Code, string Message, TimeSpan? RetryAfter, bool Retryable);

public sealed class AiException(AiError error) : Exception(error.Message)
{
    public AiError Error { get; } = error;
}

/// <summary>A read-only look-up the model may ask for.</summary>
/// <param name="Schema">JSON schema of the arguments: an object, every property required, no additional ones.</param>
public sealed record ToolSpec(string Name, string Description, JsonElement Schema);

public sealed record ToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>What was used, in the units the services bill. <paramref name="CostUsd"/> only when the service itself says so.</summary>
public sealed record AiUsage(Vendor Vendor, string Model, long InputTokens, long CachedTokens, long OutputTokens, double VoiceSeconds, long AudioInTokens, long AudioOutTokens, long Characters, decimal? CostUsd);

/// <summary>Gives the key or access token of a service, fresh for every connection. Never log or keep it.</summary>
public interface ICredentials
{
    bool Has(string provider);

    ValueTask<string> GetAsync(string provider, CancellationToken stop);
}
