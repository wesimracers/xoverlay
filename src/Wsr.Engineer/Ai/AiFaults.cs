using System.Globalization;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai;

/// <summary>Everything that can go wrong with a service, as one kind of error with one sentence for the driver.</summary>
internal static class AiFaults
{
    /// <summary>What the parts of our requests are called.</summary>
    private static readonly string[] RequestParts =
        ["messages", "input", "system", "system_instruction", "tools", "tool_choice", "thinking", "reasoning", "generation_config", "output_config", "response_format", "max_tokens", "max_output_tokens", "setup"];

    public static string NameOf(string provider) => AiServices.All.FirstOrDefault(service => service.Id == provider)?.Name ?? provider;

    public static AiException New(AiErrorKind kind, string provider, string code, TimeSpan? wait = null)
    {
        var name = NameOf(provider);
        var text = kind switch
        {
            AiErrorKind.BadKey when code == "no_key" => $"There is no key for {name} yet. Add one on the engineer page.",
            AiErrorKind.BadKey => $"{name} does not accept your key. Check it on the engineer page.",
            AiErrorKind.SignInNeeded => $"Sign in to {name} again on the engineer page.",
            AiErrorKind.NoCredit => $"Your credit at {name} is used up. Add some on their website or choose another service.",
            AiErrorKind.LimitReached => $"A limit of your {name} account is reached. Raise it on their website or choose another service.",
            AiErrorKind.RateLimited => $"{name} asks for a short break.",
            AiErrorKind.Overloaded => $"{name} is overloaded at the moment.",
            AiErrorKind.BadRequest => $"{name} did not accept the request. Another model may work.",
            AiErrorKind.Refused => $"{name} does not want to answer this.",
            AiErrorKind.Timeout => $"{name} did not answer in time.",
            AiErrorKind.Network => $"No connection to {name}.",
            _ => $"{name} has a problem at the moment.",
        };
        var again = kind is AiErrorKind.RateLimited or AiErrorKind.Overloaded or AiErrorKind.Timeout or AiErrorKind.Network or AiErrorKind.Unknown;
        return new AiException(new AiError(kind, code, text, wait, again));
    }

    /// <summary>The driver has set this limit himself: nothing that costs money is started any more.</summary>
    public static AiException OwnLimit() =>
        new(new AiError(AiErrorKind.LimitReached, "own_limit", "Your spending limit is reached. You can raise it on the engineer page.", null, false));

    public static AiException From(IOException error, string provider) => error switch
    {
        WebFault { Kind: WebFaultKind.Refused } refused when AiJson.TryParse(Encoding.UTF8.GetBytes(refused.Answer), out var said) => From(said, provider, refused.Status),
        // Without a text nothing says why. For xAI a wrong key is a 400 like any other fault, and the rest of what we send there is always the same.
        WebFault { Kind: WebFaultKind.Refused, Status: 400 } when provider == "xai" => New(AiErrorKind.BadKey, provider, "HTTP 400"),
        WebFault { Kind: WebFaultKind.Refused, Status: 404 } => NoModel(provider, "HTTP 404"),
        WebFault { Kind: WebFaultKind.Refused } refused => New(KindOf(refused.Status, "", "", null), provider, $"HTTP {refused.Status}"),
        WebFault { Kind: WebFaultKind.Timeout } => New(AiErrorKind.Timeout, provider, "timeout"),
        WebFault { Kind: WebFaultKind.Certificate } => new(new AiError(AiErrorKind.Network, "certificate", $"The connection to {NameOf(provider)} is not safe. Check the date and time of this PC.", null, Retryable: false)),
        _ => New(AiErrorKind.Network, provider, (error as WebFault)?.Kind.ToString() ?? "cut_off"),
    };

    /// <summary>A live connection that the other side has ended.</summary>
    public static AiException Closed(ILiveSocket socket, string provider)
    {
        var kind = KindOf(0, "", socket.CloseReason, null);
        if (kind == AiErrorKind.Unknown) kind = socket.CloseCode switch { 1007 => AiErrorKind.BadRequest, 1008 => AiErrorKind.BadKey, 1011 or 1013 => AiErrorKind.Overloaded, _ => AiErrorKind.Network };
        return Logged(kind, provider, $"closed {socket.CloseCode}", socket.CloseReason);
    }

    /// <summary>Reads and closes an answer that is not good.</summary>
    public static async Task<AiException> FromAsync(WebAnswer answer, string provider, CancellationToken stop)
    {
        using (answer)
        {
            _ = AiJson.TryParse((await answer.ReadAllAsync(stop, most: 1 << 20)).Span, out var root);
            return From(root, provider, answer.Status, WaitOf(answer, DateTimeOffset.UtcNow));
        }
    }

    /// <param name="status">0 = in the middle of an answer that had begun well.</param>
    public static AiException From(JsonElement root, string provider, int status = 0, TimeSpan? wait = null)
    {
        // In use are {"error":{"type","code","message"}}, the same inside a list, {"code","error":"text"} and {"code","message"}.
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0];
        var error = root.At("error");
        var text = error.ValueKind switch { JsonValueKind.String => root.Text("error"), JsonValueKind.Object => error.Text("message"), _ => root.Text("message") };
        string[] names = [error.At("details").Text("error_code"), error.Text("code"), error.Text("status"), error.Text("type"), root.Text("code"), status > 0 ? $"HTTP {status}" : "error"];
        var code = names.First(name => name.Length > 0);
        var fault = Logged(KindOf(status, code, text, wait), provider, code, text, wait);
        return fault.Error.Kind == AiErrorKind.BadRequest && (status == 404 || code is "model_not_found" or "not_found_error" or "not_found") ? NoModel(provider, code, wait) : fault;
    }

    private static AiException NoModel(string provider, string code, TimeSpan? wait = null) =>
        new(new AiError(AiErrorKind.BadRequest, code, $"{NameOf(provider)} does not have this model, or not any more. Choose another one on the engineer page.", wait, false) { NoModel = true });

    /// <summary>
    /// The words of a service can repeat the name of a driver or tell something about the account. Only those that are the
    /// name of a part of our request go to the log, for example "messages.3.content.0".
    /// </summary>
    private static AiException Logged(AiErrorKind kind, string provider, string code, string text, TimeSpan? wait = null)
    {
        var places = text.Split([' ', '\'', '"', '`', ':', ',']).Where(word => RequestParts.Contains(word.Split('.', '[')[0])).Distinct().Take(5);
        Log.Warn($"{provider}: {kind}, {string.Join(' ', places.Prepend(code))}");
        return New(kind, provider, code, wait);
    }

    private static AiErrorKind KindOf(int status, string code, string text, TimeSpan? wait)
    {
        bool Says(string words) => text.Contains(words, StringComparison.OrdinalIgnoreCase);

        return code switch
        {
            "enforced_spend_limit_reached" or "quota_exceeded" => AiErrorKind.LimitReached,
            "billing_error" or "payment_required" => AiErrorKind.NoCredit,
            "safety" or "recitation" or "language" or "prohibited_content" or "spii" or "blocklist" or "content_blocked" => AiErrorKind.Refused,
            "authentication_error" or "authentication" or "permission_error" or "permission_denied" => AiErrorKind.BadKey,
            "rate_limit_error" or "rate_limit_exceeded" or "too_many_requests" or "slow_down" => AiErrorKind.RateLimited,
            "overloaded_error" or "service_unavailable" => AiErrorKind.Overloaded,
            "timeout_error" or "deadline_exceeded" or "gateway_timeout" => AiErrorKind.Timeout,
            // Here one number stands for different things, and only the words tell them apart.
            _ when Says("usage limits") || Says("spending limit") || (Says("current quota") && wait is null) => AiErrorKind.LimitReached,
            _ when Says("credits") || Says("credit balance") => AiErrorKind.NoCredit,
            _ when Says("usage guidelines") => AiErrorKind.Refused,
            _ when Says("API key") => AiErrorKind.BadKey,
            _ when Says("not found") || code is "invalid_request" or "invalid_request_error" or "parameter_unknown" or "model_not_found" => AiErrorKind.BadRequest,
            _ when Says("inactivity") => AiErrorKind.Timeout,
            _ => status switch
            {
                401 or 403 => AiErrorKind.BadKey,
                402 => AiErrorKind.NoCredit,
                429 => AiErrorKind.RateLimited,
                502 or 503 or 529 => AiErrorKind.Overloaded,
                408 or 504 => AiErrorKind.Timeout,
                >= 400 and < 500 => AiErrorKind.BadRequest,
                _ => AiErrorKind.Unknown,
            },
        };
    }

    /// <summary>How long the service wants us to wait: "Retry-After-Ms" goes first, then "Retry-After" as seconds or as a date. Null when neither makes sense.</summary>
    public static TimeSpan? WaitOf(WebAnswer answer, DateTimeOffset now)
    {
        if (double.TryParse(answer.Header("retry-after-ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms is >= 0 and < 1e9) return TimeSpan.FromMilliseconds(ms);
        var text = answer.Header("retry-after");
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and < 1e6) return TimeSpan.FromSeconds(seconds);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at > now ? at - now : null;
    }
}
