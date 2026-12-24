using System.Globalization;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// Turns every way OpenAI can fail into one kind and one sentence for the driver. The service's own sentences are never
/// passed on: they can contain a piece of the key or of the question.
/// </summary>
internal static class OpenAiErrors
{
    public static readonly AiError OwnLimit = new(AiErrorKind.LimitReached, "own_limit", "Your own spending limit is reached. You can raise it in the engineer settings.", null, false);
    public static readonly AiError NoConnection = new(AiErrorKind.Network, "network", "No connection to OpenAI. Please check your internet connection.", null, true);
    public static readonly AiError CutOff = new(AiErrorKind.Network, "cut_off", "The connection to OpenAI broke off in the middle.", null, true);
    public static readonly AiError TooSlow = new(AiErrorKind.Timeout, "timeout", "OpenAI took too long to answer.", null, true);
    public static readonly AiError Unreadable = new(AiErrorKind.Unknown, "unreadable", "OpenAI answered something this app cannot read. Please try again.", null, true);
    public static readonly AiError SignInAgain = new(AiErrorKind.SignInNeeded, "sign_in", "Your ChatGPT sign-in has ended. Please sign in again.", null, false);
    public static readonly AiError NoKey = new(AiErrorKind.BadKey, "no_key", "There is no OpenAI key yet, or it holds a character that cannot be part of one. Copy it again into the settings.", null, false);

    /// <param name="Code">The most exact word the service gives; empty when it gives none.</param>
    /// <param name="Param">Which part of our request it means.</param>
    public readonly record struct Said(string Code, string Type, string Param);

    /// <summary>
    /// All known shapes: {"error":{…}}, the entry {"type":"error",…} of a stream with or without an inner object, and
    /// {"error":"invalid_grant"} of the sign-in service. Anything else is empty.
    /// </summary>
    public static Said Read(JsonElement answer)
    {
        var error = answer.Inner("error") is { ValueKind: not JsonValueKind.Undefined } inner ? inner : answer;
        return error.ValueKind == JsonValueKind.String ? new Said(Word(answer.Text("error")), "", "") : new Said(Word(error.Text("code")), Word(error.Text("type")), Word(error.Text("param")));

        // Goes to the log, so a sentence in this place, with a key or a question in it, must not get through.
        static string Word(string text) => text.Length <= 60 && !text.AsSpan().ContainsAnyExceptInRange('!', '~') ? text : "";
    }

    public static Said Read(ReadOnlyMemory<byte> answer)
    {
        try
        {
            using var document = JsonDocument.Parse(answer);
            return Read(document.RootElement);
        }
        catch (JsonException)
        {
            return new Said("", "", "");
        }
    }

    /// <param name="status">Of the web answer, 0 when the error came inside a stream or a live connection.</param>
    /// <param name="wait">How long the service wants us to wait.</param>
    public static AiError From(Said said, int status, bool plan = false, TimeSpan? wait = null)
    {
        var code = said.Code.Length > 0 ? said.Code : said.Type is "" or "error" ? $"http_{status}" : said.Type;
        var known = said.Param.EndsWith("voice", StringComparison.Ordinal) ? NoVoice : ByWord(said.Code) ?? ByWord(said.Type) ?? ByStatus(status, plan);
        return new AiError(known.Kind, said.Param.Length > 0 ? $"{code} {said.Param}" : code, known.Text, known.Retryable ? wait : null, known.Retryable);
    }

    public static AiError From(IOException error, bool plan = false) => error is not WebFault fault ? CutOff : fault.Kind switch
    {
        WebFaultKind.Refused => From(Read(System.Text.Encoding.UTF8.GetBytes(fault.Answer)), fault.Status, plan),
        WebFaultKind.Timeout => TooSlow,
        WebFaultKind.Certificate => new(AiErrorKind.Network, "certificate", "The connection to OpenAI is not safe. Check the date and time of this PC, and programs that filter the internet.", null, false),
        WebFaultKind.Closed => CutOff,
        _ => NoConnection,
    };

    /// <summary>"Retry-After-Ms" goes first, then "Retry-After" as seconds or as a date. Null when neither makes sense.</summary>
    public static TimeSpan? Wait(WebAnswer answer, DateTimeOffset now)
    {
        if (double.TryParse(answer.Header("retry-after-ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms is >= 0 and < 1e9) return TimeSpan.FromMilliseconds(ms);
        var text = answer.Header("retry-after");
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and < 1e6) return TimeSpan.FromSeconds(seconds);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at > now ? at - now : null;
    }

    private readonly record struct Known(AiErrorKind Kind, string Text, bool Retryable = false);

    private static readonly Known
        BadKey = new(AiErrorKind.BadKey, "OpenAI does not accept this key. Check it in the settings, or make a new one."),
        NotAllowed = new(AiErrorKind.BadKey, "This OpenAI key is not allowed to do this. Give it more rights on the OpenAI page, or make a new one."),
        Overloaded = new(AiErrorKind.Overloaded, "OpenAI is overloaded right now. It usually works again after a short while.", Retryable: true),
        TooFast = new(AiErrorKind.RateLimited, "OpenAI asks us to slow down for a moment.", Retryable: true),
        Refused = new(AiErrorKind.Refused, "OpenAI does not want to answer this."),
        OurFault = new(AiErrorKind.BadRequest, "OpenAI did not accept the request. This is a fault in the app, please report it."),
        NoVoice = new(AiErrorKind.BadRequest, "OpenAI does not know this voice. Choose another one in the settings."),
        NoModel = new(AiErrorKind.BadRequest, "OpenAI does not offer this model to your account. Choose another one in the settings.");

    /// <summary>Empty credit and reached limits come with the same status as "too fast" (429), so the word decides before the number.</summary>
    private static Known? ByWord(string word) => word switch
    {
        "insufficient_quota" or "credit_balance_exhausted" or "billing_not_active" or "billing_hard_limit_reached" =>
            new(AiErrorKind.NoCredit, "Your OpenAI credit is used up. Add some on the OpenAI billing page."),
        "organization_spend_limit_exceeded" or "project_spend_limit_exceeded" or "api_key_spend_limit_exceeded" =>
            new(AiErrorKind.LimitReached, "The spending limit in your OpenAI account is reached. Raise it there, or wait until next month."),
        "organization_usage_limit_exceeded" =>
            new(AiErrorKind.LimitReached, "OpenAI's own monthly limit for your account is reached. You can ask OpenAI for a higher one."),
        "rate_limit_exceeded" or "rate_limit_error" or "slow_down" => TooFast,
        "server_is_overloaded" or "service_unavailable_error" or "server_error" => Overloaded,
        "invalid_api_key" or "missing_authorization" or "account_deactivated" => BadKey,
        "unsupported_country_region_territory" => new(AiErrorKind.BadKey, "OpenAI is not available in this country."),
        "model_not_found" or "invalid_model" => NoModel,
        "context_length_exceeded" => new(AiErrorKind.BadRequest, "This conversation has become too long. Please start a new one."),
        "invalid_prompt" or "content_filter" or "content" or "bio_policy" or "misalignment_policy_violation" => Refused,

        "subscription_sharing_user_not_eligible" => new(AiErrorKind.BadKey, "This ChatGPT account cannot share its plan with apps. Use another account or an API key."),
        "subscription_sharing_usage_limit_exceeded" =>
            new(AiErrorKind.LimitReached, "The limit of your ChatGPT plan is reached, or the limit you gave this app. See Settings, Usage in ChatGPT."),
        "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable" =>
            new(AiErrorKind.Overloaded, "OpenAI cannot check your ChatGPT plan right now. It usually works again after a short while.", Retryable: true),
        "subscription_sharing_invalid_user" => new(AiErrorKind.SignInNeeded, SignInAgain.Message),
        "subscription_sharing_unsupported_capability" or "subscription_sharing_route_not_supported"
            or "chatpass_v2_scope_not_authorized" or "chatpass_v2_invalid_authorization_context" => OurFault,
        _ when word.Contains("moderation", StringComparison.Ordinal) => Refused,
        _ => null,
    };

    private static Known ByStatus(int status, bool plan) => status switch
    {
        401 => plan ? new(AiErrorKind.SignInNeeded, SignInAgain.Message) : BadKey,
        403 => plan ? new(AiErrorKind.BadKey, "OpenAI does not allow this ChatGPT plan to be used here. Use another account or an API key.") : NotAllowed,
        404 => NoModel,
        408 or 504 => new(AiErrorKind.Timeout, "OpenAI took too long to answer.", Retryable: true),
        429 => TooFast,
        >= 500 => Overloaded,
        >= 400 => OurFault,
        _ => new(AiErrorKind.Unknown, "OpenAI had a problem with this. Please try again."),
    };
}
