using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>The driver's Twitch login: who he is, what he has allowed, and calls in his name.</summary>
internal sealed class TwitchAccount
{
    public const string Secret = "twitch";
    public const string ReadRight = "user:read:chat", WriteRight = "user:write:chat", MarkRight = "channel:manage:broadcast";
    private const string Api = "https://api.twitch.tv/helix/";
    private readonly Login _login;
    private readonly string _client;
    private readonly TimeProvider _time;
    private long _checkedAt;

    private TwitchAccount(Login login, string client, TimeProvider time) => (_login, _client, _time) = (login, client, time);

    public string UserId { get; private set; } = "";
    public string Name { get; private set; } = "";

    /// <returns>Null when nobody is signed in.</returns>
    public static TwitchAccount? Load(IWeb web, ISecretStore secrets, string client, TimeProvider time) =>
        Login.Load(web, secrets, "Twitch", Secret, CodeSignIn.Twitch.TokenAt) is { } login ? new TwitchAccount(login, client, time) : null;

    public void Retire() => _login.Retire();

    public bool Ended => _login.Ended;

    /// <summary>Only what is switched on: Twitch forbids asking for more "for later".</summary>
    public static string RightsFor(bool replies, bool marks) => ReadRight + (replies ? " " + WriteRight : "") + (marks ? " " + MarkRight : "");

    public bool Allows(string rights) => rights.Split(' ').All(_login.Allows);

    /// <summary>Twitch demands this at every start and once an hour, and may close the app's account without it. In between it asks nothing, so call it often.</summary>
    public async Task CheckAsync(CancellationToken stop)
    {
        if (UserId.Length > 0 && _time.GetElapsedTime(_checkedAt).TotalHours < 1) return;
        try
        {
            _login.SaveAgain();
            using var answer = await _login.SendAsync(WebCall.Get("https://id.twitch.tv/oauth2/validate"), stop, scheme: "OAuth").ConfigureAwait(false);
            if (answer.Status == 401) throw new ChatException("The Twitch login has ended. Please sign in again.");
            if (!answer.Good) throw new WebFault(WebFaultKind.Other, $"Twitch did not check the login ({answer.Status}).");
            var who = await answer.JsonAsync(stop).ConfigureAwait(false);
            (UserId, Name, _checkedAt) = (who.Text("user_id"), who.Text("login"), _time.GetTimestamp());
        }
        catch (WebFault) when (UserId.Length > 0)
        {
            // A hiccup of the check is no reason to cut a line that works. Ask again in five minutes.
            _checkedAt = _time.GetTimestamp() - (long)(55 * 60 * (double)_time.TimestampFrequency);
        }
    }

    public Task<(int Status, JsonElement Body)> GetAsync(string path, CancellationToken stop) => CallAsync(WebCall.Get(Api + path), stop);

    public Task<(int Status, JsonElement Body)> PostAsync(string path, Action<Utf8JsonWriter> fields, CancellationToken stop) => CallAsync(new WebCall("POST", Api + path) { Body = Json.Write(fields) }, stop);

    private async Task<(int, JsonElement)> CallAsync(WebCall call, CancellationToken stop)
    {
        using var answer = await _login.SendAsync(call with { Headers = [new WebHeader("Client-Id", _client)] }, stop).ConfigureAwait(false);
        return (answer.Status, await answer.JsonAsync(stop).ConfigureAwait(false));
    }
}
