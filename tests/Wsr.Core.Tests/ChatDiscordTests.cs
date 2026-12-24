using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatDiscordTests : IDisposable
{
    private const string Api = "https://discord.com/api/v10/", Gateway = "wss://gateway.discord.gg/";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();
    private readonly Reports _to = new();
    private readonly CancellationTokenSource _stop = new();

    public void Dispose() => _stop.Dispose();

    private FakeSocket Prepare(int left = 900)
    {
        _web.On(Api + "gateway/bot", 200, $$$"""{"url":"wss://gateway.discord.gg","session_start_limit":{"total":1000,"remaining":{{{left}}} } }""");
        var line = _web.Live(Gateway);
        line.Arrive("""{"op":10,"d":{"heartbeat_interval":40000}}""");
        return line;
    }

    private const string Welcome = """{"op":0,"t":"READY","s":1,"d":{"session_id":"s1","resume_gateway_url":"wss://resume.discord.gg","user":{"id":"99"},"application":{"id":"77"}}}""";

    private void Ready(FakeSocket line)
    {
        ThereAreChannels();
        line.Arrive(Welcome);
    }

    private void ThereAreChannels()
    {
        _web.On(Api + "users/@me/guilds", 200, """[{"id":"50","name":"Team"}]""");
        _web.On(Api + "guilds/50/channels", 200, """[{"id":"11","type":0,"name":"racing","position":1},{"id":"12","type":0,"name":"garage","position":0},{"id":"13","type":4,"name":"group"}]""");
    }

    private static string Message(int number, string id, string channel, string content, string more = "") => $$$"""
        {"op":0,"t":"MESSAGE_CREATE","s":{{{number}}},"d":{"type":0,"id":"{{{id}}}","channel_id":"{{{channel}}}","content":"{{{content}}}","author":{"id":"5","username":"jo","global_name":"Jo"},"member":{"nick":"Jo the Fast"}{{{more}}} } }
        """;

    private (DiscordChat Chat, Task Run) Start(params string[] channels)
    {
        var chat = new DiscordChat(_web, "token", channels, _to, _time);
        return (chat, chat.RunAsync(_stop.Token));
    }

    private async Task End(Task run)
    {
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Only_chosen_channels_and_their_threads_are_read()
    {
        var line = Prepare();
        var (chat, run) = Start("11");
        Assert.Contains("\"intents\":33280", await line.Sent());
        Ready(line);
        line.Arrive(Message(2, "1", "11", "hello <@5> in <#12> <a:clap:123> **now** ~5 __laps__ ~~six~~ ||he wins||", ""","mentions":[{"id":"5","username":"jo","global_name":"Jo"}]"""));
        line.Arrive(Message(3, "2", "12", "not chosen"));
        _web.On(Api + "channels/70", 200, """{"id":"70","type":11,"name":"Stint 3","parent_id":"11"}""").On(Api + "channels/71", 200, """{"id":"71","type":11,"name":"Other","parent_id":"12"}""");
        line.Arrive(Message(4, "3", "70", "in a thread"));
        line.Arrive(Message(5, "4", "71", "in another thread"));
        line.Arrive(Message(6, "5", "70", "", ""","attachments":[{"content_type":"image/png"}]"""));
        line.Arrive("""{"op":0,"t":"MESSAGE_UPDATE","s":7,"d":{"id":"3","channel_id":"70","content":"corrected"}}""");
        line.Arrive("""{"op":0,"t":"MESSAGE_DELETE_BULK","s":8,"d":{"ids":["1","2"],"channel_id":"11"}}""");
        await _time.Until(() => _to.All.Contains("remove 2"));

        Assert.Equal(["Jo the Fast: hello @Jo in #garage :clap: now ~5 laps six (spoiler)", "Jo the Fast: in a thread", "Jo the Fast: (picture)", "change 3 corrected", "remove 1", "remove 2"], _to.All);
        Assert.Equal(("#racing", "#Stint 3"), (_to.Messages.First().Room, _to.Messages.Last().Room));
        Assert.Equal([("#garage", false), ("#racing", true)], _to.Places.Select(place => (place.Name, place.Read)));
        Assert.Contains("client_id=77&scope=bot&permissions=274877975552", chat.Invitation);
        await End(run);
    }

    [Fact]
    public async Task After_a_break_the_missed_messages_are_asked_for()
    {
        var line = Prepare();
        var (_, run) = Start();
        await line.Sent();
        Ready(line);
        line.Arrive(Message(41, "1", "11", "hello"));
        await _time.Until(() => !_to.Messages.IsEmpty);
        var next = _web.Live("wss://resume.discord.gg/?v=10&encoding=json");
        next.Arrive("""{"op":10,"d":{"heartbeat_interval":40000}}""");
        line.Close(1006);
        await _time.Until(() => next.TrySent(out var said) && said.Contains("\"op\":6", StringComparison.Ordinal) && said.Contains("\"seq\":41", StringComparison.Ordinal) && said.Contains("\"session_id\":\"s1\"", StringComparison.Ordinal));
        next.Arrive(Message(42, "2", "11", "missed"));
        next.Arrive("""{"op":0,"t":"RESUMED","s":43,"d":{}}""");
        await _time.Until(() => _to.State == "Good: Connected to Discord.");
        Assert.Equal(2, _to.Messages.Count);
        await End(run);
        // After a goodbye Discord would have forgotten the session. When the chat is switched off it may.
        Assert.Equal((true, false), (line.Dropped, next.Dropped));
    }

    [Fact]
    public async Task When_Discord_has_forgotten_the_session_the_feed_says_how_much_is_missing()
    {
        var line = Prepare();
        var (_, run) = Start();
        await line.Sent();
        Ready(line);
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal), step: 0);
        line.Close(1006);
        await _time.Until(() => line.Disposed, step: 0);
        _time.Set(_time.GetUtcNow().AddMinutes(12));
        Ready(Prepare());
        await _time.Until(() => !_to.Messages.IsEmpty);
        Assert.Equal("12 minutes of Discord chat are missing here", _to.Messages.Single().Text);
        await End(run);
    }

    [Theory]
    [InlineData(200, "Attention: The bot is in no server yet. Invite it below.")]
    [InlineData(503, "Good: Connected to Discord.")]
    [InlineData(0, "Good: Connected to Discord.")]
    public async Task Channels_that_are_not_there_yet_are_asked_for_again(int status, string said)
    {
        var line = Prepare();
        var (_, run) = Start();
        await line.Sent();
        _web.On(Api + "users/@me/guilds", _ => status == 0 ? throw new WebFault(WebFaultKind.Timeout, "a hiccup") : FakeWeb.Reply(status, "[]"));
        line.Arrive(Welcome);
        await _time.Until(() => _to.State == said, step: 0);
        // The bot was invited in the meantime, or Discord answers again. Every sign of life is answered with an 11.
        ThereAreChannels();
        line.Arrive("""{"op":11}""");
        await _time.Until(() => _to.Places.Count == 2, step: 0);
        Assert.Equal("Good: Connected to Discord.", _to.State);
        Assert.False(line.Disposed);
        await End(run);
    }

    [Fact]
    public async Task A_thread_whose_name_cannot_be_asked_for_is_read_all_the_same()
    {
        var line = Prepare();
        var (_, run) = Start();
        await line.Sent();
        Ready(line);
        _web.On(Api + "channels/70", _ => throw new WebFault(WebFaultKind.Timeout, "a hiccup"));
        line.Arrive(Message(2, "1", "70", "in a thread"));
        await _time.Until(() => !_to.Messages.IsEmpty, step: 0);
        Assert.Equal(("in a thread", "#channel"), (_to.Messages.First().Text, _to.Messages.First().Room));
        Assert.False(line.Disposed);
        await End(run);
    }

    [Fact]
    public async Task Signs_of_life_are_sent_and_a_dead_line_is_noticed()
    {
        var line = Prepare();
        var (_, run) = Start();
        await line.Sent();
        Ready(line);
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal));
        _time.Advance(41);
        Assert.Equal("""{"op":1,"d":1}""", await line.Sent());
        await _time.Until(() => _to.State.StartsWith("Waiting", StringComparison.Ordinal), step: 5);
        Assert.True(line.Disposed);
        await End(run);
    }

    [Theory]
    [InlineData(4004, "does not accept this bot token")]
    [InlineData(4014, "Message Content Intent")]
    public async Task What_only_the_user_can_fix_is_not_tried_again(int code, string said)
    {
        var line = Prepare();
        var (_, run) = Start();
        await line.Sent();
        line.Close(code);
        await run;
        Assert.Contains(said, _to.State);
    }

    [Fact]
    public async Task A_bot_is_never_signed_in_so_often_that_Discord_takes_its_token_away()
    {
        Prepare(left: 12);
        var (_, run) = Start();
        await run;
        Assert.Contains("no more sign-ins of this bot today", _to.State);
    }

    [Fact]
    public async Task A_message_that_may_have_been_lost_is_sent_again_with_the_same_number()
    {
        _web.On(Api + "channels/11/messages", _ => throw new WebFault(WebFaultKind.Timeout, "cut off")).On(Api + "channels/11/messages", 200, """{"id":"500"}""");
        var chat = new DiscordChat(_web, "token", [], _to, _time);
        var sending = chat.SendAsync(new ChatTarget(ChatPlatform.Discord, "11", "#racing", "3", "Jo"), "on my way", default);
        await _time.Until(() => sending.IsCompleted);
        Assert.Equal(new SendResult(SendOutcome.Sent, "", "500"), await sending);
        var bodies = _web.Calls.Select(FakeWeb.BodyOf).ToList();
        Assert.Equal(bodies[0], bodies[1]);
        Assert.Contains("\"allowed_mentions\":{\"parse\":[]}", bodies[0]);
        Assert.Contains("\"enforce_nonce\":true", bodies[0]);
    }

    // ---- heart rate ----

    [Fact]
    public async Task An_old_pulse_is_taken_away_and_the_line_stays()
    {
        const string address = "wss://dev.pulsoid.net/api/v2/data/real_time";
        var line = _web.Live(address);
        var shown = new List<HeartRate>();
        var state = "";
        var run = Pulsoid.RunAsync(_web, "secret", shown.Add, (health, text) => state = $"{health}: {text}", _time, _stop.Token);
        line.Arrive("""{"type":"heart_rate","timestamp":"2026-10-17T12:00:00.123Z","heartRate":{"bpm":142}}""");
        await _time.Until(() => shown.Count == 1, step: 0);
        Assert.Equal((142, _time.Seconds), (shown[0].Beats, shown[0].Clock));
        Assert.DoesNotContain("secret", line.Address);
        Assert.Equal("Bearer secret", line.Headers.Single().Value);
        _time.Advance(29);
        Assert.Single(shown);
        _time.Advance(2);
        Assert.Equal(HeartRate.None, shown[1]);
        Assert.StartsWith("Waiting: No heart rate arrives", state);
        Assert.False(line.Disposed);
        line.Arrive("""{"type":"heart_rate","heartRate":{"bpm":0}}""");
        line.Arrive("""{"type":"ingestion_pause","ingestionPause":{"ends_at":"2026-12-24T20:05:00Z"}}""");
        await _time.Until(() => state.Contains("takes no data", StringComparison.Ordinal));
        line.Arrive("""{"type":"heart_rate","heartRate":{"bpm":150}}""");
        await _time.Until(() => shown.Count == 3);
        await End(run);
        Assert.Equal([142, 0, 150, 0], shown.Select(rate => rate.Beats));
    }

    // ---- OBS ----

    [Fact]
    public async Task OBS_gets_the_proof_and_not_the_password()
    {
        Assert.Equal("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=", Obs.Answer("supersecretpassword", "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY="));
        var line = _web.Live("ws://127.0.0.1:4455");
        line.Arrive("""{"op":0,"d":{"rpcVersion":1,"authentication":{"challenge":"c","salt":"s"}}}""");
        line.Arrive("""{"op":2,"d":{"negotiatedRpcVersion":1}}""");
        await using var obs = await Obs.OpenAsync(_web, " 127.0.0.1 ", "password", _time, default);
        Assert.DoesNotContain("password", await line.Sent());
        line.Arrive("""{"op":5,"d":{"eventType":"Something"}}""");
        line.Arrive("""{"op":7,"d":{"requestType":"SaveReplayBuffer","requestId":"1","requestStatus":{"result":false,"code":501}}}""");
        Assert.False((await obs.AskAsync("SaveReplayBuffer", default)).Done);
    }

    [Fact]
    public async Task A_wrong_password_and_a_closed_OBS_are_explained()
    {
        var line = _web.Live("ws://studio:4460");
        line.Arrive("""{"op":0,"d":{"authentication":{"challenge":"c","salt":"s"}}}""");
        line.Close(4009);
        Assert.Contains("does not accept the password", (await Assert.ThrowsAsync<ChatException>(() => Obs.OpenAsync(_web, "ws://studio:4460", "x", _time, default))).Message);
        Assert.Contains("Is it running", (await Assert.ThrowsAsync<ChatException>(() => Obs.OpenAsync(_web, "127.0.0.1:4455", "x", _time, default))).Message);
    }
}
