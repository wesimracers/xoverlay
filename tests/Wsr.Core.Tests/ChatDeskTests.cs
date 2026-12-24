using Wsr.Core.Chat;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatDeskTests : IDisposable
{
    private const string Validate = "https://id.twitch.tv/oauth2/validate", Subscribe = "https://api.twitch.tv/helix/eventsub/subscriptions", Write = "https://api.twitch.tv/helix/chat/messages";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();
    private readonly MemorySecrets _secrets = new();
    private readonly FakeVoice _voice = new();
    private readonly FakeEars _ears = new("thanks, box in two laps");
    private readonly AppSettings _settings = new() { Chat = { Twitch = true } };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-chat-{Guid.NewGuid():N}");
    private readonly List<string> _links = [], _notices = [];
    private int _pictures;
    private volatile int _beats;
    private volatile ChatPanel _panel = ChatPanel.Empty;
    private readonly ChatDesk _desk;

    public ChatDeskTests()
    {
        _secrets.Write("twitch", """{"access":"a1","renew":"r1","client":"app","clientSecret":"","rights":"user:read:chat user:write:chat channel:manage:broadcast"}""");
        _desk = new ChatDesk(new ChatSurroundings
        {
            Web = _web, Secrets = _secrets, Folder = _folder, OpenLink = _links.Add, Time = _time, Voice = _voice, Ears = _ears, TwitchClient = "app", PulsoidClient = "pulse", ShowNotice = _notices.Add, ShowHeart = heart => _beats = heart.Beats,
            ShowPanel = panel =>
            {
                _panel = panel;
                Interlocked.Increment(ref _pictures);
            },
        });
    }

    public void Dispose()
    {
        _desk.DisposeAsync().AsTask().Wait(3000);
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private ChatView View => _desk.View;

    private void Press(CommandKind kind, bool released = false) => _desk.Do(new AppCommand(kind, Released: released));

    private async Task<FakeSocket> Connect()
    {
        var line = Prepare();
        _desk.Apply(_settings);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.Twitch)?.Health == Ui.Health.Good);
        return line;
    }

    private FakeSocket Prepare()
    {
        _web.On(Validate, 200, """{"login":"driver","user_id":"100"}""");
        for (var i = 0; i < 5; i++) _web.On(Subscribe, 202, "{}");
        var line = _web.Live("wss://eventsub");
        line.Arrive("""{"metadata":{"message_type":"session_welcome"},"payload":{"session":{"id":"s","keepalive_timeout_seconds":600}}}""");
        return line;
    }

    private static string Message(string id, string name, string text, string user = "") => $$"""
        {"metadata":{"message_type":"notification","subscription_type":"channel.chat.message"},"payload":{"event":{
         "chatter_user_id":"{{(user.Length > 0 ? user : name)}}","chatter_user_name":"{{name}}","message_id":"{{id}}","message":{"fragments":[{"type":"text","text":"{{text}}"}]} } } }
        """;

    private static string Deleted(string id) => $$"""{"metadata":{"message_type":"notification","subscription_type":"channel.chat.message_delete"},"payload":{"event":{"message_id":"{{id}}"} } }""";

    /// <summary>Lets a message arrive and waits until the driver can have seen it.</summary>
    private async Task Seen(FakeSocket line, string id, string name, string text)
    {
        line.Arrive(Message(id, name, text));
        await _time.Until(() => _panel.ReplyTo == $"{name} on Twitch");
    }

    /// <summary>Lets something arrive and waits for its effect without moving the clock.</summary>
    private async Task Arrives(FakeSocket line, string what, Func<bool> effect)
    {
        // A new picture is allowed again after half a second.
        _time.Advance(0.6);
        line.Arrive(what);
        await _time.Until(effect, step: 0);
    }

    private async Task Dictate()
    {
        Press(CommandKind.RecordReply);
        await _time.Until(() => _ears.Open == 1, step: 0);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Draft.Length > 0, step: 0);
    }

    private int Answers => _web.Calls.Count(call => call.Address == Write);

    [Fact]
    public async Task Everything_off_means_no_connection_and_no_timer()
    {
        _settings.Chat.Twitch = false;
        _desk.Apply(_settings);
        await _desk.DoneAsync();
        Assert.Empty(_web.Calls);
        Assert.Equal(0, _time.Running);
    }

    [Fact]
    public async Task Switching_a_chat_off_closes_its_line_and_forgets_its_messages()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _settings.Chat.Twitch = false;
        _desk.Apply(_settings);
        await _time.Until(() => line.Disposed && _time.Running == 0 && View.Messages.Count == 0 && _panel.ReplyTo.Length == 0);
    }

    [Fact]
    public async Task A_message_that_arrives_while_the_finger_moves_to_the_button_does_not_get_the_answer()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "how are the tyres?");
        await Arrives(line, Message("2", "Anna", "hi"), () => View.Messages.Count == 2);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Recording, step: 0);
        Assert.Equal("Mark on Twitch", _panel.ReplyTo);
        _time.Advance(5);
        await _desk.DoneAsync();
        Assert.Equal("Mark on Twitch", _panel.ReplyTo);
        Assert.True(_panel.Lines[0].Target && !_panel.Lines[1].Target);
    }

    [Fact]
    public async Task A_dictated_answer_is_shown_and_read_back_and_leaves_only_after_the_second_press()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "how are the tyres?");
        Press(CommandKind.RecordReply);
        await _time.Until(() => _ears.Open == 1, step: 0);
        _time.Advance(3);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Draft == "thanks, box in two laps", step: 0);
        await _time.Until(() => _voice.Said.Contains("Mark: thanks, box in two laps"), step: 0);
        Assert.Equal((0, 0), (_ears.Open, Answers));

        _web.On(Write, 200, """{"data":[{"message_id":"77","is_sent":true}]}""");
        Press(CommandKind.SendReply);
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note == "Sent to Mark on Twitch.", step: 0);
        line.Arrive(Message("77", "Driver", "thanks, box in two laps", user: "100"));
        line.Arrive(Message("3", "Anna", "hi"));
        await _time.Until(() => View.Messages.Any(message => message.Author == "Anna"));
        Assert.Equal(1, Answers);
        Assert.Contains("\"reply_parent_message_id\":\"1\"", FakeWeb.BodyOf(_web.Calls.Last()));
        Assert.Equal(("", "You"), (_panel.Draft, Assert.Single(_panel.Lines, shown => shown.Mine).Author));
    }

    [Fact]
    public async Task The_button_works_held_and_tapped_and_never_records_for_longer_than_half_a_minute()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        // Tapped: the release after a moment changes nothing.
        Press(CommandKind.RecordReply);
        await _time.Until(() => _ears.Open == 1, step: 0);
        _time.Advance(0.2);
        Press(CommandKind.RecordReply, released: true);
        await _desk.DoneAsync();
        Assert.Equal(1, _ears.Open);
        _time.Advance(30);
        await _time.Until(() => _ears.Open == 0, step: 0);
        // Held: letting go ends it.
        Press(CommandKind.RecordReply);
        await _time.Until(() => _ears.Open == 1, step: 0);
        _time.Advance(2);
        Press(CommandKind.RecordReply, released: true);
        await _time.Until(() => _ears.Open == 0, step: 0);
    }

    [Fact]
    public async Task Words_for_one_person_never_go_to_another_when_his_message_was_deleted()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Seen(line, "2", "Troll", "say something bad");
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Recording, step: 0);
        line.Arrive(Deleted("2"));
        await _time.Until(() => _panel.ReplyTo.Length == 0, step: 0);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Draft.Length > 0, step: 0);
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note.StartsWith("Nobody is chosen", StringComparison.Ordinal), step: 0);
        Assert.Equal((0, ""), (Answers, _panel.ReplyTo));
        _desk.Address(View.Everyone[0]);
        await _time.Until(() => _panel.ReplyTo == "everyone on Twitch", step: 0);
        Assert.Equal("thanks, box in two laps", _panel.Draft);
    }

    [Fact]
    public async Task A_new_recording_keeps_its_person_while_the_last_answer_is_still_on_its_way()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        var answer = new SlowBody();
        _web.On(Write, _ => new WebAnswer(200, [], answer));
        Press(CommandKind.SendReply);
        await _time.Until(() => Answers == 1, step: 0);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Recording, step: 0);
        await Arrives(line, Message("2", "Anna", "hi"), () => View.Messages.Count == 2);
        answer.Add("""{"data":[{"message_id":"77","is_sent":true}]}""");
        answer.End();
        await _time.Until(() => _panel.Note.StartsWith("Sent to Mark", StringComparison.Ordinal), step: 0);
        _time.Advance(5);
        await _desk.DoneAsync();
        Assert.Equal((true, "Mark on Twitch"), (_panel.Recording, _panel.ReplyTo));
    }

    [Fact]
    public async Task A_message_that_a_flood_has_pushed_out_was_not_deleted()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Write("on my way");
        for (var i = 0; i < ChatFeed.Most + 5; i++) line.Arrive(Message($"f{i}", $"raider {i}", "hi"));
        line.Arrive(Deleted("f300"));
        await _time.Until(() => View.Messages is [.., { Id: "f304" }]);
        Assert.Equal(("Mark on Twitch", ""), (_panel.ReplyTo, _panel.Note));
    }

    [Fact]
    public async Task When_the_line_breaks_after_sending_it_says_maybe_and_does_not_send_again()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Write("on my way");
        _web.On(Write, _ => throw new WebFault(WebFaultKind.Timeout, "cut off"));
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note.StartsWith("Maybe sent", StringComparison.Ordinal), step: 0);
        _time.Advance(30);
        await _desk.DoneAsync();
        Assert.Equal(1, Answers);
        line.Arrive(Message("9", "Driver", "on my way", user: "100"));
        await _time.Until(() => _panel.Note == "Sent to Mark on Twitch.", step: 0);
        Assert.Equal("", _panel.Draft);
    }

    [Fact]
    public async Task Without_connection_nothing_is_called_certain()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        _web.On(Write, _ => throw new WebFault(WebFaultKind.NoConnection, "gone"));
        Press(CommandKind.SendReply);
        await _time.Until(() => _voice.Said.Contains("Probably not sent: no connection."), step: 0);
        Assert.Equal(("Probably not sent: no connection.", "thanks, box in two laps"), (_panel.Note, _panel.Draft));
        line.Arrive(Message("9", "Driver", "thanks, box in two laps", user: "100"));
        await _time.Until(() => _panel.Note == "Sent to Mark on Twitch.", step: 0);
    }

    [Fact]
    public async Task A_PC_without_a_voice_is_told_so_once_and_not_all_the_time()
    {
        _settings.Chat.ReadAloud = true;
        var line = await Connect();
        _voice.Speaks = _ => throw new ChatException("Windows has no voice for this language.");
        line.Arrive(Message("1", "Mark", "hello"));
        await _time.Until(() => _panel.Note == "Windows has no voice for this language.");
        for (var i = 0; i < 50; i++)
        {
            _time.Advance(1);
            await _desk.DoneAsync();
        }
        Assert.Single(_voice.Said);
    }

    [Fact]
    public async Task What_a_web_page_adds_to_a_copied_key_is_taken_off_and_a_full_disk_is_told()
    {
        _desk.Keep("discord", " \u200Babc.def\r\n ");
        _desk.Keep("obs", " my pass\u00E9 ");
        await _desk.DoneAsync();
        Assert.Equal(("abc.def", " my pass\u00E9 "), (_secrets.Read("discord"), _secrets.Read("obs")));
        _secrets.BeforeWrite = _ => throw new IOException("full");
        _desk.Keep("discord", "new");
        await _desk.DoneAsync();
        Assert.Equal("This could not be saved. Is the disk full?", View.Note);
    }

    [Fact]
    public async Task A_refused_answer_is_said_with_its_reason_and_kept()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        _web.On(Write, 200, """{"data":[{"message_id":"","is_sent":false,"drop_reason":{"code":"slow_mode"}}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note == "Not sent: slow mode, wait a little.", step: 0);
        // Whoever has spoken it cannot look at the note.
        await _time.Until(() => _voice.Said.Contains("Not sent: slow mode, wait a little."), step: 0);
        Assert.Equal("thanks, box in two laps", _panel.Draft);
    }

    [Fact]
    public async Task A_forgotten_draft_is_not_sent_an_hour_later()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        await _time.Until(() => _panel.Draft.Length == 0, step: 10);
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note.StartsWith("There is nothing to send", StringComparison.Ordinal), step: 0);
        Assert.Equal(0, Answers);
    }

    [Fact]
    public async Task Moderators_have_time_to_delete_before_anything_is_spoken()
    {
        _settings.Chat.ReadAloud = true;
        var line = await Connect();
        await Arrives(line, Message("1", "Troll", "something bad"), () => View.Messages.Count == 1);
        await Arrives(line, Message("2", "Mark", "nice pass"), () => View.Messages.Count == 2);
        _time.Advance(2);
        await _desk.DoneAsync();
        Assert.Empty(_voice.Said);
        await Arrives(line, Deleted("1"), () => View.Messages.Count == 1);
        await _time.Until(() => !_voice.Said.IsEmpty);
        _time.Advance(100);
        await _desk.DoneAsync();
        Assert.Equal(["Mark: nice pass"], _voice.Said);
    }

    [Fact]
    public async Task Silence_stops_the_voice_at_once_and_for_ten_minutes()
    {
        _settings.Chat.ReadAloud = true;
        var speaking = new TaskCompletionSource<bool>();
        _voice.Speaks = stop =>
        {
            stop.Register(() => speaking.TrySetResult(false));
            return speaking.Task;
        };
        var line = await Connect();
        line.Arrive(Message("1", "Mark", "a very long story"));
        await _time.Until(() => View.Reading);
        Press(CommandKind.SilenceChat);
        await _time.Until(() => speaking.Task.IsCompleted, step: 0);
        _voice.Speaks = _ => Task.FromResult(true);
        for (var i = 0; i < 9; i++)
        {
            line.Arrive(Message($"q{i}", $"Viewer {i}", $"question {i}?"));
            _time.Advance(60);
            await _desk.DoneAsync();
        }
        Assert.Single(_voice.Said);
        _time.Advance(65);
        line.Arrive(Message("late", "Anna", "still there?"));
        await _time.Until(() => _voice.Said.Contains("Anna: still there?"));
    }

    [Fact]
    public async Task The_engineer_talks_first_and_what_the_driver_asked_for_waits()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Seen(line, "2", "Anna", "good luck");
        var engineerTalks = true;
        _voice.Speaks = _ => Task.FromResult(!engineerTalks);
        Press(CommandKind.ReadChat);
        await _time.Until(() => _voice.Said.Count == 3);
        engineerTalks = false;
        await _time.Until(() => _voice.Said.Last() == "Anna: good luck" && !View.Reading);
        // The one who was heard last gets the answer.
        Assert.Equal("Anna on Twitch", _panel.ReplyTo);
        Assert.True(View.Messages.All(message => message.Read));
    }

    [Fact]
    public async Task At_speed_only_what_the_driver_asks_for_is_read_and_the_race_thread_is_left_alone()
    {
        _settings.Chat.ReadAloud = true;
        var line = await Connect();
        var race = new RaceState(NoKnowledge.Instance);
        var frame = new Frame { SessionId = 1, PlayerIndex = 0, CarCount = 1 };
        void Drive(bool driving, double seconds)
        {
            frame.Player.Driving = driving;
            for (var i = 0; i < seconds * 2; i++)
            {
                _time.Advance(0.5);
                frame.Clock = _time.Seconds;
                race.Update(frame, RaceInfo.Empty);
                _desk.Watch(race);
            }
        }

        Drive(true, 1);
        line.Arrive(Message("1", "Mark", "how are the tyres?"));
        await _time.Until(() => View.Messages.Count == 1, step: 0.1);
        for (var i = 0; i < 10; i++)
        {
            Drive(true, 1);
            await _desk.DoneAsync();
        }
        Assert.Empty(_voice.Said);
        Press(CommandKind.ReadChat);
        await _time.Until(() => _voice.Said.Contains("Mark: how are the tyres?"), step: 0);
        await _time.Until(() => !View.Reading, step: 0);
        // Back in the pits everything is read, also small talk.
        line.Arrive(Message("2", "Anna", "good luck"));
        await _time.Until(() => View.Messages.Count == 2, step: 0.1);
        for (var i = 0; i < 6; i++)
        {
            Drive(false, 1);
            await _desk.DoneAsync();
        }
        await _time.Until(() => _voice.Said.Contains("Anna: good luck"), step: 0);
        await _desk.DoneAsync();
        foreach (var driving in new[] { true, false })
        {
            Drive(driving, 1);
            await _desk.DoneAsync();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) _desk.Watch(race);
            Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        }
    }

    [Fact]
    public async Task A_beating_heart_draws_no_new_picture_of_the_chat()
    {
        _settings.Chat.Twitch = false;
        _settings.Overlays["heart"] = new OverlaySettings { On = true };
        _secrets.Write("pulsoid", "token");
        var watch = _web.Live("wss://dev.pulsoid.net");
        _desk.Apply(_settings);
        Beat(120);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.Pulsoid)?.Health == Ui.Health.Good);
        await _desk.DoneAsync();
        var before = _pictures;
        for (var beats = 121; beats < 150; beats++)
        {
            _time.Advance(1);
            Beat(beats);
            await _time.Until(() => _beats == beats, step: 0);
        }
        await _desk.DoneAsync();
        Assert.Equal(before, _pictures);

        void Beat(int beats) => watch.Arrive($$"""{"type":"heart_rate","heartRate":{"bpm":{{beats}} } }""");
    }

    [Fact]
    public async Task A_flood_costs_two_pictures_a_second_and_no_memory()
    {
        var line = await Connect();
        await _desk.DoneAsync();
        var (before, began) = (_pictures, _time.Seconds);
        for (var i = 0; i < 2000; i++)
        {
            line.Arrive(Message($"f{i}", $"raider{i}", "hello from the raid"));
            if (i % 200 != 199) continue;
            await _desk.DoneAsync();
            _time.Advance(1);
        }
        await _time.Until(() => View.Messages is [.., { Id: "f1999" }]);
        Assert.Equal(ChatFeed.Most, View.Messages.Count);
        Assert.InRange(_pictures - before, 1, (2 * (_time.Seconds - began)) + 2);
    }

    [Fact]
    public async Task Sign_in_asks_only_for_the_rights_that_are_switched_on()
    {
        _settings.Chat.Replies = false;
        _secrets.Write("twitch", null);
        _desk.Keep("twitch", "");
        _desk.Apply(_settings);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.Twitch)?.Text == "Sign in to Twitch first.");
        _web.On("https://id.twitch.tv/oauth2/device", 200, """{"device_code":"dev","expires_in":1800,"interval":5,"user_code":"ABCDEFGH","verification_uri":"https://www.twitch.tv/activate?public=true&device-code=ABCDEFGH"}""");
        _web.On("https://id.twitch.tv/oauth2/token", 400, """{"status":400,"message":"authorization_pending"}""");
        _desk.SignIn(ChatPlatform.Twitch);
        await _time.Until(() => View.SignIn?.Code == "ABCDEFGH", step: 0);
        Assert.Equal(["https://www.twitch.tv/activate?public=true&device-code=ABCDEFGH"], _links);
        Assert.Contains("scopes=user%3Aread%3Achat", FakeWeb.BodyOf(_web.Calls.First()));
        Assert.DoesNotContain("write", FakeWeb.BodyOf(_web.Calls.First()));
        _web.On("https://id.twitch.tv/oauth2/token", 200, """{"access_token":"a5","refresh_token":"r5","scope":["user:read:chat"]}""");
        Prepare();
        await _time.Until(() => View.Services[ChatPlatform.Twitch].Health == Ui.Health.Good, step: 1);
        Assert.Null(View.SignIn);
        // Answers are switched on later: now, and not before, the page asks for the further right.
        Assert.False(View.TwitchNeedsMore);
        _settings.Chat.Replies = true;
        _desk.Apply(_settings);
        await _time.Until(() => View.TwitchNeedsMore);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Note == "You cannot write anywhere yet. See the chat page.", step: 0);
    }

    [Fact]
    public async Task A_replay_never_fills_the_last_of_the_disk()
    {
        _settings.Chat.Twitch = false;
        _settings.Stream.ObsAddress = "127.0.0.1:4455";
        _desk.Apply(_settings);
        var obs = _web.Live("ws://127.0.0.1:4455");
        obs.Arrive("""{"op":0,"d":{"rpcVersion":1}}""");
        obs.Arrive("""{"op":2,"d":{}}""");
        obs.Arrive("""{"op":7,"d":{"requestId":"1","requestStatus":{"result":false}}}""");
        obs.Arrive("""{"op":7,"d":{"requestId":"2","requestStatus":{"result":true},"responseData":{"availableDiskSpace":900}}}""");
        Press(CommandKind.Mark);
        await _time.Until(() => _notices.Count > 0 && obs.Disposed);
        Assert.Equal(["No replay saved: the disk is almost full"], _notices);
    }

    [Fact]
    public async Task Marks_that_come_by_themselves_are_about_our_own_car_and_disturb_nobody()
    {
        _settings.Chat.Twitch = false;
        _settings.Stream.ObsAddress = "127.0.0.1:4455";
        _settings.Recording.MarkObsReplay = true;
        _desk.Apply(_settings);
        await _desk.DoneAsync();
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy);
        simulator.RunUntil(20, 0.1, new Frame(), frame => race.Update(frame, simulator.Info));
        _desk.Watch(race);
        var obs = _web.Live("ws://127.0.0.1:4455");
        obs.Arrive("""{"op":0,"d":{"rpcVersion":1}}""");
        obs.Arrive("""{"op":2,"d":{}}""");
        race.Events.Add(RaceEventKind.PositionGained, race.Me == 0 ? 1 : 0);
        race.Events.Add(RaceEventKind.LapCompleted, race.Me);
        race.Events.Add(RaceEventKind.PositionGained, race.Me);
        race.Events.Add(RaceEventKind.PositionLost, race.Me);
        _desk.Watch(race);
        await obs.Sent();
        Assert.Matches(@"CreateRecordChapter.*Lap \d+, P\d+: place gained", await obs.Sent());
        obs.Close();
        await _time.Until(() => obs.Disposed);
        await _desk.DoneAsync();
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task A_new_key_for_one_service_leaves_the_login_of_another_alone()
    {
        var line = await Connect();
        var reads = 0;
        _secrets.BeforeRead = name => reads += name == "twitch" ? 1 : 0;
        _desk.Keep("pulsoid", "token");
        await _time.Until(() => View.Kept.Contains("pulsoid"), step: 0);
        Assert.Equal(0, reads);
        Assert.False(line.Disposed);
    }

    [Fact]
    public async Task One_press_marks_the_moment_in_OBS_and_Twitch()
    {
        _settings.Stream.ObsAddress = "127.0.0.1:4455";
        _settings.Chat.TwitchMarks = true;
        await Connect();
        _web.On("https://api.twitch.tv/helix/streams/markers", 200, """{"data":[{"id":"1"}]}""");
        var obs = _web.Live("ws://127.0.0.1:4455");
        obs.Arrive("""{"op":0,"d":{"rpcVersion":1}}""");
        obs.Arrive("""{"op":2,"d":{}}""");
        obs.Arrive("""{"op":7,"d":{"requestId":"1","requestStatus":{"result":true}}}""");
        Assert.False(_desk.Do(new AppCommand(CommandKind.Mark)));
        Press(CommandKind.Mark);
        await _time.Until(() => _notices.LastOrDefault() is "Marked: Twitch, OBS chapter" or "Marked: OBS chapter, Twitch", step: 0);
        await obs.Sent();
        Assert.Contains("CreateRecordChapter", await obs.Sent());
        Assert.False(obs.TrySent(out _));
        obs.Arrive("""{"op":7,"d":{"requestId":"2","requestStatus":{"result":true},"responseData":{"availableDiskSpace":80000.5}}}""");
        obs.Arrive("""{"op":7,"d":{"requestId":"3","requestStatus":{"result":true}}}""");
        await _time.Until(() => _notices.Last().EndsWith("OBS replay", StringComparison.Ordinal));
        await obs.Sent();
        Assert.Contains("SaveReplayBuffer", await obs.Sent());
        await _time.Until(() => obs.Disposed);
        Assert.Single(_web.Calls, call => call.Address.EndsWith("markers", StringComparison.Ordinal));
    }
}
