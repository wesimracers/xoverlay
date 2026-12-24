using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class ChatScreenTests
{
    private readonly OverlayContext _context = new(new RaceState(NoKnowledge.Instance));

    private static DisplayList Draw(Overlay overlay, OverlayContext context, int width = 0, int height = 0, float pixels = 15)
    {
        var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Width = width, Height = height, Options = { ["highest"] = "200" } }, new LookSettings(), context.Race.Info, ChatWindow.Fonts, pixels);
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
            Assert.Contains("Mark on Twitch", ChatWindow.Texts(list));
        }
    }

    [Fact]
    public void A_pulse_is_shown_only_while_it_is_fresh()
    {
        var now = _context.Race.Now;
        _context.Heart = new HeartRate(142, now);
        Assert.Equal(["142"], ChatWindow.Texts(Draw(new HeartOverlay(), _context)));
        foreach (var old in new[] { new HeartRate(142, now - 31), HeartRate.None, new HeartRate(0, now) })
        {
            _context.Heart = old;
            Assert.Equal(["--"], ChatWindow.Texts(Draw(new HeartOverlay(), _context)));
        }
    }

    [Fact]
    public void Both_overlays_draw_without_using_memory()
    {
        _context.Chat = Demo.SampleRace.Chat;
        _context.Heart = new HeartRate(142, _context.Race.Now);
        foreach (var overlay in new Overlay[] { new ChatOverlay(), new HeartOverlay() })
        {
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), _context.Race.Info, ChatWindow.Fonts, 15);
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

    [Fact]
    public void A_click_on_a_message_answers_it()
    {
        var page = new ChatWindow(new ChatView { Messages = [Message("1", "Mark", "how are the tyres?"), Message("2", "Anna", "hi")] });
        page.Click("how are the tyres?");
        Assert.Equal("Mark on Twitch", page.Target!.InWords);
        page.Click("Record an answer");
        Assert.Equal([CommandKind.RecordReply], page.Pressed);
    }

    [Fact]
    public void A_click_means_the_message_that_was_under_the_mouse_before_a_new_one_pushed_it_down()
    {
        ChatMessage first = Message("1", "Mark", "how are the tyres?"), second = Message("2", "Anna", "hi"), third = Message("3", "Tom", "hello");
        var page = new ChatWindow(new ChatView { Messages = [first, second] });
        var spot = page.Find("hi");
        page.View = new ChatView { Messages = [first, second, third] };
        page.Click(spot);
        Assert.Equal("Anna on Twitch", page.Target!.InWords);
        page.Clock += 1;
        page.Click(spot);
        Assert.Equal("Tom on Twitch", page.Target!.InWords);
    }

    [Fact]
    public void Service_and_age_are_never_cut_off_in_the_smallest_window()
    {
        var page = new ChatWindow(new ChatView { Messages = [Message("1", "Mark", "hello") with { Platform = ChatPlatform.YouTube, At = 1 - (89 * 60) }] }) { Width = 600 };
        foreach (var text in (string[])["YouTube", "89 min"]) Assert.InRange(ChatWindow.Fonts.Get(BuiltInFonts.Family, 500, 15).Measure(text), 1, page.Find(text).Width);
    }

    [Fact]
    public void The_keys_are_named_as_they_are_set()
    {
        var page = new ChatWindow(new ChatView { Messages = [Message("1", "Mark", "hello")] });
        Assert.Contains(page.Shown, text => text.StartsWith("Ctrl+Alt+F9 records, Ctrl+Alt+F11 sends", StringComparison.Ordinal));
        page.Settings.Buttons.Always.RemoveAll(line => line.Action.Command == "send-reply");
        page.Happen(default);
        Assert.DoesNotContain(page.Shown, text => text.Contains("F9", StringComparison.Ordinal));
    }

    [Fact]
    public void A_pasted_token_goes_to_the_desk_and_is_never_shown()
    {
        var page = new ChatWindow(new ChatView());
        page.Settings.Chat.Discord = true;
        page.Click("Paste it here");
        foreach (var letter in "secret-token") page.Happen(new UiEvent(UiEventKind.Letter, Letter: letter));
        Assert.DoesNotContain(page.Shown, text => text.Contains("secret", StringComparison.Ordinal));
        page.Happen(new UiEvent(UiEventKind.Key, Key: UiKey.Enter));
        Assert.Equal([("discord", "secret-token")], page.Stored);
    }

    [Fact]
    public void Without_a_registration_the_page_says_so_and_offers_no_sign_in()
    {
        var page = new ChatWindow(new ChatView { TwitchClosed = true, PulsoidClosed = true, Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Twitch] = new("Twitch", Health.Off, "This version is not registered at Twitch yet, so its chat cannot be opened.") } });
        page.Settings.Chat.Twitch = true;
        page.Happen(default);
        Assert.Contains("This version is not registered at Twitch yet, so its chat cannot be opened.", page.Shown);
        Assert.DoesNotContain(page.Shown, text => text.StartsWith("Sign in with", StringComparison.Ordinal));
    }

    [Fact]
    public void Before_the_first_chat_is_open_the_page_shows_no_empty_box_but_still_says_what_went_wrong()
    {
        var page = new ChatWindow(new ChatView { Note = "This could not be saved. Is the disk full?", Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Twitch] = new("Twitch", Health.Attention, "Sign in to Twitch first.") } });
        Assert.DoesNotContain("Messages", page.Shown);
        Assert.Contains("This could not be saved. Is the disk full?", page.Shown);
        Twitch(Health.Good);
        Assert.Contains("Messages", page.Shown);
        // A line that breaks for a moment must not take the box away in which he is just writing.
        Twitch(Health.Waiting);
        Assert.Contains("Messages", page.Shown);
        page.View = new ChatView();
        Assert.DoesNotContain("Messages", page.Shown);

        void Twitch(Health health) => page.View = page.View with { Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Twitch] = new("Twitch", health, "") } };
    }

    [Fact]
    public void An_empty_channel_list_means_all_and_the_last_one_stays()
    {
        var page = new ChatWindow(new ChatView { Kept = new HashSet<string> { "discord" }, DiscordRooms = [new("1", "#a", "S"), new("2", "#b", "S")] });
        page.Settings.Chat.Discord = true;
        page.ClickRight("#a   S");
        Assert.Equal(["2"], page.Settings.Chat.DiscordChannels);
        page.ClickRight("#b   S");
        Assert.Equal(["2"], page.Settings.Chat.DiscordChannels);
        page.ClickRight("#a   S");
        Assert.Empty(page.Settings.Chat.DiscordChannels);
    }

    [Fact]
    public void The_search_finds_the_controls_of_the_page()
    {
        var page = new ChatWindow(new ChatView { Messages = [Message("1", "Mark", "hello")] });
        page.Settings.Chat.Twitch = page.Settings.Chat.YouTube = page.Settings.Chat.Discord = true;
        page.Search("aloud");
        Assert.Contains("Read messages aloud", page.Shown);
        Assert.DoesNotContain("hello", page.Shown);
    }

    private static ChatMessage Message(string id, string author, string text) => new(ChatPlatform.Twitch, id, "c") { Author = author, Text = text };
}
