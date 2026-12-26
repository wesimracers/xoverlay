using System.Security.Cryptography;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Who works for the driver with the present choices and keys, by name.</summary>
/// <param name="Missing">What keeps a part from working and what to do about it. Empty = everybody is there.</param>
public sealed record Crew(string Voice, string Ears, string Quick, string Deep, string Missing)
{
    public BrainNow Brain { get; init; } = new();
}

public enum TalkPhase : byte { Silent, Listening, Thinking, Speaking }

/// <summary>The last talk with him over the talk button, also without a game.</summary>
/// <param name="Heard">What was understood of the driver. Empty = nothing.</param>
/// <param name="Answer">What came back.</param>
/// <param name="Trouble">What keeps him from hearing and what to do about it. Empty = nothing.</param>
public sealed record TalkNow(TalkPhase Phase = TalkPhase.Silent, string Heard = "", string Answer = "", string Trouble = "");

/// <summary>What the page needs from the engineer. The app implements it; everything answers at once from what is known already.</summary>
public interface IEngineerDesk
{
    Crew Crew { get; }

    TalkNow Talk { get; }

    /// <summary>The models of a company, the best start first. Until the company was asked it is those the app knows.</summary>
    /// <param name="quick">For answers while he drives: the quick ones first.</param>
    IReadOnlyList<BrainModel> Models(string service, bool quick);

    /// <summary>Why the driver may not hear him, and what to do: Windows has no voice, no speaker, turned down. Empty = nothing that we know of.</summary>
    string Mute { get; }

    /// <summary>How loud it is at the microphone, 0..1. 0 as long as nobody holds the talk button.</summary>
    float Loudness { get; }

    /// <summary>Name of the microphone that is used. Empty = there is none, null = Windows has not answered yet.</summary>
    string? Microphone { get; }

    /// <summary>Voices of the service that speaks now, in the driver's language.</summary>
    IReadOnlyList<(string Id, string Title)> Voices { get; }

    IReadOnlyList<(string Id, string Title)> Microphones { get; }

    /// <summary>What speaks against the one in use, also when it is the choice of Windows. Empty = nothing.</summary>
    string MicrophoneNote { get; }

    IReadOnlyList<(string Id, string Title)> Speakers { get; }

    /// <summary>US dollars.</summary>
    (decimal Session, decimal Month) Spent { get; }

    /// <summary>Asks the service whether it takes the key, with a call that costs nothing. The answer comes with <see cref="KeyNote"/>.</summary>
    void TryKey(string service);

    /// <summary>What the service said about the key and what to do. Empty = nobody has asked yet.</summary>
    string KeyNote(string service);

    /// <summary>Says one sentence with the chosen voice.</summary>
    void SayHello();
}

/// <summary>Signing in with the driver's ChatGPT plan instead of a key.</summary>
public interface IPlanSignIn
{
    bool SignedIn { get; }

    /// <summary>Waiting for the browser, or what went wrong and what to do. Empty = nothing to say.</summary>
    string Note { get; }

    /// <summary>Opens the browser and returns at once.</summary>
    void Begin();

    void SignOut();
}

/// <summary>
/// The talking engineer: one key, how it talks, what it may tell the AI service, what it costs. A driver who has pasted one
/// key needs nothing else here.
/// </summary>
public sealed class EngineerPage : Page
{
    /// <summary>Goes up when the text of the warning changes, so that everybody reads the new one once.</summary>
    public const int WarningVersion = 1;

    private static readonly (string, string)[] Languages =
        [("en", "English"), ("pt-BR", "Portugu\u00EAs (Brasil)"), ("pt-PT", "Portugu\u00EAs (Portugal)"), ("es-ES", "Espa\u00F1ol (Espa\u00F1a)"), ("es-419", "Espa\u00F1ol (Latinoam\u00E9rica)")];

    private static readonly (float, string)[] SessionLimits = [(0, "No limit"), (0.5f, "$0.50"), (1, "$1"), (2, "$2"), (5, "$5"), (10, "$10")];
    private static readonly (float, string)[] MonthLimits = [(0, "No limit"), (5, "$5"), (10, "$10"), (20, "$20"), (50, "$50"), (100, "$100")];

    private readonly KeyBox _keyBox = new();
    private readonly TalkCard _talk = new();
    /// <summary>The service whose key goes with one more click.</summary>
    private string _removing = "";
    /// <summary>What he is writing down for him.</summary>
    private string _note = "";

    public override string Title => "Engineer";
    public override string Family => "Engineer";
    public override int Icon => Shapes.Microphone;
    public override double RefreshEvery => _talk.RefreshEvery;
    public override IReadOnlyList<(string What, string Words)> Topics => [(TalkCard.Title, "talk button push speak microphone free ears speech recognition listen hear understand offline without internet key")];

    public override void Draw(Ui ui, IAppModel app)
    {
        var engineer = app.Settings.Engineer;
        const string whenOff = "Off: no microphone, no connection, no cost.";
        var changed = ui.PageSwitch("Engineer", "Engineer", ref engineer.On, whenOff);
        ui.Space();
        if (!engineer.On) ui.Paragraph(whenOff, UiTheme.Soft);
        if (engineer.On)
        {
            // One step after the other: the note first, he says nothing before it is read.
            var mayTalk = !DrawsWarning(ui, engineer);
            changed |= mayTalk ? _talk.Draw(ui, app) : DrawWarning(ui, engineer);
            changed |= DrawKeys(ui, app, engineer);
            if (HasBrain(app)) DrawNotes(ui, app.Service<DriverBook>());
            changed |= DrawManner(ui, app, engineer);
            changed |= DrawCost(ui, app, engineer);
            using (ui.Card())
                if (ui.More("Who does what, headphones")) changed |= DrawCrew(ui, app, engineer);
        }
        if (changed) app.Save(ui.SameStep);
    }

    private static bool DrawsWarning(Ui ui, EngineerSettings engineer) => engineer.WarningAccepted < WarningVersion && ui.Filter.Length == 0;

    private static bool DrawWarning(Ui ui, EngineerSettings engineer)
    {
        using var card = ui.Card("Before you race with him");
        ui.Paragraph(WarningText);
        ui.Space(6);
        if (!ui.Button("I understand", ButtonLook.Primary)) return false;
        engineer.WarningAccepted = WarningVersion;
        return true;
    }

    public const string WarningText = "With a key the engineer is an AI, and his voice may be one too. He reads, calculates and talks. He never drives and never touches the controls of your car. iRacing's pit menu and the settings of this program he changes only on your word. iRacing's terms of 22 October 2026 name AI "
        + "among the software that nobody may use to cheat or to change the game. iRacing has not said what it thinks of a talking engineer. Using him in official races is your own decision.";

    internal const string FirstKey = "Give him a brain",
        WithoutKey = "Without a key he tells you what matters with a Windows voice, free and without internet. To hear you he needs his free ears, a download on the page Engineer, or a key for ChatGPT, Gemini or Grok.";
    private const string WithKey = "Without a key he tells you what matters, and with his free ears he answers the usual questions. With a key you can ask him anything.";

    internal const string Names = "Tell him the names of drivers";

    /// <summary>The honest line stands beside the key: without one nothing is sent.</summary>
    internal static bool DrawNames(Ui ui, EngineerSettings engineer) => ui.Toggle(Names, ref engineer.SendNames,
        "iRacing asks not to show or publish names of its members without their consent. Whether this counts is not clear. Car numbers are the safe choice, and the engineer works just as well.");

    // ---- keys ----

    private bool DrawKeys(Ui ui, IAppModel app, EngineerSettings engineer)
    {
        var secrets = app.Service<ISecretStore>();
        var plan = app.Service<IPlanSignIn>();
        var known = AiService.All.Where(service => secrets.Has(service.Id)).ToArray();
        var first = known.Length == 0 && !plan.SignedIn;
        using var card = ui.Card(first ? FirstKey : "His brain", first ? WithKey : "");
        if (!first && app.Service<IEngineerDesk>().Crew.Missing is { Length: > 0 } missing) ui.Notice(missing, UiTheme.Warn, Shapes.Info);
        foreach (var service in known)
        {
            if (!ui.Row(service.Name, WhatItDoes(app, service), 90, out var place)) continue;
            place = place.Inset(0, (place.Height - ui.Px(32)) / 2);
            if (_removing != service.Id)
            {
                if (ui.IconAt(Box.FromEdges(place.Right - ui.Px(32), place.Y, place.Right, place.Bottom), $"Remove the key of {service.Name}", Shapes.Trash)) _removing = service.Id;
            }
            else if (ui.ButtonAt(place, "Remove", ButtonLook.Danger) && !ui.Doubled)
            {
                KeyBox.Store(ui, secrets, service, null);
                _removing = "";
            }
            else if (ui.Happened.Kind == UiEventKind.Down && !place.Contains(ui.Pointer.X, ui.Pointer.Y)) _removing = "";
        }
        if (plan.SignedIn && ui.Row("Using ChatGPT plan", plan.Note.Length > 0 ? plan.Note : "For thinking only. He hears you with his free ears or a key, and speaks with Windows or a key.", 220, out var end))
        {
            var manage = ui.LinkAt(end.X, end.Y, end.Height, "Manage usage", out var open);
            if (open) ui.Host.OpenLink("https://chatgpt.com/settings/usage");
            if (ui.ButtonAt(Box.FromEdges(end.X + manage + ui.Px(16), end.Y, end.Right, end.Bottom).Inset(0, (end.Height - ui.Px(32)) / 2), "Sign out")) plan.SignOut();
        }
        var changed = !first && DrawBrain(ui, app, engineer);
        changed |= !first && DrawNames(ui, engineer);
        if (!ui.Matches("Add an API key", "ChatGPT Claude Gemini Grok sign in") || (!first && !ui.More("Add another key"))) return changed;
        _keyBox.Draw(ui, app);
        ui.Paragraph(KeyBox.NotInRecordings, UiTheme.Soft, ui.Small);
        if (plan.SignedIn) return changed;
        ui.Space(6);
        const string button = "Sign in with ChatGPT";
        var width = ui.ButtonWidth(button, -1);
        var beside = ui.Width - width - ui.Px(14);
        var about = plan.Note.Length > 0 ? plan.Note : "Instead of a key: uses the ChatGPT plan you already pay, for thinking only. The plans of Claude, Gemini and Grok are not open for apps like this one.";
        var lines = ui.CountLines(about, ui.Small, beside);
        var line = ui.Take(Math.Max(ui.Px(36), lines * ui.Px(18)));
        if (ui.ButtonAt(line with { Width = width, Height = ui.Px(34) }, button)) plan.Begin();
        using (ui.Column(new Box(line.Right - beside, line.Y + Math.Max(0, (ui.Px(34) - (lines * ui.Px(18))) / 2), beside, line.Height))) ui.Paragraph(about, UiTheme.Soft, ui.Small);
        return changed;
    }

    private static bool DrawBrain(Ui ui, IAppModel app, EngineerSettings engineer)
    {
        var now = app.Service<IEngineerDesk>().Crew.Brain;
        var changed = BrainPicker.Draw(ui, app, "Who thinks", "", engineer.DeepBrain, now);
        BrainPicker.DrawMeasured(ui, now);
        var other = engineer.HasAnother(now.Service);
        if (ui.Toggle("Another AI while I drive", ref other, "For a quicker one. Off: the same AI answers you everywhere."))
        {
            var service = now.Service.Length > 0 ? now.Service : AiService.All.FirstOrDefault(service => app.Service<ISecretStore>().Has(service.Id))?.Id ?? "openai-plan";
            engineer.QuickBrain = other ? BrainPicker.ForTheCar(app, service) : new BrainChoice();
            changed = true;
        }
        return other ? changed | BrainPicker.Draw(ui, app, "Who answers while you drive", "", engineer.QuickBrain, now, quick: true) : changed;
    }

    private static bool HasBrain(IAppModel app) => app.Service<IPlanSignIn>().SignedIn || AiService.All.Any(service => app.Service<ISecretStore>().Has(service.Id));

    internal const string NotesTitle = "What he shall always know";

    /// <summary>What is known about cars stands in his handbook. What only the driver can tell him stands here, or he hears it: "remember that ...".</summary>
    private void DrawNotes(Ui ui, DriverBook book)
    {
        using var card = ui.Card(NotesTitle, "He has a handbook about setups, driving and races, and a sheet of the car you are in. What only you can tell him you write down here, or you say to him \"Remember that I brake with the left foot\". It goes to the AI with every question.");
        if (book.Problem is { Length: > 0 } problem) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
        if (book.Waiting is { Count: > 0 } waiting && ui.Filter.Length == 0)
        {
            ui.Notice("This came with your backup. Somebody could have changed it there, so he does not know it yet. Shall he?", UiTheme.Warn, Shapes.Warning);
            foreach (var line in waiting) ui.Paragraph(line);
            var answer = ui.Buttons(("Yes, he shall know it", ButtonLook.Primary), ("Leave it out", ButtonLook.Normal));
            if (answer >= 0 && !ui.Doubled && Tell(book.Answer(answer == 0))) ui.Changed();
            ui.Space(6);
        }
        foreach (var line in book.Lines)
            if (ui.RowRemove(line, "")) Tell(book.Write("", line));
        const string add = "Write it down";
        if (ui.Matches(add, "notes remember handbook"))
        {
            var (line, width) = (ui.Take(ui.Px(40)), ui.ButtonWidth(add, -1));
            const string box = "One thing more";
            bool isEntered;
            // Every line gets a box of its own: the old one would write its text back when it is left.
            using (ui.Scope($"line {book.Lines.Count}"))
            {
                isEntered = ui.Focused == ui.Id(box) && ui.Happened is { Kind: UiEventKind.Key, Key: UiKey.Enter };
                ui.TextBoxAt(new Box(line.X, line.Y + ui.Px(3), line.Width - width - ui.Px(8), ui.Px(34)), box, ref _note, "For example: I like a calm rear", most: DriverBook.LongestLine, live: true);
            }
            var hasWords = _note.AsSpan().Trim().Length > 0;
            if ((ui.ButtonAt(new Box(line.Right - width, line.Y + ui.Px(3), width, ui.Px(34)), add, enabled: hasWords) || (isEntered && hasWords)) && Tell(book.Write(_note)))
            {
                _note = "";
                ui.Changed();
            }
        }
        if (!ui.Link("Open the file")) return;
        try
        {
            ui.Host.OpenFile(book.Prepare());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Tell("The file could not be made. Is the disk full?");
        }

        bool Tell(string trouble)
        {
            if (trouble.Length > 0) ui.Toast(trouble);
            return trouble.Length == 0;
        }
    }

    /// <summary>
    /// What a key is good for, with what it is not good for: a brain alone is deaf and mute, and whoever has just pasted his first key would wait for an
    /// answer that never comes.
    /// </summary>
    internal static string WhatItDoes(IAppModel app, AiService service)
    {
        var desk = app.Service<IEngineerDesk>();
        var (note, crew) = (desk.KeyNote(service.Id), desk.Crew);
        var saved = note.Length > 0 ? note : "Key saved.";
        if (service.Listens) return $"{service.Does}. {saved} {service.Note}".TrimEnd();
        var hears = !EarsCard.Hears(app) ? "To hear you he needs his free ears or a key for ChatGPT, Gemini or Grok." : crew.Ears.Length == 0 || crew.Ears == EarsCard.Name ? "His free ears hear you." : $"{crew.Ears} hears you.";
        var speaks = crew.Voice.Length == 0 ? "" : crew.Voice.StartsWith("Windows", StringComparison.Ordinal) ? " He speaks with the voice of Windows." : $" He speaks with the voice of {crew.Voice}.";
        return $"{saved} He thinks with it, but it cannot hear you and it cannot speak. {hears}{speaks}";
    }

    // ---- how he talks ----

    /// <summary>Who speaks, and what that costs. It starts with the voice of Windows, so whoever has a better one hears of it right here.</summary>
    internal static bool DrawVoice(Ui ui, IAppModel app, EngineerSettings engineer)
    {
        var secrets = app.Service<ISecretStore>();
        var better = engineer.Voice.Provider == "windows" ? AiService.All.FirstOrDefault(service => service.Id != "anthropic" && secrets.Has(service.Id)) : null;
        if (!ui.Choice("Voice", ref engineer.Voice.Provider, [.. Offers(app, automatic: false), ("none", "None, only text")], better is null ? VoiceCost(engineer) : $"Free and without internet. With your key you can also choose {better.Name}. {VoiceOf(better.Id)}")) return false;
        // Another company does not know them.
        (engineer.Voice.Model, engineer.VoiceName) = ("", "");
        return true;
    }

    private static bool DrawManner(Ui ui, IAppModel app, EngineerSettings engineer)
    {
        using var card = ui.Card("How he talks");
        var changed = DrawVoice(ui, app, engineer);
        changed |= ui.Choice("Language", ref engineer.Language, Languages);
        changed |= ui.Toggle("Answer in the language I speak", ref engineer.FollowsLanguage, "Speak English, Portuguese or Spanish to him, and he goes on in it.");
        if (engineer.Voice.Provider == "windows") VoicesCard.Draw(ui, app);
        changed |= ui.Segments("Character", ref engineer.Character, [(Character.CalmPro, "Calm pro"), (Character.Motivator, "Motivator"), (Character.ToughCoach, "Tough coach")],
            engineer.Character switch { Character.Motivator => "Friendly, sees the good side first.", Character.ToughCoach => "Direct: what you lost, and where.", _ => "Short, quiet and exact." });
        changed |= ui.Segments("How much", ref engineer.TalkLevel, [(TalkLevel.Quiet, "Quiet"), (TalkLevel.Normal, "Normal"), (TalkLevel.Talkative, "Talkative")],
            engineer.TalkLevel switch { TalkLevel.Quiet => "Only what is important, and a word after your best laps.", TalkLevel.Talkative => "All he has: in a race also the time of every lap, and more often how far the others are.", _ => "Practice: every lap one place to find time. Race: about two calls a lap, less when nothing happens." });
        changed |= ui.Segments("When", ref engineer.SpeakPlace, [(SpeakPlace.AfterCorner, "After corners"), (SpeakPlace.Straights, "On straights"), (SpeakPlace.Anywhere, "Any time")],
            engineer.SpeakPlace switch { SpeakPlace.Straights => "Only where the whole sentence fits.", SpeakPlace.Anywhere => "Also while you brake and turn.", _ => "Never over braking." });
        if (engineer.SpeakPlace == SpeakPlace.AfterCorner) changed |= ui.Slider("Wait after the corner", ref engineer.SpeakDelay, 0, 3, 0.1f, "s", WaitInWords(engineer.SpeakDelay));
        foreach (var kind in engineer.SilentKinds.ToArray())
        {
            var words = string.Concat(kind.Select(letter => letter == '-' ? " " : char.IsUpper(letter) ? $" {char.ToLowerInvariant(letter)}" : $"{letter}")).Trim();
            if (ui.RowButton($"Silent about {words}", "You switched it off while driving.", "Talk again")) changed |= engineer.SilentKinds.Remove(kind);
        }
        var volume = (int)MathF.Round(engineer.Volume * 100);
        if (ui.Slider("Volume", ref volume, 0, 100, "%"))
        {
            engineer.Volume = volume / 100f;
            changed = true;
        }
        if (ui.Button("Let me hear him", icon: Shapes.Play)) app.Service<IEngineerDesk>().SayHello();
        return changed;
    }

    /// <summary>Measured on seven laps at Hockenheim and Portimao: how long a call waits for a free place on the track.</summary>
    private static string WaitInWords(float delay) => delay switch
    {
        <= 0.7f => "A short call then finds its place within about 12 seconds.",
        <= 1.2f => "A short call waits about 22 seconds for its place, a long one 45.",
        _ => "The longer the wait, the fewer calls fit before you brake again.",
    };

    private static string VoiceCost(EngineerSettings engineer) => engineer.Voice.Provider switch
    {
        "openai" when engineer.StayConnected => "The most natural voice. About $2.25 for a 45-minute race.",
        "openai" or "google" or "xai" => VoiceOf(engineer.Voice.Provider),
        "none" => "Only text on the screen.",
        _ => "Free and without internet.",
    };

    private static string VoiceOf(string service) => service == "openai" ? "The most natural voice. About 30 cents for a 45-minute race with 15 talks." : "Says every number exactly. About 5 cents for a 45-minute race with 15 talks.";

    private static List<(string, string)> Offers(IAppModel app, bool automatic, string now = "")
    {
        var secrets = app.Service<ISecretStore>();
        List<(string, string)> offers = automatic ? [("", now.Length > 0 ? $"Automatic: {now}" : "Automatic")] : [("windows", "Windows voice")];
        foreach (var service in AiService.All)
            if (service.Listens) offers.Add((service.Id, secrets.Has(service.Id) ? service.Name : $"{service.Name} (needs a key)"));
        return offers;
    }

    // ---- money ----

    private static bool DrawCost(Ui ui, IAppModel app, EngineerSettings engineer)
    {
        var (session, month) = app.Service<IEngineerDesk>().Spent;
        using var card = ui.Card("Cost", "You pay the AI company directly, nothing to us.");
        var changed = ui.Choice("Limit for one session", ref engineer.SessionLimit, Ui.OrNow(SessionLimits, engineer.SessionLimit, "$0.##"), $"This session: ${session:F2}");
        changed |= ui.Choice("Limit for one month", ref engineer.MonthlyLimit, Ui.OrNow(MonthLimits, engineer.MonthlyLimit, "$0.##"), $"This month: ${month:F2}. At the limit he goes on with fixed sentences and the Windows voice.");
        if (ui.Filter.Length == 0 && ui.More("What it costs"))
            ui.Document("- An answer with Sonnet at medium effort: 1 to 1.5 cents, and once in an hour about 6 more for all that he knows about setups and driving. An evening of three hours with 60 questions is about a dollar. More effort and larger models cost more.\n- Windows voice: free.\n- Voice of Gemini or Grok: about 5 cents for a 45-minute race with 15 talks.\n"
                + "- Live voice of ChatGPT: about 30 cents for the same race, about $2.25 when it stays connected all the time.\n- Once for every voice you choose: the sentences that cannot wait, like \"Box this lap\". About 3 cents with Gemini or Grok, 12 with ChatGPT.\n- With a ChatGPT plan thinking costs nothing extra.\nPrices of December 2026. The amounts above are counted by this app; the bill of the company is what counts.");
        return changed;
    }

    // ---- who does what ----

    private static bool DrawCrew(Ui ui, IAppModel app, EngineerSettings engineer)
    {
        var desk = app.Service<IEngineerDesk>();
        var crew = desk.Crew;
        var ears = Offers(app, automatic: true, crew.Ears);
        ears.Insert(1, ("pc", EarsCard.AreHere(app) ? EarsCard.Name : $"{EarsCard.Name} (needs the free ears)"));
        var changed = Role(ui, "Listens", "Only while you hold the talk button.", engineer.Ears, ears);
        changed |= ui.Choice("Voice name", ref engineer.VoiceName, [("", "Recommended"), .. desk.Voices], "Voices of the service that talks now.");
        if (engineer.Voice.Provider is "openai" or "google" or "xai") changed |= ui.TextBox("Model of the voice", ref engineer.Voice.Model, "Recommended");
        changed |= ui.Choice("Headphones or speakers", ref engineer.Speaker, [("", "As in Windows"), .. desk.Speakers]);
        changed |= ui.Toggle("Radio sound", ref engineer.RadioSound, "Like the radio in a real car.");
        changed |= ui.Toggle("Leave flags to Le Mans Ultimate", ref engineer.LeaveFlagsToGame, "Its race director reads out flags and penalties already.");
        changed |= ui.Toggle("Stay connected", ref engineer.StayConnected, "Answers come sooner. The live voice of ChatGPT then costs $3 an hour, silence included.");
        return changed;
    }

    private static bool Role(Ui ui, string title, string help, ProviderChoice choice, List<(string, string)> offers)
    {
        var changed = ui.Choice(title, ref choice.Provider, offers, help);
        if (changed) choice.Model = "";
        if (choice.Provider is "" or "pc") return changed;
        using (ui.Scope(title)) return changed | ui.TextBox("Model that listens", ref choice.Model, "Recommended");
    }
}

/// <summary>One of the AI companies a driver can have a key of.</summary>
/// <param name="Id">As in the settings, and the name under which its key is stored.</param>
/// <param name="KeyStarts">How its keys begin.</param>
/// <param name="Note">What the driver must know when he uses its key.</param>
internal sealed record AiService(string Id, string Name, string Does, string KeyPage, string[] KeyStarts, string Note = "")
{
    /// <summary>Whoever can hear can also speak.</summary>
    public bool Listens => Id != "anthropic";

    public static readonly AiService[] All =
    [
        new("openai", "ChatGPT", "Thinks, talks and listens", "https://platform.openai.com/settings/organization/api-keys", ["sk-"]),
        new("anthropic", "Claude", "Thinks", "https://platform.claude.com/settings/keys", ["sk-ant-"]),
        // Since May 2026 all new keys begin with "AQ.".
        new("google", "Gemini", "Thinks, talks and listens", "https://aistudio.google.com/api-keys", ["AIza", "AQ."],
            "Only from 18 years on, and in the EU, the UK and Switzerland only with a paid key. With a free one people at Google may read along, and it ends after a few questions a day."),
        new("xai", "Grok", "Thinks, talks and listens", "https://console.x.ai/team/default/api-keys", ["xai-"]),
    ];

    /// <summary>Whose key this looks like, null when it could be anybody's. Keys of Claude begin like those of ChatGPT and go on, so the last one that fits is meant.</summary>
    public static AiService? OwnerOf(string key) => All.LastOrDefault(service => service.KeyStarts.Any(start => key.StartsWith(start, StringComparison.Ordinal)));
}

/// <summary>One box for the keys of all companies: it finds out whose key was pasted and stores it. The key is never shown again.</summary>
internal sealed class KeyBox
{
    /// <summary>Whoever streams his screen would look for the reason: the window is hidden from others as long as <see cref="Ui.ShowsSecret"/>.</summary>
    public const string NotInRecordings = "As long as a box for a key is open here, recordings and streams do not show this window.";

    /// <summary>A key that could be anybody's. Only here until the driver says whose it is.</summary>
    private string _strange = "";

    /// <summary>A key is not stored yet, because only the driver knows whose it is.</summary>
    public bool Waits => _strange.Length > 0;

    public void Draw(Ui ui, IAppModel app)
    {
        if (Waits)
        {
            ui.Paragraph("Whose key is this?");
            ui.Space(4);
            var answer = ui.Buttons([.. AiService.All.Select(service => (service.Name, ButtonLook.Normal)), ("Forget it", ButtonLook.Quiet)]);
            if (answer < 0) return;
            if (answer < AiService.All.Length) Keep(ui, app, AiService.All[answer], _strange);
            _strange = "";
            return;
        }
        var key = "";
        if (ui.TextBoxAt(ui.Take(ui.Px(36)), "Key", ref key, "Paste a key here. That is all it needs.", secret: true, most: 400))
        {
            key = key.Trim().Trim('"', '\'');
            if (!Ui.LooksLikeKey(key)) ui.Toast("That does not look like a key. Copy it again, all of it.");
            else if (AiService.OwnerOf(key) is { } owner) Keep(ui, app, owner, key);
            else _strange = key;
        }
        var line = ui.Take(ui.Px(36));
        const string before = "Get a key:";
        ui.List.Text(line, before, ui.Body, UiTheme.Soft);
        var x = line.X + (int)ui.Body.Measure(before) + ui.Px(12);
        foreach (var service in AiService.All)
        {
            x += ui.LinkAt(x, line.Y, line.Height, service.Name, out var clicked) + ui.Px(18);
            if (clicked) ui.Host.OpenLink(service.KeyPage);
        }
    }

    private static void Keep(Ui ui, IAppModel app, AiService service, string key)
    {
        Store(ui, app.Service<ISecretStore>(), service, key);
        app.Service<IEngineerDesk>().TryKey(service.Id);
    }

    /// <param name="key">Null forgets it.</param>
    public static void Store(Ui ui, ISecretStore secrets, AiService service, string? key)
    {
        try
        {
            secrets.Write(service.Id, key);
            ui.Toast($"Key of {service.Name} {(key is null ? "removed." : service.Listens ? "saved." : "saved. He thinks with it, but it cannot hear you.")}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Error("saving a key", error);
            ui.Toast("Windows could not save this. It counts until you close the app. Is the drive full?");
        }
    }
}
