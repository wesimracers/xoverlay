using Wsr.Core.Backup;
using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Where a copy of all settings goes every day, what goes along, and the way back on a new PC.</summary>
public sealed partial class BackupPage : Page
{
    public const string Name = "Backup";
    private const string AtHome = "https://console.cloud.google.com";
    private static readonly int Picture = Shapes.Add("M4 4 L16.5 4 L20 7.5 L20 20 L4 20 Z M8 4 L8 9 L15 9 L15 4 M7.5 20 L7.5 13.5 L16.5 13.5 L16.5 20", stroked: true);
    private bool _isBusy, _atGoogle, _changesPlace, _hasSheet;
    private string _note = "";

    public override string Title => Name;
    public override int Icon => Picture;
    public override double RefreshEvery => _isBusy ? 0.25 : 2;
    public override IReadOnlyList<(string What, string Words)> Topics =>
        [("Back up now", "save copy sync cloud Google Drive OneDrive Dropbox stick disk NAS crash"), ("Bring a backup back", "restore new PC crash reset reinstall recover return lost settings")];

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IBackupDesk>();
        var view = desk.View;
        _isBusy = view.Work != BackupWork.Nothing;
        if (view is { HasLooked: false, Trouble: "" } && !_isBusy) desk.Look();
        // Whoever has just chosen a place may come from a PC that is gone: then the way back is what he looks for.
        else if (view is { To: not BackupTo.Nowhere, Pcs: null, LastGood: null, Trouble: "" } && !_isBusy && (view.To == BackupTo.Folder || view.SignedIn)) desk.FindBackups();
        ui.PageTitle(Name, "Your controls, setups, overlays, wheel and sound, once a day in a safe place. When this PC breaks, you bring them back on the next one.");
        if (view.To != BackupTo.Nowhere) DrawNow(ui, desk, view);
        else if (view.Trouble.Length > 0) ui.Notice(view.Trouble, UiTheme.Warn, Shapes.Warning);
        if (view.To == BackupTo.Nowhere || _changesPlace) DrawPlace(ui, desk, view);
        if (_atGoogle || (view is { To: BackupTo.GoogleDrive, SignedIn: false })) DrawGoogle(ui, desk, view);
        // On a new PC the way back comes first, everywhere else it is hardly ever needed.
        var isNew = view is { To: not BackupTo.Nowhere, LastGood: null, Pcs.Count: > 0 };
        if (isNew) DrawBack(ui, app, desk, view);
        DrawWhat(ui, desk, view);
        DrawKeys(ui, desk, view);
        if (!isNew) DrawBack(ui, app, desk, view);
    }

    // ---- now ----

    private void DrawNow(Ui ui, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("Your backup");
        if (view.Trouble.Length > 0) ui.Notice(view.Trouble, UiTheme.Warn, Shapes.Warning);
        var kept = view.Rows.Where(static row => row is { On: true, KeptAt: not null }).ToList();
        ui.Value("Last backup", view.LastGood is { } last ? Moment(last) : "None yet", view.LastGood is null ? UiTheme.Warn : UiTheme.Text,
            view.LastGood is null ? "The first one starts by itself in some minutes, when no game runs." : $"{Format.Count(kept.Count, "program")}. {(view.IsOpen ? "Something is left over: it follows two minutes after the next start of the app." : "Only what has changed goes along each time.")}");
        if (view.Work == BackupWork.Saving)
        {
            ui.Meter(view.Doing.Length > 0 ? $"Saving {view.Doing}" : "Looking what has changed", view.Share, $"{view.Share * 100:F0} %", UiTheme.Accent);
            if (ui.Button("Stop")) desk.Stop();
        }
        else if (ui.Button("Back up now", ButtonLook.Primary, enabled: !_isBusy && (view.To == BackupTo.Folder || view.SignedIn))) desk.BackUp();
        ui.Space(6);
        var place = view.To == BackupTo.Folder ? view.Folder : view.SignedIn ? "Your Google Drive, folder \"wesimracers backup\"" : "Google Drive, but you are not signed in";
        if (ui.RowButton("Where it goes", $"{place}. This PC is called \"{view.Pc}\" there.", _changesPlace ? "Done" : "Change")) _changesPlace = !_changesPlace;
        var atTheEnd = view.AtTheEnd;
        if (ui.Toggle("When the PC shuts down", ref atTheEnd, "In the last seconds before Windows switches off, so it holds what you have changed today. What is large waits for the next start. When this is off, it runs once a day while the app is open. Never while a game runs.", "automatic daily time")) desk.AtTheEnd(atTheEnd);
    }

    // ---- where ----

    private void DrawPlace(Ui ui, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("Where shall it go?");
        foreach (var cloud in view.Clouds.Where(cloud => !cloud.Path.Equals(view.Folder, StringComparison.OrdinalIgnoreCase)))
            if (ui.RowButton($"{cloud.Name} is on this PC", $"{cloud.Path}. Its program brings the backup into your cloud, and you have nothing to set up.", "Use it", ButtonLook.Primary)) Take(cloud.Path);
        if (ui.RowButton("A folder", "On another disk, a stick or your network. Not on the disk of Windows: it would break together with it.", "Choose a folder") && ui.Host.PickFolder("Where shall your backup go?") is { } folder) Take(folder);
        if (ui.RowButton("Google Drive, without its program", "Straight into your Drive, also in the last seconds before the PC switches off. The app can see only what it has put there itself.", view.SignedIn && view.To != BackupTo.GoogleDrive ? "Use it" : "Sign in", also: "cloud"))
        {
            if (view.SignedIn) desk.Choose(BackupTo.GoogleDrive);
            else if (!view.WantsClient) desk.SignIn();
            _atGoogle = !view.SignedIn;
            _changesPlace = false;
        }

        void Take(string path)
        {
            desk.Choose(BackupTo.Folder, path);
            (_changesPlace, _atGoogle) = (false, false);
        }
    }

    private void DrawGoogle(Ui ui, IBackupDesk desk, BackupView view)
    {
        if (view.SignedIn)
        {
            _atGoogle = false;
            return;
        }
        using var card = ui.Card("Sign in at Google", view.WantsClient ? "Google lets a program into a Drive only through a project. This version brings none along, so you make one of your own once. It is free and takes about ten minutes." : "");
        if (view.Work == BackupWork.SigningIn)
        {
            ui.Paragraph("Your browser is open. Allow it there, then come back.");
            switch (ui.Buttons(("Open the page again", ButtonLook.Normal), ("Cancel", ButtonLook.Normal)))
            {
                case 0 when view.SignInLink.Length > 0: ui.Host.OpenLink(view.SignInLink); break;
                case 1: desk.Stop(); break;
            }
            return;
        }
        if (!view.WantsClient)
        {
            if (ui.Button("Sign in", ButtonLook.Primary)) desk.SignIn();
            return;
        }
        Step("1. Make a project", "Any name will do.", $"{AtHome}/projectcreate");
        Step("2. Switch on \"Google Drive API\" for it", "", $"{AtHome}/apis/library/drive.googleapis.com");
        Step("3. Say who may sign in", "A name for the app, your mail address, \"External\". Then \"Publish app\": otherwise Google signs you out every seven days.", $"{AtHome}/auth/audience");
        Step("4. Make a client", "Type \"Desktop app\". Download its file at once: Google shows it only this time.", $"{AtHome}/auth/clients/create");
        if (ui.RowButton("5. Choose the file and sign in", "On a new PC the page about your backup does it too.", "Choose the file", ButtonLook.Primary) && ui.Host.PickFile("The file of your Google client, or your page about the backup", "Google client or backup page|*.json;*.txt") is { } file) desk.SignIn(file);

        void Step(string title, string help, string link)
        {
            if (ui.RowButton(title, help, "Open")) ui.Host.OpenLink(link);
        }
    }

    // ---- what ----

    private void DrawWhat(Ui ui, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("What goes along", "Found on this PC. Pictures, replays, telemetry and logs stay here.");
        if (view.Rows.Count == 0) ui.Paragraph(view.HasLooked ? "Nothing was found yet." : "Looking...", UiTheme.Soft);
        foreach (var group in view.Rows.GroupBy(static row => row.Group))
        {
            if (ui.Filter.Length == 0)
            {
                ui.Space(6);
                ui.Heading2(group.Key);
            }
            foreach (var row in group)
                using (ui.Scope(row.Id))
                {
                    var on = row.On;
                    if (row.IsOwn)
                    {
                        if (ui.RowRemove(row.Name, $"{row.Place}. {InWords(row, view)}")) desk.Remove(row.Id);
                    }
                    else if (ui.Toggle(row.Name, ref on, InWords(row, view))) desk.Tick(row.Id, on);
                    if (row is { Shrunk: true, On: true })
                    {
                        ui.Notice($"{row.Name} has much less than the last time: {Format.Count(row.Files, "file")} now, {row.FilesBefore} before. The good backup stays as it is until you say that this is right.", UiTheme.Warn, Shapes.Warning);
                        if (ui.Button("Yes, that is right")) desk.Agree(row.Id);
                    }
                    if (!row.On) continue;
                    foreach (var more in row.More)
                    {
                        var also = more.On;
                        if (ui.Toggle($"{row.Name}: {Format.Small(more.Name)}", ref also, "Can be large.")) desk.Tick(more.Id, also);
                    }
                }
        }
        ui.Space(6);
        if (ui.Button("Add a folder of your own", icon: Shapes.Plus, enabled: !_isBusy) && ui.Host.PickFolder("Which folder shall go along?") is { } folder) desk.Add(folder);
    }

    private static string InWords(BackupRow row, BackupView view)
    {
        List<string> words = [row.Files == 0 ? "Its folder is empty now" : $"{Format.Count(row.Files, "file")}, {Size(row.Size)}"];
        if (!row.On && !row.IsOwn) words[0] += ", stays here";
        else if (row.Files > 0 && !row.Shrunk) words[0] += row.KeptAt is not { } at ? row.Logins == row.Files && !view.WithKeys ? "" : ", not kept yet" : row.IsKept ? $", kept {Moment(at)}" : $", changed since {Moment(at)}";
        if (row.Logins > 0 && (row.On || row.IsOwn)) words.Add($"{(row.Logins == row.Files ? row.Files == 1 ? "It holds" : "They hold" : row.Logins == 1 ? "1 of them holds" : $"{row.Logins} of them hold")} a sign-in and {(view.WithKeys ? "go along locked" : "stay here, see below")}".Replace("holds a sign-in and go ", "holds a sign-in and goes ", StringComparison.Ordinal).Replace("holds a sign-in and stay ", "holds a sign-in and stays ", StringComparison.Ordinal));
        if (row.Unread > 0) words.Add($"{row.Unread} could not be read");
        return string.Join(". ", words) + ".";
    }

    // ---- keys ----

    private void DrawKeys(Ui ui, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("Keys and sign-ins");
        var on = view.WithKeys;
        if (ui.Toggle("Keep them too, locked", ref on, "Your keys for the AI, and the files of other programs that hold a sign-in, for example the stream key of OBS. They are locked on this PC before they go. Nobody opens them without your code, and you neither.", "password login credentials secret stream key")) desk.WithKeys(on);
        if (view.WithKeys && view.Code.Length > 0)
        {
            ui.Value("Your code", view.Code, UiTheme.Strong, "You need it on a new PC. Do not keep it on this one alone.");
            if (ui.Button("Copy the code"))
            {
                ui.Host.WriteClipboard(view.Code);
                ui.Toast("The code is copied");
            }
        }
        if (view.To != BackupTo.Nowhere && ui.RowButton("A page for your drawer", $"Where your backup is, {(view.WithKeys ? "your code, " : "")}and what to do on a new PC. Print it, or put it on your phone.", _hasSheet ? "Save it again" : "Save the page", _hasSheet || !view.WithKeys ? ButtonLook.Normal : ButtonLook.Primary)
            && ui.Host.PickFolder("Where shall the page go?") is { } folder)
        {
            _note = desk.SaveSheet(folder);
            _hasSheet = _note.Length == 0;
            if (_hasSheet) ui.Toast("The page is saved", "Open the folder", () => ui.Host.OpenLink(folder));
        }
        if (_note.Length > 0) ui.Notice(_note, UiTheme.Warn, Shapes.Warning);
        if (view.SignIn.Count > 0) ui.Paragraph($"After a crash you sign in again yourself at {Format.List(view.SignIn)}: Windows ties these sign-ins to this PC.", UiTheme.Soft, ui.Small);
        if (view.SignedIn && ui.RowButton("Google Drive on this PC", "What is kept there stays, and your other PCs stay signed in.", "Sign out")) desk.SignOut();
    }

    // ---- words ----

    /// <summary>"120 MB", and for the many that are tiny "under 1 MB".</summary>
    private static string Size(long bytes) => bytes < 1 << 20 ? "under 1 MB" : DebugState.InWords(bytes);

    /// <summary>"today 20:15", "yesterday 23:10", "24 December 21:00".</summary>
    public static string Moment(DateTime made)
    {
        var (then, today) = (made.ToLocalTime(), DateTime.Now.Date);
        var day = then.Date == today ? "today" : then.Date == today.AddDays(-1) ? "yesterday" : then.Year == today.Year ? $"{then:d MMMM}" : $"{then:d MMMM yyyy}";
        return $"{day} {then:HH:mm}";
    }
}
