using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>
/// Sign-in with a code: the driver allows it in his normal browser, or on his phone, while we ask the service every few
/// seconds whether he has. No password and no secret of ours is involved.
/// </summary>
/// <param name="RightsField">Twitch names it "scopes" here and "scope" everywhere else.</param>
/// <param name="Site">The only site the browser may be sent to.</param>
internal sealed record CodeSignIn(string Service, string StartAt, string TokenAt, string RightsField, string Site)
{
    public static readonly CodeSignIn Twitch = new("Twitch", "https://id.twitch.tv/oauth2/device", "https://id.twitch.tv/oauth2/token", "scopes", "www.twitch.tv");

    /// <param name="show">Gets the address for the browser and the code to compare.</param>
    /// <returns>The answer with the keys.</returns>
    public async Task<JsonElement> RunAsync(IWeb web, string client, string rights, Action<string, string> show, TimeProvider time, CancellationToken stop)
    {
        var (status, start) = await web.JsonAsync(Json.Form(StartAt, "client_id", client, RightsField, rights), stop).ConfigureAwait(false);
        var link = start.Text("verification_uri_complete") is { Length: > 0 } complete ? complete : start.Text("verification_uri");
        if (status != 200 || !Uri.TryCreate(link, UriKind.Absolute, out var page) || page.Scheme != "https" || page.Host != Site) throw new ChatException($"{Service} did not start the sign-in. Try again in a few minutes.");
        var code = start.Text("user_code");
        show(link, code.Length <= 12 ? code : "");
        var began = time.GetTimestamp();
        var lasts = start.Number("expires_in") is > 0 and var seconds ? Math.Min(seconds, 1800) : 600;
        var every = Math.Max(3, start.Number("interval") is > 0 and var wish ? wish : 5);
        while (await Line.SleepAsync(every, time, stop).ConfigureAwait(false))
        {
            if (time.GetElapsedTime(began).TotalSeconds > lasts) throw new ChatException($"The sign-in at {Service} took too long. Please start it again.");
            JsonElement answer;
            try
            {
                (status, answer) = await web.JsonAsync(Json.Form(TokenAt, "client_id", client, RightsField, rights, "device_code", start.Text("device_code"), "grant_type", "urn:ietf:params:oauth:grant-type:device_code"), stop).ConfigureAwait(false);
            }
            catch (WebFault)
            {
                continue;
            }
            if (status == 200 && answer.Text("access_token").Length > 0) return answer;
            var said = answer.Text("message") + answer.Text("error");
            if (said.Contains("slow_down", StringComparison.Ordinal)) every += 5;
            else if (status is 400 or 401 or 403 && !said.Contains("authorization_pending", StringComparison.Ordinal)) throw new ChatException($"{Service} says no: the sign-in was refused or is too old. Please start it again.");
        }
        throw new OperationCanceledException(stop);
    }
}

/// <summary>
/// Google's sign-in for programs: the browser comes back to a page on this PC that lives only that long. It needs a client
/// file of the user's own Google project, because YouTube counts its free quota per project and forbids keys in open source.
/// </summary>
internal static class GoogleSignIn
{
    public const string TokenAt = "https://oauth2.googleapis.com/token", Rights = "https://www.googleapis.com/auth/youtube.force-ssl";

    /// <summary>The file Google offers for a client of the type "Desktop app". Null when it is another file.</summary>
    public static (string Client, string Secret)? ReadFile(ReadOnlySpan<byte> file)
    {
        var client = Json.Parse(file).Get("installed");
        return client.Text("client_id").Length > 0 && client.Text("client_secret").Length > 0 ? (client.Text("client_id"), client.Text("client_secret")) : null;
    }

    /// <summary>
    /// The id and the secret of his own Google client by themselves, in the words of that file. A sign-in renews itself and is worth nothing on another PC, his client works on all of them: so this goes along in the
    /// backup, and with it he signs in again without looking for the file.
    /// </summary>
    public const string ClientName = "google-client";

    /// <summary>What was kept of his client. Null when there is nothing.</summary>
    public static (string Client, string Secret)? Kept(ISecretStore secrets) => ReadFile(Encoding.UTF8.GetBytes(secrets.Read(ClientName) ?? ""));

    public static void Keep(ISecretStore secrets, string client, string secret)
    {
        if (Kept(secrets) == (client, secret)) return;
        using var text = new MemoryStream();
        using (var json = new Utf8JsonWriter(text))
        {
            json.WriteStartObject();
            json.WriteStartObject("installed");
            json.WriteString("client_id", client);
            json.WriteString("client_secret", secret);
            json.WriteEndObject();
            json.WriteEndObject();
        }
        secrets.Write(ClientName, Encoding.UTF8.GetString(text.ToArray()));
    }

    /// <param name="rights">What the app may do there, <see cref="Rights"/> for the chat.</param>
    // public static async Task<JsonElement> RunAsync(IWeb web, string client, string clientSecret, Action<string, string> show, TimeProvider time, CancellationToken stop)  // 261226-110601 CLA
    public static async Task<JsonElement> RunAsync(IWeb web, string client, string clientSecret, string rights, Action<string, string> show, TimeProvider time, CancellationToken stop)  // 261226-110601 CLA
    {
        var proof = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48));
        var ours = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new LocalServer(IPAddress.Loopback, 0, request =>
        {
            if (request.Path != "/" || request.Query.GetValueOrDefault("state") != ours) return LocalAnswer.NotFound;
            reply.TrySetResult(request.Query.GetValueOrDefault("code", ""));
            return LocalAnswer.Text("<!doctype html><meta charset=utf-8><title>wesimracers</title><body style=\"background:#0e1116;color:#f2f4f7;font:18px sans-serif;text-align:center;padding-top:20vh\">Thank you. Close this page and go back to wesimracers.");
        });
        var back = $"http://127.0.0.1:{server.Port}";
        show("https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent&code_challenge_method=S256"
            // + $"&client_id={Uri.EscapeDataString(client)}&redirect_uri={Uri.EscapeDataString(back)}&scope={Uri.EscapeDataString(Rights)}&state={ours}&code_challenge={Challenge(proof)}", "");  // 261226-110601 CLA
            + $"&client_id={Uri.EscapeDataString(client)}&redirect_uri={Uri.EscapeDataString(back)}&scope={Uri.EscapeDataString(rights)}&state={ours}&code_challenge={Challenge(proof)}", "");  // 261226-110601 CLA
        string code;
        try
        {
            code = await reply.Task.WaitAsync(TimeSpan.FromMinutes(10), time, stop).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            code = "";
        }
        if (code.Length == 0) throw new ChatException("The sign-in at Google was refused or took too long. Please start it again.");
        var (status, answer) = await web.JsonAsync(Json.Form(TokenAt, "client_id", client, "client_secret", clientSecret, "code", code, "code_verifier", proof, "grant_type", "authorization_code", "redirect_uri", back), stop).ConfigureAwait(false);
        return status == 200 && answer.Text("refresh_token").Length > 0 ? answer : throw new ChatException("Google did not finish the sign-in. Is the client in the file still there, and of the type Desktop app?");
    }

    public static string Challenge(string proof) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(proof)));
}
