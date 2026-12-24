using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>
/// The chat of one Twitch channel. Twitch talks over a live line on which we must stay silent; everything we want goes
/// through ordinary calls. What was written while the line was down is lost, and the feed says so.
/// </summary>
/// <param name="where">Name or link of the channel, empty = the driver's own.</param>
internal sealed class TwitchChat(IWeb web, TwitchAccount account, string where, IChatSink to, TimeProvider time) : IChatSource
{
    private const string Address = "wss://eventsub.wss.twitch.tv/ws?keepalive_timeout_seconds=30";
    private const double GapWorthAWord = 5;
    private static readonly string[] Events = ["channel.chat.message", "channel.chat.notification", "channel.chat.message_delete", "channel.chat.clear_user_messages", "channel.chat.clear"];
    private readonly string _channel = NameIn(where);
    private string _room = "", _roomName = "";
    private long _checkedAt, _lostAt;

    public int LongestFor(ChatTarget target) => 500;

    public Task RunAsync(CancellationToken stop) => Line.HoldAsync("Twitch", TalkAsync, to.Tell, time, stop);

    /// <summary>"name", "@name", "#name" or the link of the channel.</summary>
    public static string NameIn(string text)
    {
        const string site = "twitch.tv/";
        if (text.IndexOf(site, StringComparison.OrdinalIgnoreCase) is >= 0 and var at) text = text[(at + site.Length)..];
        return new string([.. text.Trim().TrimStart('@', '#').TakeWhile(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_')]);
    }

    private sealed record Connection(ILiveSocket Socket, string Session, double Patience);

    private async Task TalkAsync(CancellationToken stop)
    {
        to.Tell(Health.Waiting, "Connecting to Twitch.");
        await account.CheckAsync(stop).ConfigureAwait(false);
        _checkedAt = time.GetTimestamp();
        if (_room.Length == 0) await FindRoomAsync(stop).ConfigureAwait(false);
        var line = await ConnectAsync(Address, stop).ConfigureAwait(false);
        var listening = false;
        try
        {
            await SubscribeAsync(line.Session, stop).ConfigureAwait(false);
            listening = true;
            SayWhatIsMissing();
            to.Rooms([new ChatRoom(_room, "Twitch")]);
            to.Tell(Health.Good, $"Connected to the chat of {_roomName}.");
            while (true)
            {
                await CheckEveryHourAsync(stop).ConfigureAwait(false);
                var message = await line.Socket.NextAsync(line.Patience, time, stop).ConfigureAwait(false);
                if (message.Kind == LiveMessageKind.Closed) throw new WebFault(WebFaultKind.Closed, $"Twitch closed the line ({line.Socket.CloseCode}).");
                var json = Json.Parse(message.Data.Span);
                switch (json.Get("metadata").Text("message_type"))
                {
                    case "notification": Take(json); break;
                    case "session_reconnect": line = await MoveAsync(line, json.Get("payload").Get("session").Text("reconnect_url"), stop).ConfigureAwait(false); break;
                    case "revocation": Revoked(json.Get("payload").Get("subscription")); break;
                }
            }
        }
        finally
        {
            if (listening) _lostAt = time.GetTimestamp();
            await line.Socket.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task FindRoomAsync(CancellationToken stop)
    {
        if (_channel.Length == 0 || _channel.Equals(account.Name, StringComparison.OrdinalIgnoreCase))
        {
            (_room, _roomName) = (account.UserId, account.Name);
            return;
        }
        var (status, answer) = await account.GetAsync($"users?login={_channel}", stop).ConfigureAwait(false);
        if (status is not (200 or 400)) throw new WebFault(WebFaultKind.Other, $"Twitch did not answer the question for a channel ({status}).");
        var found = answer.Items("data").FirstOrDefault();
        if (found.Text("id").Length == 0) throw new ChatException($"There is no Twitch channel \"{_channel}\". Is the name right?");
        (_room, _roomName) = (found.Text("id"), found.Text("login"));
    }

    /// <summary>Opens a line and waits for its welcome.</summary>
    private async Task<Connection> ConnectAsync(string address, CancellationToken stop)
    {
        var socket = await web.OpenAsync(address, [], time, stop).ConfigureAwait(false);
        try
        {
            var welcome = Json.Parse((await socket.NextAsync(10, time, stop).ConfigureAwait(false)).Data.Span);
            var session = welcome.Get("payload").Get("session");
            if (welcome.Get("metadata").Text("message_type") != "session_welcome") throw new WebFault(WebFaultKind.Other, "Twitch did not say welcome.");
            return new Connection(socket, session.Text("id"), (session.Number("keepalive_timeout_seconds") is > 0 and var quiet ? quiet : 10) + 5);
        }
        catch
        {
            await socket.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The first one must arrive within ten seconds, or Twitch closes the line.</summary>
    private async Task SubscribeAsync(string session, CancellationToken stop)
    {
        foreach (var kind in Events)
        {
            var (status, _) = await account.PostAsync("eventsub/subscriptions", json =>
            {
                json.WriteString("type", kind);
                json.WriteString("version", "1");
                json.WriteStartObject("condition");
                json.WriteString("broadcaster_user_id", _room);
                json.WriteString("user_id", account.UserId);
                json.WriteEndObject();
                json.WriteStartObject("transport");
                json.WriteString("method", "websocket");
                json.WriteString("session_id", session);
                json.WriteEndObject();
            }, stop).ConfigureAwait(false);
            const int accepted = 202, alreadyThere = 409;
            if (status is accepted or alreadyThere) continue;
            if (kind != Events[0]) Log.Warn($"twitch refused {kind} ({status})");
            else if (status is 401 or 403) throw new ChatException($"Twitch does not let you read the chat of {_roomName}. Please sign in again.");
            else throw new WebFault(WebFaultKind.Refused, $"Twitch refused to send the chat ({status}).");
        }
    }

    private void SayWhatIsMissing()
    {
        if (_lostAt == 0) return;
        var gap = time.GetElapsedTime(_lostAt).TotalSeconds;
        if (gap < GapWorthAWord) return;
        to.Add(new ChatMessage(ChatPlatform.Twitch, $"gap-{time.GetTimestamp()}", _room) { Kind = ChatKind.System, Text = gap < 90 ? $"{gap:F0} seconds of chat are missing here" : $"{gap / 60:F0} minutes of chat are missing here" });
    }

    private async Task CheckEveryHourAsync(CancellationToken stop)
    {
        if (time.GetElapsedTime(_checkedAt).TotalHours < 1) return;
        try
        {
            await account.CheckAsync(stop).ConfigureAwait(false);
            _checkedAt = time.GetTimestamp();
        }
        catch (WebFault)
        {
            // The line itself is fine. Ask again in five minutes.
            _checkedAt = time.GetTimestamp() - (long)(55 * 60 * (double)time.TimestampFrequency);
        }
    }

    /// <summary>Twitch wants us on another machine: open the new line, take what still comes on the old one, then close it. The subscriptions move by themselves.</summary>
    private async Task<Connection> MoveAsync(Connection old, string address, CancellationToken stop)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var target) || target.Scheme != "wss" || !target.Host.EndsWith(".twitch.tv", StringComparison.Ordinal)) throw new WebFault(WebFaultKind.Other, "Twitch sent us to a strange address.");
        var next = await ConnectAsync(address, stop).ConfigureAwait(false);
        var moved = time.GetTimestamp();
        try
        {
            // Not for longer than two seconds: in a busy chat the old line never gets quiet, and everything comes on both.
            while (time.GetElapsedTime(moved).TotalSeconds < 2 && await old.Socket.NextAsync(1, time, stop).ConfigureAwait(false) is { Kind: LiveMessageKind.Text } rest)
                if (Json.Parse(rest.Data.Span) is var json && json.Get("metadata").Text("message_type") == "notification") Take(json);
        }
        catch (WebFault)
        {
            // Silent for a second: nothing is left on it.
        }
        catch
        {
            await next.Socket.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        await old.Socket.DisposeAsync().ConfigureAwait(false);
        return next;
    }

    private void Revoked(JsonElement subscription)
    {
        var why = subscription.Text("status");
        if (why == "authorization_revoked") throw new ChatException("Twitch has withdrawn the permission to read the chat. Please sign in again.");
        if (subscription.Text("type") == Events[0]) throw new ChatException(why == "chat_user_banned" ? $"You are banned from the chat of {_roomName}." : "Twitch has ended the connection to this chat. Look for an update of this app.");
    }

    // ---- messages ----

    private void Take(JsonElement json)
    {
        var happened = json.Get("payload").Get("event");
        switch (json.Get("metadata").Text("subscription_type"))
        {
            case "channel.chat.message": to.Add(Message(happened)); break;
            case "channel.chat.notification": to.Add(News(happened)); break;
            case "channel.chat.message_delete": to.Remove(happened.Text("message_id")); break;
            case "channel.chat.clear_user_messages": to.RemoveAuthor(happened.Text("target_user_id")); break;
            case "channel.chat.clear": to.Clear(); break;
        }
    }

    private ChatMessage Message(JsonElement e)
    {
        var bits = e.Get("cheer").Text("bits");
        var message = Start(e) with
        {
            Paid = bits.Length > 0 ? $"{bits} bits" : "", Kind = bits.Length > 0 ? ChatKind.Paid : ChatKind.Text,
            ToMe = e.Get("reply").Text("parent_user_id") == account.UserId || e.Text("message_type") == "channel_points_highlighted",
        };
        return Read(message, e.Get("message"));
    }

    /// <summary>Subscriptions, gifts, raids, announcements: Twitch writes the sentence itself.</summary>
    private ChatMessage News(JsonElement e)
    {
        var kind = e.Text("notice_type");
        var message = Read(Start(e) with { Kind = kind == "raid" ? ChatKind.Raid : kind == "announcement" ? ChatKind.Text : ChatKind.Member }, e.Get("message"));
        var sentence = e.Text("system_message");
        return message with { Text = $"{sentence} {message.Text}", Spoken = $"{sentence} {message.Spoken}" };
    }

    private ChatMessage Start(JsonElement e)
    {
        var role = ChatRole.None;
        foreach (var badge in e.Items("badges"))
            role |= badge.Text("set_id") switch
            {
                "broadcaster" => ChatRole.Owner, "moderator" or "lead_moderator" => ChatRole.Moderator, "vip" => ChatRole.Vip, "subscriber" or "founder" => ChatRole.Member, "bot-badge" => ChatRole.Bot, _ => ChatRole.None,
            };
        var author = e.Text("chatter_user_id");
        return new ChatMessage(ChatPlatform.Twitch, e.Text("message_id"), _room)
        {
            AuthorId = author, Author = e.Text("chatter_user_name") is { Length: > 0 } name ? name : e.Text("chatter_user_login"), Role = role, Mine = author == account.UserId,
            Room = e.Text("source_broadcaster_user_id") is { Length: > 0 } from && from != _room ? e.Text("source_broadcaster_user_name") : "",
        };
    }

    /// <summary>The pieces are clean; the full text has markers in it. The voice leaves emotes out.</summary>
    private ChatMessage Read(ChatMessage message, JsonElement text)
    {
        var shown = new StringBuilder();
        var spoken = new StringBuilder();
        var toMe = message.ToMe;
        foreach (var piece in text.Items("fragments"))
        {
            var words = piece.Text("type") == "gif" ? "(GIF)" : piece.Text("text");
            shown.Append(words);
            spoken.Append(piece.Text("type") is "text" or "mention" or "" ? words : " ");
            toMe |= piece.Get("mention").Text("user_id") is { Length: > 0 } named && named == account.UserId;
        }
        return message with { Text = shown.ToString(), Spoken = spoken.ToString(), ToMe = toMe };
    }

    // ---- writing ----

    public async Task<SendResult> SendAsync(ChatTarget target, string text, CancellationToken stop)
    {
        var (status, answer) = await account.PostAsync("chat/messages", json =>
        {
            json.WriteString("broadcaster_id", _room);
            json.WriteString("sender_id", account.UserId);
            json.WriteString("message", text);
            if (target.MessageId.Length > 0) json.WriteString("reply_parent_message_id", target.MessageId);
        }, stop).ConfigureAwait(false);
        if (status >= 500) return new SendResult(SendOutcome.Unknown);
        var result = answer.Items("data").FirstOrDefault();
        if (status == 200 && result.Flag("is_sent")) return new SendResult(SendOutcome.Sent, Id: result.Text("message_id"));
        return new SendResult(SendOutcome.Refused, status switch
        {
            200 => Reason(result.Get("drop_reason").Text("code")),
            401 or 403 => "Twitch wants you to sign in again, with the right to write",
            422 => "the text is too long",
            429 => "too many messages in a short time",
            _ => $"Twitch refused it ({status})",
        });
    }

    private static string Reason(string code) => code switch
    {
        "msg_duplicate" => "you have just sent the same text",
        "user_banned" => "you are banned from this chat",
        "user_timed_out" => "you may not write for a while",
        "user_warned" => "the moderators have warned you, look at twitch.tv first",
        "emote_only_mode" => "only emotes are allowed now",
        "slow_mode" => "slow mode, wait a little",
        "followers_only_mode" => "only followers may write",
        "subs_only_mode" => "only subscribers may write",
        "unique_mode" => "every message must be new here, use other words",
        "verified_account" or "verified_phone_number" => "this channel wants a confirmed phone number or e-mail",
        "automod_held" => "a moderator has to allow it first",
        _ => "Twitch or a moderator did not want it",
    };
}
