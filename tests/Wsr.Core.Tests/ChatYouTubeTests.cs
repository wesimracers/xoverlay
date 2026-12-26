using System.Text;
using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatYouTubeTests : IDisposable
{
    private const string Api = "https://youtube.googleapis.com/youtube/v3/";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();
    private readonly Reports _to = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"wsr-youtube-{Guid.NewGuid():N}.json");
    private double _raceLeft = double.NaN;

    public void Dispose()
    {
        _stop.Dispose();
        File.Delete(_file);
    }

    private YouTubeBudget Budget(string key = "key") => new(_file, key, _time);

    /// <summary>One that cannot write its count, as on a full disk: it works all the same.</summary>
    private YouTubeBudget BudgetInMemory => new(Path.Combine(typeof(ChatYouTubeTests).Assembly.Location, "count"), "key", _time);

    private YouTubeChat Chat(string where = "https://youtu.be/abcdefghijk", YouTubeBudget? budget = null) => new(_web, null, "key", where, budget ?? BudgetInMemory, () => _raceLeft, _to, _time);

    private void StreamIsLive() => _web.On(Api + "videos?", 200, """{"items":[{"id":"abcdefghijk","snippet":{"title":"Spa 6 h"},"liveStreamingDetails":{"activeLiveChatId":"chat1"}}]}""");

    private static string Item(string id, string text) => $$"""{"id":"{{id}}","snippet":{"type":"textMessageEvent","authorChannelId":"UC1","displayMessage":"{{text}}","textMessageDetails":{"messageText":"{{text}}"} },"authorDetails":{"displayName":"@viewer","isChatModerator":true} }""";

    [Fact]
    public void A_day_ends_at_midnight_in_California_in_summer_and_winter()
    {
        Assert.Equal(At("2026-12-25T08:00Z"), YouTubeBudget.NextReset(At("2026-12-24T18:00Z")));
        Assert.Equal(At("2026-07-02T07:00Z"), YouTubeBudget.NextReset(At("2026-07-01T07:00Z")));
        // The days on which the clocks change have 23 and 25 hours.
        Assert.Equal(At("2026-03-09T07:00Z"), YouTubeBudget.NextReset(At("2026-03-08T08:00Z")));
        Assert.Equal(At("2026-11-02T08:00Z"), YouTubeBudget.NextReset(At("2026-11-01T07:00Z")));
        static DateTimeOffset At(string text) => DateTimeOffset.Parse(text);
    }

    [Theory]
    [InlineData(3, 11.1, 12)]
    [InlineData(12, 20, 32)]
    [InlineData(24, 18, 32)]
    public void The_free_units_last_for_the_whole_race_and_answers_still_fit(int hours, double shortest, double longest)
    {
        var budget = BudgetInMemory;
        var end = _time.GetUtcNow().AddHours(hours);
        var usedToday = 0;
        double sum = 0, count = 0;
        while (_time.GetUtcNow() < end)
        {
            var before = _time.GetUtcNow();
            var cycle = budget.Cycle(end);
            budget.Spend(YouTubeBudget.PerOpening);
            usedToday = Math.Max(usedToday, budget.Used);
            _time.Set(before.AddSeconds(Math.Max(11.3, cycle)));
            (sum, count) = (sum + (_time.GetUtcNow() - before).TotalSeconds, count + 1);
        }
        Assert.InRange(usedToday, 1, YouTubeBudget.PerDay - 550);
        Assert.InRange(sum / count, shortest, longest);
    }

    [Fact]
    public void The_count_survives_a_restart_and_belongs_to_one_project()
    {
        var budget = Budget();
        budget.Spend(1234);
        Assert.InRange(Budget().Used, 1234, 1300);
        Assert.Equal(0, Budget("another key").Used);
        _time.Set(_time.GetUtcNow().AddDays(1));
        Assert.Equal(0, Budget().Used);
    }

    [Fact]
    public void Reading_and_answering_at_the_same_time_are_both_counted()
    {
        var budget = Budget();
        var faults = 0;
        void Count(string line) => faults += line.Contains("YouTube count", StringComparison.Ordinal) ? 1 : 0;
        Log.Written += Count;
        Parallel.For(0, 400, _ => budget.Spend(YouTubeBudget.PerOpening));
        Log.Written -= Count;
        Assert.Equal((2000, 0), (budget.Used, faults));
        Assert.InRange(Budget().Used, 2000, 2050);
    }

    [Fact]
    public async Task Messages_are_read_while_the_answer_still_grows_and_pages_follow_each_other()
    {
        StreamIsLive();
        var slow = new SlowBody();
        _web.On(Api + "liveChat/messages/stream", call =>
        {
            Assert.DoesNotContain("pageToken", call.Address);
            Assert.Equal("key", call.Headers.Single(header => header.Name == "X-goog-api-key").Value);
            return new WebAnswer(200, [], slow);
        });
        _web.On(Api + "liveChat/messages/stream", 200, $$"""[{"nextPageToken":"p3","items":[{{Item("4", "after the pause")}},{"id":"2","snippet":{"type":"tombstone"} },{"id":"9","snippet":{"type":"userBannedEvent","userBannedDetails":{"bannedUserDetails":{"channelId":"UC9"} } } }]}]""");
        var run = Chat().RunAsync(_stop.Token);
        slow.Add($$"""[{"nextPageToken":"p1","items":[{{Item("1", "an old one")}}""");
        slow.Add("]}\n,\r\n");
        await _time.Until(() => _to.Messages.Count == 1, step: 0);
        // Cut in the middle of an object, of a text and of a letter.
        var second = Encoding.UTF8.GetBytes($$"""{"nextPageToken":"p2","items":[{{Item("2", "brace } quote \\\" ü")}},{{Item("3", "new")}}]}""");
        foreach (var part in second.Chunk(37)) slow.Add(part);
        await _time.Until(() => _to.Messages.Count == 3, step: 0);
        slow.Add("]");
        slow.End();
        await _time.Until(() => _to.All.Contains("remove author UC9"), step: 2);

        Assert.Equal([true, false, false, false], _to.Messages.Select(message => message.Earlier));
        Assert.Equal("brace } quote \" ü", _to.Messages.ElementAt(1).Text);
        Assert.Contains("remove 2", _to.All);
        Assert.Contains("pageToken=p2", _web.Calls.Last().Address);
        Assert.Equal("Good: Reads the chat of \"Spa 6 h\".", _to.State);
        Assert.Empty(_to.Places);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task When_the_free_limit_is_used_up_nothing_is_asked_before_midnight_in_California()
    {
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 403, """[{"error":{"code":403,"message":"The request cannot be completed because you have exceeded your quota.","errors":[{"domain":"youtube.quota","reason":"quotaExceeded"}]}}]""");
        var budget = BudgetInMemory;
        var run = Chat(budget: budget).RunAsync(_stop.Token);
        await _time.Until(() => _to.State.StartsWith("Attention: YouTube's free limit", StringComparison.Ordinal));
        var calls = _web.Calls.Count;
        _time.Advance(13 * 3600);
        await Task.Delay(5);
        Assert.Equal(calls, _web.Calls.Count);
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, "[]");
        _time.Advance(3600);
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal), step: 5);
        Assert.InRange(budget.Used, 1, 20);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_stream_that_only_broke_off_is_found_again_soon_and_one_that_is_over_is_asked_for_seldom()
    {
        for (var i = 0; i < 17; i++)
        {
            StreamIsLive();
            _web.On(Api + "liveChat/messages/stream", 200, """[{"nextPageToken":"x","offlineAt":"2026-12-24T18:00:00Z","items":[]}]""");
        }
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, $$"""[{"nextPageToken":"y","items":[{{Item("1", "back again")}}]}]""");
        var run = Chat().RunAsync(_stop.Token);
        await _time.Until(() => _to.State == "Waiting: The YouTube stream has ended.", step: 0);
        Assert.InRange(await SecondsUntilLook(2), 60, 70);
        await SecondsUntilLook(16);
        Assert.InRange(await SecondsUntilLook(17), 300, 370);
        await SecondsUntilLook(18);
        await _time.Until(() => !_to.Messages.IsEmpty, step: 0);
        await _stop.CancelAsync();
        await run;

        async Task<double> SecondsUntilLook(int number)
        {
            var from = _time.Seconds;
            while (Looks() < number)
            {
                await _time.Until(() => _time.Running > 0 || Looks() >= number, step: 0);
                if (Looks() < number) _time.Advance(5);
            }
            return _time.Seconds - from;
        }

        int Looks() => _web.Calls.Count(call => call.Address.StartsWith(Api + "videos?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_link_of_last_week_is_noticed()
    {
        _web.On(Api + "videos?", 200, """{"items":[{"id":"abcdefghijk","snippet":{"title":"Last week"},"liveStreamingDetails":{"actualStartTime":"2026-12-17T18:00:00Z","actualEndTime":"2026-12-17T22:00:00Z"}}]}""");
        await Chat().RunAsync(_stop.Token);
        Assert.StartsWith("Attention: This YouTube stream is over.", _to.State);
    }

    [Fact]
    public async Task A_stream_that_begins_hours_later_is_found_as_soon_as_the_game_runs()
    {
        for (var i = 0; i < 40; i++) _web.On(Api + "videos?", 200, """{"items":[{"id":"abcdefghijk","snippet":{},"liveStreamingDetails":{"scheduledStartTime":"2026-12-25T20:00:00Z"}}]}""");
        var chat = Chat();
        var run = chat.RunAsync(_stop.Token);
        await _time.Until(() => _web.Calls.Count > 20, step: 60);
        var seldom = _web.Calls.Count;
        _time.Advance(200);
        await Task.Delay(5);
        Assert.Equal(seldom, _web.Calls.Count);
        chat.LookNow();
        await _time.Until(() => _web.Calls.Count == seldom + 1, step: 0);
        var looked = _time.GetUtcNow();
        await _time.Until(() => _web.Calls.Count > seldom + 1, step: 10);
        // Again after a minute, not after five as before.
        Assert.InRange((_time.GetUtcNow() - looked).TotalMinutes, 0.9, 4.9);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_stream_that_never_comes_costs_fewer_searches_than_a_day_has()
    {
        _web.On(Api + "channels?", 200, """{"items":[{"id":"UC1"}]}""");
        for (var i = 0; i < 120; i++) _web.On(Api + "search?", 200, """{"items":[]}""");
        var run = Chat("@somebody").RunAsync(_stop.Token);
        await Wait(hours: 4);
        Assert.InRange(_web.Calls.Count, 40, 60);
        await Wait(hours: 10);
        Assert.InRange(_web.Calls.Count, 60, 95);
        Assert.EndsWith("switch YouTube off and on.", _to.State);
        await _stop.CancelAsync();
        await run;

        // Jumps from pause to pause.
        async Task Wait(int hours)
        {
            for (var minute = 0; minute < 60 * hours; minute++)
            {
                await _time.Until(() => _time.Running > 0, step: 0);
                _time.Advance(60);
            }
        }
    }

    [Fact]
    public async Task A_break_in_the_middle_of_an_answer_loses_nothing()
    {
        StreamIsLive();
        var cut = new SlowBody();
        _web.On(Api + "liveChat/messages/stream", _ => new WebAnswer(200, [], cut));
        _web.On(Api + "liveChat/messages/stream", 200, $$"""[{"nextPageToken":"p2","items":[{{Item("2", "after the break")}}]}]""");
        var run = Chat().RunAsync(_stop.Token);
        cut.Add($$"""[{"nextPageToken":"p1","items":[{{Item("1", "before")}}]},{"nextPageToken":"p1b","it""");
        await _time.Until(() => _to.Messages.Count == 1, step: 0);
        cut.End(new IOException("reset"));
        await _time.Until(() => _to.Messages.Count == 2, step: 2);
        Assert.Contains("pageToken=p1", _web.Calls.Last().Address);
        Assert.False(_to.Messages.Last().Earlier);
        await _stop.CancelAsync();
        await run;
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(20, false)]
    public async Task After_minutes_without_internet_it_goes_on_where_it_stopped_but_does_not_tell_old_news_as_new(int minutes, bool goesOn)
    {
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, """[{"nextPageToken":"p1","items":[]}]""");
        for (var i = 0; i < 7; i++) _web.On(Api + "liveChat/messages/stream", _ => throw new WebFault(WebFaultKind.NoConnection, "offline"));
        _web.On(Api + "liveChat/messages/stream", _ =>
        {
            _time.Set(_time.GetUtcNow().AddMinutes(minutes));
            throw new WebFault(WebFaultKind.NoConnection, "still offline");
        });
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, "[]");
        var run = Chat().RunAsync(_stop.Token);
        await _time.Until(() => _web.Calls.Count >= 12, step: 20);
        Assert.Equal(goesOn, _web.Calls.ElementAt(11).Address.Contains("pageToken=p1", StringComparison.Ordinal));
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Too_many_calls_in_a_minute_are_not_the_end_of_the_day()
    {
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 429, """[{"error":{"code":429,"message":"Quota exceeded for quota metric 'Queries' and limit 'Queries per minute' of service 'youtube.googleapis.com'.","status":"RESOURCE_EXHAUSTED","details":[{"reason":"RATE_LIMIT_EXCEEDED"}]}}]""");
        _web.On(Api + "liveChat/messages/stream", 200, "[]");
        var run = Chat().RunAsync(_stop.Token);
        await _time.Until(() => _to.State.StartsWith("Waiting: No connection", StringComparison.Ordinal), step: 0);
        await _time.Until(() => _to.State.StartsWith("Good", StringComparison.Ordinal), step: 1);
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Searches_that_somebody_else_has_used_up_cost_the_search_and_not_the_chat()
    {
        _web.On(Api + "channels?", 200, """{"items":[{"id":"UC1"}]}""");
        _web.On(Api + "search?", 429, """{"error":{"code":429,"message":"Quota exceeded for quota metric 'Search Queries' and limit 'Search Queries per day' of service 'youtube.googleapis.com'.","status":"RESOURCE_EXHAUSTED"}}""");
        var budget = Budget();
        var run = Chat("@driver", budget).RunAsync(_stop.Token);
        await _time.Until(() => _to.State.Length > 0, step: 0);
        Assert.Equal("Attention: YouTube allows no more searches today. Paste the link of your stream here instead of the channel.", _to.State);
        Assert.Equal((1, false), (budget.Used, budget.MaySearch));
        // The next day it looks again by itself.
        _web.On(Api + "search?", 200, """{"items":[{"id":{"videoId":"abcdefghijk"}}]}""");
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, "[]");
        await _time.Until(() => _time.Running > 0, step: 0);
        _time.Set(_time.GetUtcNow().AddHours(15));
        await _time.Until(() => _web.Calls.Any(call => call.Address.Contains("liveChat/messages", StringComparison.Ordinal)), step: 60);
        Assert.Equal(2, _web.Calls.Count(call => call.Address.StartsWith(Api + "search?", StringComparison.Ordinal)));
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Hours_without_internet_cost_no_searches()
    {
        _web.On(Api + "channels?", 200, """{"items":[{"id":"UC1"}]}""");
        for (var i = 0; i < 20; i++) _web.On(Api + "search?", _ => throw new WebFault(WebFaultKind.NoConnection, "offline"));
        var budget = Budget();
        var run = Chat("@driver", budget).RunAsync(_stop.Token);
        await _time.Until(() => _web.Calls.Count > 15, step: 40);
        Assert.True(budget.MaySearch);
        Assert.Contains("\"searches\":0", File.ReadAllText(_file));
        await _stop.CancelAsync();
        await run;
    }

    [Fact]
    public async Task When_the_sign_in_has_ended_the_key_still_reads()
    {
        var secrets = new MemorySecrets();
        secrets.Write("youtube", """{"access":"a1","renew":"r1","client":"c","clientSecret":"s","rights":""}""");
        _web.On(Api + "channels?part=id,snippet&mine=true", 401, "{}").On("https://oauth2.googleapis.com/token", 400, """{"error":"invalid_grant"}""").On(Api + "channels?part=id,snippet&mine=true", 401, "{}");
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, $$"""[{"nextPageToken":"p1","items":[{{Item("1", "hello")}}]}]""");
        var chat = new YouTubeChat(_web, Login.Load(_web, secrets, "YouTube", "youtube", GoogleSignIn.TokenAt), "key", "https://youtu.be/abcdefghijk", BudgetInMemory, () => double.NaN, _to, _time);
        var run = chat.RunAsync(_stop.Token);
        await _time.Until(() => !_to.Messages.IsEmpty);
        Assert.EndsWith("To answer, please sign in again.", _to.State);
        await _stop.CancelAsync();
        await run;
    }

    [Theory]
    [InlineData("@Driver")]
    [InlineData("https://www.youtube.com/channel/UC1234567890123456789012")]
    public async Task His_own_channel_needs_no_search_once_he_has_signed_in(string where)
    {
        var secrets = new MemorySecrets();
        secrets.Write("youtube", """{"access":"a1","renew":"r1","client":"c","clientSecret":"s","rights":""}""");
        _web.On(Api + "channels?part=id,snippet&mine=true", 200, """{"items":[{"id":"UC1234567890123456789012","snippet":{"customUrl":"@driver"}}]}""");
        _web.On(Api + "liveBroadcasts?part=id,snippet&broadcastStatus=active", 200, """{"items":[{"id":"abcdefghijk","snippet":{"title":"Unlisted","liveChatId":"chat1"}}]}""");
        _web.On(Api + "liveChat/messages/stream", 200, "[]");
        var run = new YouTubeChat(_web, Login.Load(_web, secrets, "YouTube", "youtube", GoogleSignIn.TokenAt), "", where, BudgetInMemory, () => double.NaN, _to, _time).RunAsync(_stop.Token);
        await _time.Until(() => _to.State == "Good: Reads the chat of \"Unlisted\".", step: 0);
        await _stop.CancelAsync();
        await run;
    }

    [Theory]
    [InlineData(400, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""", "does not accept this key")]
    [InlineData(403, """{"error":{"code":403,"message":"YouTube Data API v3 has not been used in project 1 before","details":[{"reason":"SERVICE_DISABLED"}]}}""", "Switch it on there")]
    [InlineData(403, """{"error":{"code":403,"message":"Requests are blocked.","details":[{"reason":"API_KEY_SERVICE_BLOCKED"}]}}""", "This key is restricted")]
    public async Task What_is_wrong_with_the_key_is_said_in_words(int status, string answer, string said)
    {
        _web.On(Api + "videos?", status, answer);
        await Chat().RunAsync(_stop.Token);
        Assert.Contains(said, _to.State);
        Assert.StartsWith("Attention", _to.State);
    }

    [Fact]
    public async Task When_the_new_address_is_refused_the_old_one_is_used()
    {
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 404, "Not Found");
        _web.On(Api + "liveChat/messages/stream", 404, """{"error":{"code":404,"message":"Method not found."}}""");
        _web.On(Api + "liveChat/messages?part", 200, $$"""{"nextPageToken":"p1","pollingIntervalMillis":5000,"items":[{{Item("1", "hello")}}]}""");
        var run = Chat().RunAsync(_stop.Token);
        await _time.Until(() => !_to.Messages.IsEmpty, step: 2);
        await _stop.CancelAsync();
        await run;
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abcdefghijk&t=5", "abcdefghijk", "", "")]
    [InlineData("youtu.be/abc-efg_ijk?si=1", "abc-efg_ijk", "", "")]
    [InlineData("https://www.youtube.com/live/abcdefghijk?feature=share", "abcdefghijk", "", "")]
    [InlineData("https://studio.youtube.com/video/abcdefghijk/livestreaming", "abcdefghijk", "", "")]
    [InlineData("https://www.youtube.com/@some.driver/streams", "", "", "some.driver")]
    [InlineData("https://www.youtube.com/channel/UC1234567890123456789012", "", "UC1234567890123456789012", "")]
    [InlineData("UC1234567890123456789012", "", "UC1234567890123456789012", "")]
    [InlineData("@elevenletrs", "", "", "elevenletrs")]
    [InlineData("elevenlettr", "", "", "elevenlettr")]
    [InlineData("  ", "", "", "")]
    public void Everything_people_paste_is_understood(string text, string video, string channel, string handle) => Assert.Equal(new YouTubePlace(video, channel, handle), YouTubePlace.From(text));

    [Fact]
    public async Task An_answer_names_the_person_and_fits_into_two_hundred_letters()
    {
        _web.On(Api + "liveChat/messages?part=snippet", 200, """{"id":"mine"}""");
        var chat = Chat();
        var target = new ChatTarget(ChatPlatform.YouTube, "chat1", "YouTube", "1", "viewer");
        Assert.Equal(192, chat.LongestFor(target));
        Assert.Equal(new SendResult(SendOutcome.Sent, "", "mine"), await chat.SendAsync(target, "thanks", default));
        Assert.Contains("\"messageText\":\"@viewer thanks\"", FakeWeb.BodyOf(_web.Calls.Single()));
    }
}
