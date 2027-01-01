using Wsr.Core.Chat;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatDeskTests : WithFolder
{
    private const string Validate = "https://id.twitch.tv/oauth2/validate", Subscribe = "https://api.twitch.tv/helix/eventsub/subscriptions", Write = "https://api.twitch.tv/helix/chat/messages";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();
    private readonly MemorySecrets _secrets = new();
    private readonly FakeVoice _voice = new();
    private readonly FakeEars _ears = new("thanks, box in two laps");
    private readonly FakeStrapRadio _radio = new();
    private readonly AppSettings _settings = new() { Chat = { Twitch = true } };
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
            Web = _web, Secrets = _secrets, Folder = _folder, OpenLink = _links.Add, Time = _time, Voice = _voice, Ears = _ears, TwitchClient = "app", Straps = _radio, ShowNotice = _notices.Add, ShowHeart = heart => _beats = heart.Beats,
            ShowPanel = panel =>
            {
                _panel = panel;
                Interlocked.Increment(ref _pictures);
            },
        });
    }

    public override void Dispose()
    {
        _desk.DisposeAsync().AsTask().Wait(3000);
        base.Dispose();
    }

    private ChatView View => _desk.View;

    /// <summary>"done but youtube still not connected": his other Windows account had begun to share, and the chat found it only after a new start.</summary>
    [Fact]
    public async Task A_sign_in_that_comes_from_his_other_account_is_found_without_a_new_start()
    {
        _settings.Chat.Twitch = false;
        _settings.Chat.YouTube = true;
        _desk.Apply(_settings);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.YouTube)?.Health == Health.Attention);
        Assert.DoesNotContain("youtube-key", View.Kept);
        _secrets.Write("youtube-key", "k");
        await _time.Until(() => View.Kept.Contains("youtube-key"));
        Assert.NotEqual("YouTube needs a key of your own Google project first.", View.Services[ChatPlatform.YouTube].Text);
    }

    private void Press(CommandKind kind, bool released = false) => _desk.Do(new AppCommand(kind, Released: released));

    private async Task<FakeSocket> Connect()
    {
        var line = Prepare();
        _desk.Apply(_settings);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.Twitch)?.Health == Health.Good);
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

    /// <summary>Lets a message arrive and waits until the driver has seen that it gets the answer.</summary>
    private async Task Seen(FakeSocket line, string id, string name, string text)
    {
        line.Arrive(Message(id, name, text));
        await _time.Until(() => _panel.ReplyTo == $"{name} on Twitch");
        _time.Advance(1);
        await _desk.DoneAsync();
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

    /// <summary>The page with the real desk behind it.</summary>
    private Stage Page()
    {
        var app = new StandInApp();
        app.Settings.Chat = _settings.Chat;
        app.Extras.Insert(0, _desk);
        return new Stage(app, [new ChatPage()], height: 3000);
    }

    /// <summary>Lets the page look at the desk a few times, as it does every second.</summary>
    private async Task LookAt(Stage page)
    {
        for (var i = 0; i < 4; i++)
        {
            page.Send(default);
            await _desk.DoneAsync();
            _time.Advance(0.6);
            await _desk.DoneAsync();
        }
    }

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
        Assert.Same(ChatPanel.Empty, _panel);
    }

    /// <summary>Nothing can come any more, so the overlay goes: it asks for exactly this panel. Beside another chat only what was written there goes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signing_out_takes_the_messages_from_the_screen_and_without_another_chat_all_of_it(bool hasAnother)
    {
        _secrets.Write("discord", "token");
        _settings.Chat.Discord = hasAnother;
        _web.On("https://id.twitch.tv/oauth2/revoke", 200, "");
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Keep("twitch", "");
        await _desk.DoneAsync();
        Assert.Equal((!hasAnother, 0, 0), (ReferenceEquals(ChatPanel.Empty, _panel), _panel.Lines.Count, View.Messages.Count));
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
    public async Task An_answer_that_was_seen_in_the_chat_has_arrived_whatever_the_line_says_later()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Write("on my way \U0001F525");
        var hanging = new SlowBody();
        _web.On(Write, _ => new WebAnswer(200, [], hanging));
        Press(CommandKind.SendReply);
        await _time.Until(() => Answers == 1, step: 0);
        line.Arrive(Message("9", "Driver", "@Mark on my way \U0001F525", user: "100"));
        await _time.Until(() => _panel.Note == "Sent to Mark on Twitch.", step: 0);
        hanging.End(new WebFault(WebFaultKind.Timeout, "nothing came"));
        await _desk.DoneAsync();
        Assert.Equal(("Sent to Mark on Twitch.", ""), (_panel.Note, _panel.Draft));
        // And the next one does not wait for the line that hangs.
        _time.Advance(3);
        _desk.Write("see you there");
        _web.On(Write, 200, """{"data":[{"message_id":"78","is_sent":true}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => Answers == 2, step: 0);
    }

    [Fact]
    public async Task After_an_answer_that_broke_off_the_next_one_can_still_be_sent()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Write("on my way");
        var broken = new SlowBody();
        broken.End(new IOException("reset"));
        _web.On(Write, _ => new WebAnswer(200, [], broken));
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note.StartsWith("Maybe sent", StringComparison.Ordinal), step: 0);
        _time.Advance(3);
        _web.On(Write, 200, """{"data":[{"message_id":"77","is_sent":true}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note == "Sent to Mark on Twitch.", step: 0);
    }

    [Fact]
    public async Task Letters_that_do_not_fit_are_not_lost_in_silence()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Write(string.Join(' ', Enumerable.Range(100, 100).Select(number => $"word{number}")));
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note == "Only this much fits on Twitch. Press send again.", step: 0);
        var draft = _panel.Draft;
        Assert.Equal((0, 495), (Answers, draft.Length));
        _web.On(Write, 200, """{"data":[{"message_id":"77","is_sent":true}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => Answers == 1, step: 0);
        Assert.Contains($"\"message\":\"{draft}\"", FakeWeb.BodyOf(_web.Calls.Last()));
    }

    [Fact]
    public async Task Words_for_one_channel_do_not_go_to_the_next_one()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _desk.Write("on my way");
        _settings.Chat.TwitchChannel = "other";
        _web.On("https://api.twitch.tv/helix/users?login=other", 200, """{"data":[{"id":"200","login":"other"}]}""");
        Prepare();
        _desk.Apply(_settings);
        await _time.Until(() => View.Services[ChatPlatform.Twitch].Text == "Connected to the chat of other.");
        _web.On(Write, 200, """{"data":[{"message_id":"77","is_sent":true}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => Answers == 1, step: 0);
        Assert.Contains("\"broadcaster_id\":\"100\"", FakeWeb.BodyOf(_web.Calls.Last()));
        // Words for everybody are meant for the channel that is open now.
        await _time.Until(() => _panel.Draft.Length == 0);
        _desk.Address(View.Everyone[0]);
        _settings.Chat.TwitchChannel = "";
        Prepare();
        _desk.Apply(_settings);
        await _time.Until(() => View.Services[ChatPlatform.Twitch].Text == "Connected to the chat of driver.");
        Assert.NotEqual("200", View.Target?.Channel);
    }

    [Fact]
    public async Task A_dictated_draft_is_safe_from_a_cursor_that_was_left_in_the_box()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        var page = Page();
        page.Click("Write an answer, or record it");
        await Dictate();
        await LookAt(page);
        Assert.Equal("thanks, box in two laps", _panel.Draft);
        Assert.Contains("thanks, box in two laps", page.Texts);
    }

    [Fact]
    public async Task What_was_typed_and_sent_with_the_button_on_the_wheel_does_not_come_back()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        var page = Page();
        page.Click("Write an answer, or record it");
        page.Type("on my way");
        await LookAt(page);
        Assert.Equal("on my way", _panel.Draft);
        _web.On(Write, 200, """{"data":[{"message_id":"77","is_sent":true}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note == "Sent to Mark on Twitch.", step: 0);
        await LookAt(page);
        Assert.Equal("", _panel.Draft);
        Assert.Contains("Write an answer, or record it", page.Texts);
    }

    [Fact]
    public async Task The_newest_message_can_be_chosen_again_while_there_is_a_draft()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Seen(line, "2", "Anna", "hi");
        _desk.Address(ChatTarget.For(View.Messages[0]));
        _desk.Write("on my way");
        await _desk.DoneAsync();
        Assert.Equal("Mark on Twitch", _panel.ReplyTo);
        _desk.Address(null);
        await _desk.DoneAsync();
        Assert.Equal("Anna on Twitch", _panel.ReplyTo);
    }

    [Theory]
    [InlineData(0.5, "Mark on Twitch")]
    [InlineData(1.2, "Anna on Twitch")]
    public async Task A_press_right_after_the_mark_has_moved_means_the_one_who_was_marked_before(double later, string who)
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "how are the tyres?");
        await Arrives(line, Message("2", "Anna", "hi"), () => View.Messages.Count == 2);
        _time.Advance(1.51);
        await _time.Until(() => _panel.ReplyTo == "Anna on Twitch", step: 0);
        _time.Advance(later);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Recording, step: 0);
        Assert.Equal(who, _panel.ReplyTo);
    }

    [Fact]
    public async Task While_he_brakes_or_turns_the_answer_goes_to_the_one_he_still_sees_on_the_panel()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "how are the tyres?");
        // The panel keeps still in corners, so he does not see that somebody else has written.
        line.Arrive(Message("2", "Anna", "hi"));
        for (var i = 0; i < 30; i++) await Drive(busy: true);
        Assert.Equal((2, "Mark on Twitch"), (View.Messages.Count, _panel.ReplyTo));
        for (var i = 0; i < 20; i++) await Drive(busy: false);
        Assert.Equal("Anna on Twitch", _panel.ReplyTo);
        // But never to somebody whose words are gone.
        line.Arrive(Deleted("2"));
        for (var i = 0; i < 10; i++) await Drive(busy: true);
        Assert.Equal("Mark on Twitch", _panel.ReplyTo);

        async Task Drive(bool busy)
        {
            _time.Advance(0.1);
            _desk.Notice(_time.Seconds, 0, double.NaN, busy);
            await _desk.DoneAsync();
            await Task.Delay(1);
        }
    }

    [Fact]
    public async Task Without_connection_nothing_is_called_certain()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        _web.On(Write, _ => throw new WebFault(WebFaultKind.NoConnection, "gone"));
        Press(CommandKind.SendReply);
        await _time.Until(() => _voice.Said.Contains("Probably not sent: no connection.") && _panel.Note == "Probably not sent: no connection.", step: 0);
        Assert.Equal("thanks, box in two laps", _panel.Draft);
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

    [Theory]
    [InlineData("pt-BR", "não enviado", "talvez não enviado")]
    [InlineData("es-419", "no enviado", "quizá no enviado")]
    public async Task A_failure_is_spoken_in_the_language_of_the_voice(string language, string certain, string uncertain)
    {
        _settings.Engineer.Language = language;
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        _web.On(Write, 401, "{}").On("https://id.twitch.tv/oauth2/token", 400, """{"status":400,"message":"Invalid refresh token"}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => _voice.Said.Contains(certain), step: 0);
        await _time.Until(() => _panel.Note == "Not sent: The Twitch login has ended. Please sign in again.", step: 0);
        _time.Advance(3);
        _web.On(Write, _ => throw new WebFault(WebFaultKind.NoConnection, "gone"));
        Press(CommandKind.SendReply);
        await _time.Until(() => _voice.Said.Contains(uncertain), step: 0);
    }

    [Fact]
    public async Task A_draft_that_was_refused_gets_its_time_again()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        await Dictate();
        _time.Advance(115);
        _web.On(Write, 200, """{"data":[{"message_id":"","is_sent":false,"drop_reason":{"code":"slow_mode"}}]}""");
        Press(CommandKind.SendReply);
        await _time.Until(() => _panel.Note.StartsWith("Not sent: slow mode", StringComparison.Ordinal), step: 0);
        _time.Advance(20);
        await _desk.DoneAsync();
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
        // The desk reads a moment before the voice begins. Who is silenced in that moment never says a word.
        await _time.Until(() => !_voice.Said.IsEmpty);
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
        Assert.True(View.Silent);
        _time.Advance(65);
        // The page shows the end of the silence also when nobody writes. On a busy machine the desk sets its alarm only after our jump.
        await _time.Until(() => !View.Silent);
        line.Arrive(Message("late", "Anna", "still there?"));
        await _time.Until(() => _voice.Said.Contains("Anna: still there?"));
    }

    [Fact]
    public async Task On_a_straight_a_question_is_read_when_it_fits_and_cut_off_when_he_has_to_brake()
    {
        _settings.Chat.ReadAloud = true;
        _voice.Speaks = stop => Task.Delay(Timeout.Infinite, stop).ContinueWith(_ => false, TaskScheduler.Default);
        var line = await Connect();
        await Arrives(line, Message("1", "Mark", "how are the tyres?"), () => View.Messages.Count == 1);
        await Arrives(line, Message("2", "Anna", "good luck"), () => View.Messages.Count == 2);
        // Mark's words take 2.4 seconds and may use 80 percent of the quiet time.
        await Drive(seconds: 8, listen: 2.9);
        Assert.Empty(_voice.Said);
        await Drive(seconds: 0.2, listen: 3.1);
        await _time.Until(() => View.Reading && !_voice.Said.IsEmpty, step: 0);
        await Drive(seconds: 0.2, listen: 0);
        await _time.Until(() => !View.Reading, step: 0);
        Assert.Equal(["Mark: how are the tyres?"], _voice.Said);

        async Task Drive(double seconds, double listen)
        {
            for (var end = _time.Seconds + seconds; _time.Seconds < end;)
            {
                _time.Advance(0.1);
                _desk.Notice(_time.Seconds, listen, double.NaN, busy: false);
                await _desk.DoneAsync();
            }
        }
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_he_could_not_hear_does_not_get_his_answer(bool engineerTalks)
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "hello");
        _voice.Speaks = _ => engineerTalks ? Task.FromResult(false) : throw new ChatException("Windows has no voice for this language.");
        Press(CommandKind.ReadChat);
        await _time.Until(() => !_voice.Said.IsEmpty, step: 0);
        await Seen(line, "2", "Anna", "hi");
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
        _desk.Choose(Mine);
        _radio.Shows(Mine);
        _desk.Apply(_settings);
        await _time.Until(() => _radio.IsConnected);
        Beat(120);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.Heart)?.Health == Health.Good);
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

        void Beat(int beats) => _radio.Says(0, (byte)beats);
    }

    private static readonly Strap Mine = new(0xC1_02_03_04_05_06, IsRandom: true, "Helio Strap"), Other = new(0xA0_02_03_04_05_07, IsRandom: false, "");

    /// <summary>One search and one click: that is all he has to do, ever.</summary>
    [Fact]
    public async Task He_searches_takes_his_strap_and_it_comes_back_after_the_next_start()
    {
        _settings.Chat.Twitch = false;
        _settings.Overlays["heart"] = new OverlaySettings { On = true };
        var surroundings = new ChatSurroundings { Web = _web, Secrets = _secrets, Folder = _folder, OpenLink = _links.Add, Time = _time, Straps = _radio, ShowHeart = heart => _beats = heart.Beats };
        await using (var today = new ChatDesk(surroundings))
        {
            today.Apply(_settings);
            await _time.Until(() => Pulse(today) == (Health.Waiting, "Choose your strap first."));
            today.SearchStraps();
            await _time.Until(() => today.View.Search is { Running: true, Found.Count: 0, Trouble: "" });
            _radio.Shows(Other, -80);
            _radio.Shows(Mine with { Name = "" }, -50);
            await _time.Until(() => today.View.Search?.Found.Count == 2);
            // The name comes a moment later, and a line without it does not take it away again. Nothing changes its place.
            _radio.Shows(Mine, -55);
            await _time.Until(() => today.View.Search!.Found[1] == new FoundStrap(Mine, -55));
            _radio.Shows(Mine with { Name = "" }, -58);
            await _time.Until(() => today.View.Search!.Found[1] == new FoundStrap(Mine, -58));
            Assert.Equal(Other, today.View.Search!.Found[0].Strap);

            _radio.Shows(Mine);
            today.Choose(Mine);
            await _time.Until(() => _radio.IsConnected && today.View is { Search: null, StrapName: "Helio Strap" });
            _radio.Says(0x06, 77);
            await _time.Until(() => _beats == 77 && Pulse(today) == (Health.Good, "Connected to your strap."));
            Assert.Equal((77, true), (today.Beats, today.View.Kept.Contains("pulse-strap")));
        }
        Assert.False(_radio.IsConnected);

        await using var tomorrow = new ChatDesk(surroundings);
        tomorrow.Apply(_settings);
        await _time.Until(() => _radio.IsConnected);
        // The heart is off: nobody needs the strap, and it is free for others.
        _settings.Overlays["heart"].On = false;
        tomorrow.Apply(_settings);
        await _time.Until(() => !_radio.IsConnected && tomorrow.View.Services.Count == 0);

        static (Health, string) Pulse(ChatDesk desk) => desk.View.Services.GetValueOrDefault(ChatPlatform.Heart) is { } status ? (status.Health, status.Text) : default;
    }

    [Theory]
    [InlineData(BluetoothState.On, "")]
    [InlineData(BluetoothState.Off, "Bluetooth is switched off. Switch it on in the settings of Windows.")]
    [InlineData(BluetoothState.Missing, "This PC has no Bluetooth. A small USB adapter is enough.")]
    public async Task A_search_ends_by_itself_and_says_why_it_found_nothing(BluetoothState state, string trouble)
    {
        _radio.State = state;
        _desk.SearchStraps();
        await _time.Until(() => View.Search is { Running: false } search && search.Trouble == trouble, step: 1);
        Assert.Empty(View.Search!.Found);
        // What comes in too late from the old search is nothing for the new one.
        _desk.SearchStraps();
        _desk.StopSearch();
        _radio.Shows(Mine);
        await _desk.DoneAsync();
        await _time.Until(() => View.Search is null);
    }

    [Fact]
    public async Task The_address_of_a_widget_brings_the_pulse_and_is_kept_as_a_secret()
    {
        const string id = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d";
        _settings.Chat.Twitch = false;
        _settings.Overlays["heart"] = new OverlaySettings { On = true };
        _desk.Apply(_settings);
        await _time.Until(() => Pulse() is (Health.Waiting, "Choose your strap first."));
        _desk.Keep("pulsoid-widget", "https://pulsoid.net/");
        await _time.Until(() => View.Note == "That is no address of a Pulsoid widget. Please copy it once more.", step: 0);
        Assert.False(_secrets.Has("pulsoid-widget"));

        var watch = Widget("one");
        _desk.Keep("pulsoid-widget", $" https://pulsoid.net/widget/view/{id}\r\n");
        watch.Arrive("""{"data":{"heartRate":77}}""");
        await _time.Until(() => _beats == 77);
        Assert.Equal(id, _secrets.Read("pulsoid-widget"));
        Assert.Contains("pulsoid-widget", View.Kept);

        // Another address is used at once, and a strap of his own goes before all of them.
        var next = Widget("two");
        _desk.Keep("pulsoid-widget", id);
        next.Arrive("""{"data":{"heartRate":78}}""");
        await _time.Until(() => _beats == 78);
        await _time.Until(() => watch.Disposed, step: 0);
        _radio.Shows(Mine);
        _desk.Choose(Mine);
        await _time.Until(() => _radio.IsConnected && next.Disposed);
        _radio.Says(0, 79);
        await _time.Until(() => _beats == 79);
        // Forgotten, the widget counts again.
        var last = Widget("three");
        _desk.Keep("pulse-strap", "");
        last.Arrive("""{"data":{"heartRate":80}}""");
        await _time.Until(() => _beats == 80 && !_radio.IsConnected);
        Assert.False(_secrets.Has("pulse-strap"));

        (Health, string) Pulse() => View.Services.GetValueOrDefault(ChatPlatform.Heart) is { } status ? (status.Health, status.Text) : default;

        FakeSocket Widget(string at)
        {
            _web.On("https://pulsoid.net/v1/api/public/rpc", 200, $$"""{"result":{"ramielUrl":"wss://ramiel.pulsoid.net/{{at}}"} }""");
            return _web.Live("wss://ramiel.pulsoid.net/" + at);
        }
    }

    /// <summary>He brought his old settings along with a version that could not read a widget. The old file still names it.</summary>
    [Fact]
    public async Task The_widget_of_the_old_app_is_taken_over_once_when_he_has_none()
    {
        const string id = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d";
        var (asked, remembered) = (0, 0);
        var surroundings = new ChatSurroundings
        {
            Web = _web, Secrets = _secrets, Folder = _folder, OpenLink = _links.Add, Time = _time, SawOldWidget = () => remembered++,
            OldWidget = () =>
            {
                asked++;
                return id;
            },
        };
        _settings.Chat.Twitch = false;
        await using (var desk = new ChatDesk(surroundings))
        {
            // As long as no screen shows a pulse nobody looks.
            desk.Apply(_settings);
            await desk.DoneAsync();
            Assert.Equal((0, 0), (asked, remembered));
            _web.On("https://pulsoid.net/v1/api/public/rpc", 200, """{"result":{"ramielUrl":"wss://ramiel.pulsoid.net/one"}}""");
            _web.Live("wss://ramiel.pulsoid.net/one").Arrive("""{"data":{"heartRate":77}}""");
            _settings.Overlays["heart"] = new OverlaySettings { On = true };
            desk.Apply(_settings);
            await _time.Until(() => desk.View.Services.GetValueOrDefault(ChatPlatform.Heart)?.Health == Health.Good);
            Assert.Equal((1, 1, id), (asked, remembered, _secrets.Read("pulsoid-widget")));
            // Thrown away it stays away.
            desk.Keep("pulsoid-widget", "");
            desk.Apply(_settings);
            await _time.Until(() => desk.View.Services[ChatPlatform.Heart].Health == Health.Waiting);
        }
        _settings.Chat.OldWidgetSeen = true;
        await using (var later = new ChatDesk(surroundings))
        {
            later.Apply(_settings);
            await later.DoneAsync();
        }
        Assert.Equal((1, 1, false), (asked, remembered, _secrets.Has("pulsoid-widget")));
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
        await _time.Until(() => View is { SignIn: null } && View.Services[ChatPlatform.Twitch].Health == Health.Good, step: 1);
        // Answers are switched on later: now, and not before, the page asks for the further right.
        Assert.False(View.TwitchNeedsLogin);
        _settings.Chat.Replies = true;
        _desk.Apply(_settings);
        await _time.Until(() => View.TwitchNeedsLogin);
        Press(CommandKind.RecordReply);
        await _time.Until(() => _panel.Note == "You cannot write anywhere yet. See the chat page.", step: 0);
    }

    [Fact]
    public async Task A_version_without_a_registration_signs_in_with_the_drivers_own_id()
    {
        await using var desk = new ChatDesk(new ChatSurroundings { Web = _web, Secrets = _secrets, Folder = _folder, OpenLink = _links.Add, Time = _time, TwitchClient = "" });
        desk.Keep("twitch", "");
        desk.Apply(_settings);
        await _time.Until(() => desk.View is { TwitchWantsId: true, TwitchClosed: true } && desk.View.Services.GetValueOrDefault(ChatPlatform.Twitch) is { Health: Health.Attention, Text: "This version is not registered at Twitch. An id of your own makes it work: two steps, once and free." });
        _settings.Chat.TwitchClient = "mine";
        desk.Apply(_settings);
        await _time.Until(() => desk.View is { TwitchWantsId: true, TwitchClosed: false } && desk.View.Services[ChatPlatform.Twitch].Text == "Sign in to Twitch first.");
        _web.On("https://id.twitch.tv/oauth2/device", 200, """{"device_code":"dev","expires_in":1800,"interval":5,"user_code":"ABCDEFGH","verification_uri":"https://www.twitch.tv/activate"}""");
        _web.On("https://id.twitch.tv/oauth2/token", 200, """{"access_token":"a5","refresh_token":"r5","scope":["user:read:chat","user:write:chat"]}""");
        Prepare();
        desk.SignIn(ChatPlatform.Twitch);
        await _time.Until(() => desk.View.Services[ChatPlatform.Twitch].Health == Health.Good, step: 1);
        Assert.Contains("client_id=mine", FakeWeb.BodyOf(_web.Calls.First(call => call.Address.EndsWith("/device", StringComparison.Ordinal))));
        Assert.Contains(_web.Calls.First(call => call.Address == Subscribe).Headers, header => header is { Name: "Client-Id", Value: "mine" });
        // Another id later does not end this login: it goes on with the one it was made with.
        _settings.Chat.TwitchClient = "";
        desk.Apply(_settings);
        await desk.DoneAsync();
        Assert.False(desk.View.TwitchClosed);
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
        race.Events.Add(RaceEventKind.PositionLost, race.Me);       // before a restart of the app: no news any more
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
    public async Task His_own_press_counts_also_right_after_a_mark_that_came_by_itself()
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
        FakeSocket first = Obs(), second = Obs();
        race.Events.Add(RaceEventKind.PositionGained, race.Me);
        _desk.Watch(race);
        await first.Sent();
        _time.Advance(1);
        Press(CommandKind.Mark);
        await second.Sent();
        await _time.Until(() => _notices.Contains("Marked: OBS chapter"), step: 0);

        FakeSocket Obs()
        {
            var obs = _web.Live("ws://127.0.0.1:4455");
            obs.Arrive("""{"op":0,"d":{"rpcVersion":1}}""");
            obs.Arrive("""{"op":2,"d":{}}""");
            obs.Arrive("""{"op":7,"d":{"requestId":"1","requestStatus":{"result":true}}}""");
            return obs;
        }
    }

    [Fact]
    public async Task Whoever_wants_only_marks_can_sign_in_and_is_told_what_is_missing()
    {
        _settings.Chat.Twitch = false;
        _settings.Chat.TwitchMarks = true;
        _desk.Keep("twitch", "");
        _desk.Apply(_settings);
        _web.On("https://id.twitch.tv/oauth2/revoke", 200, "");
        Press(CommandKind.Mark);
        await _time.Until(() => _notices.Count == 1);
        Assert.Equal("No mark in Twitch: please sign in on the chat page", _notices[0]);
        Assert.Contains("Sign in with Twitch", Page().Texts);
    }

    [Fact]
    public async Task A_channel_that_does_not_exist_is_no_reason_to_sign_in_again()
    {
        _settings.Chat.TwitchChannel = "nobody";
        _web.On(Validate, 200, """{"login":"driver","user_id":"100"}""").On("https://api.twitch.tv/helix/users?login=nobody", 200, """{"data":[]}""");
        _desk.Apply(_settings);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.Twitch)?.Health == Health.Attention);
        Assert.DoesNotContain("Sign in again", Page().Texts);
    }

    [Fact]
    public async Task A_word_that_is_hidden_now_disappears_from_what_is_already_there()
    {
        var line = await Connect();
        await Seen(line, "1", "Mark", "what a pineapple");
        _settings.Chat.HiddenWords = ["pineapple"];
        _desk.Apply(_settings);
        await _time.Until(() => _panel.Lines is [{ Author: "Mark", Text: "what a p\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7\u00B7" }]);
    }

    [Fact]
    public async Task Fifty_times_off_and_on_eats_no_free_units_and_leaves_nothing_running()
    {
        const string videos = "https://youtube.googleapis.com/youtube/v3/videos?", stream = "https://youtube.googleapis.com/youtube/v3/liveChat/messages/stream";
        _settings.Chat.Twitch = false;
        _secrets.Write("youtube-key", "key");
        _settings.Chat.YouTubeChannel = " https://youtu.be/abcdefghijk ";
        for (var i = 0; i < 50; i++)
        {
            _web.On(videos, 200, """{"items":[{"id":"abcdefghijk","snippet":{"title":"Spa 6 h"},"liveStreamingDetails":{"activeLiveChatId":"chat1"}}]}""").On(stream, _ => new WebAnswer(200, [], new SlowBody()));
            _settings.Chat.YouTube = true;
            _desk.Apply(_settings);
            await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.YouTube)?.Health == Health.Good, step: 0.2);
            Assert.Equal((i + 1) * 6, View.YouTubeUsed);
            _settings.Chat.YouTube = false;
            _desk.Apply(_settings);
            await _time.Until(() => View.Services.Count == 0, step: 0.2);
        }
        await _time.Until(() => _time.Running == 0, step: 0);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\u200B\n")]
    public async Task A_space_typed_by_mistake_does_not_throw_a_stored_key_away(string typed)
    {
        _secrets.Write("discord", "token");
        _desk.Keep("discord", typed);
        await _desk.DoneAsync();
        Assert.Equal("token", _secrets.Read("discord"));
        _desk.Keep("discord", " new\n");
        await _desk.DoneAsync();
        Assert.Equal("new", _secrets.Read("discord"));
        _desk.Keep("discord", "");
        await _desk.DoneAsync();
        Assert.Null(_secrets.Read("discord"));
    }

    [Fact]
    public async Task Signing_in_does_not_make_the_used_units_of_the_same_project_forgotten()
    {
        const string api = "https://youtube.googleapis.com/youtube/v3/";
        _settings.Chat.Twitch = false;
        _settings.Chat.YouTube = true;
        _settings.Chat.YouTubeChannel = "https://youtu.be/abcdefghijk";
        _secrets.Write("youtube-key", "key");
        Stream();
        _desk.Apply(_settings);
        await _time.Until(() => View.Services.GetValueOrDefault(ChatPlatform.YouTube)?.Health == Health.Good, step: 0.2);
        Assert.Equal(6, View.YouTubeUsed);
        _web.On(api + "channels?part=id,snippet&mine=true", 200, """{"items":[{"id":"UCme"}]}""");
        Stream();
        _desk.Keep("youtube", """{"access":"a","renew":"r","client":"c","clientSecret":"s","rights":""}""");
        await _time.Until(() => View.Everyone.Count == 1, step: 0.2);
        Assert.Equal(13, View.YouTubeUsed);

        void Stream() => _web.On(api + "videos?", 200, """{"items":[{"id":"abcdefghijk","snippet":{"title":"Spa 6 h"},"liveStreamingDetails":{"activeLiveChatId":"chat1"}}]}""").On(api + "liveChat/messages/stream", 200, "[]");
    }

    [Fact]
    public async Task A_new_key_for_one_service_leaves_the_login_of_another_alone()
    {
        var line = await Connect();
        var reads = 0;
        _secrets.BeforeRead = name => reads += name == "twitch" ? 1 : 0;
        _desk.Keep("discord", "token");
        await _time.Until(() => View.Kept.Contains("discord"), step: 0);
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
