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
    private static readonly FontSet Fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
    private readonly OverlayContext _context = new(new RaceState(NoKnowledge.Instance));

    private static DisplayList Draw(Overlay overlay, OverlayContext context, int width = 0, int height = 0, float pixels = 15)
    {
        var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Width = width, Height = height, Options = { ["highest"] = "200" } }, new LookSettings(), context.Race.Info, Fonts, pixels);
        var (w, h) = overlay.Measure(context, style);
        var list = new DisplayList();
        list.Begin(w, h, style.Background);
        overlay.Compose(context, style, list);
        return list;
    }

    private static List<string> Texts(DisplayList list)
    {
        var texts = new List<string>();
        foreach (ref readonly var command in list.Commands)
            if (command.Kind == DrawKind.Text) texts.Add(list.TextOf(command).ToString());
        return texts;
    }

    // ---- overlays ----

    [Theory]
    [InlineData(360, 210)]
    [InlineData(900, 80)]
    [InlineData(150, 60)]
    [InlineData(150, 1200)]
    public void Whatever_people_write_stays_in_the_panel_and_the_person_who_gets_the_answer_is_shown(int width, int height)
    {
        const string alphabet = "WWW iii \u0416\u00E9\u4E2D ";
        var chance = new Random(3);
        for (var i = 0; i < 60; i++)
        {
            string Text(int most) => string.Concat(Enumerable.Range(0, chance.Next(most)).Select(_ => alphabet[chance.Next(alphabet.Length)]));
            var lines = Enumerable.Range(0, chance.Next(12)).Select(n => new ChatLine(n % 4 == 0 ? "" : "Twitch", Text(25), Text(25), Text(500), n % 5 == 0, n % 3 == 0, n % 7 == 0)).ToList();
            _context.Chat = new ChatPanel(lines, Text(500), i % 2 == 0, "Mark on Twitch", Text(200));
            var list = Draw(new ChatOverlay(), _context, width, height);
            foreach (ref readonly var command in list.Commands) Assert.Equal(command.Box, command.Box.Intersect(new Box(0, 0, width, height)));
            Assert.Contains("Mark on Twitch", Texts(list));
        }
    }

    [Fact]
    public void A_pulse_is_shown_only_while_it_is_fresh()
    {
        var now = _context.Race.Now;
        _context.Heart = new HeartRate(142, now);
        Assert.Equal(["142"], Texts(Draw(new HeartOverlay(), _context)));
        foreach (var old in new[] { new HeartRate(142, now - 31), HeartRate.None, new HeartRate(0, now) })
        {
            _context.Heart = old;
            Assert.Equal(["--"], Texts(Draw(new HeartOverlay(), _context)));
        }
    }

    [Fact]
    public void Both_overlays_draw_without_using_memory()
    {
        _context.Chat = Demo.SampleRace.Chat;
        _context.Heart = new HeartRate(142, _context.Race.Now);
        foreach (var overlay in new Overlay[] { new ChatOverlay(), new HeartOverlay() })
        {
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), _context.Race.Info, Fonts, 15);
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
        var page = new Screen(new ChatView { Messages = [Message("1", "Mark", "how are the tyres?"), Message("2", "Anna", "hi")], CanRecord = true });
        page.Click("how are the tyres?");
        Assert.Equal("Mark on Twitch", page.Target!.InWords);
        page.Click("Record an answer");
        Assert.Equal([CommandKind.RecordReply], page.Pressed);
    }

    [Fact]
    public void A_click_means_the_message_that_was_under_the_mouse_before_a_new_one_pushed_it_down()
    {
        ChatMessage first = Message("1", "Mark", "how are the tyres?"), second = Message("2", "Anna", "hi"), third = Message("3", "Tom", "hello");
        var page = new Screen(new ChatView { Messages = [first, second] });
        var spot = page.Find("hi");
        page.View = new ChatView { Messages = [first, second, third] };
        page.Click(spot);
        Assert.Equal("Anna on Twitch", page.Target!.InWords);
        page.Clock += 1;
        page.Click(spot);
        Assert.Equal("Tom on Twitch", page.Target!.InWords);
    }

    [Fact]
    public void The_keys_are_named_as_they_are_set()
    {
        var page = new Screen(new ChatView());
        Assert.Contains(page.Shown, text => text.StartsWith("Ctrl+Alt+F9 records, Ctrl+Alt+F11 sends", StringComparison.Ordinal));
        page.Settings.Buttons.Always.RemoveAll(line => line.Action.Command == "send-reply");
        page.Happen(default);
        Assert.DoesNotContain(page.Shown, text => text.Contains("F9", StringComparison.Ordinal));
    }

    [Fact]
    public void A_pasted_token_goes_to_the_desk_and_is_never_shown()
    {
        var page = new Screen(new ChatView());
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
        var page = new Screen(new ChatView { TwitchClosed = true, PulsoidClosed = true, Services = new Dictionary<ChatPlatform, PartStatus> { [ChatPlatform.Twitch] = new("Twitch", Health.Off, "This version is not registered at Twitch yet, so its chat cannot be opened.") } });
        page.Settings.Chat.Twitch = true;
        page.Happen(default);
        Assert.Contains("This version is not registered at Twitch yet, so its chat cannot be opened.", page.Shown);
        Assert.DoesNotContain(page.Shown, text => text.StartsWith("Sign in with", StringComparison.Ordinal));
    }

    [Fact]
    public void An_empty_channel_list_means_all_and_the_last_one_stays()
    {
        var page = new Screen(new ChatView { Kept = new HashSet<string> { "discord" }, DiscordRooms = [new("1", "#a", "S"), new("2", "#b", "S")] });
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
        var page = new Screen(new ChatView { Messages = [Message("1", "Mark", "hello")] });
        page.Settings.Chat.Twitch = page.Settings.Chat.YouTube = page.Settings.Chat.Discord = true;
        page.Search("aloud");
        Assert.Contains("Read messages aloud", page.Shown);
        Assert.DoesNotContain("hello", page.Shown);
    }

    private static ChatMessage Message(string id, string author, string text) => new(ChatPlatform.Twitch, id, "c") { Author = author, Text = text };

    /// <summary>The page alone in a window that a test can click in.</summary>
    private sealed class Screen : IAppModel, IUiHost, IChatDesk
    {
        private const int Width = 920, Height = 3000;
        private readonly ChatPage _page = new();
        private readonly Ui.Ui _ui;
        private readonly DisplayList _list = new();

        public Screen(ChatView view)
        {
            View = view;
            Settings.Chat.Twitch = true;
            _ui = new Ui.Ui(Fonts, this, 1);
            Happen(default);
        }

        public AppSettings Settings { get; } = new();
        public ChatView View { get; set; }
        public ChatTarget? Target { get; private set; }
        public List<CommandKind> Pressed { get; } = [];
        public List<(string, string)> Stored { get; } = [];
        public IReadOnlyList<string> Shown => Texts(_list);
        public AppStatus Status => AppStatus.Empty;
        public IReadOnlyList<Overlay> Overlays { get; } = AllOverlays.Create();
        public double Clock { get; set; } = 1;

        public void Happen(UiEvent happened)
        {
            do
            {
                _ui.Begin(_list, Width, Height, happened);
                _page.Draw(_ui, this);
                _ui.End();
                happened = default;
            }
            while (_ui.Again);
        }

        public void Click(string text)
        {
            var box = Find(text);
            Clock += 1;
            Click(box);
        }

        public void Click(Box box) => Click(box.X + (Math.Min(box.Width, 20) / 2), box.Y + (box.Height / 2));

        /// <summary>Clicks the switch at the end of the row with this title.</summary>
        public void ClickRight(string text)
        {
            var box = Find(text);
            Click(Width - 40, box.Y + (box.Height / 2));
        }

        public void Search(string words)
        {
            _ui.Filter = words;
            Happen(default);
        }

        private void Click(int x, int y)
        {
            Happen(new UiEvent(UiEventKind.Move, x, y));
            Happen(new UiEvent(UiEventKind.Down, x, y));
            Happen(new UiEvent(UiEventKind.Up, x, y));
        }

        public Box Find(string text)
        {
            Happen(default);
            foreach (ref readonly var command in _list.Commands)
                if (command.Kind == DrawKind.Text && _list.TextOf(command).SequenceEqual(text)) return command.Box;
            throw new InvalidOperationException($"\"{text}\" is not on the page.");
        }

        public T Service<T>() where T : class => (T)(object)this;
        public void Do(AppCommand command) => Pressed.Add(command.Kind);
        public void Address(ChatTarget? target) => Target = target;
        public void Keep(string secret, string value) => Stored.Add((secret, value));
        public void Save(bool sameStep = false) { }
        public void Undo() { }
        public void Write(string draft) { }
        public void SignIn(ChatPlatform platform, string clientFile = "") { }
        public void StopSignIn() { }
        public void TestObs() { }
        public string ReadClipboard() => "";
        public void WriteClipboard(string text) { }
        public void OpenLink(string address) { }
        public string? PickFile(string title, string filter) => null;
        public string? PickFolder(string title) => null;
    }
}
