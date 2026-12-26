using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ChatScreenTests
{
    private readonly OverlayContext _context = new(new RaceState(NoKnowledge.Instance));

    private static DisplayList Draw(Overlay overlay, OverlayContext context, int width = 0, int height = 0, float pixels = 15)
    {
        var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Width = width, Height = height, Options = { ["highest"] = "200" } }, new LookSettings(), context.Race.Info, CockpitStage.Fonts, pixels);
        var (w, h) = overlay.Measure(context, style);
        var list = new DisplayList();
        list.Begin(w, h, style.Background);
        overlay.Compose(context, style, list);
        return list;
    }

    // ---- overlays ----

    [Theory]
    [InlineData(360, 210, 15)]
    [InlineData(900, 80, 15)]
    [InlineData(150, 1200, 15)]
    [InlineData(120, 70, 15)]
    [InlineData(120, 70, 34)]
    public void Whatever_people_write_stays_in_the_panel_and_the_person_who_gets_the_answer_is_shown(int width, int height, float pixels)
    {
        const string alphabet = "WWW iii \u0416\u00E9\u4E2D ";
        var chance = new Random(3);
        for (var i = 0; i < 60; i++)
        {
            string Text(int most) => string.Concat(Enumerable.Range(0, chance.Next(most)).Select(_ => alphabet[chance.Next(alphabet.Length)]));
            var lines = Enumerable.Range(0, chance.Next(12)).Select(n => new ChatLine(n % 4 == 0 ? "" : "Twitch", Text(25), Text(25), Text(500), n % 5 == 0, n % 3 == 0, n % 7 == 0)).ToList();
            _context.Chat = new ChatPanel(lines, Text(500), i % 2 == 0, "Mark on Twitch", Text(200));
            var list = Draw(new ChatOverlay(), _context, width, height, pixels);
            foreach (ref readonly var command in list.Commands) Assert.Equal(command.Box, command.Box.Intersect(new Box(0, 0, width, height)));
            Assert.Contains("Mark on Twitch", ViewsStage.Texts(list));
        }
    }

    /// <summary>A panel without a chat behind it stood in the picture all evening. Only while he arranges his screen it says what is missing.</summary>
    [Fact]
    public void Without_a_chat_there_is_nothing_to_show_and_one_that_is_still_silent_says_so()
    {
        var overlay = new ChatOverlay();
        Assert.False(overlay.HasData(_context));
        Assert.Equal(["No chat yet, see the page Chat"], ViewsStage.Texts(Draw(overlay, _context)));
        _context.Chat = new ChatPanel([], "", false, "", "");
        Assert.True(overlay.HasData(_context));
        Assert.Equal(["No messages yet"], ViewsStage.Texts(Draw(overlay, _context)));
    }

    /// <summary>In a window half as wide two rows held half of the question that he was just answering, and "see the page Chat" ended in dots. A very long message still leaves room for those before it.</summary>
    [Fact]
    public void However_narrow_he_pulls_the_window_a_question_can_be_read_to_its_end()
    {
        const string question = "how much fuel do you need to the end, and will you change the tyres when you stop?";
        var overlay = new ChatOverlay();
        foreach (var width in new[] { 230, 260, 300, 360, 700 })
        {
            _context.Chat = ChatPanel.Empty;
            Assert.Equal([], CockpitStage.CutOff(Draw(overlay, _context, width, 210)));
            _context.Chat = new ChatPanel([new("Twitch", "", "Jo", "good luck", false, false), new("Twitch", "", "Anna", question, false, false, Target: true)], "", false, "Anna on Twitch", "");
            var list = Draw(overlay, _context, width, 210);
            Assert.Equal([], CockpitStage.CutOff(list));
            Assert.Contains(question, string.Join(' ', ViewsStage.Texts(list).Select(text => text.Trim())));
            _context.Chat = _context.Chat with { Lines = [_context.Chat.Lines[0], new("Twitch", "", "Anna", string.Join(' ', Enumerable.Repeat(question, 6)), false, false)] };
            Assert.Contains("good luck", ViewsStage.Texts(Draw(overlay, _context, width, 210)));
        }
    }

    [Fact]
    public void A_pulse_is_shown_only_while_it_is_fresh()
    {
        var now = _context.Race.Now;
        _context.Heart = new HeartRate(142, now);
        Assert.Equal(["142"], ViewsStage.Texts(Draw(new HeartOverlay(), _context)));
        foreach (var old in new[] { new HeartRate(142, now - 31), HeartRate.None, new HeartRate(0, now) })
        {
            _context.Heart = old;
            Assert.Equal(["--"], ViewsStage.Texts(Draw(new HeartOverlay(), _context)));
        }
    }

    /// <summary>"A similar option to show it in a square, similar to wind": side by side the two look like one row, in every size. Nothing is cut off, and the number is the largest thing in it.</summary>
    [Fact]
    public void The_pulse_can_stand_in_a_box_as_large_as_the_one_of_the_wind()
    {
        var (heart, wind) = (new HeartOverlay(), new WindOverlay());
        var settings = new OverlaySettings { Options = { ["look"] = "box", ["highest"] = "150" } };
        foreach (var pixels in (float[])[11, 14.11f, 20, 40])
        {
            // Both at 100 %.
            settings.TextSize = heart.Spec.HundredPercent;
            var (style, beside) = (Dress(heart, settings, pixels), Dress(wind, new() { TextSize = wind.Spec.HundredPercent, Options = { ["number"] = "on" } }, pixels));
            Assert.Equal(wind.Measure(_context, beside).Height, heart.Measure(_context, style).Height);
            Assert.InRange(heart.Measure(_context, style).Width, wind.Measure(_context, beside).Width, wind.Measure(_context, beside).Width * 1.1f);
            foreach (var (beats, text, color) in ((int, string, Rgba)[])[(142, "142", style.Theme.Loss), (100, "100", style.Theme.Key), (0, "--", style.Theme.Off)])
            {
                _context.Heart = new HeartRate(beats, _context.Race.Now);
                var list = CockpitStage.Draw(_context, heart, style, new DisplayList());
                Assert.Equal([text, "bpm"], ViewsStage.Texts(list));
                Assert.Empty(CockpitStage.CutOff(list));
                Assert.Empty(CockpitStage.Covered(list));
                var parts = list.Commands.ToArray();
                Assert.Equal(color, parts.Single(part => part.Kind == DrawKind.Text && list.TextOf(part).SequenceEqual(text)).Color);
                var inks = parts.Where(static part => part.Kind != DrawKind.Fill).Select(part => CockpitStage.InkOf(list, part)).ToList();
                Assert.All(inks, ink => Assert.Equal(ink, ink.Intersect(new Box(0, 0, list.Width, list.Height))));
                for (var i = 0; i < inks.Count; i++)
                    for (var other = 0; other < i; other++) Assert.True(inks[i].Intersect(inks[other]).IsEmpty, $"{pixels}: {i} lies on {other}");
            }
        }

        OverlayStyle Dress(Overlay overlay, OverlaySettings own, float pixels) => new(overlay.Spec, own, new LookSettings(), _context.Race.Info, CockpitStage.Fonts, pixels);
    }

    [Fact]
    public void Both_overlays_draw_without_using_memory()
    {
        _context.Chat = Demo.SampleRace.Chat;
        _context.Heart = new HeartRate(142, _context.Race.Now);
        foreach (var overlay in new Overlay[] { new ChatOverlay(), new HeartOverlay() })
        {
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), _context.Race.Info, CockpitStage.Fonts, 15);
            var (width, height) = overlay.Measure(_context, style);
            var list = new DisplayList();
            for (var i = 0; i < 3; i++) Compose();
            var before = GC.GetAllocatedBytesForCurrentThread();
            Compose();
            Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());

            void Compose()
            {
                list.Begin(width, height, style.Background);
                overlay.Compose(_context, style, list);
            }
        }
    }

    // ---- page ----

    private static Stage Open(IChatDesk chat, int width = 1180)
    {
        var app = new StandInApp();
        app.Settings.Chat.Twitch = true;
        app.Extras.Insert(0, chat);
        return new Stage(app, [new ChatPage()], width, 3000);
    }

    /// <summary>He had switched it on in one game and in a layout of his own. The switch on the page changed only the normal one, and the chat stayed.</summary>
    [Fact]
    public void The_switch_of_the_page_takes_the_chat_from_every_screen()
    {
        var page = Open(new StandInChat(new ChatView()));
        var (app, settings, chat) = (page.App, page.App.Settings, new ChatOverlay().Spec);
        settings.Meet(Sim.IRacing);
        settings.Meet(Sim.LeMansUltimate);
        settings.Layouts.Add(new LayoutSettings { Name = "Night" });
        settings.Change(chat, Sim.LeMansUltimate, own => own.On = true, settings.Layouts[0]);
        app.Status = AppStatus.Empty with { Sim = Sim.LeMansUltimate, Layout = "Night" };
        Assert.Equal([false, false, false, true], Shown());
        // It says what he sees, so one click is enough.
        page.Click("Show the chat on the screen");
        Assert.Equal([false, false, false, false], Shown());
        page.Click("Show the chat on the screen");
        Assert.Equal([true, true, true, true], Shown());

        bool[] Shown() =>
        [
            settings.Overlay(chat, null, Sim.IRacing).On, settings.Overlay(chat, null, Sim.LeMansUltimate).On,
            settings.Overlay(chat, settings.Layouts[0], Sim.IRacing).On, settings.Overlay(chat, settings.Layouts[0], Sim.LeMansUltimate).On,
        ];
    }

    [Fact]
    public void A_click_on_a_message_answers_it()
    {
        var chat = new StandInChat(new ChatView { Messages = [Message("1", "Mark", "how are the tyres?"), Message("2", "Anna", "hi")] });
        var page = Open(chat);
        Click(page, "how are the tyres?");
        Assert.Equal("Mark on Twitch", chat.Target!.InWords);
        Click(page, "Record an answer");
        Assert.Equal([new AppCommand(CommandKind.RecordReply)], page.App.Commands);
    }

    [Fact]
    public void A_click_means_the_message_that_was_under_the_mouse_before_a_new_one_pushed_it_down()
    {
        ChatMessage first = Message("1", "Mark", "how are the tyres?"), second = Message("2", "Anna", "hi"), third = Message("3", "Tom", "hello");
        var chat = new StandInChat(new ChatView { Messages = [first, second] });
        var page = Open(chat);
        var spot = page.Find("hi")!.Value;
        chat.View = new ChatView { Messages = [first, second, third] };
        page.Click(spot.X + 5, spot.Y + 5);
        Assert.Equal("Anna on Twitch", chat.Target!.InWords);
        page.Clock += 1;
        page.Click(spot.X + 5, spot.Y + 5);
        Assert.Equal("Tom on Twitch", chat.Target!.InWords);
    }

    [Fact]
    public void Service_and_age_are_never_cut_off_in_the_smallest_window()
    {
        var page = Open(new StandInChat(new ChatView { Messages = [Message("1", "Mark", "hello") with { Platform = ChatPlatform.YouTube, At = 100 - (89 * 60) }] }), width: 860);
        Assert.True(page.Shows("YouTube") && page.Shows("89 min"));
        Assert.Empty(page.CutOff());
    }

    [Fact]
    public void The_keys_are_named_as_they_are_set()
    {
        var page = Open(new StandInChat(new ChatView { Messages = [Message("1", "Mark", "hello")] }));
        Assert.Contains(page.Texts, text => text.StartsWith("Ctrl+Alt+F9 records, Ctrl+Alt+F11 sends", StringComparison.Ordinal));
        page.App.Settings.Buttons.Always.RemoveAll(line => line.Action.Command == "send-reply");
        page.Send(default);
        Assert.DoesNotContain(page.Texts, text => text.Contains("F9", StringComparison.Ordinal));
    }

    [Fact]
    public void A_pasted_token_goes_to_the_desk_and_is_never_shown()
    {
        var chat = new StandInChat(new ChatView());
        var page = Open(chat);
        page.App.Settings.Chat.Discord = true;
        page.Send(default);
        Click(page, "Paste it here").Type("secret-token");
        Assert.DoesNotContain(page.Texts, text => text.Contains("secret", StringComparison.Ordinal));
        page.Key(UiKey.Enter);
        Assert.Equal([("discord", "secret-token")], chat.Kept);
    }

    /// <summary>His old app had an id of its own at Twitch. A version without one asks him for that, and offers a sign-in only where it can work.</summary>
    [Fact]
    public void Without_a_registration_the_page_asks_for_an_id_of_his_own()
    {
        var chat = new StandInChat(new ChatView { TwitchWantsId = true, TwitchClosed = true, TwitchNeedsLogin = true });
        var page = Open(chat);
        page.App.Settings.Chat.Twitch = true;
        page.Send(default);
        Assert.Contains("1. Register an app of your own at Twitch", page.Texts);
        Assert.DoesNotContain(page.Texts, text => text.StartsWith("Sign in with", StringComparison.Ordinal));
        Click(page, "Paste it here").Type(" abc123xyz\u200B ").Key(UiKey.Enter);
        Assert.Equal("abc123xyz", page.App.Settings.Chat.TwitchClient);

        chat.View = chat.View with { TwitchClosed = false };
        page.Send(default);
        Assert.Contains("abc123xyz", page.Texts);
        Assert.Contains("Sign in with Twitch", page.Texts);
        Assert.DoesNotContain("1. Register an app of your own at Twitch", page.Texts);
        // A version that is registered needs nothing of that.
        chat.View = chat.View with { TwitchWantsId = false };
        page.Send(default);
        Assert.DoesNotContain("Client ID of your own app", page.Texts);
    }

    private static Stage OpenHeart(StandInChat chat)
    {
        var page = Open(chat);
        page.App.Settings.Chat.Twitch = false;
        page.App.Settings.Switch(page.App.Overlays.Single(overlay => overlay is HeartOverlay).Spec, true);
        return page.Send(default);
    }

    /// <summary>He wants no other app for his pulse: one search, one click, and the number is there.</summary>
    [Fact]
    public void His_strap_is_the_first_way_to_the_pulse()
    {
        Strap mine = new(0xC10203040506, true, "Helio Strap"), other = new(2, false, "");
        var chat = new StandInChat(new ChatView());
        var page = OpenHeart(chat);
        Click(page, "Search");
        chat.View = new ChatView { Search = new StrapSearch(true, [new(other, -85), new(mine, -50)], "") };
        page.Send(default);
        Assert.True(page.Shows("Searching") && page.Shows("A strap without a name") && page.Shows("Strong signal.") && page.Shows("Weak signal: come closer, or give Bluetooth an antenna."));
        page.Clock += 1;
        page.Click("This is mine", 1);
        Assert.Equal(["search", "Helio Strap"], chat.Straps);
        // Connected: name and live number, and no word about any other way.
        chat.View = new ChatView { StrapName = "Helio Strap", Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Heart] = new("Heart rate", Health.Good, "Connected to your strap.") } };
        chat.Beats = 77;
        page.Send(default);
        Assert.True(page.Shows("Connected to your strap. 77 beats a minute.") && page.Shows("Helio Strap") && !page.Shows("Another way") && !page.Shows("Pulsoid"));
        Click(page, "Another one");
        Assert.Equal("search", chat.Straps[^1]);
        Assert.DoesNotContain(page.Texts, text => text.Contains("0203", StringComparison.Ordinal));
        Assert.Empty(page.CutOff());
    }

    /// <summary>The most likely evening: Pulsoid on the phone still holds the strap. Then he must read what to do, and what his strap needs.</summary>
    [Fact]
    public void Whoever_finds_no_strap_reads_who_may_hold_it()
    {
        var chat = new StandInChat(new ChatView());
        var page = OpenHeart(chat);
        chat.View = new ChatView { Search = new StrapSearch(false, [], "") };
        var read = string.Join(' ', page.Send(default).Texts);
        Assert.Contains("No strap found. A strap talks to one device at a time: close Pulsoid, or what else holds it on your phone. An Amazfit shows itself only when \"Heart rate push\" is on in the app Zepp.", read, StringComparison.Ordinal);
        Click(page, "Search again");
        chat.View = new ChatView { Search = new StrapSearch(false, [], "Bluetooth is switched off. Switch it on in the settings of Windows.") };
        page.Send(default);
        Assert.True(page.Shows("Bluetooth is switched off.") && !page.Shows("No strap found."));
        Click(page, "Close");
        Assert.Equal(["search", "stop"], chat.Straps);
    }

    [Fact]
    public void A_widget_of_Pulsoid_needs_one_pasted_address()
    {
        const string address = "https://pulsoid.net/widget/view/0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d", wrong = "That was no address of a Pulsoid widget. Please copy it once more.";
        var chat = new StandInChat(new ChatView());
        var page = OpenHeart(chat);
        Assert.False(page.Shows("Paste it here"));
        Click(page, "Show");
        Click(page, "Paste it here").Type("my heart").Key(UiKey.Enter);
        Assert.Contains(wrong, page.Texts);
        Assert.Empty(chat.Kept);
        Click(page, "Paste it here").Type(address);
        Assert.DoesNotContain(page.Texts, text => text.Contains("0a1b", StringComparison.Ordinal));
        page.Key(UiKey.Enter);
        Assert.Equal([("pulsoid-widget", address)], chat.Kept);
        chat.View = new ChatView { Kept = new HashSet<string> { "pulsoid-widget" } };
        page.Send(default);
        Assert.Contains("Address of your Pulsoid widget", page.Texts);
        Assert.Contains("Saved. Paste a new one here.", page.Texts);
        Assert.DoesNotContain(page.Texts, text => text == wrong || text.StartsWith("1. ", StringComparison.Ordinal));
        Assert.Empty(page.CutOff());
    }

    [Fact]
    public void Before_the_first_chat_is_open_the_page_shows_no_empty_box_but_still_says_what_went_wrong()
    {
        var chat = new StandInChat(new ChatView { Note = "This could not be saved. Is the disk full?", Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Twitch] = new("Twitch", Health.Attention, "Sign in to Twitch first.") } });
        var page = Open(chat);
        Assert.DoesNotContain("Messages", page.Texts);
        Assert.Contains("This could not be saved. Is the disk full?", page.Texts);
        Twitch(Health.Good);
        Assert.Contains("Messages", page.Texts);
        // A line that breaks for a moment must not take the box away in which he is just writing.
        Twitch(Health.Waiting);
        Assert.Contains("Messages", page.Texts);
        chat.View = new ChatView();
        page.Send(default);
        Assert.DoesNotContain("Messages", page.Texts);

        void Twitch(Health health)
        {
            chat.View = chat.View with { Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Twitch] = new("Twitch", health, "") } };
            page.Send(default);
        }
    }

    [Fact]
    public void An_empty_channel_list_means_all_and_the_last_one_stays()
    {
        var page = Open(new StandInChat(new ChatView { Kept = new HashSet<string> { "discord" }, DiscordRooms = [new("1", "#a", "S"), new("2", "#b", "S")] }));
        page.App.Settings.Chat.Discord = true;
        page.Switch("#a   S");
        Assert.Equal(["2"], page.App.Settings.Chat.DiscordChannels);
        page.Switch("#b   S");
        Assert.Equal(["2"], page.App.Settings.Chat.DiscordChannels);
        page.Switch("#a   S");
        Assert.Empty(page.App.Settings.Chat.DiscordChannels);
    }

    [Fact]
    public void The_search_finds_the_controls_of_the_page()
    {
        var page = Open(new StandInChat(new ChatView { Messages = [Message("1", "Mark", "hello")] }));
        page.App.Settings.Chat.Twitch = page.App.Settings.Chat.YouTube = page.App.Settings.Chat.Discord = true;
        page.Click("Find a setting").Type("aloud");
        Assert.Contains("Read messages aloud", page.Texts);
        Assert.DoesNotContain("hello", page.Texts);
    }

    /// <summary>Nobody reacts to something that has just appeared.</summary>
    private static Stage Click(Stage page, string text)
    {
        page.Clock += 1;
        return page.Click(text);
    }

    private static ChatMessage Message(string id, string author, string text) => new(ChatPlatform.Twitch, id, "c") { Author = author, Text = text };
}
