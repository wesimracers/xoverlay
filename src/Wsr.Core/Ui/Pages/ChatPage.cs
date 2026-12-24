using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the chat page needs from the chat. Recording, sending, reading and silence go through the same commands as the buttons on the wheel.</summary>
public interface IChatDesk
{
    /// <summary>The state of everything, replaced as a whole.</summary>
    ChatView View { get; }

    /// <summary>Who gets the next answer. Null = the desk chooses again by itself.</summary>
    void Address(ChatTarget? target);

    void Write(string draft);

    /// <summary>Opens the sign-in in the browser.</summary>
    /// <param name="clientFile">YouTube: the file from the user's Google project, empty = the one of last time.</param>
    void SignIn(ChatPlatform platform, string clientFile = "");

    void StopSignIn();

    /// <summary>Stores a key, a token or a password under its name; empty = forget it.</summary>
    void Keep(string secret, string value);

    void TestObs();
}

/// <summary>A sign-in that is going on, or why the last one failed.</summary>
/// <param name="Link">Empty until the service has answered.</param>
/// <param name="Code">To compare with the browser; empty when the service shows none.</param>
public sealed record SignInStep(ChatPlatform Platform, string Link, string Code, string Trouble = "");

/// <summary>Everything the chat page shows.</summary>
public sealed record ChatView
{
    public static readonly ChatView Empty = new();

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<ChatMessage> Messages { get; init; } = [];
    /// <summary>Whole rooms one can write to.</summary>
    public IReadOnlyList<ChatTarget> Everyone { get; init; } = [];
    public ChatTarget? Target { get; init; }
    /// <summary>The driver has chosen it, or already has words for it. Otherwise it follows the newest message.</summary>
    public bool TargetHeld { get; init; }
    public string Draft { get; init; } = "";
    public int LongestDraft { get; init; } = 500;
    /// <summary>What happened to the last answer, or why something does not work.</summary>
    public string Note { get; init; } = "";
    public bool Recording { get; init; }
    public bool Reading { get; init; }
    public bool Silent { get; init; }
    public bool CanRecord { get; init; }
    public bool CanRead { get; init; }
    public IReadOnlyDictionary<ChatPlatform, PartStatus> Services { get; init; } = new Dictionary<ChatPlatform, PartStatus>();
    public SignInStep? SignIn { get; init; }
    /// <summary>Names of the secrets that are stored.</summary>
    public IReadOnlySet<string> Kept { get; init; } = new HashSet<string>();
    public IReadOnlyList<ChatRoom> DiscordRooms { get; init; } = [];
    public string DiscordInvitation { get; init; } = "";
    /// <summary>The login lacks a right that something switched on needs.</summary>
    public bool TwitchNeedsMore { get; init; }
    public bool TwitchClosed { get; init; }
    public bool PulsoidClosed { get; init; }
    public int YouTubeUsed { get; init; }
    public string Obs { get; init; } = "";
}

/// <summary>Race chat, heart rate and marks for the stream. A service that is off takes one line; its steps appear when it is switched on.</summary>
public sealed class ChatPage : Page
{
    private const int FeedRows = 8, ChannelRows = 6;
    /// <summary>Seconds nobody can react in.</summary>
    private const double Reaction = 0.4;
    private IReadOnlyList<ChatMessage> _shown = [], _shownBefore = [];
    private double _shownSince;

    public override string Title => "Chat";
    public override int Icon => Shapes.Chat;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IChatDesk>();
        var view = desk.View;
        var chat = app.Settings.Chat;
        ui.PageTitle("Chat", "Read Twitch, YouTube and Discord while you race, and answer with a button and your voice.");
        if (chat.Twitch || chat.YouTube || chat.Discord) Messages(ui, app, desk, view);
        Twitch(ui, app, desk, view);
        YouTube(ui, app, desk, view);
        Discord(ui, app, desk, view);
        Habits(ui, app);
        Heart(ui, app, desk, view);
        Marks(ui, app, desk, view);
    }

    // ---- the chat itself ----

    private void Messages(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        if (!ReferenceEquals(_shown, view.Messages)) (_shownBefore, _shown, _shownSince) = (_shown, view.Messages, ui.Host.Clock);
        if (ui.Filter.Length > 0) return;
        using var card = ui.Card("Messages");
        var count = view.Messages.Count;
        var target = view.Target;
        var chosen = target is { MessageId.Length: > 0 } ? view.Messages.ToList().FindIndex(message => message.Platform == target.Platform && message.Id == target.MessageId) : -1;
        using (ui.Scroll("feed", ui.Take(ui.Px(count == 0 ? 72 : 28 + (Math.Min(count, FeedRows) * 32)))))
        {
            var clicked = ui.Table("feed", [new("", 1.5f), new("Who", 3.2f), new("Message", 11), new("", 1.3f, TextAlign.Right)], count, chosen < 0 ? -1 : count - 1 - chosen, (row, column) => Cell(ui, view.Messages[count - 1 - row], column), "Nothing was written yet.");
            // A message that has just come in pushes the others down: the click still means what was there before.
            var seen = ui.Host.Clock - _shownSince < Reaction ? _shownBefore : _shown;
            if (clicked >= 0 && clicked < seen.Count) desk.Address(ChatTarget.For(seen[seen.Count - 1 - clicked]));
        }
        ui.Space(8);
        if (app.Settings.Chat.Replies)
        {
            var next = view.TargetHeld ? target : null;
            List<(ChatTarget?, string)> choices = [(null, !view.TargetHeld && target is not null ? $"The newest: {target.InWords}" : "The newest message"), .. view.Everyone.Select(room => ((ChatTarget?)room, room.InWords))];
            if (next is { MessageId.Length: > 0 }) choices.Insert(1, (next, next.InWords));
            if (ui.Choice("Your answer goes to", ref next, choices, "Click a message to answer it. Without a choice it is the newest one, or the one that was read aloud last.")) desk.Address(next);
            var line = ui.Take(ui.Px(40));
            var send = ui.ButtonWidth("Send", -1);
            var draft = view.Draft;
            if (ui.TextBoxAt(new Box(line.X, line.Y + ui.Px(3), line.Width - send - ui.Px(8), ui.Px(34)), "draft", ref draft, "Write an answer, or record it", most: view.LongestDraft, live: true)) desk.Write(draft);
            if (ui.ButtonAt(new Box(line.Right - send, line.Y + ui.Px(3), send, ui.Px(34)), "Send", ButtonLook.Primary, enabled: view.Draft.Length > 0 && target is not null)) Press(ui, app, CommandKind.SendReply);
        }
        CommandKind[] kinds = [CommandKind.RecordReply, CommandKind.ReadChat, CommandKind.SilenceChat];
        var pressed = ui.Buttons((view.Recording ? "Stop recording" : "Record an answer", ButtonLook.Normal), (view.Reading ? "Stop reading" : "Read aloud", ButtonLook.Normal), (view.Silent ? "End the silence" : "Silence for ten minutes", ButtonLook.Normal));
        if (pressed >= 0) Press(ui, app, kinds[pressed]);
        ui.Paragraph(view.Note.Length > 0 ? view.Note : $"{Keys(app.Settings.Buttons)}On the buttons page you can put recording, sending and reading on your wheel.", view.Note.Length > 0 ? UiTheme.Strong : UiTheme.Soft, ui.Small);
    }

    /// <summary>The key combinations as they are set now, empty when one of them is missing.</summary>
    private static string Keys(ButtonSettings buttons)
    {
        const string keyboard = "Key:";
        return For(CommandKind.RecordReply) is { } record && For(CommandKind.SendReply) is { } send && For(CommandKind.ReadChat) is { } read ? $"{record} records, {send} sends and {read} reads aloud. " : "";

        string? For(CommandKind kind) => buttons.Always.FirstOrDefault(line => line.Input.StartsWith(keyboard, StringComparison.Ordinal) && AppCommand.Parse(line.Action.Command).Kind == kind)?.Input[keyboard.Length..];
    }

    private static void Press(Ui ui, IAppModel app, CommandKind kind)
    {
        app.Do(new AppCommand(kind));
        ui.WakeIn(0.15);
    }

    private static (string, Rgba) Cell(Ui ui, ChatMessage message, int column) => column switch
    {
        0 => (message.Kind == ChatKind.System ? "" : message.Platform.ToString(), UiTheme.Soft),
        1 => (message.Mine ? "You" : message.Room.Length > 0 ? $"{message.Author} {message.Room}" : message.Author, message.Mine ? UiTheme.Accent : UiTheme.Strong),
        2 => (message.Paid.Length > 0 ? $"{message.Paid} {message.Text}" : message.Text, message.Kind == ChatKind.System ? UiTheme.Off : message.ToMe || message.Paid.Length > 0 ? UiTheme.Strong : UiTheme.Text),
        _ => (Ago(ui.Host.Clock - message.At), UiTheme.Off),
    };

    private static string Ago(double seconds) => seconds < 60 ? "now" : seconds < 5400 ? $"{seconds / 60:F0} min" : $"{seconds / 3600:F0} h";

    // ---- services ----

    /// <summary>The first line of every card: name, state in words, switch.</summary>
    private static bool Switch(Ui ui, ChatView view, ChatPlatform platform, string title, string whenOff, ref bool on)
    {
        var status = on ? view.Services.GetValueOrDefault(platform) : null;
        if (!ui.Row(title, status?.Text ?? whenOff, 180, out var place)) return false;
        if (status is not null)
        {
            var (word, color) = status.Health switch { Health.Good => ("Connected", UiTheme.Good), Health.Attention => ("Needs you", UiTheme.Warn), Health.Waiting => ("Waiting", UiTheme.Soft), _ => ("Not possible yet", UiTheme.Soft) };
            ui.Pill(new Box(place.X, place.Y, place.Width - ui.Px(54), place.Height), word, color);
        }
        return ui.ToggleAt(new Box(place.Right - ui.Px(42), place.Y, ui.Px(42), place.Height), title, ref on);
    }

    private static void Twitch(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        using var card = ui.Card();
        var chat = app.Settings.Chat;
        if (Switch(ui, view, ChatPlatform.Twitch, "Twitch", "Your chat, or that of another channel.", ref chat.Twitch)) app.Save();
        if (!chat.Twitch || view.TwitchClosed) return;
        var signedIn = view.Kept.Contains(TwitchAccount.Secret);
        if (signedIn && ui.TextBox("Channel", ref chat.TwitchChannel, "Your own", "Empty = the channel of the one who signed in.", most: 60)) app.Save();
        if (view.TwitchNeedsMore) ui.Notice("Twitch has to allow what you have switched on since the last sign-in.", UiTheme.Warn, Shapes.Info);
        SignIn(ui, desk, view, ChatPlatform.Twitch, !signedIn ? "Sign in with Twitch" : view.TwitchNeedsMore || NeedsYou(view, ChatPlatform.Twitch) ? "Sign in again" : "", signedIn ? TwitchAccount.Secret : "");
    }

    private static bool NeedsYou(ChatView view, ChatPlatform platform) => view.Services.GetValueOrDefault(platform)?.Health == Health.Attention;

    /// <param name="button">Empty = no sign-in needed now.</param>
    /// <param name="secret">What "Sign out" forgets, empty = nobody is signed in.</param>
    private static void SignIn(Ui ui, IChatDesk desk, ChatView view, ChatPlatform platform, string button, string secret)
    {
        if (view.SignIn is { Trouble.Length: 0 } step && step.Platform == platform)
        {
            ui.Notice(step.Link.Length == 0 ? "One moment." : step.Code.Length > 0 ? $"Your browser asks whether the app may do this. The code is {step.Code}. Say yes there and come back." : "Your browser asks whether the app may do this. Say yes there and come back.", UiTheme.Accent, Shapes.Info);
            switch (ui.Buttons(("Open the page again", ButtonLook.Normal), ("Cancel", ButtonLook.Quiet)))
            {
                case 0: ui.Host.OpenLink(step.Link); break;
                case 1: desk.StopSignIn(); break;
            }
            return;
        }
        if (view.SignIn is { } failed && failed.Platform == platform) ui.Notice(failed.Trouble, UiTheme.Warn, Shapes.Warning);
        if (button.Length > 0 && ui.Button(button, ButtonLook.Primary)) desk.SignIn(platform);
        if (secret.Length > 0 && ui.Row($"Your login at {platform}", "Kept encrypted on this PC.", 180, out var place) && ButtonIn(ui, place, "Sign out")) desk.Keep(secret, "");
    }

    private static void YouTube(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        using var card = ui.Card();
        var chat = app.Settings.Chat;
        if (Switch(ui, view, ChatPlatform.YouTube, "YouTube", "The live chat of your stream, through a free Google project of your own.", ref chat.YouTube)) app.Save();
        if (!chat.YouTube) return;
        bool hasKey = view.Kept.Contains(YouTubeChat.KeySecret), signedIn = view.Kept.Contains(YouTubeChat.Secret);
        if (ui.TextBox("Channel", ref chat.YouTubeChannel, signedIn ? "Your own" : "@name", "The name of the channel, or the link of one stream.", most: 200)) app.Save();
        if (!hasKey && !signedIn)
        {
            Open(ui, "1. Make a Google project", "Any name will do. YouTube gives every project its own free share per day, so everybody needs his own.", "https://console.cloud.google.com/projectcreate");
            Open(ui, "2. Switch on \"YouTube Data API v3\" for it", "", "https://console.cloud.google.com/apis/library/youtube.googleapis.com");
            Open(ui, "3. Create an API key", "Create credentials, API key. Limit it to the YouTube Data API v3.", "https://console.cloud.google.com/apis/credentials");
        }
        if (!signedIn) Secret(ui, desk, view, YouTubeChat.KeySecret, hasKey ? "API key" : "4. Paste the key here", "Enough for reading.");
        if (hasKey || signedIn) ui.Meter("Free share of today", view.YouTubeUsed / (float)YouTubeBudget.PerDay, $"{100f * view.YouTubeUsed / YouTubeBudget.PerDay:F0} %", UiTheme.Accent);
        if (!chat.Replies || !(hasKey || signedIn)) return;
        if (!signedIn && ui.Filter.Length == 0)
        {
            ui.Divider();
            ui.Paragraph("To answer on YouTube you also have to sign in.", UiTheme.Text);
            Open(ui, "1. Allow yourself to sign in", "Choose Personal: only you can sign in then, and it does not end after a week.", "https://console.cloud.google.com/auth/overview/personal");
            Open(ui, "2. Create a client of the type Desktop app", "Then download its file.", "https://console.cloud.google.com/auth/clients");
            if (ui.Row("3. Choose the file and sign in", "", 180, out var place) && ButtonIn(ui, place, "Choose the file") && ui.Host.PickFile("The file of your Google client", "Google client|*.json") is { } file) desk.SignIn(ChatPlatform.YouTube, file);
        }
        SignIn(ui, desk, view, ChatPlatform.YouTube, signedIn && NeedsYou(view, ChatPlatform.YouTube) ? "Sign in again" : "", signedIn ? YouTubeChat.Secret : "");
    }

    private static void Discord(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        using var card = ui.Card();
        var chat = app.Settings.Chat;
        if (Switch(ui, view, ChatPlatform.Discord, "Discord", "Channels of your own server, for example with your team.", ref chat.Discord)) app.Save();
        if (!chat.Discord) return;
        var hasToken = view.Kept.Contains(DiscordChat.Secret);
        if (!hasToken) Open(ui, "1. Make a bot", "New Application, then Bot: switch on \"Message Content Intent\", press Reset Token and copy the token.", "https://discord.com/developers/applications");
        Secret(ui, desk, view, DiscordChat.Secret, hasToken ? "Token of your bot" : "2. Paste its token here", "Your answers appear under the name of the bot.");
        if (view.DiscordInvitation.Length > 0) Open(ui, "Invite the bot to a server", "You need the right to manage that server.", view.DiscordInvitation, "Invite");
        if (view.DiscordRooms.Count == 0 || ui.Filter.Length > 0) return;
        ui.Divider();
        ui.Paragraph("Which channels do you want to see?", UiTheme.Text);
        using var scroll = ui.Scroll("channels", ui.Take(ui.Px(44 * Math.Min(view.DiscordRooms.Count, ChannelRows))));
        foreach (var room in view.DiscordRooms)
        {
            using var own = ui.Scope(room.Id);
            var read = chat.DiscordChannels.Count == 0 || chat.DiscordChannels.Contains(room.Id);
            if (!ui.Row($"{room.Name}   {room.Group}", "", 60, out var place) || !ui.ToggleAt(new Box(place.Right - ui.Px(42), place.Y, ui.Px(42), place.Height), "read", ref read)) continue;
            // An empty list means all of them, also those that are made later.
            var wanted = view.DiscordRooms.Select(other => other.Id).Where(id => id == room.Id ? read : chat.DiscordChannels.Count == 0 || chat.DiscordChannels.Contains(id)).ToList();
            if (wanted.Count == 0)
            {
                ui.Toast("Keep one channel, or switch Discord off");
                continue;
            }
            chat.DiscordChannels = wanted.Count == view.DiscordRooms.Count ? [] : wanted;
            app.Save();
        }
    }

    // ---- how it behaves ----

    private static void Habits(Ui ui, IAppModel app)
    {
        using var card = ui.Card("While driving");
        var chat = app.Settings.Chat;
        if (app.Overlays.FirstOrDefault(overlay => overlay is ChatOverlay) is { } overlay)
        {
            var shown = app.Settings.Overlay(overlay.Spec).On;
            if (ui.Toggle("Show the chat on the screen", ref shown, "The last messages in an overlay. It keeps still while you brake or turn."))
            {
                app.Settings.EditOverlay(overlay.Spec).On = shown;
                app.Save();
            }
        }
        if (ui.Toggle("Answer from the app", ref chat.Replies, "Nothing is ever sent before you press send. Off = the app only reads.")) app.Save();
        if (ui.Toggle("Read messages aloud", ref chat.ReadAloud, "With a Windows voice, free and only on this PC. On straights you hear questions and gifts, in the pits everything. The engineer always comes first.")) app.Save();
        var words = string.Join(", ", chat.HiddenWords);
        if (!ui.TextBox("Words you never want to see", ref words, "none", "Insults in English, Portuguese and Spanish are hidden already. Put commas between your own.", most: 1000)) return;
        chat.HiddenWords = [.. words.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Distinct()];
        app.Save();
    }

    private static void Heart(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        if (app.Overlays.FirstOrDefault(overlay => overlay is HeartOverlay) is not { } overlay) return;
        using var card = ui.Card();
        var on = app.Settings.Overlay(overlay.Spec).On;
        if (Switch(ui, view, ChatPlatform.Pulsoid, "Heart rate", "Your pulse on the screen, from a watch or a chest strap through the app Pulsoid.", ref on))
        {
            app.Settings.EditOverlay(overlay.Spec).On = on;
            app.Save();
        }
        if (!on) return;
        var signedIn = view.Kept.Contains(Pulsoid.Secret);
        if (view.PulsoidClosed) Secret(ui, desk, view, Pulsoid.Secret, "Token from Pulsoid", "With their paid plan you can make one yourself: pulsoid.net/ui/keys.");
        else SignIn(ui, desk, view, ChatPlatform.Pulsoid, !signedIn ? "Sign in with Pulsoid" : NeedsYou(view, ChatPlatform.Pulsoid) ? "Sign in again" : "", signedIn ? Pulsoid.Secret : "");
    }

    private static void Marks(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        using var card = ui.Card("Marks in your stream", "One press on the mark button, and you find the moment again after the race.");
        var settings = app.Settings;
        if (ui.TextBox("OBS Studio", ref settings.Stream.ObsAddress, "127.0.0.1:4455", "Saves the replay, and makes a chapter when you record as Hybrid MP4. In OBS: Tools, WebSocket Server Settings. Empty = off.", most: 100)) app.Save();
        if (settings.Stream.ObsAddress.Length > 0)
        {
            Secret(ui, desk, view, Obs.Secret, "OBS password", "From the same window in OBS.");
            if (ui.Button("Test OBS")) desk.TestObs();
            if (view.Obs.Length > 0) ui.Paragraph(view.Obs, UiTheme.Text, ui.Small);
            if (ui.Toggle("Mark by itself", ref settings.Recording.MarkObsReplay, "The start, places won and lost, contacts and the finish, at most every 30 seconds.")) app.Save();
        }
        if (!view.TwitchClosed && ui.Toggle("Marker in Twitch", ref settings.Chat.TwitchMarks, "For your past broadcast. Twitch asks for a right of its own.")) app.Save();
        if (settings.Chat.TwitchMarks && view.TwitchNeedsMore && !settings.Chat.Twitch) SignIn(ui, desk, view, ChatPlatform.Twitch, "Sign in with Twitch", "");
    }

    // ---- rows ----

    private static bool ButtonIn(Ui ui, Box place, string text)
    {
        var width = ui.ButtonWidth(text, -1);
        return ui.ButtonAt(new Box(place.Right - width, place.Y + ((place.Height - ui.Px(34)) / 2), width, ui.Px(34)), text);
    }

    private static void Open(Ui ui, string title, string help, string link, string button = "Open")
    {
        using var own = ui.Scope(title);
        if (ui.Row(title, help, 180, out var place) && ButtonIn(ui, place, button)) ui.Host.OpenLink(link);
    }

    /// <summary>A key, a token or a password. What is stored is never shown again.</summary>
    private static void Secret(Ui ui, IChatDesk desk, ChatView view, string secret, string title, string help)
    {
        if (!ui.Row(title, help, 260, out var place)) return;
        var kept = view.Kept.Contains(secret);
        var typed = "";
        var box = new Box(place.X, place.Y + ((place.Height - ui.Px(32)) / 2), place.Width - (kept ? ui.Px(40) : 0), ui.Px(32));
        if (ui.TextBoxAt(box, secret, ref typed, kept ? "Saved. Paste a new one here." : "Paste it here", secret: true, most: 400) && typed.Length > 0) desk.Keep(secret, typed);
        if (kept && ui.IconAt(new Box(place.Right - ui.Px(32), box.Y, ui.Px(32), ui.Px(32)), "forget " + secret, Shapes.Trash)) desk.Keep(secret, "");
    }
}
