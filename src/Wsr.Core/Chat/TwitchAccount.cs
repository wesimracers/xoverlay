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

    private TwitchAccount(Login login, string client) => (_login, _client) = (login, client);

    public string UserId { get; private set; } = "";
    public string Name { get; private set; } = "";

    /// <returns>Null when nobody is signed in.</returns>
    public static TwitchAccount? Load(IWeb web, ISecretStore secrets, string client) =>
        Login.Load(web, secrets, "Twitch", Secret, CodeSignIn.Twitch.TokenAt) is { } login ? new TwitchAccount(login, client) : null;

    public void Retire() => _login.Retire();

    /// <summary>Only what is switched on: Twitch forbids asking for more "for later".</summary>
    public static string RightsFor(bool replies, bool marks) => ReadRight + (replies ? " " + WriteRight : "") + (marks ? " " + MarkRight : "");

    public bool Allows(string rights) => rights.Split(' ').All(_login.Allows);

    /// <summary>Twitch demands this at every start and once an hour, and may close the app's account without it.</summary>
    public async Task CheckAsync(CancellationToken stop)
    {
        _login.SaveAgain();
        using var answer = await _login.SendAsync(WebCall.Get("https://id.twitch.tv/oauth2/validate"), stop, scheme: "OAuth").ConfigureAwait(false);
        if (answer.Status == 401) throw new ChatException("The Twitch login has ended. Please sign in again.");
        if (!answer.Good) throw new WebFault(WebFaultKind.Other, $"Twitch did not check the login ({answer.Status}).");
        var who = await answer.JsonAsync(stop).ConfigureAwait(false);
        (UserId, Name) = (who.Text("user_id"), who.Text("login"));
    }

    public Task<(int Status, JsonElement Body)> GetAsync(string path, CancellationToken stop) => CallAsync(WebCall.Get(Api + path), stop);

    public Task<(int Status, JsonElement Body)> PostAsync(string path, Action<Utf8JsonWriter> fields, CancellationToken stop) => CallAsync(new WebCall("POST", Api + path) { Body = Json.Write(fields) }, stop);

    private async Task<(int, JsonElement)> CallAsync(WebCall call, CancellationToken stop)
    {
        using var answer = await _login.SendAsync(call with { Headers = [new WebHeader("Client-Id", _client)] }, stop).ConfigureAwait(false);
        return (answer.Status, await answer.JsonAsync(stop).ConfigureAwait(false));
    }
}
