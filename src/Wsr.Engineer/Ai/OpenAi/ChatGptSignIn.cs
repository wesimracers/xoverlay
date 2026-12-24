using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai.OpenAi;

/// <param name="Email">To show which account it is.</param>
/// <param name="PlanAllowed">False: signed in, but the driver did not allow this app to use the plan.</param>
public sealed record ChatGptAccount(string Email, bool PlanAllowed);

/// <summary>
/// "Sign in with ChatGPT" for open-source apps on the driver's own PC: thinking is then paid by the ChatGPT plan. It gives
/// text only, never voice, and may only be used with OpenAI's public address. Nobody has to register anything: the first
/// sign-in does that by itself, and the number it returns is kept so that the driver's account does not fill up with copies.
/// </summary>
/// <param name="openBrowser">Opens an address in the driver's own browser. Never log it: it can contain the identity.</param>
public sealed class ChatGptSignIn(IWeb web, ISecretStore secrets, Action<string> openBrowser, TimeProvider? clock = null) : IDisposable
{
    private const string Issuer = "https://auth.openai.com", Resource = "https://api.openai.com/v1";
    private const string LoginSecret = OpenAiModels.Plan, AppSecret = $"{OpenAiModels.Plan}-app";
    private const string PlanScope = "chatgpt.tokens.use.direct", Scopes = $"openid profile email offline_access resource.invoke {PlanScope}";
    private const string CallbackPath = "/auth/callback";
    private static readonly TimeSpan DriverTime = TimeSpan.FromMinutes(10);
    /// <summary>A sign-in is renewed this long before it ends, and clocks may differ by as much.</summary>
    private const int Margin = 300;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>A renewal key works once. Two renewals at the same time would end the sign-in.</summary>
    private readonly SemaphoreSlim _one = new(1);
    private Login? _login;
    private bool _unsaved, _refused;

    /// <summary>This installation, and the number OpenAI gave it for one account. Survives signing out.</summary>
    internal sealed record App(string Host, string Client = "", string Subject = "", string Email = "");

    /// <param name="Expires">Seconds since 1970, like <paramref name="Earliest"/>: no renewal before that.</param>
    internal sealed record Login(string Client, string Email, bool Plan, string Access, string Refresh, string Identity, long Expires, long Earliest);

    /// <summary>Null when nobody is signed in.</summary>
    public ChatGptAccount? Account => (_login ?? Load()) is { } login ? new ChatGptAccount(login.Email, login.Plan) : null;

    /// <summary>
    /// Opens the browser and waits until the driver has decided there, ten minutes at most. The account that was active
    /// stays active until the new one is complete.
    /// </summary>
    /// <param name="otherAccount">True registers anew, for another ChatGPT account than last time.</param>
    /// <exception cref="AiException">With a sentence for the driver. Nothing has changed then.</exception>
    public async Task<ChatGptAccount> SignInAsync(bool otherAccount, CancellationToken stop)
    {
        var app = Read(AppSecret, SignInJson.Default.App);
        if (app is null) Save(app = new App($"urn:uuid:{Guid.NewGuid()}"));
        if (otherAccount) app = new App(app.Host);
        string state = Secret(), nonce = Secret(), verifier = Secret();
        var decided = new TaskCompletionSource<IReadOnlyDictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = "";
        using var page = Listen(request => Answer(request, host, state, decided));
        host = $"127.0.0.1:{page.Port}";
        openBrowser(Address(app, $"http://{host}{CallbackPath}", state, nonce, verifier));

        IReadOnlyDictionary<string, string> back;
        try
        {
            back = await decided.Task.WaitAsync(DriverTime, _clock, stop).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw Failed(AiErrorKind.Timeout, "sign_in_timeout", "The sign-in took too long. Please try again.");
        }
        if (back.TryGetValue("error", out var no))
            throw no == "access_denied" ? Failed(AiErrorKind.SignInNeeded, no, "You did not allow it, so nothing was changed.") : Failed(AiErrorKind.Unknown, "sign_in_failed", "OpenAI did not finish the sign-in. Please try again.");
        var issued = back.GetValueOrDefault("client_id", app.Client);
        if (issued.Length == 0 || !back.TryGetValue("code", out var code)) throw Failed(AiErrorKind.Unknown, "sign_in_incomplete", "OpenAI did not finish the sign-in. Please try again.");
        if (app.Client.Length > 0 && issued != app.Client) throw OtherAccount();
        // Before anything can go wrong below, or the next attempt would register a second time.
        Save(app = app with { Client = issued });

        using var answer = await AskAsync("oauth/token", stop, ("grant_type", "authorization_code"), ("client_id", issued), ("code", code), ("code_verifier", verifier),
            ("redirect_uri", $"http://{host}{CallbackPath}"), ("resource", Resource)).ConfigureAwait(false);
        var tokens = answer.RootElement;
        var (subject, email) = await IdentifyAsync(tokens.Text("id_token"), issued, nonce, stop).ConfigureAwait(false);
        if (app.Subject.Length > 0 && subject != app.Subject) throw OtherAccount();

        await _one.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            Keep(Taken(tokens, new Login(issued, email, Plan: false, "", "", "", 0, 0)));
        }
        finally
        {
            _one.Release();
        }
        Save(app with { Subject = subject, Email = email });
        return Account!;

        AiException OtherAccount() => Failed(AiErrorKind.SignInNeeded, "other_account", "That was a different ChatGPT account. To change it, choose \"Use another account\".");
    }

    /// <summary>
    /// What a call to OpenAI needs right now. Stopping only ends the waiting, never a renewal that is under way: its answer
    /// holds the only key to the next one.
    /// </summary>
    public async ValueTask<string> TokenAsync(CancellationToken stop) => (await CurrentAsync().WaitAsync(stop).ConfigureAwait(false)).Access;

    /// <summary>OpenAI did not accept it although its time is not up: the next call renews it.</summary>
    public void Refused(string token) => _refused |= token == _login?.Access;

    /// <summary>
    /// Ends the sign-in at OpenAI and forgets it here. False when OpenAI could not be reached: then the driver should also
    /// remove this app in ChatGPT, under Settings.
    /// </summary>
    public async Task<bool> SignOutAsync(CancellationToken stop)
    {
        await _one.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if ((_login ?? Load()) is not { } login) return true;
            var confirmed = false;
            for (var tries = 0; tries < 2 && !confirmed; tries++)
            {
                try
                {
                    using var _ = await AskAsync("oauth/revoke", stop, ("token", login.Refresh), ("token_type_hint", "refresh_token"), ("client_id", login.Client)).ConfigureAwait(false);
                    confirmed = true;
                }
                catch (AiException error) when (error.Error.Retryable)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), _clock, stop).ConfigureAwait(false);
                }
                catch (AiException)
                {
                    break;
                }
            }
            Forget();
            return confirmed;
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose() => _one.Dispose();

    // ---------- the browser ----------

    private static LocalServer Listen(Func<LocalRequest, LocalAnswer> answer)
    {
        try
        {
            return new LocalServer(IPAddress.Loopback, 1455, answer);
        }
        catch (SocketException)
        {
            return new LocalServer(IPAddress.Loopback, 0, answer);
        }
    }

    /// <summary>Every page in the browser could call this address. Only the one with our secret is the answer of OpenAI.</summary>
    private static LocalAnswer Answer(LocalRequest request, string host, string state, TaskCompletionSource<IReadOnlyDictionary<string, string>> decided)
    {
        if (request.Path != CallbackPath || request.Headers.GetValueOrDefault("Host") != host) return LocalAnswer.NotFound;
        if (request.Query.GetValueOrDefault("state") != state) return Page("This is not the sign-in that was started last. Please start again in wesimracers.", 400);
        decided.TrySetResult(request.Query);
        return Page(request.Query.ContainsKey("error") ? "Nothing was changed. You can close this page." : "Thank you. You can close this page and go back to wesimracers.");

        static LocalAnswer Page(string text, int status = 200) =>
            LocalAnswer.Text($"<!DOCTYPE html><html lang=\"en\"><meta charset=\"utf-8\"><title>wesimracers</title><body style=\"font:20px sans-serif;margin:15vh auto;max-width:30em;text-align:center\"><p>{text}</p></body></html>", status: status);
    }

    private string Address(App app, string callback, string state, string nonce, string verifier)
    {
        var again = app.Client.Length > 0;
        List<(string Name, string Value)> fields =
        [
            ("client_id", again ? app.Client : "dynamic_agent_client"), ("ext_agent_host_id", app.Host), ("response_type", "code"), ("redirect_uri", callback), ("scope", Scopes),
            ("resource", Resource), ("state", state), ("nonce", nonce), ("code_challenge", Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))), ("code_challenge_method", "S256"),
        ];
        if (!again) fields.Add(("agent_name_hint", "wesimracers"));
        else
        {
            if (app.Email.Length > 0) fields.Add(("login_hint", app.Email));
            if ((_login ?? Load()) is { } login && login.Client == app.Client)
            {
                fields.Add(("id_token_hint", login.Identity));
                // The driver said no to the plan last time and now asks for it.
                if (!login.Plan) fields.Add(("prompt", "consent"));
            }
        }
        return $"{Issuer}/api/accounts/authorize?{Joined(fields)}";
    }

    private static string Joined(IEnumerable<(string Name, string Value)> fields) => string.Join('&', fields.Select(field => $"{field.Name}={Uri.EscapeDataString(field.Value)}"));

    private static string Secret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    // ---------- the tokens ----------

    private long Seconds => _clock.GetUtcNow().ToUnixTimeSeconds();

    private async Task<Login> CurrentAsync()
    {
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_unsaved && _login is { } waiting) Keep(waiting);
            if ((_login ??= Load()) is not { } login) throw OpenAiCalls.Failed(OpenAiErrors.SignInAgain);
            if (!login.Plan) throw Failed(AiErrorKind.SignInNeeded, "plan_not_allowed", "You are signed in, but this app may not use your ChatGPT plan yet. Sign in again to allow it.");
            if (!Due(login)) return login;
            // Another Windows user, or a second copy of the app, may have renewed it already.
            if (!_unsaved && Load() is { } newer && newer.Refresh != login.Refresh)
            {
                (_login, _refused, login) = (newer, false, newer);
                if (!Due(login)) return login;
            }
            return await RenewAsync(login).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    private bool Due(Login login) => (_refused || Seconds >= login.Expires - Margin) && Seconds >= login.Earliest;

    private async Task<Login> RenewAsync(Login login)
    {
        try
        {
            using var answer = await AskAsync("oauth/token", CancellationToken.None, ("grant_type", "refresh_token"), ("client_id", login.Client), ("refresh_token", login.Refresh), ("resource", Resource)).ConfigureAwait(false);
            var renewed = Taken(answer.RootElement, login);
            Keep(renewed);
            return renewed;
        }
        catch (AiException error) when (IsFinal(error.Error.Code))
        {
            Forget();
            // OpenAI no longer knows this installation, so the next sign-in has to register again.
            if (error.Error.Code == "invalid_client" && Read(AppSecret, SignInJson.Default.App) is { } app) Save(new App(app.Host));
            throw;
        }
        // The service is away for a moment. What we have works a few minutes longer, and the key for the next try is still good.
        catch (AiException) when (Seconds < login.Expires && !_refused)
        {
            return login;
        }
    }

    /// <summary>What is missing in the answer stays as it was.</summary>
    private Login Taken(JsonElement tokens, Login before)
    {
        if (tokens.Text("access_token") is not { Length: > 0 } access) throw Failed(AiErrorKind.Unknown, "sign_in_incomplete", "OpenAI did not finish the sign-in. Please try again.");
        return before with
        {
            Access = access,
            Refresh = Or(tokens.Text("refresh_token"), before.Refresh),
            Identity = Or(tokens.Text("id_token"), before.Identity),
            Plan = tokens.Text("scope") is { Length: > 0 } scope ? scope.Split(' ').Contains(PlanScope) : before.Plan,
            Expires = Seconds + (tokens.Number("expires_in") is > 0 and var seconds ? seconds : 3600),
            Earliest = Moment(tokens.Inner("earliest_refresh_at")),
        };

        static string Or(string now, string before) => now.Length > 0 ? now : before;

        // Not described anywhere: a number of seconds, or a date.
        static long Moment(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number
            : value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), out var date) ? date.ToUnixTimeSeconds() : 0;
    }

    /// <summary>On disk first. With a full disk the app goes on with what it has in memory, and tries to save it at every call.</summary>
    private void Keep(Login login)
    {
        (_login, _refused) = (login, false);
        _unsaved = !Written(LoginSecret, JsonSerializer.Serialize(login, SignInJson.Default.Login));
    }

    private void Forget()
    {
        (_login, _unsaved, _refused) = (null, false, false);
        Written(LoginSecret, null);
    }

    private void Save(App app)
    {
        if (!Written(AppSecret, JsonSerializer.Serialize(app, SignInJson.Default.App))) throw Failed(AiErrorKind.Unknown, "not_saved", "The sign-in could not be saved. Is the disk full?");
    }

    private bool Written(string name, string? value)
    {
        try
        {
            secrets.Write(name, value);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("saving the ChatGPT sign-in", error);
            return false;
        }
    }

    private Login? Load() => Read(LoginSecret, SignInJson.Default.Login);

    private T? Read<T>(string name, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return secrets.Read(name) is { } text ? JsonSerializer.Deserialize(text, type) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------- the sign-in service ----------

    private async Task<JsonDocument> AskAsync(string what, CancellationToken stop, params (string Name, string Value)[] fields)
    {
        try
        {
            using var answer = await web.SendAsync(new WebCall("POST", $"{Issuer}/api/accounts/{what}")
            {
                Body = Encoding.ASCII.GetBytes(Joined(fields)),
                ContentType = "application/x-www-form-urlencoded",
                Patience = TimeSpan.FromSeconds(20),
            }, stop).ConfigureAwait(false);
            var body = await answer.ReadAllAsync(stop, most: 1 << 18).ConfigureAwait(false);
            if (answer.Good) return JsonDocument.Parse(body.Length > 0 ? body : "{}"u8.ToArray());
            var said = OpenAiErrors.Read(body);
            throw OpenAiCalls.Failed(IsFinal(said.Code) ? OpenAiErrors.SignInAgain with { Code = said.Code } : OpenAiErrors.From(said, answer.Status, plan: true));
        }
        catch (WebFault fault)
        {
            throw OpenAiCalls.Failed(OpenAiErrors.From(fault, plan: true));
        }
        catch (JsonException)
        {
            throw OpenAiCalls.Failed(OpenAiErrors.Unreadable);
        }
    }

    /// <summary>The key for the next renewal is dead. Everything else may pass, so the sign-in is kept.</summary>
    private static bool IsFinal(string code) =>
        code is "invalid_grant" or "invalid_client" or "invalid_refresh_token" or "token_expired" or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused";

    /// <summary>Who signed in. The identity counts only when it is signed by OpenAI, made for us, and an answer to this very attempt.</summary>
    private async Task<(string Subject, string Email)> IdentifyAsync(string identity, string client, string nonce, CancellationToken stop)
    {
        try
        {
            var parts = identity.Split('.');
            if (parts.Length != 3) throw NotGenuine();
            using var answer = await web.SendAsync(WebCall.Get($"{Issuer}/.well-known/jwks.json"), stop).ConfigureAwait(false);
            if (!answer.Good) throw OpenAiCalls.Failed(OpenAiErrors.Unreadable);
            using var keys = JsonDocument.Parse(await answer.ReadAllAsync(stop, most: 1 << 18).ConfigureAwait(false));
            using var head = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
            using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
            var key = keys.RootElement.GetProperty("keys").EnumerateArray().FirstOrDefault(key => key.Text("kid") == head.RootElement.Text("kid") && key.Text("kty") == "RSA");
            using var rsa = RSA.Create(new RSAParameters { Modulus = Base64Url.DecodeFromChars(key.Text("n")), Exponent = Base64Url.DecodeFromChars(key.Text("e")) });
            var genuine = head.RootElement.Text("alg") == "RS256" && rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var who = claims.RootElement;
            var forUs = who.Inner("aud") is { ValueKind: JsonValueKind.Array } several ? several.EnumerateArray().Any(one => one.GetString() == client) : who.Text("aud") == client;
            if (!genuine || !forUs || who.Text("iss") != Issuer || who.Text("nonce") != nonce || who.Text("sub").Length == 0) throw NotGenuine();
            if (who.Number("exp") + Margin < Seconds) throw Failed(AiErrorKind.Unknown, "wrong_clock", "The clock of this PC is wrong. Please set date and time, then sign in again.");
            return (who.Text("sub"), who.Text("email"));
        }
        catch (WebFault fault)
        {
            throw OpenAiCalls.Failed(OpenAiErrors.From(fault, plan: true));
        }
        catch (Exception error) when (error is JsonException or FormatException or CryptographicException or InvalidOperationException or KeyNotFoundException)
        {
            throw NotGenuine();
        }

        static AiException NotGenuine() => Failed(AiErrorKind.Unknown, "not_genuine", "This sign-in could not be verified, so it is not used. Please try again.");
    }

    private static AiException Failed(AiErrorKind kind, string code, string text) => OpenAiCalls.Failed(new AiError(kind, code, text, null, false));
}

[JsonSerializable(typeof(ChatGptSignIn.App))]
[JsonSerializable(typeof(ChatGptSignIn.Login))]
internal sealed partial class SignInJson : JsonSerializerContext;
