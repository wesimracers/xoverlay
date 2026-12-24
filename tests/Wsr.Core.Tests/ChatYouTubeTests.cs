using System.Text;
using Wsr.Core.Chat;
using Wsr.Core.Net;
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

    private YouTubeChat Chat(string where = "https://youtu.be/abcdefghijk", YouTubeBudget? budget = null) => new(_web, null, "key", where, budget ?? Budget(), () => _raceLeft, _to, _time);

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
        var budget = Budget();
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
        await _time.Until(() => _to.All.Contains("remove author UC9"));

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
        var budget = Budget();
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
    public async Task After_the_end_of_a_stream_the_next_one_is_awaited_slowly()
    {
        StreamIsLive();
        _web.On(Api + "liveChat/messages/stream", 200, """[{"nextPageToken":"x","offlineAt":"2026-12-24T18:00:00Z","items":[]}]""");
        var run = Chat().RunAsync(_stop.Token);
        await _time.Until(() => _to.State == "Waiting: The YouTube stream has ended.");
        var calls = _web.Calls.Count;
        _time.Advance(290);
        await Task.Delay(5);
        Assert.Equal(calls, _web.Calls.Count);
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
        await _time.Until(() => !_to.Messages.IsEmpty);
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

    /// <summary>An answer that arrives bit by bit.</summary>
    private sealed class SlowBody : Stream
    {
        private readonly System.Threading.Channels.Channel<byte[]> _parts = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();

        public void Add(string part) => Add(Encoding.UTF8.GetBytes(part));

        public void Add(byte[] part) => _parts.Writer.TryWrite(part);

        public void End() => _parts.Writer.Complete();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!await _parts.Reader.WaitToReadAsync(cancellationToken) || !_parts.Reader.TryRead(out var part)) return 0;
            part.CopyTo(buffer);
            return part.Length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
