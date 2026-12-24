using Wsr.Core.Chat;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>Draws the chat page in its three moments (untouched, half set up, in use) and the chat overlay in the situations of a race.</summary>
internal static class ChatSheet
{
    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        Page(Path.Combine(folder, "page-1-untouched.png"), new AppSettings { Chat = { Replies = true } }, ChatView.Empty, 1000);
        Page(Path.Combine(folder, "page-2-half.png"), Everything(), HalfDone(), 2300);
        Page(Path.Combine(folder, "page-2b-not-registered.png"), Everything(), HalfDone() with { SignIn = null, TwitchClosed = true, PulsoidClosed = true, Services = new Dictionary<ChatPlatform, PartStatus>
        {
            [ChatPlatform.Twitch] = new("Twitch", Health.Off, "This version is not registered at Twitch yet, so its chat cannot be opened."), [ChatPlatform.Pulsoid] = new("Pulsoid", Health.Off, "This version is not registered at Pulsoid yet. It needs a token from there."),
        } }, 2200);
        var used = Everything();
        used.Chat.HiddenWords = ["pineapple", "wall*"];
        Page(Path.Combine(folder, "page-3-in-use.png"), used, InUse(), 2300);
        Overlays(Path.Combine(folder, "overlays.png"));
        return 0;
    }

    private static AppSettings Everything() => new()
    {
        Chat = { Twitch = true, YouTube = true, Discord = true, ReadAloud = true, TwitchMarks = true, YouTubeChannel = "@driver" },
        Stream = { ObsAddress = "127.0.0.1:4455" }, Overlays = { ["heart"] = new() { On = true }, ["chat"] = new() { On = true } },
    };

    private static ChatView HalfDone() => new()
    {
        TwitchNeedsLogin = true, SignIn = new SignInStep(ChatPlatform.Twitch, "https://www.twitch.tv/activate", "ABCDEFGH"),
        Services = new Dictionary<ChatPlatform, PartStatus>
        {
            [ChatPlatform.Twitch] = new("Twitch", Health.Attention, "Sign in to Twitch first."), [ChatPlatform.YouTube] = new("YouTube", Health.Attention, "YouTube needs a key of your own Google project first."),
            [ChatPlatform.Discord] = new("Discord", Health.Attention, "Discord needs the token of your own bot first."), [ChatPlatform.Pulsoid] = new("Pulsoid", Health.Attention, "Sign in to Pulsoid first."),
        },
        Note = "Nobody can write down what you say yet. Choose who listens on the engineer page.",
    };

    private static ChatView InUse()
    {
        var text = new ChatText([], "en");
        ChatMessage[] raw =
        [
            new(ChatPlatform.Twitch, "1", "c") { Author = "pitwall_pete", Text = "that was close in the first corner, well saved", At = -900 },
            new(ChatPlatform.YouTube, "2", "y") { Author = "Anna", Text = "Good luck for the last hour!", Paid = "€5.00", Kind = ChatKind.Paid, At = -500 },
            new(ChatPlatform.Discord, "3", "d") { Author = "Jo", Room = "#team", Text = "I'm in the car in ten minutes, the tyres are ready and the fuel is in, just bring it home", At = -300 },
            new(ChatPlatform.Twitch, "gap", "c") { Kind = ChatKind.System, Text = "12 seconds of Twitch chat are missing here", At = -200 },
            new(ChatPlatform.Twitch, "4", "c") { Author = "driver", Text = "box in two laps", Mine = true, At = -130 },
            new(ChatPlatform.Twitch, "5", "c") { Author = "mark_racing", Text = "how much fuel do you need to the end?", ToMe = true, At = -5 },
        ];
        var target = new ChatTarget(ChatPlatform.Twitch, "c", "Twitch", "5", "mark_racing");
        return new ChatView
        {
            Messages = [.. raw.Select(text.Clean)], Target = target, TargetHeld = true, Draft = "about thirty litres, it will be tight", DraftNumber = 1, Note = "Press send, or record again.",
            Everyone = [new(ChatPlatform.Twitch, "c", "Twitch"), new(ChatPlatform.Discord, "d", "#team")],
            Services = new Dictionary<ChatPlatform, PartStatus>
            {
                [ChatPlatform.Twitch] = new("Twitch", Health.Good, "Connected to the chat of driver."), [ChatPlatform.YouTube] = new("YouTube", Health.Good, "Reads the chat of \"Spa 24 hours\" every 32 seconds, so that YouTube's free limit lasts to the end."),
                [ChatPlatform.Discord] = new("Discord", Health.Waiting, "No connection to Discord. It is tried again by itself."), [ChatPlatform.Pulsoid] = new("Pulsoid", Health.Good, "Your heart rate arrives."),
            },
            Kept = new HashSet<string> { "twitch", "youtube-key", "discord", "pulsoid", "obs" }, YouTubeUsed = 3120, TwitchNeedsLogin = true, DiscordInvitation = "https://discord.com/",
            DiscordRooms = [new("d", "#team", "Night Shift Racing"), new("e", "#general", "Night Shift Racing", Read: false), new("f", "#results", "League")], Obs = "Connected to OBS 32.2.0. The replay buffer is running.",
        };
    }

    private static void Page(string output, AppSettings settings, ChatView view, int height)
    {
        const int width = 1180;
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var model = new Model(settings, view);
        var ui = new Ui(fonts, model, 1);
        var shell = new Shell([new HomePage(), new ChatPage()]);
        shell.Open("Chat");
        var list = new DisplayList();
        for (var pass = 0; pass < 3; pass++) shell.Draw(ui, model, list, width, height, default);
        using var surface = new Surface(width, height);
        Painter.PaintAll(surface, list, fonts);
        Png.Save(output, surface);
    }

    private static void Overlays(string output)
    {
        var context = SampleRace.Make();
        var usual = context.Chat;
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        ChatPanel[] panels =
        [
            usual, usual with { Draft = "", Note = "" }, usual with { Draft = "", Recording = true, Note = "Speak now." },
            usual with { ReplyTo = "", Draft = "", Note = "" }, usual with { Draft = "thanks a lot, we box in two laps, take new tyres on the left side only and fuel to the end of the race", Note = "Not sent: the moderators have warned you, look at twitch.tv first." },
            new([], "", false, "", ""), ChatPanel.Empty,
            new([new("Discord", "#a-very-long-channel-name", "a_name_that_never_ends_123", "Donaudampfschifffahrtsgesellschaftskapitänsmützenabzeichenverordnung", false, false), new("", "", "", "12 seconds of Twitch chat are missing here", false, false), new("YouTube", "", "ЖеняRacing", "Αυτό ήταν απίθανο! Отлично!", false, false)], "", false, "everyone on Twitch", "Sent to a_name_that_never_ends_123 in #a-very-long-channel-name."),
        ];
        var sheet = new DisplayList();
        sheet.Begin(1640, 660, Rgba.Rgb(0x55606B));
        var chat = new ChatOverlay();
        for (var i = 0; i < panels.Length; i++) Put(chat, panels[i], new HeartRate(0, 0), 20 + (i % 4 * 400), 20 + (i / 4 * 250));
        var heart = new HeartOverlay();
        HeartRate[] rates = [new(142, context.Race.Now), new(58, context.Race.Now), new(183, context.Race.Now), HeartRate.None, new(142, context.Race.Now - 40)];
        for (var i = 0; i < rates.Length; i++) Put(heart, usual, rates[i], 20 + (i * 140), 560);
        using var surface = new Surface(sheet.Width, sheet.Height);
        Painter.PaintAll(surface, sheet, fonts);
        Png.Save(output, surface);

        void Put(Overlay overlay, ChatPanel panel, HeartRate rate, int x, int y)
        {
            (context.Chat, context.Heart) = (panel, rate);
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Options = { ["highest"] = "190" } }, new LookSettings(), context.Race.Info, fonts, 15);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            sheet.Include(list, x, y);
        }
    }

    private sealed class Model(AppSettings settings, ChatView view) : IAppModel, IUiHost, IChatDesk
    {
        public AppSettings Settings => settings;
        public AppStatus Status => AppStatus.Empty;
        public IReadOnlyList<Overlay> Overlays { get; } = AllOverlays.Create();
        public ChatView View => view;
        public double Clock => 0;

        public T Service<T>() where T : class => (T)(object)this;
        public void Save(bool sameStep = false) { }
        public void Undo() { }
        public void Do(AppCommand command) { }
        public void Address(ChatTarget? target) { }
        public void Write(string draft) { }
        public void SignIn(ChatPlatform platform, string clientFile = "") { }
        public void StopSignIn() { }
        public void Keep(string secret, string value) { }
        public void TestObs() { }
        public string ReadClipboard() => "";
        public void WriteClipboard(string text) { }
        public void OpenLink(string address) { }
        public string? PickFile(string title, string filter) => null;
        public string? PickFolder(string title) => null;
    }
}
