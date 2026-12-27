using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Update;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

public enum ProgramHome : byte
{
    /// <summary>Runs from where the user has put the file.</summary>
    Loose,
    /// <summary>In this Windows user's program folder and Start menu.</summary>
    Installed,
    /// <summary>Everything lies beside the program file, nothing in Windows.</summary>
    Portable,
}

/// <summary>What the pages about the program itself need. The app implements it; everything returns at once.</summary>
public interface IHelpDesk
{
    /// <summary>"1.4.0".</summary>
    string Version { get; }
    /// <summary>False in a build without a key: it could not tell a real update from a false one.</summary>
    bool CanUpdate { get; }
    UpdateState Update { get; }
    /// <summary>The version beside this one, empty = none.</summary>
    string Previous { get; }
    /// <summary>A game is running: nothing is fetched and nothing starts again.</summary>
    bool GameRuns { get; }
    void Look();
    void TakeUpdate();
    void GoBack();

    ProgramHome Home { get; }
    /// <summary>The folder of the program file.</summary>
    string ProgramFolder { get; }
    string DataFolder { get; }
    /// <summary>Somebody else on this PC uses the same data.</summary>
    bool DataIsShared { get; }
    /// <summary>What the last thing that was tried here has to say to the user, empty = nothing.</summary>
    string Note { get; }
    /// <summary>The user has not said yet whether he wants the program installed.</summary>
    bool AsksWhereToLive { get; }
    /// <summary>The version that is installed while another copy runs, empty = none.</summary>
    string InstalledVersion { get; }
    /// <summary>Copies the program into its place and goes on from there.</summary>
    /// <param name="starts">With Windows.</param>
    // void Install();  // 261226-110601 CLA
    void Install(bool starts);  // 261226-110601 CLA
    /// <summary>What the question about it begins with.</summary>
    bool WillStart => true;
    /// <summary>It starts with Windows since this version, and he does not know it yet.</summary>
    bool TellsOfStart => false;
    /// <summary>His answer to that.</summary>
    void TakeStart(bool on)
    {
    }
    void StayHere();
    /// <summary>Starts the removal, which asks its own question about the data.</summary>
    void Remove();
    /// <summary>As Windows has it for this user: who shares his setup does not start the app for the others. Null = not possible, the program is portable.</summary>
    bool? StartsWithWindows { get; }
    void StartWithWindows(bool on);

    /// <summary>Null as long as nobody has looked, and in a race: then nothing is known.</summary>
    CheckUp? CheckUp { get; }
    string Report { get; }
    /// <summary>The app closed by itself the last time and the user has not looked at it yet.</summary>
    bool Crashed { get; }
    void ForgetCrash();
}

/// <summary>Is everything ready for a race, which version is this, where does it keep its things, and what to send when it goes wrong.</summary>
public sealed class UpdatesPage : Page
{
    public const string Name = "Help and updates";
    internal const string LookTitle = "Look for a new version once a day", LookHelp = "Only while no game runs, and nothing installs itself. GitHub sees your internet address.";
    /// <summary>As it was when the user unfolded it: exactly what he reads is what he copies.</summary>
    private string _report = "";

    public override string Title => Name;
    public override int Icon => Shapes.Info;
    public override double RefreshEvery => 1;
    public override IReadOnlyList<(string What, string Words)> Topics =>
        [("Remove from this PC", "uninstall delete"), ("Open the data folder", "backup export files settings"), ("Something went wrong?", "report problem bug crash error log support contact")];

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IHelpDesk>();
        ui.PageTitle(Name);
        if (desk.Note.Length > 0) ui.Notice(desk.Note, UiTheme.Accent, Shapes.Info);
        DrawCheckUp(ui, desk.CheckUp);
        DrawVersion(ui, app, desk);
        DrawPlace(ui, desk);
        DrawReport(ui, app, desk);
    }

    private static void DrawCheckUp(Ui ui, CheckUp? checkUp)
    {
        using var card = ui.Card("Ready to race?");
        if (checkUp is null)
        {
            ui.Paragraph("Games, drive, power, monitors, controllers, sign-ins and other programs are looked at while you do not drive.", UiTheme.Soft);
            return;
        }
        if (checkUp.Ready && ui.Row("All is well", "Games, drive, power, monitors, controllers, sign-ins and other programs were looked at.", 40, out var mark))
            ui.List.Shape(IconIn(ui, mark with { X = mark.Right - ui.Px(28) }), Shapes.Check, UiTheme.Good);
        foreach (var finding in checkUp.Findings)
            using (ui.Scope(finding.Title))
            {
                if (!ui.Row(finding.Title, finding.Text, 128, out var control)) continue;
                var leads = finding.Help.Length > 0;
                if (finding.Serious) ui.List.Shape(IconIn(ui, leads ? control : control with { X = control.Right - ui.Px(28) }), Shapes.Warning, UiTheme.Warn);
                if (!leads || !ui.ButtonAt(Box.FromEdges(control.X + ui.Px(40), control.Y + ((control.Height - ui.Px(34)) / 2), control.Right, control.Y + ((control.Height + ui.Px(34)) / 2)), "Show")) continue;
                if (finding.Help.Contains(':')) ui.Host.OpenLink(finding.Help);
                else ui.GoTo = finding.Help;
            }
    }

    private static Box IconIn(Ui ui, Box row) => new(row.X, row.Y + ((row.Height - ui.Px(22)) / 2), ui.Px(22), ui.Px(22));

    private static void DrawVersion(Ui ui, IAppModel app, IHelpDesk desk)
    {
        using var card = ui.Card($"Version {desk.Version}");
        if (!desk.CanUpdate)
        {
            ui.Paragraph("This build cannot look for updates. New versions are on the project page.");
            return;
        }
        var state = desk.Update;
        ui.Paragraph(state.Text);
        if (state is { Step: UpdateStep.Found or UpdateStep.Fetching, News: { } news })
        {
            ui.Space(4);
            ui.Document(string.Join('\n', news.Notes.Select(note => $"- {note}")));
            ui.Space(8);
            if (state.Step == UpdateStep.Fetching) ui.Meter("On its way", state.Share, $"{state.Share * 100:F0} %", UiTheme.Accent);
            else if (ui.Button(desk.GameRuns ? "After the race" : $"Install {news.Version} and start again", ButtonLook.Primary, enabled: !desk.GameRuns)) desk.TakeUpdate();
        }
        else
        {
            ui.Space(6);
            if (ui.Button("Look now", enabled: state.Step != UpdateStep.Looking && !desk.GameRuns)) desk.Look();
        }
        ui.Space(4);
        if (ui.Toggle(LookTitle, ref app.Settings.General.CheckForUpdates, LookHelp)) app.Save();
        if (desk.Previous.Length > 0 && ui.More("If this version gives you trouble") && ui.Button($"Go to {desk.Previous} and start again", enabled: !desk.GameRuns)) desk.GoBack();
    }

    private static void DrawPlace(Ui ui, IHelpDesk desk)
    {
        using var card = ui.Card("On this PC");
        ui.Paragraph(desk.Home switch
        {
            ProgramHome.Installed => "Installed for your Windows account. You find it in the Start menu.",
            ProgramHome.Portable => "Portable: the program and its data stay together in one folder, and Windows knows nothing about it.",
            _ => $"Runs from {desk.ProgramFolder}. It works like this, but the Start menu does not know it, and it is gone when that folder is tidied up.",
        });
        ui.Paragraph(desk.DataIsShared ? "Settings, laps and races lie in a folder that you share with other Windows users." : "Settings, laps and races lie in a folder of your own.", UiTheme.Soft);
        ui.Space(8);
        var pressed = desk.Home switch
        {
            ProgramHome.Installed => ui.Buttons(("Open the data folder", ButtonLook.Normal), ("Remove from this PC", ButtonLook.Normal)),
            ProgramHome.Portable => ui.Buttons(("Open the data folder", ButtonLook.Normal)),
            _ => ui.Buttons(("Open the data folder", ButtonLook.Normal), ("Install it", ButtonLook.Primary)),
        };
        if (pressed == 0) ui.Host.OpenLink(desk.DataFolder);
        else if (pressed == 1 && desk.Home == ProgramHome.Installed) desk.Remove();
        // else if (pressed == 1) desk.Install();  // 261226-110601 CLA
        else if (pressed == 1) desk.Install(desk.WillStart);  // 261226-110601 CLA
    }

    private void DrawReport(Ui ui, IAppModel app, IHelpDesk desk)
    {
        using var card = ui.Card("Something went wrong?");
        ui.Paragraph(desk.Crashed ? "wesimracers closed by itself the last time. This report says where, and it helps to find the fault." : "This report helps to find a fault.");
        ui.Paragraph("Read it first. It holds no names, no folders, no keys and no chat, and it goes nowhere by itself.", UiTheme.Soft);
        DrawText(ui, desk);
        if (!app.Settings.Limits.Debug && ui.RowButton("It happens only while you drive?", "Switch on Debug before you go out. It keeps the game's data, your voice, every word of your engineer and what the overlays showed.", "Show")) ui.GoTo = "General";
    }

    private void DrawText(Ui ui, IHelpDesk desk)
    {
        if (!ui.More("Read the report") || ui.Filter.Length > 0)
        {
            _report = "";
            return;
        }
        if (_report.Length == 0) _report = desk.Report;
        ui.Paragraph(_report, UiTheme.Text, ui.Small);
        ui.Space(8);
        var pressed = desk.Crashed ? ui.Buttons(("Copy it", ButtonLook.Normal), ("Copy it and write to us on GitHub", ButtonLook.Normal), ("Forget it", ButtonLook.Quiet))
            : ui.Buttons(("Copy it", ButtonLook.Normal), ("Copy it and write to us on GitHub", ButtonLook.Normal));
        ui.Paragraph("On GitHub everybody can read what you write.", UiTheme.Soft, ui.Small);
        if (pressed is 0 or 1)
        {
            ui.Toast("The report is copied");
            // Says so itself when another program holds the clipboard.
            ui.Host.WriteClipboard(_report);
        }
        if (pressed == 1) ui.Host.OpenLink(ProblemReport.AddressFor(_report));
        if (pressed >= 0) desk.ForgetCrash();
    }
}

/// <summary>The very first question, before the first start: install the program, or run it from where it is.</summary>
public sealed class InstallPage : Page
{
    private bool _install = true;
    private bool? _starts;

    public override string Title => "Welcome";
    public override int Icon => -1;

    public override bool Covers(IAppModel app) => app.Service<IHelpDesk>().AsksWhereToLive;

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IHelpDesk>();
        var older = desk.InstalledVersion;
        var itsName = Version.TryParse(older, out var installed) && installed.IsTrial() ? "the trial build" : $"version {older}";
        var width = Math.Min(ui.Px(900), ui.List.Width - ui.Px(72));
        var left = (ui.List.Width - width) / 2;
        Logo.Draw(ui.List, new Box(left, ui.Px(24), ui.Px(30), ui.Px(30)), UiTheme.Soft, UiTheme.Accent);
        ui.List.Text(new Box(left + ui.Px(40), ui.Px(5), ui.Px(200), ui.Px(76)), "wesimracers", ui.Heading, UiTheme.Strong);
        // In the smallest window it begins higher, so that nothing lies under the button.
        // using (ui.Column(new Box(left, ui.Px(130), width, ui.List.Height)))  // 261226-110601 CLA
        using (ui.Column(new Box(left, Math.Clamp(ui.List.Height - ui.Px(460), ui.Px(80), ui.Px(130)), width, ui.List.Height)))  // 261226-110601 CLA
        {
            if (older.Length > 0) ui.PageTitle(older == desk.Version ? $"Replace the installed {older} with this build?" : $"Replace {itsName} with {desk.Version}?", "Your overlays, buttons and laps stay as they are.");
            else ui.PageTitle("Install wesimracers?", "It is one small file. No administrator rights are needed.");
            var row = ui.Take(ui.Px(168));
            var half = (row.Width - ui.Px(16)) / 2;
            if (ui.AnswerAt(row with { Width = half }, older.Length > 0 ? "Replace it" : "Install",
                "For your Windows account only: in your program folder and in the Start menu. You can remove it like every other program.", Shapes.Check, _install)) _install = true;
            if (ui.AnswerAt(new Box(row.Right - half, row.Y, half, row.Height), "Only run it",
                $"It stays where it is now, and nothing is added to Windows.{(older.Length > 0 ? $" {Format.Capital(itsName)} stays installed." : "")}", Shapes.Play, !_install)) _install = false;
            ui.Space();
            using (ui.Card())
            {
                if (_install)
                {
                    var starts = _starts ??= desk.WillStart;
                    if (ui.Toggle(GeneralPage.StartTitle, ref starts, GeneralPage.StartHelp)) _starts = starts;
                }
                if (ui.Toggle(UpdatesPage.LookTitle, ref app.Settings.General.CheckForUpdates, UpdatesPage.LookHelp)) app.Save();
            }
            if (desk.Note.Length > 0) ui.Notice(desk.Note, UiTheme.Warn, Shapes.Warning);
        }
        var next = ui.ButtonWidth("Next", -1) + ui.Px(16);
        if (!ui.ButtonAt(new Box(left + width - next, ui.List.Height - ui.Px(60), next, ui.Px(40)), "Next", ButtonLook.Primary)) return;
        // if (_install) desk.Install();  // 261226-110601 CLA
        if (_install) desk.Install(_starts ?? true);  // 261226-110601 CLA
        else desk.StayHere();
        ui.Changed();
    }
}
