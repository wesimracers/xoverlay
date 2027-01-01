using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Ui;

namespace Wsr.Core.Chat;

/// <summary>
/// Channels of the user's own Discord server, read by a bot that belongs to him. Discord sends everything over one live
/// line and wants a sign of life from us every 40 seconds. After a break it repeats what was missed.
/// </summary>
/// <param name="chosen">Channel ids; none = every channel the bot can see.</param>
internal sealed class DiscordChat(IWeb web, string token, IReadOnlyList<string> chosen, IChatSink to, TimeProvider time) : IChatSource
{
    public const string Secret = "discord";
    private const string Api = "https://discord.com/api/v10/";
    /// <summary>Messages in servers, and permission to see their text.</summary>
    private const int Wanted = 512 | 32768;
    /// <summary>See channels, write there, read what was written before, write in threads.</summary>
    private const long Permissions = 1024 | 2048 | 65536 | (1L << 38);
    private const int Dispatch = 0, Beat = 1, Identify = 2, Resume = 6, Reconnect = 7, InvalidSession = 9, BeatHeard = 11;
    /// <summary>Names of channels and threads, with the channel a thread belongs to.</summary>
    private readonly Dictionary<string, (string Name, string Parent)> _names = [];
    private volatile IReadOnlyList<ChatRoom> _rooms = [];
    private volatile IReadOnlyList<string> _chosen = chosen;
    private string _session = "", _resumeAt = "", _me = "";
    /// <summary>The last message or sign of life of a session that worked.</summary>
    private long _heardAt;
    private long _sequence = -1;

    /// <summary>Address that brings the bot into a server, empty until it has signed in once.</summary>
    public string Invitation { get; private set; } = "";

    public int LongestFor(ChatTarget target) => 2000;

    /// <summary>Discord takes a thousand sign-ins a day and then replaces the token: the pauses may grow to three minutes.</summary>
    public Task RunAsync(CancellationToken stop) => Line.HoldAsync("Discord", TalkAsync, to.Tell, time, stop, longestPause: 180);

    private async Task TalkAsync(CancellationToken stop)
    {
        var resuming = _session.Length > 0 && time.GetElapsedTime(_heardAt).TotalMinutes < 5;
        if (!resuming)
        {
            (_session, _sequence) = ("", -1);
            to.Tell(Health.Waiting, "Connecting to Discord.");
        }
        var address = resuming ? _resumeAt : await AskForAddressAsync(stop).ConfigureAwait(false);
        var socket = await web.OpenAsync(address.TrimEnd('/') + "/?v=10&encoding=json", [], time, stop).ConfigureAwait(false);
        try
        {
            await ListenAsync(socket, resuming, stop).ConfigureAwait(false);
        }
        finally
        {
            // After a goodbye Discord would forget the session, and with it what is written until we are back.
            if (stop.IsCancellationRequested) await socket.DisposeAsync().ConfigureAwait(false);
            else await socket.DropAsync().ConfigureAwait(false);
        }
    }

    private async Task ListenAsync(ILiveSocket socket, bool resuming, CancellationToken stop)
    {
        var pulse = Json.Parse((await socket.NextAsync(15, time, stop).ConfigureAwait(false)).Data.Span).Get("d").Number("heartbeat_interval") / 1000;
        if (!(pulse > 0)) throw new WebFault(WebFaultKind.Other, "Discord did not say hello.");
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var beating = BeatAsync(socket, pulse, over.Token);
        try
        {
            if (resuming) await SayResumeAsync(socket, stop).ConfigureAwait(false);
            else await SayWhoIAmAsync(socket, stop).ConfigureAwait(false);
            while (true)
            {
                // Every sign of life is answered, so a line that is silent for longer is dead.
                var message = await socket.NextAsync(pulse + 15, time, stop).ConfigureAwait(false);
                if (message.Kind == LiveMessageKind.Closed) throw Closed(socket.CloseCode);
                var json = Json.Parse(message.Data.Span);
                switch (json.Number("op"))
                {
                    case Dispatch:
                        if (json.Number("s") is var number && !double.IsNaN(number)) _sequence = (long)number;
                        await HearAsync(json.Text("t"), json.Get("d"), stop).ConfigureAwait(false);
                        _heardAt = time.GetTimestamp();
                        break;
                    case BeatHeard when _session.Length > 0:
                        _heardAt = time.GetTimestamp();
                        if (_rooms.Count == 0) await LookAroundAsync(stop).ConfigureAwait(false);
                        break;
                    case Beat: await SayBeatAsync(socket, stop).ConfigureAwait(false); break;
                    case Reconnect: return;
                    case InvalidSession:
                        if (!json.Flag("d")) _session = "";
                        return;
                }
            }
        }
        finally
        {
            await over.CancelAsync().ConfigureAwait(false);
            await beating.ConfigureAwait(false);
        }
    }

    private async Task<string> AskForAddressAsync(CancellationToken stop)
    {
        var (status, answer) = await web.JsonAsync(Call("GET", "gateway/bot", []), stop).ConfigureAwait(false);
        if (status == 401) throw WrongToken();
        if (answer.Get("session_start_limit").Number("remaining") < 20) throw new ChatException("Discord takes no more sign-ins of this bot today. Switch it on again tomorrow.");
        return status == 200 ? Trusted(answer.Text("url")) : throw new WebFault(WebFaultKind.Other, $"Discord gave no address ({status}).");
    }

    private static string Trusted(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var link) && link.Scheme == "wss" && link.Host.EndsWith(".discord.gg", StringComparison.Ordinal) ? address : throw new WebFault(WebFaultKind.Other, "Discord sent us to a strange address.");

    private static ChatException WrongToken() => new("Discord does not accept this bot token. Make a new one in the Developer Portal and paste it here.");

    private Exception Closed(int code)
    {
        const int wrongToken = 4004, wrongNumber = 4007, sessionTooOld = 4009, notAllowed = 4014;
        if (code is wrongNumber or sessionTooOld) _session = "";
        return code switch
        {
            wrongToken => WrongToken(),
            notAllowed => new ChatException("The bot may not read texts yet. Open discord.com/developers, choose your app, then Bot, and switch on \"Message Content Intent\"."),
            > 4009 and < notAllowed => new ChatException("Discord has changed something. Look for an update of this app."),
            _ => new WebFault(WebFaultKind.Closed, $"Discord closed the line ({code})."),
        };
    }

    // ---- what we say ----

    private async Task BeatAsync(ILiveSocket socket, double every, CancellationToken stop)
    {
        var pause = every * Random.Shared.NextDouble();
        while (await Line.SleepAsync(pause, time, stop).ConfigureAwait(false))
        {
            try
            {
                await SayBeatAsync(socket, stop).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            pause = every;
        }
    }

    private ValueTask SayBeatAsync(ILiveSocket socket, CancellationToken stop) => SayAsync(socket, Beat, json =>
    {
        if (_sequence < 0) json.WriteNull("d");
        else json.WriteNumber("d", _sequence);
    }, stop);

    private ValueTask SayWhoIAmAsync(ILiveSocket socket, CancellationToken stop) => SayAsync(socket, Identify, json =>
    {
        json.WriteStartObject("d");
        json.WriteString("token", token);
        json.WriteNumber("intents", Wanted);
        json.WriteStartObject("properties");
        json.WriteString("os", "windows");
        json.WriteString("browser", "wesimracers");
        json.WriteString("device", "wesimracers");
        json.WriteEndObject();
        json.WriteEndObject();
    }, stop);

    private ValueTask SayResumeAsync(ILiveSocket socket, CancellationToken stop) => SayAsync(socket, Resume, json =>
    {
        json.WriteStartObject("d");
        json.WriteString("token", token);
        json.WriteString("session_id", _session);
        json.WriteNumber("seq", _sequence);
        json.WriteEndObject();
    }, stop);

    private static ValueTask SayAsync(ILiveSocket socket, int kind, Action<Utf8JsonWriter> content, CancellationToken stop) => socket.SendAsync(Json.Write(json =>
    {
        json.WriteNumber("op", kind);
        content(json);
    }), binary: false, stop);

    // ---- what we hear ----

    private async Task HearAsync(string what, JsonElement d, CancellationToken stop)
    {
        switch (what)
        {
            case "READY":
                // A new session repeats nothing of what was written since the old one.
                to.SayGap(ChatPlatform.Discord, _heardAt, time);
                (_session, _resumeAt, _me) = (d.Text("session_id"), Trusted(d.Text("resume_gateway_url")), d.Get("user").Text("id"));
                Invitation = $"https://discord.com/oauth2/authorize?client_id={Uri.EscapeDataString(d.Get("application").Text("id"))}&scope=bot&permissions={Permissions}";
                await LookAroundAsync(stop).ConfigureAwait(false);
                break;
            case "RESUMED" when _rooms.Count == 0: await LookAroundAsync(stop).ConfigureAwait(false); break;
            case "RESUMED": to.Tell(Health.Good, "Connected to Discord."); break;
            case "MESSAGE_CREATE": await TakeAsync(d, stop).ConfigureAwait(false); break;
            case "MESSAGE_UPDATE" when d.Get("content").ValueKind == JsonValueKind.String: to.Change(d.Text("id"), Readable(d)); break;
            case "MESSAGE_DELETE": to.Remove(d.Text("id")); break;
            case "MESSAGE_DELETE_BULK":
                foreach (var id in d.Items("ids")) to.Remove(id.ToString());
                break;
        }
    }

    /// <summary>
    /// Which channels are there? For their names, for the list on the chat page and for answers. While there are none it is
    /// asked again with every sign of life: Discord may have had a hiccup, or the bot is just being invited.
    /// </summary>
    private async Task LookAroundAsync(CancellationToken stop)
    {
        const int text = 0, voice = 2, news = 5, mostServers = 20;
        var servers = await AskAsync("users/@me/guilds", stop).ConfigureAwait(false);
        var found = new List<ChatRoom>();
        foreach (var server in Json.List(servers).Take(mostServers))
        {
            var channels = await AskAsync($"guilds/{server.Text("id")}/channels", stop).ConfigureAwait(false);
            foreach (var channel in Json.List(channels).Where(channel => channel.Number("type") is text or voice or news).OrderBy(channel => channel.Number("position")))
            {
                var room = new ChatRoom(channel.Text("id"), Name(channel), ChatText.Plain(server.Text("name"), 40));
                found.Add(room);
                _names[room.Id] = (room.Name, "");
            }
        }
        _rooms = found;
        Choose(_chosen);
        var alone = servers.ValueKind == JsonValueKind.Array && servers.GetArrayLength() == 0;
        to.Tell(alone ? Health.Attention : Health.Good, alone ? "The bot is in no server yet. Invite it below." : "Connected to Discord.");
    }

    /// <summary>Other channels from now on, without signing in again.</summary>
    public void Choose(IReadOnlyList<string> channels)
    {
        _chosen = channels;
        to.Rooms([.. _rooms.Select(room => room with { Read = Reads(room.Id) })]);
    }

    private bool Reads(string id) => _chosen.Count == 0 || _chosen.Contains(id);

    private static string Name(JsonElement channel) => "#" + ChatText.Plain(channel.Text("name"), 25);

    private async Task<(string Name, string Parent)> NameAsync(string id, CancellationToken stop)
    {
        if (_names.TryGetValue(id, out var known)) return known;
        // Most likely a thread: it belongs to the channel in which it was opened.
        var channel = await AskAsync($"channels/{Uri.EscapeDataString(id)}", stop).ConfigureAwait(false);
        return channel.ValueKind == JsonValueKind.Object ? _names[id] = (Name(channel), channel.Text("parent_id")) : ("#channel", "");
    }

    private async Task TakeAsync(JsonElement d, CancellationToken stop)
    {
        const int ordinary = 0, reply = 19, command = 20;
        if (d.Number("type") is not (ordinary or reply or command)) return;
        var channel = d.Text("channel_id");
        var (room, parent) = await NameAsync(channel, stop).ConfigureAwait(false);
        if (!(Reads(channel) || Reads(parent))) return;
        var (text, author) = (Readable(d), d.Get("author"));
        to.Add(new ChatMessage(ChatPlatform.Discord, d.Text("id"), channel)
        {
            AuthorId = author.Text("id"), Author = FirstOf(d.Get("member").Text("nick"), author.Text("global_name"), author.Text("username")), Text = text, Spoken = text, Room = room,
            Role = author.Flag("bot") ? ChatRole.Bot : ChatRole.None, Mine = author.Text("id") == _me,
            ToMe = d.Get("referenced_message").Get("author").Text("id") == _me || d.Items("mentions").Any(user => user.Text("id") == _me),
        });
    }

    private static string FirstOf(params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
            if (name.Length > 0) return name;
        return "";
    }

    /// <summary>Discord writes people, channels, emoji and dates as numbers in angle brackets, and hides spoilers behind double bars.</summary>
    private string Readable(JsonElement d)
    {
        var raw = d.Text("content");
        var text = new StringBuilder(raw.Length);
        for (var at = 0; at < raw.Length; at++)
        {
            if (raw.AsSpan(at).StartsWith("||") && raw.IndexOf("||", at + 2, StringComparison.Ordinal) is > 0 and var hidden)
            {
                text.Append("(spoiler)");
                at = hidden + 1;
            }
            // No mark holds a second '<'. Without this a text full of them would be copied thousands of times.
            else if (raw[at] == '<' && raw.AsSpan(at + 1).IndexOfAny('<', '>') is >= 0 and var length && raw[at + 1 + length] == '>' && Named(raw.Substring(at + 1, length), d) is { } name)
            {
                text.Append(name);
                at += length + 1;
            }
            // Underlined and struck out. A single one means something: "~5 laps".
            else if (raw[at] is '_' or '~' && at + 1 < raw.Length && raw[at + 1] == raw[at]) at++;
            else if (raw[at] is not ('*' or '`')) text.Append(raw[at]);
        }
        if (text.Length > 0) return text.ToString();
        var file = d.Items("attachments").FirstOrDefault();
        return file.ValueKind == JsonValueKind.Object ? file.Text("content_type").StartsWith("image/", StringComparison.Ordinal) ? "(picture)" : "(file)" : d.Items("sticker_items").Any() ? "(sticker)" : "";
    }

    private string? Named(string mark, JsonElement d) => mark switch
    {
        ['@', '&', ..] => "@role",
        ['@', ..] => "@" + (d.Items("mentions").FirstOrDefault(user => user.Text("id") == mark.TrimStart('@', '!')) is { ValueKind: JsonValueKind.Object } user ? FirstOf(user.Get("member").Text("nick"), user.Text("global_name"), user.Text("username")) : "somebody"),
        ['#', ..] => _names.TryGetValue(mark[1..], out var channel) ? channel.Name : "#channel",
        ['t', ':', ..] => "(time)",
        [':', ..] or ['a', ':', ..] when mark.Split(':') is [_, var emoji, _] => $":{emoji}:",
        ['h', 't', 't', 'p', ..] => mark,
        _ => null,
    };

    // ---- writing ----

    /// <summary>The number we give a message makes a second try harmless: Discord recognises it. No other service can do that.</summary>
    public async Task<SendResult> SendAsync(ChatTarget target, string text, CancellationToken stop)
    {
        var number = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        var call = Call("POST", $"channels/{Uri.EscapeDataString(target.Channel)}/messages", Json.Write(json =>
        {
            json.WriteString("content", text);
            json.WriteString("nonce", number);
            json.WriteBoolean("enforce_nonce", true);
            json.WriteStartObject("allowed_mentions");
            json.WriteStartArray("parse");
            json.WriteEndArray();
            json.WriteEndObject();
            if (target.MessageId.Length == 0) return;
            json.WriteStartObject("message_reference");
            json.WriteString("message_id", target.MessageId);
            json.WriteBoolean("fail_if_not_exists", false);
            json.WriteEndObject();
        }));
        for (var again = false; ; again = true)
        {
            double pause = 1;
            try
            {
                var (status, answer) = await web.JsonAsync(call, stop).ConfigureAwait(false);
                if (status is >= 200 and < 300) return new SendResult(SendOutcome.Sent, Id: answer.Text("id"));
                if (status == 429) pause = answer.Number("retry_after") is > 0 and var wish ? wish : 5;
                if (again || pause > 5 || status is not (429 or >= 500))
                    return status >= 500 ? new SendResult(SendOutcome.Unknown) : new SendResult(SendOutcome.Refused, status switch
                    {
                        401 => "Discord does not accept the bot token any more",
                        403 => "the bot may not write in this channel",
                        404 => "the channel is gone",
                        429 => $"Discord wants a pause of {pause:F0} seconds",
                        _ => "Discord does not take this text",
                    });
            }
            catch (WebFault) when (!again)
            {
            }
            await Task.Delay(TimeSpan.FromSeconds(pause), time, stop).ConfigureAwait(false);
        }
    }

    /// <summary>Names and lists are worth a try, but no reason to lose the line: nothing (every field empty) when Discord does not answer.</summary>
    private async Task<JsonElement> AskAsync(string path, CancellationToken stop)
    {
        try
        {
            return await web.JsonAsync(Call("GET", path, []), stop).ConfigureAwait(false) is (200, var answer) ? answer : default;
        }
        catch (WebFault)
        {
            return default;
        }
    }

    private WebCall Call(string method, string path, byte[] body) => new(method, Api + path)
    {
        // Headers = [new WebHeader("Authorization", "Bot " + token), new WebHeader("User-Agent", "DiscordBot (https://github.com/wesimracers/xoverlay, 1.0)")], Body = body, Patience = TimeSpan.FromSeconds(10),  // 261226-224151 CLA
        Headers = [new WebHeader("Authorization", "Bot " + token), new WebHeader("User-Agent", "DiscordBot (https://github.com/wesimracers/overlay, 1.0)")], Body = body, Patience = TimeSpan.FromSeconds(10),  // 261226-224151 CLA
    };
}
