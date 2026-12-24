using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatTwitchTests : IDisposable
{
    private const string Validate = "https://id.twitch.tv/oauth2/validate", Token = "https://id.twitch.tv/oauth2/token", Subscribe = "https://api.twitch.tv/helix/eventsub/subscriptions", Line = "wss://eventsub.wss.twitch.tv/ws";
    private const string WhoIAm = """{"client_id":"app","login":"driver","user_id":"100","expires_in":9000}""";
    private const string Welcome = """{"metadata":{"message_type":"session_welcome"},"payload":{"session":{"id":"session-1","status":"connected","keepalive_timeout_seconds":30,"reconnect_url":null}}}""";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();
    private readonly MemorySecrets _secrets = new();
    private readonly Reports _to = new();
    private readonly CancellationTokenSource _stop = new();

    public ChatTwitchTests() => _secrets.Write("twitch", """{"access":"a1","renew":"r1","client":"app","clientSecret":"","rights":"user:read:chat user:write:chat"}""");

    public void Dispose() => _stop.Dispose();

    private TwitchAccount Account => TwitchAccount.Load(_web, _secrets, "app", _time)!;

    private static string Message(string id, string text, string user = "200", string more = "") => $$"""
        {"metadata":{"message_id":"m-{{id}}","message_type":"notification","subscription_type":"channel.chat.message"},"payload":{"event":{
         "broadcaster_user_id":"100","chatter_user_id":"{{user}}","chatter_user_login":"viewer","chatter_user_name":"Viewer","message_id":"{{id}}",
         "message":{"text":"\u0001ACTION {{text}}\u0001","fragments":[{"type":"text","text":"{{text}} "},{"type":"emote","text":"Kappa"}]},
         "badges":[{"set_id":"moderator","id":"1"}],"message_type":"text","cheer":null,"reply":null{{more}} } } }
        """;

    private static string Event(string kind, string content) => $$$"""{"metadata":{"message_type":"notification","subscription_type":"{{{kind}}}"},"payload":{"event":{{{content}}} } }""";

    private FakeSocket Prepare(bool subscribed = true)
    {
        _web.On(Validate, 200, WhoIAm);
        for (var i = 0; subscribed && i < 5; i++) _web.On(Subscribe, 202, "{}");
        var line = _web.Live(Line);
        line.Arrive(Welcome);
        return line;
    }

    private (TwitchChat Chat, Task Run) Start(string channel = "")
    {
        var chat = new TwitchChat(_web, Account, channel, _to, _time);
        return (chat, chat.RunAsync(_stop.Token));
    }

    [Fact]
    public async Task Messages_arrive_and_we_never_speak_on_the_line()
    {
        var line = Prepare();
        var (_, run) = Start();
        line.Arrive(Message("1", "hello there"));
        line.Arrive(Event("channel.chat.message_delete", """{"message_id":"1"}"""));
        line.Arrive(Event("channel.chat.clear_user_messages", """{"target_user_id":"200"}"""));
        line.Arrive(Event("channel.chat.clear", "{}"));
        line.Arrive(Event("channel.chat.notification", """{"chatter_user_id":"7","chatter_user_name":"Anna","message_id":"2","notice_type":"raid","system_message":"12 raiders from Anna have joined!","message":{"text":"","fragments":[]}}"""));
        await _time.Until(() => _to.Messages.Count == 2);

        Assert.Equal("Good: Connected to the chat of driver.", _to.State);
        Assert.Equal(["Viewer: hello there Kappa", "remove 1", "remove author 200", "clear", "Anna: 12 raiders from Anna have joined! "], _to.All);
        var first = _to.Messages.First();
        Assert.Equal((ChatRole.Moderator, false, "hello there  "), (first.Role, first.Mine, first.Spoken));
        Assert.Equal(ChatKind.Raid, _to.Messages.Last().Kind);
        Assert.False(line.TrySent(out _));
        var subscription = FakeWeb.BodyOf(_web.Calls.First(call => call.Address == Subscribe));
        Assert.Contains("\"session_id\":\"session-1\"", subscription);
        Assert.Contains("\"broadcaster_user_id\":\"100\"", subscription);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_renewed_login_is_on_the_disk_before_it_is_used()
    {
        _web.On(Validate, 401, """{"status":401,"message":"invalid access token"}""");
        _web.On(Token, 200, """{"access_token":"a2","refresh_token":"r2","expires_in":14124,"scope":["user:read:chat"],"token_type":"bearer"}""");
        _web.On(Validate, call =>
        {
            Assert.Equal("OAuth a2", call.Headers.Single(header => header.Name == "Authorization").Value);
            Assert.Contains("\"renew\":\"r2\"", _secrets.Read("twitch"));
            return FakeWeb.Reply(200, WhoIAm);
        });
        var account = Account;
        await account.CheckAsync(default);
        Assert.Equal("100", account.UserId);
        Assert.Contains("refresh_token=r1", FakeWeb.BodyOf(_web.Calls.ElementAt(1)));
    }

    [Fact]
    public async Task Two_calls_with_an_ended_key_renew_it_once()
    {
        for (var i = 0; i < 4; i++) _web.On("https://api.twitch.tv/helix/", call => FakeWeb.Reply(call.Headers.Any(header => header.Value == "Bearer a2") ? 200 : 401, "{}"));
        _web.On(Token, _ =>
        {
            Thread.Sleep(50);
            return FakeWeb.Reply(200, """{"access_token":"a2","refresh_token":"r2"}""");
        });
        var account = Account;
        var answers = await Task.WhenAll(Task.Run(() => account.GetAsync("users?login=a", default)), Task.Run(() => account.GetAsync("users?login=b", default)));
        Assert.All(answers, answer => Assert.Equal(200, answer.Status));
        Assert.Single(_web.Calls, call => call.Address == Token);
        Assert.Contains("\"renew\":\"r2\"", _secrets.Read("twitch"));
    }

    [Fact]
    public async Task A_full_disk_does_not_end_the_chat_of_tonight()
    {
        _web.On("https://api.twitch.tv/helix/", 401, "{}").On(Token, 200, """{"access_token":"a2","refresh_token":"r2"}""").On("https://api.twitch.tv/helix/", 200, "{}");
        var account = Account;
        _secrets.BeforeWrite = _ => throw new IOException("disk full");
        Assert.Equal(200, (await account.GetAsync("users", default)).Status);
        _secrets.BeforeWrite = null;
        _web.On(Validate, 200, WhoIAm);
        await account.CheckAsync(default);
        Assert.Contains("\"renew\":\"r2\"", _secrets.Read("twitch"));
    }

    [Fact]
    public async Task An_ended_login_is_said_calmly_and_not_tried_again()
    {
        _web.On(Validate, 401, "{}").On(Token, 400, """{"status":400,"message":"Invalid refresh token"}""");
        var (_, run) = Start();
        await run;
        Assert.Equal("Attention: The Twitch login has ended. Please sign in again.", _to.State);
        Assert.Equal(2, _web.Calls.Count);
    }

    [Fact]
    public async Task A_line_that_is_silent_for_too_long_is_opened_again_and_the_gap_counts_from_the_last_sign_of_life()
    {
        var first = Prepare();
        var second = Prepare();
        var (_, run) = Start();
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal));
        _time.Advance(34);
        await Task.Delay(5);
        Assert.False(first.Disposed);
        await _time.Until(() => first.Disposed);
        second.Arrive(Message("1", "back"));
        await _time.Until(() => _to.Messages.Count == 2);
        Assert.Equal("Good: Connected to the chat of driver.", _to.State);
        // It was dead for all of the 35 seconds and not only while it was opened again.
        Assert.Matches("^3[5-9] seconds of Twitch chat are missing here$", _to.Messages.First().Text);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task After_a_break_the_feed_says_how_much_is_missing()
    {
        var first = Prepare();
        var (_, run) = Start();
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal));
        first.Close(4006);
        await _time.Until(() => _to.State.StartsWith("Waiting: No connection", StringComparison.Ordinal));
        _time.Set(_time.GetUtcNow().AddMinutes(12));
        Prepare();
        await _time.Until(() => !_to.Messages.IsEmpty);
        Assert.Equal((ChatKind.System, "12 minutes of Twitch chat are missing here"), (_to.Messages.First().Kind, _to.Messages.First().Text));
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task News_of_a_shared_chat_are_told_like_our_own()
    {
        var line = Prepare();
        var (_, run) = Start();
        line.Arrive(Event("channel.chat.notification", """{"chatter_user_id":"7","chatter_user_name":"Anna","message_id":"2","notice_type":"shared_chat_raid","system_message":"12 raiders from Anna have joined!","message":{"fragments":[]}}"""));
        line.Arrive(Event("channel.chat.notification", """{"chatter_user_id":"8","chatter_user_name":"Tom","message_id":"3","notice_type":"shared_chat_announcement","system_message":"","message":{"fragments":[{"type":"text","text":"we start"}]}}"""));
        await _time.Until(() => _to.Messages.Count == 2, step: 0);
        Assert.Equal([ChatKind.Raid, ChatKind.Text], _to.Messages.Select(message => message.Kind));
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task When_Twitch_moves_us_nothing_on_the_old_line_is_lost()
    {
        var old = Prepare();
        var (_, run) = Start();
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal));
        var calls = _web.Calls.Count;
        var next = _web.Live("wss://eventsub.wss.twitch.tv/ws?challenge=abc&id=1");
        next.Arrive(Welcome.Replace("session-1", "session-2", StringComparison.Ordinal));
        old.Arrive("""{"metadata":{"message_type":"session_reconnect"},"payload":{"session":{"id":"session-1","status":"reconnecting","reconnect_url":"wss://eventsub.wss.twitch.tv/ws?challenge=abc&id=1"}}}""");
        old.Arrive(Message("1", "still on the old one"));
        next.Arrive(Message("2", "on the new one"));
        await _time.Until(() => _to.Messages.Count == 2);
        Assert.Equal(["1", "2"], _to.Messages.Select(message => message.Id));
        Assert.True(old.Disposed);
        Assert.Equal(calls, _web.Calls.Count);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_busy_old_line_does_not_keep_us()
    {
        var old = Prepare();
        var (_, run) = Start();
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal));
        var next = _web.Live(Line);
        next.Arrive(Welcome);
        next.Arrive(Message("new", "on the new one"));
        old.Arrive($$"""{"metadata":{"message_type":"session_reconnect"},"payload":{"session":{"reconnect_url":"{{Line}}?id=2"} } }""");
        var number = 0;
        await _time.Until(() =>
        {
            old.Arrive(Message($"old {number++}", "still on the old one"));
            return _to.Messages.Any(message => message.Id == "new");
        });
        Assert.True(old.Disposed);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_strange_address_is_not_followed()
    {
        var line = Prepare();
        var (_, run) = Start();
        line.Arrive("""{"metadata":{"message_type":"session_reconnect"},"payload":{"session":{"reconnect_url":"wss://eventsub.wss.twitch.tv.example.com/ws"}}}""");
        await _time.Until(() => line.Disposed);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_withdrawn_permission_ends_the_chat_with_a_reason()
    {
        var line = Prepare();
        var (_, run) = Start();
        line.Arrive("""{"metadata":{"message_type":"revocation"},"payload":{"subscription":{"status":"authorization_revoked","type":"channel.chat.message"}}}""");
        await run;
        Assert.StartsWith("Attention: Twitch has withdrawn", _to.State);
    }

    [Fact]
    public async Task An_unknown_channel_is_named()
    {
        _web.On(Validate, 200, WhoIAm).On("https://api.twitch.tv/helix/users?login=nobody", 200, """{"data":[]}""");
        var (_, run) = Start("nobody");
        await run;
        Assert.Equal("Attention: There is no Twitch channel \"nobody\". Is the name right?", _to.State);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(" @Some_Driver ", "Some_Driver")]
    [InlineData("https://www.twitch.tv/some_driver/videos?filter=all", "some_driver")]
    public void A_channel_may_be_a_name_or_a_link(string text, string name) => Assert.Equal(name, TwitchChat.NameIn(text));

    [Theory]
    [InlineData(200, """{"data":[{"message_id":"9","is_sent":true,"drop_reason":null}]}""", SendOutcome.Sent, "")]
    [InlineData(200, """{"data":[{"message_id":"","is_sent":false,"drop_reason":{"code":"slow_mode","message":"x"}}]}""", SendOutcome.Refused, "slow mode, wait a little")]
    [InlineData(200, """{"data":[{"message_id":"","is_sent":false,"drop_reason":{"code":"something_new","message":"x"}}]}""", SendOutcome.Refused, "Twitch or a moderator did not want it")]
    [InlineData(422, "{}", SendOutcome.Refused, "the text is too long")]
    [InlineData(503, "", SendOutcome.Unknown, "")]
    public async Task A_message_that_Twitch_takes_and_drops_does_not_count_as_sent(int status, string answer, SendOutcome outcome, string why)
    {
        _web.On("https://api.twitch.tv/helix/chat/messages", status, answer);
        var chat = new TwitchChat(_web, Account, "", _to, _time);
        var result = await chat.SendAsync(new ChatTarget(ChatPlatform.Twitch, "100", "Twitch", "parent", "Viewer"), "thanks", default);
        Assert.Equal((outcome, why), (result.Outcome, result.Why));
        Assert.Contains("\"reply_parent_message_id\":\"parent\"", FakeWeb.BodyOf(_web.Calls.Single()));
    }

    [Fact]
    public async Task The_login_is_checked_every_hour_as_Twitch_demands()
    {
        var line = Prepare();
        var (_, run) = Start();
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal));
        _web.On(Validate, _ => throw new WebFault(WebFaultKind.NoConnection, "a hiccup")).On(Validate, 200, WhoIAm);
        // A hiccup of the check must not cut a healthy line: it is asked again five minutes later.
        foreach (var (minutes, checks) in new[] { (59, 1), (2, 2), (4, 2), (2, 3), (50, 3) })
        {
            _time.Set(_time.GetUtcNow().AddMinutes(minutes));
            // The check comes between two messages, so after the second it is done.
            line.Arrive(Message($"{_time.Seconds} a", "alive"));
            line.Arrive(Message($"{_time.Seconds} b", "alive"));
            await _time.Until(() => _to.Messages.LastOrDefault()?.Id == $"{_time.Seconds} b", step: 0);
            Assert.Equal(checks, _web.Calls.Count(call => call.Address == Validate));
        }
        Assert.False(line.Disposed);
        await _stop.CancelAsync();
        await run;
    }
}
