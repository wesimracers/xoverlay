using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatSignInTests
{
    private const string TokenAt = "https://oauth2.googleapis.com/token";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();

    /// <summary>Begins to sign in and returns what the browser would be asked for.</summary>
    private async Task<(Task<string> Done, Dictionary<string, string> Asked)> Begin()
    {
        var link = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = RunAsync();
        return (done, Fields(await link.Task.WaitAsync(TimeSpan.FromSeconds(10))));

        // async Task<string> RunAsync() => (await GoogleSignIn.RunAsync(_web, "client", "secret", (page, _) => link.TrySetResult(page), _time, default)).Text("refresh_token");  // 261226-110601 CLA
        async Task<string> RunAsync() => (await GoogleSignIn.RunAsync(_web, "client", "secret", GoogleSignIn.Rights, (page, _) => link.TrySetResult(page), _time, default)).Text("refresh_token");  // 261226-110601 CLA
    }

    private static Dictionary<string, string> Fields(string text) =>
        text[(text.IndexOf('?', StringComparison.Ordinal) + 1)..].Split('&').Select(field => field.Split('=')).ToDictionary(field => field[0], field => Uri.UnescapeDataString(field[1]));

    private static async Task<int> Visit(string address)
    {
        using var browser = new DotNetWeb();
        using var page = await browser.SendAsync(WebCall.Get(address), default);
        return page.Status;
    }

    [Fact]
    public async Task Google_sends_the_browser_back_to_this_PC_and_a_stranger_cannot_slip_in_his_own_login()
    {
        _web.On(TokenAt, 200, """{"access_token":"a","refresh_token":"r"}""");
        var (done, asked) = await Begin();
        Assert.StartsWith("http://127.0.0.1:", asked["redirect_uri"]);
        Assert.Equal(404, await Visit($"{asked["redirect_uri"]}/?state=guessed&code=evil"));
        Assert.False(done.IsCompleted);
        Assert.Equal(200, await Visit($"{asked["redirect_uri"]}/?state={asked["state"]}&code=4%2Fabc&scope=x"));
        Assert.Equal("r", await done);
        var sent = Fields(FakeWeb.BodyOf(_web.Calls.Single()));
        Assert.Equal(("4/abc", asked["redirect_uri"], "secret"), (sent["code"], sent["redirect_uri"], sent["client_secret"]));
        Assert.Equal(asked["code_challenge"], GoogleSignIn.Challenge(sent["code_verifier"]));
    }

    [Fact]
    public async Task A_sign_in_that_the_other_Windows_user_has_renewed_is_taken_over_and_not_renewed_again()
    {
        var secrets = new MemorySecrets();
        secrets.Write("twitch", """{"access":"a-1","renew":"r-1","client":"c","clientSecret":"","rights":""}""");
        var login = Login.Load(_web, secrets, "Twitch", "twitch", "https://id.example/token")!;
        _web.On("https://api.example/", 401, "{}");
        _web.On("https://api.example/", 200, "{}");
        secrets.Write("twitch", """{"access":"a-2","renew":"r-2","client":"c","clientSecret":"","rights":""}""");
        using var answer = await login.SendAsync(WebCall.Get("https://api.example/"), default);
        Assert.Equal((200, "Bearer a-2"), (answer.Status, _web.Calls.Last().Headers.Single(static header => header.Name == "Authorization").Value));
        Assert.DoesNotContain(_web.Calls, static call => call.Address.Contains("token", StringComparison.Ordinal));
        Assert.Contains("r-2", secrets.Read("twitch"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whoever_says_no_at_Google_is_told_how_to_begin_again()
    {
        var (done, asked) = await Begin();
        await Visit($"{asked["redirect_uri"]}/?state={asked["state"]}&error=access_denied");
        Assert.Contains("start it again", (await Assert.ThrowsAsync<ChatException>(() => done)).Message);
        Assert.Empty(_web.Calls);
    }

    [Fact]
    public async Task A_sign_in_that_nobody_finishes_ends_and_takes_its_page_with_it()
    {
        var (done, asked) = await Begin();
        _time.Advance(601);
        await Assert.ThrowsAsync<ChatException>(() => done);
        await Assert.ThrowsAsync<WebFault>(() => Visit(asked["redirect_uri"] + "/"));
    }

    /// <summary>The example of the standard (RFC 7636).</summary>
    [Fact]
    public void The_proof_is_made_as_the_standard_says() =>
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", GoogleSignIn.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

    [Fact]
    public void Only_the_file_of_a_desktop_client_is_taken()
    {
        Assert.Equal(("id", "s"), GoogleSignIn.ReadFile("""{"installed":{"client_id":"id","client_secret":"s"}}"""u8));
        Assert.Null(GoogleSignIn.ReadFile("""{"web":{"client_id":"id","client_secret":"s"}}"""u8));
        Assert.Null(GoogleSignIn.ReadFile("no JSON"u8));
    }
}
