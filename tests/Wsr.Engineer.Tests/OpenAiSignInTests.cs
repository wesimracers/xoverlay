using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Net;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OpenAiSignInTests : IDisposable
{
    private const string Tokens = "https://auth.openai.com/api/accounts/oauth/token", Revoke = "https://auth.openai.com/api/accounts/oauth/revoke", Signatures = "https://auth.openai.com/.well-known/jwks.json";
    private const string Everything = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private static readonly RSA OpenAi = RSA.Create(1024);
    private readonly FakeWeb _web = new();
    private readonly MemorySecrets _secrets = new();
    private readonly FakeTime _clock = new();
    private readonly DotNetWeb _browser = new();
    private readonly List<Dictionary<string, string>> _asked = [];
    private readonly List<ChatGptSignIn> _all = [];

    public void Dispose()
    {
        _browser.Dispose();
        foreach (var one in _all) one.Dispose();
    }

    /// <param name="decides">What comes back to the app when the driver has decided in the browser.</param>
    private ChatGptSignIn App(Func<Dictionary<string, string>, string> decides)
    {
        var app = new ChatGptSignIn(_web, _secrets, address =>
        {
            Assert.StartsWith("https://auth.openai.com/api/accounts/authorize?", address);
            var asked = address.Split('?')[1].Split('&').Select(field => field.Split('=')).ToDictionary(field => field[0], field => Uri.UnescapeDataString(field[1]));
            _asked.Add(asked);
            var back = decides(asked);
            _ = _browser.SendAsync(WebCall.Get($"{asked["redirect_uri"]}?{back}"), default);
        }, _clock);
        _all.Add(app);
        return app;
    }

    private static string Accepts(Dictionary<string, string> asked, string client = "oaiapp_1") => $"code=the-code&state={asked["state"]}&client_id={client}&scope=openid";

    private string Identity(string nonce, string client = "oaiapp_1", string subject = "user-1", string issuer = "https://auth.openai.com", int validFor = 3600, RSA? signedBy = null)
    {
        var head = Base64Url.EncodeToString("""{"alg":"RS256","kid":"key-1","typ":"JWT"}"""u8);
        var claims = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"iss":"{{issuer}}","aud":["{{client}}"],"sub":"{{subject}}","email":"driver@example.com","nonce":"{{nonce}}","exp":{{_clock.GetUtcNow().ToUnixTimeSeconds() + validFor}}}"""));
        return $"{head}.{claims}.{Base64Url.EncodeToString((signedBy ?? OpenAi).SignData(Encoding.ASCII.GetBytes($"{head}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))}";
    }

    /// <summary>The sign-in service answers the exchange, and shows its public key.</summary>
    private void Serves(Func<Dictionary<string, string>, string> identity, string access = "access-1", string scope = Everything, long earliest = 0)
    {
        _web.On(Tokens, _ => FakeWeb.Reply(200, Answer(access, "refresh-1", identity(_asked[^1]), scope, earliest)));
        var key = OpenAi.ExportParameters(false);
        _web.On(Signatures, 200, $$"""{"keys":[{"kty":"EC","kid":"key-1"},{"kty":"RSA","use":"sig","alg":"RS256","kid":"key-1","n":"{{Base64Url.EncodeToString(key.Modulus)}}","e":"{{Base64Url.EncodeToString(key.Exponent)}}"}]}""");
    }

    private static string Answer(string access, string refresh, string identity = "", string scope = Everything, long earliest = 0) =>
        $$"""{"access_token":"{{access}}","refresh_token":"{{refresh}}","id_token":"{{identity}}","token_type":"Bearer","expires_in":3600,"scope":"{{scope}}","earliest_refresh_at":{{earliest}}}""";

    private async Task<ChatGptSignIn> SignedIn()
    {
        var app = App(asked => Accepts(asked));
        Serves(asked => Identity(asked["nonce"]));
        await app.SignInAsync(false, default);
        return app;
    }

    private static Dictionary<string, string> Form(WebCall call) => FakeWeb.BodyOf(call).Split('&').Select(field => field.Split('=')).ToDictionary(field => field[0], field => Uri.UnescapeDataString(field[1]));

    private static async Task<AiError> Fails(Task work) => (await Assert.ThrowsAsync<AiException>(() => work)).Error;

    [Fact]
    public async Task The_first_sign_in_registers_this_installation_and_the_next_one_uses_it_again()
    {
        var app = await SignedIn();
        Assert.Equal(new ChatGptAccount(true), app.Account);
        Assert.Equal("access-1", await app.TokenAsync(default));

        var asked = _asked[0];
        Assert.Equal(("dynamic_agent_client", "wesimracers", "code", Everything, "https://api.openai.com/v1", "S256"), (asked["client_id"], asked["agent_name_hint"], asked["response_type"], asked["scope"], asked["resource"], asked["code_challenge_method"]));
        Assert.StartsWith("urn:uuid:", asked["ext_agent_host_id"]);
        Assert.Matches("^http://127\\.0\\.0\\.1:\\d+/auth/callback$", asked["redirect_uri"]);
        var exchange = Form(_web.Calls.First());
        Assert.Equal(("authorization_code", "oaiapp_1", "the-code", asked["redirect_uri"]), (exchange["grant_type"], exchange["client_id"], exchange["code"], exchange["redirect_uri"]));
        Assert.Equal(asked["code_challenge"], Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(exchange["code_verifier"]))));

        Serves(again => Identity(again["nonce"]), access: "access-2");
        await app.SignInAsync(false, default);
        Assert.Equal(("oaiapp_1", asked["ext_agent_host_id"], "driver@example.com"), (_asked[1]["client_id"], _asked[1]["ext_agent_host_id"], _asked[1]["login_hint"]));
        Assert.True(_asked[1].ContainsKey("id_token_hint"));
        Assert.False(_asked[1].ContainsKey("agent_name_hint"));
        Assert.NotEqual(asked["state"], _asked[1]["state"]);
        Assert.Equal("access-2", await app.TokenAsync(default));
        // After a restart the sign-in is still there.
        Assert.Equal("access-2", await App(_ => "").TokenAsync(default));
    }

    [Fact]
    public async Task Saying_no_in_the_browser_changes_nothing()
    {
        var app = App(asked => $"error=access_denied&state={asked["state"]}");
        var error = await Fails(app.SignInAsync(false, default));
        Assert.Equal(("access_denied", "You did not allow it, so nothing was changed."), (error.Code, error.Message));
        Assert.Null(app.Account);
        Assert.Empty(_web.Calls);
        Assert.Equal(AiErrorKind.SignInNeeded, (await Fails(app.TokenAsync(default).AsTask())).Kind);
    }

    /// <summary>The app is done as soon as it has the answer. The page for the driver is then still on its way.</summary>
    [Fact]
    public async Task The_browser_gets_its_page_although_the_server_is_gone()
    {
        LocalServer? server = null;
        server = new LocalServer(System.Net.IPAddress.Loopback, 0, _ =>
        {
            server!.Dispose();
            return LocalAnswer.Text("You can close this page.");
        });
        using var page = await _browser.SendAsync(WebCall.Get($"http://127.0.0.1:{server.Port}/"), default);
        Assert.Equal("You can close this page.", Encoding.UTF8.GetString((await page.ReadAllAsync(default)).Span));
    }

    [Fact]
    public async Task A_failed_exchange_does_not_register_a_second_time()
    {
        var app = App(asked => Accepts(asked));
        _web.On(Tokens, 503, "");
        await Fails(app.SignInAsync(false, default));
        Serves(asked => Identity(asked["nonce"]));
        await app.SignInAsync(false, default);
        Assert.Equal("oaiapp_1", _asked[1]["client_id"]);
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("client")]
    [InlineData("issuer")]
    [InlineData("signature")]
    [InlineData("shape")]
    public async Task An_identity_that_is_not_the_answer_to_this_sign_in_is_not_used(string wrong)
    {
        using var stranger = RSA.Create(1024);
        var app = App(asked => Accepts(asked));
        Serves(asked => wrong switch
        {
            "nonce" => Identity("another"),
            "client" => Identity(asked["nonce"], client: "oaiapp_other"),
            "issuer" => Identity(asked["nonce"], issuer: "https://example.com"),
            "signature" => Identity(asked["nonce"], signedBy: stranger),
            _ => "abc.def",
        });
        Assert.Equal("not_genuine", (await Fails(app.SignInAsync(false, default))).Code);
        Assert.Null(app.Account);
    }

    [Fact]
    public async Task A_wrong_clock_is_named_as_the_reason()
    {
        var app = App(asked => Accepts(asked));
        Serves(asked => Identity(asked["nonce"], validFor: -7200));
        Assert.Contains("clock", (await Fails(app.SignInAsync(false, default))).Message);
    }

    [Fact]
    public async Task Other_pages_in_the_browser_cannot_answer_for_openai()
    {
        var statuses = new List<int>();
        App(asked => Accepts(asked));
        using var second = new ChatGptSignIn(_web, _secrets, address =>
        {
            var asked = address.Split('?')[1].Split('&').Select(field => field.Split('=')).ToDictionary(field => field[0], field => Uri.UnescapeDataString(field[1]));
            _asked.Add(asked);
            _ = Task.Run(async () =>
            {
                foreach (var bad in (string[])[$"{asked["redirect_uri"]}?code=x&state=guessed&client_id=oaiapp_evil", asked["redirect_uri"].Replace("/auth/callback", "/") + "?state=" + asked["state"], asked["redirect_uri"].Replace("127.0.0.1", "localhost") + "?state=" + asked["state"]])
                    statuses.Add((await _browser.SendAsync(WebCall.Get(bad), default)).Status);
                await _browser.SendAsync(WebCall.Get($"{asked["redirect_uri"]}?{Accepts(asked)}"), default);
            });
        }, _clock);
        Serves(asked => Identity(asked["nonce"]));
        await second.SignInAsync(false, default);
        Assert.Equal([400, 404, 404], statuses);
    }

    [Fact]
    public async Task Nobody_waits_for_a_forgotten_browser_for_ever()
    {
        var app = new ChatGptSignIn(_web, _secrets, _ => { }, _clock);
        _all.Add(app);
        var waiting = app.SignInAsync(false, default);
        _clock.Advance(601);
        Assert.Equal(AiErrorKind.Timeout, (await Fails(waiting)).Kind);
    }

    [Fact]
    public async Task Another_account_never_mixes_with_the_old_one()
    {
        var client = "oaiapp_1";
        var app = App(asked => Accepts(asked, client));
        Serves(asked => Identity(asked["nonce"]));
        await app.SignInAsync(false, default);
        Serves(asked => Identity(asked["nonce"], subject: "user-2"), access: "access-of-user-2");
        Assert.Equal("other_account", (await Fails(app.SignInAsync(false, default))).Code);
        Assert.Equal("access-1", await app.TokenAsync(default));

        client = "oaiapp_2";
        Serves(asked => Identity(asked["nonce"], client: "oaiapp_2", subject: "user-2"), access: "access-of-user-2");
        await app.SignInAsync(true, default);
        Assert.Equal("dynamic_agent_client", _asked[^1]["client_id"]);
        Assert.Equal("access-of-user-2", await app.TokenAsync(default));
    }

    [Fact]
    public async Task Without_permission_for_the_plan_the_sign_in_stays_and_can_be_extended()
    {
        var app = App(asked => Accepts(asked));
        Serves(asked => Identity(asked["nonce"]), scope: "openid profile email");
        Assert.False((await app.SignInAsync(false, default)).PlanAllowed);
        Assert.Equal("plan_not_allowed", (await Fails(app.TokenAsync(default).AsTask())).Code);
        Serves(asked => Identity(asked["nonce"]));
        Assert.True((await app.SignInAsync(false, default)).PlanAllowed);
        Assert.Equal((null, "consent"), (_asked[0].GetValueOrDefault("prompt"), _asked[1]["prompt"]));
    }

    [Fact]
    public async Task Ten_questions_at_once_renew_the_sign_in_only_once()
    {
        var app = await SignedIn();
        _clock.Advance(3601);
        var savedBefore = "";
        _web.On(Tokens, _ => FakeWeb.Reply(200, Answer("access-2", "refresh-2")));
        var all = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            var token = await app.TokenAsync(default);
            savedBefore = _secrets.All["openai-plan"];
            return token;
        }));
        Assert.All(all, token => Assert.Equal("access-2", token));
        var renewal = Form(_web.Calls.Last());
        Assert.Equal(("refresh_token", "refresh-1", "oaiapp_1", false), (renewal["grant_type"], renewal["refresh_token"], renewal["client_id"], renewal.ContainsKey("scope")));
        // The key for the next renewal is on the disk before anybody uses the new token.
        Assert.Contains("refresh-2", savedBefore);
        Assert.DoesNotContain("refresh-1", savedBefore);
        Assert.Equal(3, _web.Calls.Count);
    }

    [Fact]
    public async Task A_sign_in_that_the_other_Windows_user_has_renewed_is_taken_over()
    {
        var mine = await SignedIn();
        var theirs = App(asked => Accepts(asked));
        _clock.Advance(3601);
        _web.On(Tokens, _ => FakeWeb.Reply(200, Answer("access-2", "refresh-2")));
        Assert.Equal("access-2", await theirs.TokenAsync(default));
        var calls = _web.Calls.Count;
        Assert.Equal("access-2", await mine.TokenAsync(default));
        Assert.Equal(calls, _web.Calls.Count);
        // Much later it is renewed with the newest key and not with the one of long ago.
        _clock.Advance(3601);
        _web.On(Tokens, _ => FakeWeb.Reply(200, Answer("access-3", "refresh-3")));
        Assert.Equal("access-3", await theirs.TokenAsync(default));
        _clock.Advance(3601);
        _web.On(Tokens, _ => FakeWeb.Reply(200, Answer("access-4", "refresh-4")));
        Assert.Equal("access-4", await mine.TokenAsync(default));
        Assert.Equal("refresh-3", Form(_web.Calls.Last())["refresh_token"]);
    }

    [Fact]
    public async Task Nobody_waits_for_a_renewal_while_the_old_token_still_works()
    {
        var app = await SignedIn();
        _clock.Advance(3400);
        var body = new SlowJson();
        _web.On(Tokens, _ => new WebAnswer(200, [], body));
        Assert.Equal("access-1", await app.TokenAsync(default).AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("access-1", await app.TokenAsync(default).AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        body.Finish(Answer("access-2", "refresh-2"));
        await FakeLine.Soon(() => _secrets.All["openai-plan"].Contains("refresh-2"));
        await FakeLine.Soon(() => app.TokenAsync(default).AsTask().Result == "access-2");
        Assert.Equal(3, _web.Calls.Count);
    }

    [Fact]
    public async Task An_interrupted_question_does_not_cost_the_sign_in()
    {
        var app = await SignedIn();
        _clock.Advance(3601);
        var body = new SlowJson();
        _web.On(Tokens, _ => new WebAnswer(200, [], body));
        using var stop = new CancellationTokenSource();
        var asking = app.TokenAsync(stop.Token).AsTask();
        await FakeLine.Soon(() => _web.Calls.Count == 3);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        // OpenAI has already used up the old key. Its answer must not be lost.
        body.Finish(Answer("access-2", "refresh-2"));
        Assert.Equal("access-2", await app.TokenAsync(default));
        Assert.Contains("refresh-2", _secrets.All["openai-plan"]);
        Assert.Equal(3, _web.Calls.Count);
    }

    [Fact]
    public async Task A_full_disk_or_a_short_failure_does_not_end_the_race_without_an_engineer()
    {
        var app = await SignedIn();
        _secrets.BeforeWrite = _ => throw new IOException("There is not enough space on the disk.");
        _clock.Advance(3601);
        _web.On(Tokens, 200, Answer("access-2", "refresh-2"));
        Assert.Equal("access-2", await app.TokenAsync(default));
        // An hour later the next one is made with the key that is only in memory, and then the disk has room again.
        _secrets.BeforeWrite = null;
        _clock.Advance(3601);
        _web.On(Tokens, _ => throw new WebFault(WebFaultKind.NoConnection, "no net")).On(Tokens, 200, Answer("access-3", "refresh-3"));
        Assert.Equal(AiErrorKind.Network, (await Fails(app.TokenAsync(default).AsTask())).Kind);
        Assert.NotNull(app.Account);
        Assert.Equal("access-3", await app.TokenAsync(default));
        Assert.Equal("refresh-2", Form(_web.Calls.Last())["refresh_token"]);
        Assert.Contains("refresh-3", _secrets.All["openai-plan"]);
    }

    [Fact]
    public async Task A_pc_with_a_slow_clock_can_renew_all_the_same()
    {
        var app = App(asked => Accepts(asked));
        // By the clock of this PC "not before" lies hours in the future.
        Serves(asked => Identity(asked["nonce"]), earliest: _clock.GetUtcNow().ToUnixTimeSeconds() + 10_000);
        await app.SignInAsync(false, default);
        _clock.Advance(3400);
        Assert.Equal("access-1", await app.TokenAsync(default));
        Assert.Equal(2, _web.Calls.Count);
        _clock.Advance(201);
        _web.On(Tokens, 200, Answer("access-2", "refresh-2"));
        Assert.Equal("access-2", await app.TokenAsync(default));
    }

    [Fact]
    public async Task A_used_key_ends_the_sign_in_but_not_the_registration()
    {
        var app = await SignedIn();
        _clock.Advance(3601);
        _web.On(Tokens, 400, """{"error":{"code":"refresh_token_reused","message":"x"}}""");
        Assert.Equal((AiErrorKind.SignInNeeded, "refresh_token_reused"), await Fails(app.TokenAsync(default).AsTask()) is var error ? (error.Kind, error.Code) : default);
        Assert.Null(app.Account);
        Assert.False(_secrets.Has("openai-plan"));
        // So the next sign-in is a short one.
        Serves(asked => Identity(asked["nonce"]));
        await app.SignInAsync(false, default);
        Assert.Equal("oaiapp_1", _asked[^1]["client_id"]);
        Assert.False(_asked[^1].ContainsKey("id_token_hint"));
    }

    [Theory]
    [InlineData("""{"Client":"oaiapp_1","Plan":true,"Expires":99999999999}""")]
    [InlineData("not json")]
    public async Task A_sign_in_that_another_version_has_saved_counts_as_none(string saved)
    {
        _secrets.All["openai-plan"] = _secrets.All["openai-plan-app"] = saved;
        var app = App(asked => Accepts(asked));
        Assert.Null(app.Account);
        Assert.Equal(AiErrorKind.SignInNeeded, (await Fails(app.TokenAsync(default).AsTask())).Kind);
        Serves(asked => Identity(asked["nonce"]));
        await app.SignInAsync(false, default);
        Assert.Equal("dynamic_agent_client", _asked[0]["client_id"]);
    }

    [Fact]
    public async Task A_token_that_openai_does_not_take_is_renewed_although_its_time_is_not_up()
    {
        var app = await SignedIn();
        app.Refused("some older token");
        Assert.Equal("access-1", await app.TokenAsync(default));
        app.Refused("access-1");
        _web.On(Tokens, 200, Answer("access-2", "refresh-2"));
        Assert.Equal("access-2", await app.TokenAsync(default));
        Assert.Equal("access-2", await app.TokenAsync(default));
    }

    [Fact]
    public async Task Signing_out_ends_it_at_openai_and_here()
    {
        var app = await SignedIn();
        _web.On(Revoke, 200, "");
        Assert.True(await app.SignOutAsync(default));
        var sent = Form(_web.Calls.Last());
        Assert.Equal(("refresh-1", "refresh_token", "oaiapp_1"), (sent["token"], sent["token_type_hint"], sent["client_id"]));
        Assert.Null(app.Account);
        Assert.DoesNotContain("refresh-1", string.Concat(_secrets.All.Values));

        Serves(asked => Identity(asked["nonce"]));
        await app.SignInAsync(false, default);
        _web.On(Revoke, _ => throw new WebFault(WebFaultKind.NoConnection, "")).On(Revoke, _ => throw new WebFault(WebFaultKind.NoConnection, ""));
        var leaving = app.SignOutAsync(default);
        await FakeLine.Soon(() =>
        {
            _clock.Advance(0.1);
            return leaving.IsCompleted;
        });
        // Signed out here, but the driver has to finish it in ChatGPT himself.
        Assert.False(await leaving);
        Assert.Null(app.Account);
    }

    /// <summary>One answer that begins and then takes its time.</summary>
    private sealed class SlowJson : MemoryStream
    {
        private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Finish(string text)
        {
            Write(Encoding.UTF8.GetBytes(text));
            Position = 0;
            _finished.SetResult();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _finished.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}
