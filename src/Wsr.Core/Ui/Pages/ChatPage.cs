using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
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

    /// <summary>His pulse on the screen now, 0 = none.</summary>
    int Beats { get; }

    /// <summary>Looks for heart rate straps, for some seconds. See <see cref="ChatView.Search"/>.</summary>
    void SearchStraps();

    void StopSearch();

    /// <summary>From now on this one is his.</summary>
    void Choose(Strap strap);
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
    /// <summary>Another number = the draft was changed by somebody else than the page: dictated, sent, or too old.</summary>
    public int DraftNumber { get; init; }
    public int LongestDraft { get; init; } = 500;
    /// <summary>What happened to the last answer, or why something does not work.</summary>
    public string Note { get; init; } = "";
    public bool Recording { get; init; }
    public bool Reading { get; init; }
    public bool Silent { get; init; }
    public IReadOnlyDictionary<ChatPlatform, PartStatus> Services { get; init; } = new Dictionary<ChatPlatform, PartStatus>();
    public SignInStep? SignIn { get; init; }
    /// <summary>Names of the secrets that are stored.</summary>
    public IReadOnlySet<string> Kept { get; init; } = new HashSet<string>();
    public IReadOnlyList<ChatRoom> DiscordRooms { get; init; } = [];
    public string DiscordInvitation { get; init; } = "";
    /// <summary>There is no login, it has ended, or it lacks a right that something switched on needs.</summary>
    public bool TwitchNeedsLogin { get; init; }
    /// <summary>This version has no id of its own there: the driver's counts. Closed = he has none either, so nobody can sign in.</summary>
    public bool TwitchWantsId { get; init; }
    public bool TwitchClosed { get; init; }
    /// <summary>The login has ended.</summary>
    public bool YouTubeNeedsLogin { get; init; }
    /// <summary>The search for straps that goes on or has just ended, null = he looks for none.</summary>
    public StrapSearch? Search { get; init; }
    /// <summary>What his strap calls itself, empty = he has chosen none.</summary>
    public string StrapName { get; init; } = "";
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
    private string _draft = "";
    private int _draftNumber = -1;
    private bool _wasOpen, _setsUpAnswers, _otherWay, _noWidget;

    public override string Title => "Chat";
    public override int Icon => Shapes.Chat;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IChatDesk>();
        var view = desk.View;
        ui.PageTitle("Chat", "Read Twitch, YouTube and Discord while you race, and answer with a button and your voice.");
        // Before the first chat is open there is nothing to read and nobody to answer. After that a broken line takes nothing away.
        _wasOpen = view.Messages.Count > 0 || view.Services.Any(service => service.Key != ChatPlatform.Heart && (_wasOpen || service.Value.Health == Health.Good));
        if (_wasOpen) Messages(ui, app, desk, view);
        else if (view.Note.Length > 0) ui.Notice(view.Note, UiTheme.Warn, Shapes.Info);
        // Two of them have a box called "Channel": without names of their own they would be one box.
        using (ui.Scope("Twitch")) Twitch(ui, app, desk, view);
        using (ui.Scope("YouTube")) YouTube(ui, app, desk, view);
        using (ui.Scope("Discord")) Discord(ui, app, desk, view);
        Habits(ui, app);
        Heart(ui, app, desk, view);
        Marks(ui, app, desk, view);
        if (ui.ShowsSecret && ui.Filter.Length == 0) ui.Paragraph(KeyBox.NotInRecordings, UiTheme.Soft, ui.Small);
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
            // Service and age keep their letters in every window: "15 min" cut to "1..." would be another number.
            float service = ui.Px(80), age = ui.Px(66), rest = ui.Width - service - age;
            var clicked = ui.Table("feed", [new("", service), new("Who", rest * 0.23f), new("Message", rest * 0.77f), new("", age, TextAlign.Right)], count, chosen < 0 ? -1 : count - 1 - chosen, (row, column) => Cell(ui, view.Messages[count - 1 - row], column), "Nothing was written yet.");
            // A message that has just come in pushes the others down: the click still means what was there before.
            var seen = ui.Host.Clock - _shownSince < Reaction ? _shownBefore : _shown;
            if (clicked >= 0 && clicked < seen.Count && seen[seen.Count - 1 - clicked] is { Kind: not ChatKind.System } message) desk.Address(ChatTarget.For(message));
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
            // A new draft gets a new box. The old one, with the cursor still in it, would write its own text over what was dictated.
            if (_draftNumber != view.DraftNumber) (_draftNumber, _draft) = (view.DraftNumber, view.Draft);
            using (ui.Scope($"draft {_draftNumber}"))
                if (ui.TextBoxAt(new Box(line.X, line.Y + ui.Px(3), line.Width - send - ui.Px(8), ui.Px(34)), "Your answer", ref _draft, "Write an answer, or record it", most: view.LongestDraft, live: true)) desk.Write(_draft);
            if (ui.ButtonAt(new Box(line.Right - send, line.Y + ui.Px(3), send, ui.Px(34)), "Send", ButtonLook.Primary, enabled: _draft.Length > 0 && target is not null)) Press(ui, app, CommandKind.SendReply);
        }
        List<(CommandKind Kind, string Text)> buttons = [(CommandKind.ReadChat, view.Reading ? "Stop reading" : "Read aloud")];
        if (app.Settings.Chat.Replies) buttons.Insert(0, (CommandKind.RecordReply, view.Recording ? "Stop recording" : "Record an answer"));
        if (app.Settings.Chat.ReadAloud || view.Silent) buttons.Add((CommandKind.SilenceChat, view.Silent ? "End the silence" : "Silence for ten minutes"));
        var pressed = ui.Buttons([.. buttons.Select(button => (button.Text, ButtonLook.Normal))]);
        if (pressed >= 0) Press(ui, app, buttons[pressed].Kind);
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
    /// <param name="more">What changes too often for the state, behind it.</param>
    private static bool Switch(Ui ui, ChatView view, ChatPlatform platform, string title, string whenOff, ref bool on, string more = "")
    {
        var status = on ? view.Services.GetValueOrDefault(platform) : null;
        if (!ui.Row(title, status is null ? whenOff : status.Text + more, 180, out var place)) return false;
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
        if (!chat.Twitch) return;
        if (view.TwitchWantsId)
        {
            if (view.TwitchClosed)
                Open(ui, "1. Register an app of your own at Twitch", "Any name, redirect address http://localhost, category Application Integration, client type Public. It costs nothing; Twitch wants two-factor sign-in for it.", "https://dev.twitch.tv/console/apps/create");
            if (OwnId(ui, view.TwitchClosed ? "2. Paste its client ID here" : "Client ID of your own app", ref chat.TwitchClient)) app.Save();
        }
        if (view.TwitchClosed) return;
        var signedIn = view.Kept.Contains(TwitchAccount.Secret);
        if (signedIn && ui.TextBox("Channel", ref chat.TwitchChannel, "Your own", "Empty: your own.", most: 60)) app.Save();
        // When the login has ended, the first line says so.
        if (signedIn && view.TwitchNeedsLogin && !NeedsYou(view, ChatPlatform.Twitch)) ui.Notice("Twitch has to allow what you have switched on since the last sign-in.", UiTheme.Warn, Shapes.Info);
        SignIn(ui, desk, view, ChatPlatform.Twitch, view.TwitchNeedsLogin, signedIn ? TwitchAccount.Secret : "");
    }

    private static bool NeedsYou(ChatView view, ChatPlatform platform) => view.Services.GetValueOrDefault(platform)?.Health == Health.Attention;

    /// <param name="secret">What "Sign out" forgets, empty = nobody is signed in.</param>
    private static void SignIn(Ui ui, IChatDesk desk, ChatView view, ChatPlatform platform, bool needed, string secret)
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
        if (needed && ui.Button(secret.Length > 0 ? "Sign in again" : $"Sign in with {platform}", ButtonLook.Primary)) desk.SignIn(platform);
        if (secret.Length > 0 && ui.RowButton($"Your login at {platform}", "Kept encrypted on this PC.", "Sign out")) desk.Keep(secret, "");
    }

    private void YouTube(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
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
        if (hasKey || signedIn) ui.Meter("Used of today's free share", view.YouTubeUsed / (float)YouTubeBudget.PerDay, $"{100f * view.YouTubeUsed / YouTubeBudget.PerDay:F0} %", UiTheme.Accent);
        if (!chat.Replies || !(hasKey || signedIn)) return;
        if (!signedIn)
        {
            const string answers = "Answer on YouTube", why = "YouTube wants you to sign in for that, through the same Google project.";
            if (_setsUpAnswers) ui.Value(answers, "", help: why);
            else if (ui.RowButton(answers, why, "Set up")) _setsUpAnswers = true;
            if (_setsUpAnswers)
            {
                Open(ui, "1. Allow yourself to sign in", "Choose Personal: only you can sign in then, and it does not end after a week.", "https://console.cloud.google.com/auth/overview/personal");
                Open(ui, "2. Create a client of the type Desktop app", "Then download its file.", "https://console.cloud.google.com/auth/clients");
                if (ui.RowButton("3. Choose the file and sign in", "", "Choose the file") && ui.Host.PickFile("The file of your Google client", "Google client|*.json") is { } file) desk.SignIn(ChatPlatform.YouTube, file);
            }
        }
        SignIn(ui, desk, view, ChatPlatform.YouTube, view.YouTubeNeedsLogin, signedIn ? YouTubeChat.Secret : "");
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
            var name = $"{room.Name}   {room.Group}";
            if (!ui.Row(name, "", 60, out var place) || !ui.ToggleAt(new Box(place.Right - ui.Px(42), place.Y, ui.Px(42), place.Height), name, ref read)) continue;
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
            var shown = app.Settings.Overlay(overlay.Spec, app.Settings.Layouts.Find(layout => layout.Name == app.Status.Layout), app.Status.Sim).On;
            if (ui.Toggle("Show the chat on the screen", ref shown, "The last messages in an overlay. It comes and goes with the game, and keeps still while you brake or turn."))
            {
                app.Settings.Switch(overlay.Spec, shown);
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

    private void Heart(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        if (app.Overlays.FirstOrDefault(overlay => overlay is HeartOverlay) is not { } overlay) return;
        using var card = ui.Card();
        var on = app.Settings.Overlay(overlay.Spec, null, app.Status.Sim).On;
        if (Switch(ui, view, ChatPlatform.Heart, "Heart rate", "Your pulse on the screen, straight from your strap or watch.", ref on, desk.Beats > 0 ? $" {desk.Beats} beats a minute." : ""))
        {
            app.Settings.Switch(overlay.Spec, on);
            app.Save();
        }
        if (!on)
        {
            if (view.Search is not null) desk.StopSearch();
            return;
        }
        MyStrap(ui, desk, view);
        // With a strap of his own a widget is only noise.
        if (view.StrapName.Length == 0) Widget(ui, desk, view);
    }

    /// <summary>The first and simplest way: one search, one click.</summary>
    private static void MyStrap(Ui ui, IChatDesk desk, ChatView view)
    {
        if (view.StrapName.Length > 0)
        {
            if (ui.Row("My strap", view.StrapName, 200, out var place))
            {
                var width = ui.ButtonWidth("Another one", -1);
                var side = ui.Px(32);
                if (ui.ButtonAt(new Box(place.Right - side - ui.Px(8) - width, place.Y + ((place.Height - side) / 2), width, side), "Another one", enabled: view.Search is not { Running: true })) desk.SearchStraps();
                if (ui.IconAt(new Box(place.Right - side, place.Y + ((place.Height - side) / 2), side, side), "Forget my strap", Shapes.Trash)) desk.Keep(Strap.Secret, "");
            }
        }
        else if (view.Search is null && ui.RowButton("My strap, directly", "Over the Bluetooth of this PC: no account, no phone, nothing to pair.", "Search", ButtonLook.Primary, also: "bluetooth watch")) desk.SearchStraps();
        if (view.Search is not { } search || ui.Filter.Length > 0) return;
        if (search.Running && ui.RowButton("Searching", "Wear the strap: on the table it may be silent.", "Stop")) desk.StopSearch();
        for (var i = 0; i < search.Found.Count; i++)
        {
            var (strap, signal) = search.Found[i];
            using var own = ui.Scope($"strap {i}");
            if (ui.RowButton(strap.Name.Length > 0 ? strap.Name : Strap.Nameless, signal >= -60 ? "Strong signal." : signal >= -78 ? "Good signal." : "Weak signal: come closer, or give Bluetooth an antenna.", "This is mine", ButtonLook.Primary)) desk.Choose(strap);
        }
        if (search.Running) return;
        if (search.Trouble.Length > 0) ui.Notice(search.Trouble, UiTheme.Warn, Shapes.Warning);
        else if (search.Found.Count == 0) ui.Notice($"No strap found. {StrapLine.OneAtATime} An Amazfit shows itself only when \"Heart rate push\" is on in the app Zepp. Wear it, then search again.", UiTheme.Warn, Shapes.Info);
        switch (ui.Buttons(("Search again", ButtonLook.Normal), ("Close", ButtonLook.Quiet)))
        {
            case 0: desk.SearchStraps(); break;
            case 1: desk.StopSearch(); break;
        }
    }

    private void Widget(Ui ui, IChatDesk desk, ChatView view)
    {
        var hasWidget = view.Kept.Contains(Pulsoid.Widget);
        if (!hasWidget && !_otherWay)
        {
            _otherWay = ui.RowButton("Another way", "A widget of Pulsoid, for a strap that your phone holds or that is too far away.", "Show", also: "pulsoid");
            return;
        }
        if (!hasWidget) Open(ui, "1. Copy the address of a widget", "Any widget will do, and the free plan is enough. Press Configure there and copy its URL.", "https://pulsoid.net/ui/configuration");
        Secret(ui, desk, view, Pulsoid.Widget, hasWidget ? "Address of your Pulsoid widget" : "2. Paste it here", hasWidget ? "Kept encrypted on this PC: whoever has it can see your pulse." : "It begins with https://pulsoid.net/widget/view/.", typed =>
        {
            _noWidget = Pulsoid.WidgetIn(typed).Length == 0;
            if (!_noWidget) desk.Keep(Pulsoid.Widget, typed);
        });
        if (_noWidget) ui.Notice("That was no address of a Pulsoid widget. Please copy it once more.", UiTheme.Warn, Shapes.Warning);
    }

    private static void Marks(Ui ui, IAppModel app, IChatDesk desk, ChatView view)
    {
        using var card = ui.Card("Marks in your stream", "One press on the mark button, and you find the moment again after the race.");
        var settings = app.Settings;
        // Whoever looks here for his replays needs no other program for them.
        if (ui.RowButton("A film of the moment", "This app keeps the last seconds itself, and a button saves them. No other program is needed.", "Show", also: "clip replay")) ui.GoTo = "Stream and phone";
        var obs = settings.Stream.ObsAddress.Length > 0;
        if (ui.Toggle("OBS Studio", ref obs, "Saves the replay, and makes a chapter when you record as Hybrid MP4."))
        {
            settings.Stream.ObsAddress = obs ? Obs.UsualAddress : "";
            app.Save();
        }
        if (obs)
        {
            if (ui.TextBox("OBS address", ref settings.Stream.ObsAddress, "", "In OBS under Tools, WebSocket Server Settings. Switch the server on there.", most: 100)) app.Save();
            Secret(ui, desk, view, Obs.Secret, "OBS password", "From the same window in OBS.");
            if (ui.Button("Test OBS")) desk.TestObs();
            if (view.Obs.Length > 0) ui.Paragraph(view.Obs, UiTheme.Text, ui.Small);
            if (ui.Toggle("Mark by itself", ref settings.Recording.MarkObsReplay, "The start, places won and lost, contacts and the finish, at most every 30 seconds.")) app.Save();
        }
        if (!view.TwitchClosed && ui.Toggle("Marker in Twitch", ref settings.Chat.TwitchMarks, "For your past broadcast. Twitch asks for a right of its own.")) app.Save();
        // With the chat on, the sign-in stands there.
        if (settings.Chat is { TwitchMarks: true, Twitch: false } && !view.TwitchClosed && view.TwitchNeedsLogin) SignIn(ui, desk, view, ChatPlatform.Twitch, needed: true, "");
    }

    // ---- rows ----

    private static void Open(Ui ui, string title, string help, string link, string button = "Open")
    {
        if (ui.RowButton(title, help, button)) ui.Host.OpenLink(link);
    }

    /// <summary>The id of an app is public, so it stays readable.</summary>
    private static bool OwnId(Ui ui, string title, ref string id)
    {
        if (!ui.TextBox(title, ref id, "Paste it here", most: 100)) return false;
        id = string.Concat(id.Where(letter => char.IsAsciiLetterOrDigit(letter) || letter == '-'));
        return true;
    }

    /// <summary>A key, a token or a password. What is stored is never shown again.</summary>
    /// <param name="keep">Gets what was typed, when it has to be looked at first.</param>
    private static void Secret(Ui ui, IChatDesk desk, ChatView view, string secret, string title, string help, Action<string>? keep = null)
    {
        if (!ui.Row(title, help, 260, out var place)) return;
        var kept = view.Kept.Contains(secret);
        var typed = "";
        var box = new Box(place.X, place.Y + ((place.Height - ui.Px(32)) / 2), place.Width - (kept ? ui.Px(40) : 0), ui.Px(32));
        if (ui.TextBoxAt(box, title, ref typed, kept ? "Saved. Paste a new one here." : "Paste it here", secret: true, most: 400) && typed.Length > 0) (keep ?? (text => desk.Keep(secret, text)))(typed);
        if (kept && ui.IconAt(new Box(place.Right - ui.Px(32), box.Y, ui.Px(32), ui.Px(32)), "Forget: " + title, Shapes.Trash)) desk.Keep(secret, "");
    }
}
