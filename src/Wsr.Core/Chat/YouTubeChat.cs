using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Ui;

namespace Wsr.Core.Chat;

/// <summary>Which stream: from what the driver pasted, a link to the stream, a link to the channel, or the channel's name.</summary>
internal readonly record struct YouTubePlace(string Video, string ChannelId, string Handle)
{
    public static YouTubePlace From(string text)
    {
        text = text.Trim();
        if (Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var link))
        {
            var path = link.AbsolutePath.Trim('/').Split('/');
            if (link.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase)) return new(Id(path[0]), "", "");
            if (link.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase))
            {
                if (link.Query.IndexOf("v=", StringComparison.Ordinal) is > 0 and var video) return new(Id(link.Query[(video + 2)..]), "", "");
                return path switch
                {
                    ["live" or "embed" or "video", var id, ..] => new(Id(id), "", ""), ["channel", var id, ..] => new("", id, ""), ["c" or "user", var name, ..] => new("", "", name), _ => new("", "", path[0].TrimStart('@')),
                };
            }
        }
        // A video always needs its link: its bare id has eleven letters, and so has many a channel name.
        return text.StartsWith("UC", StringComparison.Ordinal) && text.Length == 24 ? new("", text, "") : new("", "", text.TrimStart('@'));

        static string Id(string text) => new([.. text.TakeWhile(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_').Take(11)]);
    }
}

/// <summary>
/// The chat of a YouTube stream, through the user's own Google project. A key is enough to read; writing needs a sign-in.
/// The chat comes over a connection that YouTube closes every ten seconds; <see cref="YouTubeBudget"/> says when to open the next.
/// </summary>
/// <param name="login">Null = read only, with <paramref name="key"/>.</param>
/// <param name="where">Channel or link. Empty = the stream of the one who signed in.</param>
/// <param name="secondsLeft">Seconds until the race ends, NaN when nobody knows.</param>
internal sealed class YouTubeChat(IWeb web, Login? login, string key, string where, YouTubeBudget budget, Func<double> secondsLeft, IChatSink to, TimeProvider time) : IChatSource
{
    public const string Secret = "youtube", KeySecret = "youtube-key";
    private const string Api = "https://youtube.googleapis.com/youtube/v3/";
    private const double LongestStream = 6 * 3600, AfterTheRace = 1800;
    /// <summary>How often to look for a stream that has not begun or has ended: often at first, then seldom. The searches of a whole evening and night stay below YouTube's 100 a day.</summary>
    private const int EagerLooks = 15, EveningLooks = 50;
    private readonly YouTubePlace _place = YouTubePlace.From(where);
    private string _channelId = "", _video = "", _me = "", _myName = "";
    private volatile string _chat = "";
    /// <summary>Where the last answer of which chat ended. Kept after every piece, so a break loses nothing.</summary>
    private string _page = "", _pageOf = "";
    private long _pageAt;
    private volatile int _looks;
    private volatile TaskCompletionSource _hurry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _plain;

    /// <summary>An answer begins with the name: YouTube knows no replies.</summary>
    public int LongestFor(ChatTarget target) => 200 - Prefix(target).Length;

    public Task RunAsync(CancellationToken stop) => Line.HoldAsync("YouTube", TalkAsync, to.Tell, time, stop);

    /// <summary>Today's free units are gone: nothing more can be asked before midnight in California.</summary>
    private sealed class NothingLeft : Exception;

    /// <summary>The stream is over or has no chat.</summary>
    private sealed class ChatOver(string text) : Exception(text);

    private async Task TalkAsync(CancellationToken stop)
    {
        try
        {
            if (SignedIn is not null && _me.Length == 0) await AskWhoIAmAsync(stop).ConfigureAwait(false);
            var title = await FindAsync(stop).ConfigureAwait(false);
            await ReadAsync(title, stop).ConfigureAwait(false);
        }
        catch (ChatOver over)
        {
            // It may only have broken off, and YouTube goes on calling a stream live for a while after its end: look again, but not at once.
            _video = "";
            to.Tell(Health.Waiting, over.Message);
            await PauseAsync(stop).ConfigureAwait(false);
        }
        catch (NothingLeft)
        {
            budget.Drain();
            var reset = YouTubeBudget.NextReset(time.GetUtcNow());
            to.Tell(Health.Attention, $"YouTube's free limit for today is used up. The chat comes back at {reset.ToLocalTime():HH:mm}.");
            await SleepAsync((reset - time.GetUtcNow()).TotalSeconds + 60, stop).ConfigureAwait(false);
        }
        finally
        {
            _chat = "";
            to.Rooms([]);
        }
    }

    // ---- finding the stream ----

    private async Task AskWhoIAmAsync(CancellationToken stop)
    {
        try
        {
            var mine = (await GetAsync("channels?part=id,snippet&mine=true", 1, stop).ConfigureAwait(false)).Items("items").FirstOrDefault();
            (_me, _myName) = (mine.Text("id"), mine.Get("snippet").Text("customUrl"));
        }
        catch (ChatException) when (SignedIn is null)
        {
            // A key does not know who asks.
        }
    }

    /// <summary>Waits until there is a chat and returns the title of the stream.</summary>
    private async Task<string> FindAsync(CancellationToken stop)
    {
        while (true)
        {
            (_chat, var title) = await LookAsync(stop).ConfigureAwait(false);
            if (_chat.Length > 0) return title;
            if (Searches && !budget.MaySearch) to.Tell(Health.Attention, "YouTube allows no more searches today. Paste the link of your stream here instead of the channel.");
            else to.Tell(Health.Waiting, $"Waiting for your YouTube stream to begin.{(_looks < EagerLooks ? "" : " To look right now, switch YouTube off and on.")}");
            await PauseAsync(stop).ConfigureAwait(false);
        }
    }

    /// <summary>His own channel, also when he has written its name. It needs no search, and streams that are not listed are found as well.</summary>
    private bool IsOwn => where.Length == 0 || (SignedIn is not null && _me.Length > 0 && (_place.ChannelId == _me || (_place.Handle.Length > 0 && _place.Handle.Equals(_myName.TrimStart('@'), StringComparison.OrdinalIgnoreCase))));

    /// <summary>A search is dear; looking at a known stream or at one's own costs next to nothing.</summary>
    private bool Searches => _place.Video.Length == 0 && !IsOwn;

    private async Task PauseAsync(CancellationToken stop)
    {
        var minutes = _looks++ switch { < EagerLooks => Searches ? 2 : 1, < EveningLooks => 5, _ => Searches ? 20 : 5 };
        await _hurry.Task.WaitAsync(TimeSpan.FromMinutes(minutes), time, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_hurry.Task.IsCompleted) _hurry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stop.ThrowIfCancellationRequested();
    }

    /// <summary>The driver has sat down in the car: if his stream has not been found yet, look often again.</summary>
    public void LookNow()
    {
        if (_chat.Length > 0) return;
        _looks = 0;
        _hurry.TrySetResult();
    }

    private async Task<(string Chat, string Title)> LookAsync(CancellationToken stop)
    {
        if (IsOwn)
        {
            if (login is null) throw new ChatException("Which channel? Write its name, or paste the link of the stream.");
            var mine = (await GetAsync("liveBroadcasts?part=id,snippet&broadcastStatus=active&broadcastType=all", 1, stop).ConfigureAwait(false)).Items("items").FirstOrDefault();
            return (mine.Get("snippet").Text("liveChatId"), mine.Get("snippet").Text("title"));
        }
        if (_video.Length == 0) _video = _place.Video.Length > 0 ? _place.Video : await SearchAsync(stop).ConfigureAwait(false);
        if (_video.Length == 0) return ("", "");
        var stream = (await GetAsync($"videos?part=snippet,liveStreamingDetails&id={_video}", 1, stop).ConfigureAwait(false)).Items("items").FirstOrDefault();
        if (stream.Text("id").Length == 0 && _place.Video.Length > 0) throw new ChatException("YouTube knows no stream under this link. Is it private?");
        var live = stream.Get("liveStreamingDetails");
        if (_place.Video.Length > 0 && live.Text("actualEndTime").Length > 0) throw new ChatException("This YouTube stream is over. Paste the link of the next one, or the name of your channel.");
        var chat = live.Text("activeLiveChatId");
        // What a search found and has no chat is old: search again next time.
        if (chat.Length == 0) _video = "";
        return (chat, stream.Get("snippet").Text("title"));
    }

    private async Task<string> SearchAsync(CancellationToken stop)
    {
        if (_channelId.Length == 0) _channelId = _place.ChannelId;
        if (_channelId.Length == 0) _channelId = (await GetAsync($"channels?part=id&forHandle={Uri.EscapeDataString("@" + _place.Handle)}", 1, stop).ConfigureAwait(false)).Items("items").FirstOrDefault().Text("id");
        if (_channelId.Length == 0) throw new ChatException($"There is no YouTube channel \"@{_place.Handle}\". Is the name right?");
        if (!budget.MaySearch) return "";
        try
        {
            var found = await GetAsync($"search?part=id&channelId={_channelId}&eventType=live&type=video", 0, stop).ConfigureAwait(false);
            budget.Searched();
            return found.Items("items").FirstOrDefault().Get("id").Text("videoId");
        }
        catch (NothingLeft)
        {
            // Searches are counted apart from the units: the chat itself can still be read.
            budget.Searched(wasLast: true);
            return "";
        }
    }

    // ---- reading ----

    private async Task ReadAsync(string title, CancellationToken stop)
    {
        title = ChatText.Plain(title, 40);
        to.Rooms(SignedIn is null ? [] : [new ChatRoom(_chat, "YouTube")]);
        // After a long break the last few messages are enough. All the others would come as if they were new, and be read aloud.
        if (_pageOf != _chat || time.GetElapsedTime(_pageAt).TotalMinutes > 10) (_page, _pageOf) = ("", _chat);
        var broken = 0;
        while (true)
        {
            var opened = time.GetTimestamp();
            var left = secondsLeft();
            var cycle = budget.Cycle(time.GetUtcNow().AddSeconds(double.IsNaN(left) ? LongestStream : left + AfterTheRace));
            budget.Spend(YouTubeBudget.PerOpening);
            try
            {
                await OpenAsync(() => to.Tell(Health.Good, $"Reads the chat of \"{title}\"{Pace(cycle)}{(login is { Ended: true } ? " To answer, please sign in again." : "")}"), stop).ConfigureAwait(false);
                (broken, _looks) = (0, 0);
            }
            catch (IOException) when (++broken < 8)
            {
                to.Tell(Health.Waiting, "No connection to YouTube. It is tried again by itself.");
                cycle = Math.Max(cycle, 1 << broken);
            }
            await SleepAsync(cycle - time.GetElapsedTime(opened).TotalSeconds, stop).ConfigureAwait(false);
        }
    }

    private static string Pace(double cycle) => cycle switch
    {
        < 20 => ".",
        < 600 => $" every {cycle:F0} seconds, so that YouTube's free limit lasts to the end.",
        _ => " seldom now: YouTube's free limit for today is nearly used up.",
    };

    /// <summary>One opening: everything since the last one, and what comes in the next ten seconds.</summary>
    private async Task OpenAsync(Action works, CancellationToken stop)
    {
        var address = $"{Api}liveChat/messages{(_plain ? "" : "/stream")}?part=id,snippet,authorDetails&liveChatId={Uri.EscapeDataString(_chat)}&maxResults=200&profileImageSize=16{(_page.Length > 0 ? $"&pageToken={Uri.EscapeDataString(_page)}" : "")}";
        using var answer = await SendAsync(WebCall.Get(address), stop).ConfigureAwait(false);
        if (answer.Good) works();
        await foreach (var piece in Json.PiecesAsync(answer.Body, stop).ConfigureAwait(false))
        {
            if (!answer.Good || piece.Get("error").ValueKind == JsonValueKind.Object)
            {
                var reason = Reason(piece.Get("error"));
                if (reason.Contains("pageTokenInvalid", StringComparison.Ordinal))
                {
                    _page = "";
                    return;
                }
                // The stream address is new. The old one gives the same, a little later.
                if (!_plain && answer.Status is 400 or 404 or 501 && !reason.Contains("liveChat", StringComparison.Ordinal) && !reason.Contains("KEY", StringComparison.OrdinalIgnoreCase))
                {
                    _plain = true;
                    return;
                }
                throw Fault(answer.Status, piece.Get("error"));
            }
            // The first answer without a page brings up to 75 messages from before.
            var over = Take(piece, earlier: _page.Length == 0);
            if (piece.Text("nextPageToken") is { Length: > 0 } next) (_page, _pageAt) = (next, time.GetTimestamp());
            if (over) throw new ChatOver("The YouTube stream has ended.");
        }
        if (!answer.Good) throw Fault(answer.Status, default);
    }

    private bool Take(JsonElement piece, bool earlier)
    {
        var over = piece.Text("offlineAt").Length > 0;
        foreach (var item in piece.Items("items"))
        {
            var what = item.Get("snippet");
            switch (what.Text("type"))
            {
                case "tombstone": to.Remove(item.Text("id")); break;
                case "userBannedEvent": to.RemoveAuthor(what.Get("userBannedDetails").Get("bannedUserDetails").Text("channelId")); break;
                case "chatEndedEvent": over = true; break;
                case var kind:
                    var message = Message(item, what, kind, earlier);
                    if (message.Text.Length + message.Paid.Length > 0) to.Add(message);
                    break;
            }
        }
        return over;
    }

    private ChatMessage Message(JsonElement item, JsonElement what, string kind, bool earlier)
    {
        var who = item.Get("authorDetails");
        var author = what.Text("authorChannelId") is { Length: > 0 } id ? id : who.Text("channelId");
        var shown = what.Text("displayMessage");
        var (text, paid) = kind switch
        {
            "textMessageEvent" => (what.Get("textMessageDetails").Text("messageText") is { Length: > 0 } words ? words : shown, ""),
            "superChatEvent" => (what.Get("superChatDetails").Text("userComment"), what.Get("superChatDetails").Text("amountDisplayString")),
            "superStickerEvent" => ("(sticker)", what.Get("superStickerDetails").Text("amountDisplayString")),
            _ => (shown, ""),
        };
        return new ChatMessage(ChatPlatform.YouTube, item.Text("id"), _chat)
        {
            AuthorId = author, Author = who.Text("displayName").TrimStart('@'), Text = text, Spoken = text, Paid = paid, Earlier = earlier, Mine = _me.Length > 0 && author == _me,
            Kind = kind switch { "superChatEvent" or "superStickerEvent" or "giftEvent" => ChatKind.Paid, "textMessageEvent" => ChatKind.Text, _ => ChatKind.Member },
            Role = (who.Flag("isChatOwner") ? ChatRole.Owner : 0) | (who.Flag("isChatModerator") ? ChatRole.Moderator : 0) | (who.Flag("isChatSponsor") ? ChatRole.Member : 0),
            ToMe = _myName.Length > 1 && text.Contains(_myName, StringComparison.OrdinalIgnoreCase),
        };
    }

    // ---- writing ----

    private static string Prefix(ChatTarget target) => target.MessageId.Length > 0 ? $"@{target.Author} " : "";

    public async Task<SendResult> SendAsync(ChatTarget target, string text, CancellationToken stop)
    {
        budget.Spend(YouTubeBudget.PerMessage);
        using var answer = await SendAsync(new WebCall("POST", Api + "liveChat/messages?part=snippet")
        {
            Body = Json.Write(json =>
            {
                json.WriteStartObject("snippet");
                json.WriteString("liveChatId", target.Channel);
                json.WriteString("type", "textMessageEvent");
                json.WriteStartObject("textMessageDetails");
                json.WriteString("messageText", Prefix(target) + text);
                json.WriteEndObject();
                json.WriteEndObject();
            }),
        }, stop).ConfigureAwait(false);
        var json = await answer.JsonAsync(stop).ConfigureAwait(false);
        if (answer.Good) return new SendResult(SendOutcome.Sent, Id: json.Text("id"));
        if (answer.Status >= 500) return new SendResult(SendOutcome.Unknown);
        var reason = Reason(json.Get("error"));
        return new SendResult(SendOutcome.Refused, Why("quota") ? "YouTube's free limit for today is used up" : Why("liveChatEnded") || Why("NotFound") ? "the stream has ended" : Why("liveChatDisabled") ? "the chat is switched off"
            : Why("rateLimit") ? "too many messages in a short time" : Why("messageText") ? "YouTube does not take this text" : answer.Status is 401 or 403 ? "YouTube does not let you write here" : $"YouTube refused it ({answer.Status})");

        bool Why(string part) => reason.Contains(part, StringComparison.OrdinalIgnoreCase);
    }

    // ---- calls ----

    /// <summary>Null when only the key is left, which can read but not write.</summary>
    private Login? SignedIn => login is { Ended: false } ? login : null;

    private async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        if (SignedIn is { } signedIn)
        {
            try
            {
                return await signedIn.SendAsync(call, stop).ConfigureAwait(false);
            }
            catch (ChatException) when (key.Length > 0 && where.Length > 0)
            {
                // Reading goes on with the key: better than no chat tonight.
                to.Rooms([]);
            }
        }
        return await web.SendAsync(call with { Headers = [new WebHeader("X-goog-api-key", key)] }, stop).ConfigureAwait(false);
    }

    private async Task<JsonElement> GetAsync(string path, int units, CancellationToken stop)
    {
        budget.Spend(units);
        using var answer = await SendAsync(WebCall.Get(Api + path), stop).ConfigureAwait(false);
        var json = await answer.JsonAsync(stop).ConfigureAwait(false);
        return answer.Good ? json : throw Fault(answer.Status, json.Get("error"));
    }

    /// <summary>Google has an old and a new way to say what is wrong, in different places. All of them in one text.</summary>
    private static string Reason(JsonElement error) =>
        string.Join(' ', error.Items("errors").Concat(error.Items("details")).Select(detail => detail.Text("reason")).Append(error.Text("status")).Append(error.Text("message")));

    private static Exception Fault(int status, JsonElement error)
    {
        var reason = Reason(error);
        if (Says("quotaExceeded") || Says("dailyLimitExceeded") || (Says("RESOURCE_EXHAUSTED") && Says("per day"))) return new NothingLeft();
        if (Says("liveChatEnded") || Says("liveChatNotFound")) return new ChatOver("The YouTube stream has ended.");
        if (Says("liveStreamingNotEnabled")) return new ChatException("Live streaming is not switched on for your YouTube channel yet.");
        if (Says("liveChatDisabled")) return new ChatOver("The chat of this YouTube stream is switched off.");
        if (Says("API key not valid") || Says("keyInvalid") || Says("API_KEY_INVALID")) return new ChatException("YouTube does not accept this key. Please copy it once more.");
        if (Says("SERVICE_DISABLED") || Says("accessNotConfigured") || Says("has not been used")) return new ChatException("Your Google project has no \"YouTube Data API v3\" yet. Switch it on there, then switch YouTube off and on here.");
        if (Says("API_KEY_SERVICE_BLOCKED") || Says("REFERRER_BLOCKED") || Says("IP_ADDRESS_BLOCKED")) return new ChatException("This key is restricted. Allow it to use the \"YouTube Data API v3\" from any address.");
        if (status is 401 or 403 && !Says("rateLimit")) return new ChatException("YouTube does not show this chat to you. Is the stream private?");
        return new WebFault(WebFaultKind.Other, $"YouTube answered {status}.");

        bool Says(string word) => reason.Contains(word, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SleepAsync(double seconds, CancellationToken stop)
    {
        if (seconds > 0 && !await Line.SleepAsync(seconds, time, stop).ConfigureAwait(false)) throw new OperationCanceledException(stop);
    }
}
