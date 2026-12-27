using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <param name="Id">The account's own number (SID): names can change.</param>
public sealed record WindowsUser(string Id, string Name);

/// <param name="With">Ids of the others who use the same settings and laps. Empty = only mine.</param>
/// <param name="Logins">They also use the same keys.</param>
/// <param name="SignIns">And the same sign-ins. Everybody switches that on for himself.</param>
// public sealed record Sharing(IReadOnlyList<string> With, bool Logins)  // 261227-163136 CLA
public sealed record Sharing(IReadOnlyList<string> With, bool Logins, bool SignIns = false)  // 261227-163136 CLA
{
    public static readonly Sharing Nobody = new([], false);
}

/// <summary>Settings, laps and AI keys alone or together with other Windows users. The app implements it.</summary>
public interface IDataHome
{
    /// <summary>Other people with an account on this PC. Empty = nobody to share with, so nobody is asked.</summary>
    IReadOnlyList<WindowsUser> OtherUsers { get; }

    Sharing Now { get; }

    /// <summary>Does it. Returns in plain words what the driver must know or do next, empty when there is nothing.</summary>
    string Change(Sharing wish);

    /// <summary>Those who use a shared setup on this PC already and let this user in. Empty = nobody, or he uses it himself.</summary>
    IReadOnlyList<WindowsUser> SharedBy { get; }

    /// <summary>Something was decided that begins with the next start.</summary>
    bool WaitsForStart { get; }

    /// <summary>What the others type in once to use the same keys, empty while they are not shared.</summary>
    string Code { get; }

    /// <summary>Somebody shares his keys with this user, who has not typed in the present code yet.</summary>
    bool WantsCode { get; }

    /// <summary>False when the code does not open them.</summary>
    bool Enter(string code);
}

/// <summary>Start, debug, sharing with other Windows users, limits, recording, about.</summary>
public sealed class GeneralPage : Page
{
    private static readonly (float, string)[] Processor = [(1, "1 %"), (2, "2 %"), (5, "5 %"), (10, "10 %"), (20, "20 %")];
    private static readonly (int, string)[] Memory = [(256, "256 MB"), (512, "512 MB"), (1024, "1 GB"), (2048, "2 GB"), (4096, "4 GB"), (8192, "8 GB")];
    private static readonly (int, string)[] Disk = [(500, "500 MB"), (1000, "1 GB"), (2000, "2 GB"), (5000, "5 GB"), (10000, "10 GB"), (50000, "50 GB")];
    internal const string StartTitle = "Start with Windows", StartHelp = "It sleeps beside the Windows clock until a game runs, and makes your backup when the PC shuts down.";
    internal const string ShareKeys = "Share your keys too",
        // WhichKeys = "Of the AI services, YouTube and Discord. They then use your AI credit too. Sign-ins, as at Twitch, renew themselves and stay your own.";  // 261227-163136 CLA
        WhichKeys = "Of the AI services, YouTube and Discord. They then use your AI credit too.",  // 261227-163136 CLA
        ShareSignIns = "Share your sign-ins too", WhichSignIns = "ChatGPT, Twitch, YouTube, Pulsoid and the backup in Google Drive. For somebody with two Windows accounts: the other one can then write in your name.";
    private readonly DebugCard _debug = new();
    private readonly FoldersCard _folders = new();
    private string _sharingNote = "";
    private string? _licences;

    public override string Title => "General";
    public override int Icon => Shapes.Gear;
    public override bool StartsGroup => true;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var settings = app.Settings;
        ui.PageTitle("General");
        var changed = false;
        var desk = app.Service<IHelpDesk>();
        if (desk.StartsWithWindows is { } starts)
            using (ui.Card())
                // if (ui.Toggle("Start with Windows", ref starts, "It sleeps beside the Windows clock until a game runs.")) desk.StartWithWindows(starts);  // 261226-110601 CLA
                if (ui.Toggle(StartTitle, ref starts, StartHelp)) desk.StartWithWindows(starts);  // 261226-110601 CLA
        changed |= _debug.Draw(ui, app);
        DrawSharing(ui, app);
        using (ui.Card("Limits", "The game always comes first."))
        {
            changed |= ui.Choice("Processor", ref settings.Limits.MaxCpuPercent, Ui.OrNow(Processor, settings.Limits.MaxCpuPercent, "0.# \\%"), $"Now {app.Status.CpuPercent:F1} %. Above the limit the overlays update less often.");
            changed |= ui.Choice("Memory", ref settings.Limits.MaxMemoryMb, Ui.OrNow(Memory, settings.Limits.MaxMemoryMb, "0 MB"), $"{(app.Status.MemoryMb > 0 ? $"Now {app.Status.MemoryMb:F0} MB. " : "")}Above the limit the app gives back what it can spare.");
        }
        using (ui.Card("Recording"))
        {
            changed |= ui.Toggle("Keep the data of my races", ref settings.Recording.On, "Only on this PC. The review, the engineer and everything the app learns need it.");
            if (settings.Recording.On)
            {
                changed |= ui.Choice("Use at most", ref settings.Recording.MaxTotalMb, Ui.OrNow(Disk, settings.Recording.MaxTotalMb, "0 MB"), "The oldest races go first.");
                changed |= OldTelemetry(ui, app);
            }
        }
        _folders.Draw(ui, app);
        using (ui.Card("About"))
        {
            ui.Paragraph("Free for everybody and open source (MIT licence). With a key the engineer is an AI, and his voice may be one too.");
            // if (ui.Link("Project page")) ui.Host.OpenLink("https://github.com/wesimracers/xoverlay");  // 261226-224151 CLA
            if (ui.Link("Project page")) ui.Host.OpenLink("https://github.com/wesimracers/overlay");  // 261226-224151 CLA
            if (ui.More())
            {
                if (ui.RowButton("First start", "All its questions once more. It can also import the settings of Overlay Manager and InputForge.", "Ask again"))
                {
                    settings.General.FirstRunDone = false;
                    changed = true;
                }
                if (ui.More("Licences of others") && ui.Filter.Length == 0) ui.Paragraph(_licences ??= Licences(), UiTheme.Soft, ui.Small);
            }
        }
        if (changed) app.Save(ui.SameStep);
    }

    private static bool OldTelemetry(Ui ui, IAppModel app)
    {
        var (old, recording) = (app.Service<IOldTelemetry>(), app.Settings.Recording);
        if (old.Found.Files == 0) return false;
        var reads = recording.OldTelemetry == true;
        var help = reads && old.State.Length > 0 ? old.State : $"What {old.Found.Games} wrote before this app came: it knows your fuel, corners and tracks. Read bit by bit, only while no game runs.";
        if (!ui.Toggle("Learn from my old telemetry", ref reads, help)) return false;
        recording.OldTelemetry = reads;
        return true;
    }

    /// <summary>The font and the parts of .NET inside the program ask that their texts travel with it.</summary>
    private static string Licences()
    {
        using var text = new StreamReader(typeof(GeneralPage).Assembly.GetManifestResourceStream("Licences.txt")!);
        return text.ReadToEnd();
    }

    private void DrawSharing(Ui ui, IAppModel app)
    {
        var home = app.Service<IDataHome>();
        if (home.OtherUsers.Count == 0) return;
        using var card = ui.Card("Other Windows users of this PC", "Whoever you share with has the same overlays, buttons and learned laps as you. A button can start a program, so share only with people you trust.");
        var now = home.Now;
        foreach (var user in home.OtherUsers)
        {
            var on = now.With.Contains(user.Id);
            if (ui.Toggle($"Share with {user.Name}", ref on)) _sharingNote = home.Change(now with { With = on ? [.. now.With, user.Id] : [.. now.With.Where(id => id != user.Id)] });
        }
        var logins = now.Logins;
        if (now.With.Count > 0 && !home.WantsCode && ui.Toggle(ShareKeys, ref logins, WhichKeys)) _sharingNote = home.Change(now with { Logins = logins });
        var signIns = now.SignIns;
        if (now.Logins && !home.WantsCode && ui.Toggle(ShareSignIns, ref signIns, WhichSignIns)) _sharingNote = home.Change(now with { SignIns = signIns });
        if (home.Code.Length > 0 && ui.More("The code for the others")) ui.Value(home.Code, "", help: "They type it in once, at this place.");
        var code = "";
        if (home.WantsCode && ui.TextBox("Code for the shared keys", ref code, "", "Whoever shares them finds it at this place.")) _sharingNote = home.Enter(code) ? "Done. You use the same keys now." : "This code does not fit. Please look at it again.";
        if (_sharingNote.Length > 0) ui.Notice(_sharingNote, UiTheme.Accent, Shapes.Info);
        if (home.WaitsForStart && ui.Button("Start again now", enabled: !app.Service<IHelpDesk>().GameRuns)) app.Do(new AppCommand(CommandKind.StartAgain));
    }
}
