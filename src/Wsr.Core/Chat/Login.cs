using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>
/// A login with two keys: one for the calls, which ends after a few hours, and one that fetches the next pair. Twitch's
/// second key works exactly once: whoever uses it twice, or loses the answer, is signed out. So there is one renewal at a
/// time, nothing interrupts it, and the new pair is on the disk before it is used.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "The semaphore gives out no handle, so there is nothing to free.")]
internal sealed class Login
{
    private readonly IWeb _web;
    private readonly ISecretStore _secrets;
    private readonly string _service, _secret, _renewAt;
    private readonly SemaphoreSlim _renewing = new(1);
    private volatile Keys _keys;
    private bool _unsaved;
    private volatile bool _retired, _ended;

    private sealed record Keys(string Access, string Renew, string Client, string ClientSecret, string Rights);

    private Login(IWeb web, ISecretStore secrets, string service, string secret, string renewAt, Keys keys) =>
        (_web, _secrets, _service, _secret, _renewAt, _keys) = (web, secrets, service, secret, renewAt, keys);

    /// <param name="secret">Name in the secret store.</param>
    /// <returns>Null when nobody is signed in.</returns>
    public static Login? Load(IWeb web, ISecretStore secrets, string service, string secret, string renewAt)
    {
        return KeysIn(secrets.Read(secret)) is { } keys ? new Login(web, secrets, service, secret, renewAt, keys) : null;
    }

    private static Keys? KeysIn(string? stored)
    {
        // var json = Json.Parse(Encoding.UTF8.GetBytes(secrets.Read(secret) ?? ""));  // 261227-163136 CLA
        var json = Json.Parse(Encoding.UTF8.GetBytes(stored ?? ""));  // 261227-163136 CLA
        // return json.Text("access").Length == 0 ? null  // 261227-163136 CLA
        return json.Text("access").Length == 0 ? null : new Keys(json.Text("access"), json.Text("renew"), json.Text("client"), json.Text("clientSecret"), json.Text("rights"));  // 261227-163136 CLA
            // : new Login(web, secrets, service, secret, renewAt, new Keys(json.Text("access"), json.Text("renew"), json.Text("client"), json.Text("clientSecret"), json.Text("rights")));  // 261227-163136 CLA
            // removed  261227-163136 CLA
    }

    /// <summary>Keeps what a finished sign-in brought.</summary>
    public static void Store(ISecretStore secrets, string secret, JsonElement answer, string client, string clientSecret, string rights) =>
        secrets.Write(secret, AsText(new Keys(answer.Text("access_token"), answer.Text("refresh_token"), client, clientSecret, rights)));

    /// <summary>The key for the calls out of a stored login, to end it at the service.</summary>
    public static string KeyIn(string stored) => Json.Parse(Encoding.UTF8.GetBytes(stored)).Text("access");

    /// <summary>The id of the app with which it was made.</summary>
    public static string ClientIn(string stored) => Json.Parse(Encoding.UTF8.GetBytes(stored)).Text("client");

    /// <summary>Somebody has signed in anew: from now on this login must not write its keys over the new ones.</summary>
    public void Retire() => _retired = true;

    /// <summary>The service does not renew it any more: only signing in again helps.</summary>
    public bool Ended => _ended;

    public string Client => _keys.Client;
    public string ClientSecret => _keys.ClientSecret;

    public bool Allows(string right) => _keys.Rights.Split(' ').Contains(right);

    /// <summary>Sends the call with the key. When the service says the key has ended, the login is renewed and the call repeated once: a refused call has done nothing yet.</summary>
    public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop, string scheme = "Bearer")
    {
        var keys = _keys;
        var answer = await _web.SendAsync(With(keys), stop).ConfigureAwait(false);
        if (answer.Status != 401) return answer;
        answer.Dispose();
        await RenewAsync(keys, stop).ConfigureAwait(false);
        return await _web.SendAsync(With(_keys), stop).ConfigureAwait(false);

        WebCall With(Keys now) => call with { Headers = [.. call.Headers, new WebHeader("Authorization", $"{scheme} {now.Access}")] };
    }

    private async Task RenewAsync(Keys used, CancellationToken stop)
    {
        await _renewing.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(_keys, used)) return;
            // Another Windows user of this PC shares this sign-in and has renewed it already: the old key would end it for both.
            if (!_unsaved && !_retired && KeysIn(_secrets.Read(_secret)) is { } newer && newer.Access != used.Access)
            {
                _keys = newer;
                return;
            }
            var form = Json.Form(_renewAt, "grant_type", "refresh_token", "refresh_token", used.Renew, "client_id", used.Client);
            if (used.ClientSecret.Length > 0) form = Json.Form(_renewAt, "grant_type", "refresh_token", "refresh_token", used.Renew, "client_id", used.Client, "client_secret", used.ClientSecret);
            var (status, answer) = used.Renew.Length == 0 ? (401, default) : await _web.JsonAsync(form, CancellationToken.None).ConfigureAwait(false);
            _ended = status is 400 or 401 or 403;
            if (_ended) throw new ChatException($"The {_service} login has ended. Please sign in again.");
            if (status != 200 || answer.Text("access_token").Length == 0) throw new WebFault(WebFaultKind.Other, $"{_service} did not renew the login ({status}).");
            // Google sends its second key only once and goes on using it.
            var fresh = used with { Access = answer.Text("access_token"), Renew = answer.Text("refresh_token") is { Length: > 0 } next ? next : used.Renew };
            Save(fresh);
            _keys = fresh;
        }
        finally
        {
            _renewing.Release();
        }
    }

    /// <summary>A full disk must not end the chat of tonight: the keys then live in memory, and saving is tried again with <see cref="SaveAgain"/>.</summary>
    private void Save(Keys keys)
    {
        if (_retired) return;
        try
        {
            _secrets.Write(_secret, AsText(keys));
            _unsaved = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _unsaved = true;
            Log.Error($"saving the {_service} login", error);
        }
    }

    public void SaveAgain()
    {
        if (_unsaved) Save(_keys);
    }

    private static string AsText(Keys keys) => Encoding.UTF8.GetString(Json.Write(json =>
    {
        json.WriteString("access", keys.Access);
        json.WriteString("renew", keys.Renew);
        json.WriteString("client", keys.Client);
        json.WriteString("clientSecret", keys.ClientSecret);
        json.WriteString("rights", keys.Rights);
    }));
}
