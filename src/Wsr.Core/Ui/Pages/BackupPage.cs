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
    private bool _isBusy, _atGoogle, _changesPlace;
    /// <summary>The program whose bin he has clicked: what becomes of its backups?</summary>
    private string _note = "", _goes = "";

    public override string Title => Name;
    public override int Icon => Picture;
    public override double RefreshEvery => _isBusy ? 0.25 : 2;
    public override IReadOnlyList<(string What, string Words)> Topics =>
        [("Back up now", "save copy sync cloud Google Drive OneDrive Dropbox stick disk NAS crash"), ("What goes along in the backup", "add remove delete program folder file list"), ("Bring a backup back", "restore new PC crash reset reinstall recover return lost settings")];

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
        if (view is { WithKeys: true, KeepsCode: false, Code.Length: > 0 } && (view.HasLocked || view.LastGood is null))
        {
            ui.Notice("Your keys and sign-ins go along, locked. Keep the code for them somewhere else than on this PC: without it nobody opens them on a new one, and you neither.", UiTheme.Warn, Shapes.Warning);
            switch (ui.Buttons(("Save the page with the code", ButtonLook.Primary), ("I have written it down", ButtonLook.Normal)))
            {
                case 0: SaveSheet(ui, desk); break;
                case 1: desk.KeepsCode(); break;
            }
            ui.Space(6);
        }
        var kept = view.Rows.Where(static row => row is { On: true, KeptAt: not null }).ToList();
        ui.Value("Last backup", view.LastGood is { } last ? Moment(last) : "None yet", view.LastGood is null ? UiTheme.Warn : UiTheme.Text,
            view.LastGood is null ? "The first one starts by itself in some minutes, when no game runs." : $"{Format.Count(kept.Count, "program")}. {(view.Asks.Count > 0 ? $"{Format.List(view.Asks)} {(view.Asks.Count == 1 ? "waits" : "wait")} for your word below." : view.IsOpen ? "Something is left over: it follows two minutes after the next start of the app." : "Only what has changed goes along each time.")}");
        if (view.Work == BackupWork.Saving)
        {
            ui.Meter(view.Doing.Length > 0 ? $"Saving {view.Doing}" : "Looking what has changed", view.Share, $"{view.Share * 100:F0} %", UiTheme.Accent);
            if (ui.Button("Stop")) desk.Stop();
        }
        else if (view.Work == BackupWork.Deleting) ui.Paragraph($"Deleting what was kept of {view.Doing}", UiTheme.Soft);
        else if (ui.Button("Back up now", ButtonLook.Primary, enabled: !_isBusy && (view.To == BackupTo.Folder || view.SignedIn))) desk.BackUp();
        ui.Space(6);
        var place = view.To == BackupTo.Folder ? view.Folder : view.SignedIn ? "Your Google Drive, folder \"wesimracers\"" : "Google Drive, but you are not signed in";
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
            // Google shows an app only what the same client has made: with ours his backup would look empty.
            if (ui.RowButton("My backup was made with a Google client of my own", "Then choose its file, or your page about the backup.", "Choose the file") && PickClient(ui) is { } his) desk.SignIn(his);
            return;
        }
        Step("1. Make a project", "Any name will do.", $"{AtHome}/projectcreate");
        Step("2. Switch on \"Google Drive API\" for it", "", $"{AtHome}/apis/library/drive.googleapis.com");
        Step("3. Say who may sign in", "A name for the app, your mail address, \"External\". Then \"Publish app\": otherwise Google signs you out every seven days.", $"{AtHome}/auth/audience");
        Step("4. Make a client", "Type \"Desktop app\". Download its file at once: Google shows it only this time.", $"{AtHome}/auth/clients/create");
        if (ui.RowButton("5. Choose the file and sign in", "On a new PC the page about your backup does it too.", "Choose the file", ButtonLook.Primary) && PickClient(ui) is { } file) desk.SignIn(file);

        void Step(string title, string help, string link)
        {
            if (ui.RowButton(title, help, "Open")) ui.Host.OpenLink(link);
        }
    }

    private static string? PickClient(Ui ui) => ui.Host.PickFile("The file of your Google client, or your page about the backup", "Google client or backup page|*.json;*.txt");

    // ---- what ----

    private void DrawWhat(Ui ui, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("What goes along", "Found on this PC. Pictures, replays, telemetry and logs stay here. Switch off what shall stay here for now. The bin takes it off the list.");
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
                    if (ui.ToggleRemove(row.Name, ref on, $"{(row.IsOwn ? $"{row.Place}. " : "")}{InWords(row, view)}", out var isRemoved)) desk.Tick(row.Id, on);
                    if (isRemoved && row.KeptAt is null) TakeOff(ui, desk, row, withBackups: false);
                    else if (isRemoved) _goes = _goes == row.Id ? "" : row.Id;
                    if (_goes == row.Id) DrawFarewell(ui, desk, view, row);
                    if (row is { Shrunk: true, On: true })
                    {
                        ui.Notice($"{row.Name} has much less than the last time{LessInWords(row)}. The good backup stays as it is until you say that this is right.", UiTheme.Warn, Shapes.Warning);
                        if (ui.Button("Yes, that is right")) desk.Agree(row.Id);
                    }
                    if (!row.On) continue;
                    foreach (var more in row.More)
                    {
                        var also = more.On;
                        if (ui.ToggleRemove($"{row.Name}: {Format.Small(more.Name)}", ref also, "Can be large.", out _, canGo: false)) desk.Tick(more.Id, also);
                    }
                }
        }
        ui.Space(6);
        switch (ui.Buttons(("Add a folder", ButtonLook.Normal), ("Add a file", ButtonLook.Normal)))
        {
            case 0 when ui.Host.PickFolder("Which folder shall go along?") is { } folder: desk.Add(folder); break;
            case 1 when ui.Host.PickFile("Which file shall go along?", "All files|*.*") is { } file: desk.Add(file, isFile: true); break;
        }
        if (view.Off.Count == 0) return;
        ui.Space(6);
        ui.Paragraph("Off the list. A click puts it back.", UiTheme.Soft, ui.Small);
        if (ui.Chips("off", [.. view.Off.Select(static program => program.Name)], static _ => false) is >= 0 and var back) desk.PutBack(view.Off[back].Id);
    }

    private void DrawFarewell(Ui ui, IBackupDesk desk, BackupView view, BackupRow row)
    {
        ui.Notice($"{row.Name} comes off the list. What is kept of it too? {(view.To == BackupTo.GoogleDrive ? "It goes into the folder \"quarantine\" of your Google Drive, and is deleted after 30 days." : $"It goes into the folder \"quarantine\" in {view.Folder}, and is deleted after 30 days.")}{(row.LoginsBefore > 0 ? " Its sign-ins lie locked together with all others: new backups come without them, and the old ones go little by little." : "")}", UiTheme.Warn, Shapes.Trash);
        switch (ui.Buttons(("Delete that too", ButtonLook.Primary), ("Only off the list", ButtonLook.Normal), ("Leave it", ButtonLook.Normal)))
        {
            case 0: TakeOff(ui, desk, row, withBackups: true); break;
            case 1: TakeOff(ui, desk, row, withBackups: false); break;
            case 2:
                _goes = "";
                ui.Changed();
                break;
        }
        ui.Space(6);
    }

    private void TakeOff(Ui ui, IBackupDesk desk, BackupRow row, bool withBackups)
    {
        _goes = "";
        desk.TakeOff(row.Id, withBackups);
        ui.Toast(!withBackups ? $"{row.Name} is off the list" : row.LoginsBefore > 0 ? $"{row.Name} is off the list, and new backups come without it" : $"{row.Name} is off the list, and what was kept of it is deleted");
    }

    private static string LessInWords(BackupRow row) => row.Files < row.FilesBefore ? $": {Format.Count(row.Files, "file")} now, {row.FilesBefore} before"
        : row.Logins < row.LoginsBefore ? $": {(row.Logins == 0 ? "no file" : Format.Count(row.Logins, "file"))} with a sign-in now, {row.LoginsBefore} before" : "";

    private static string InWords(BackupRow row, BackupView view)
    {
        List<string> words = [row.Files == 0 ? "Its folder is empty now" : $"{Format.Count(row.Files, "file")}, {Size(row.Size)}"];
        if (!row.On) words[0] += row is { IsHuge: true, KeptAt: null } ? ". It is large, so it goes along only when you switch it on" : ", stays here";
        else if (row.Files > 0 && !row.Shrunk) words[0] += row.KeptAt is not { } at ? row.Logins == row.Files && !view.WithKeys ? "" : ", not kept yet" : row.IsKept ? $", kept {Moment(at)}" : $", changed since {Moment(at)}";
        if (row.Logins > 0 && row.On) words.Add($"{(row.Logins == row.Files ? row.Files == 1 ? "It holds" : "They hold" : row.Logins == 1 ? "1 of them holds" : $"{row.Logins} of them hold")} a sign-in and {(view.WithKeys ? "go along locked" : "stay here, see below")}".Replace("holds a sign-in and go ", "holds a sign-in and goes ", StringComparison.Ordinal).Replace("holds a sign-in and stay ", "holds a sign-in and stays ", StringComparison.Ordinal));
        if (row.Missed > 0 && row.KeptAt is { } made) words.Add($"{row.Missed} {(row.Missed == 1 ? "was" : "were")} open in another program {Moment(made)}{(row.WholeAt is { } whole ? $", the last whole backup is of {Moment(whole)}" : "")}");
        if (row.Unread > 0) words.Add($"{row.Unread} could not be read");
        if (row.Links > 0) words.Add($"{(row.Links == 1 ? "1 link to another folder stays" : $"{row.Links} links to other folders stay")} here");
        if (row.TooMany > 0) words.Add($"{row.TooMany} are too many: 60000 can go along");
        return string.Join(". ", words) + ".";
    }

    // ---- keys ----

    private void DrawKeys(Ui ui, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("Keys and sign-ins");
        var on = view.WithKeys;
        if (ui.Toggle("Keep them too, locked", ref on, "Your keys for the AI, and the files of other programs that hold a sign-in, for example the stream key of OBS. They are locked on this PC before they go. Nobody opens them without your code, and you neither.", "password login credentials secret stream key")) desk.WithKeys(on);
        if (view.WithKeys && view.KeysMissed > 0) ui.Paragraph($"{view.KeysMissed} {(view.KeysMissed == 1 ? "file was" : "files were")} open in another program the last time. The next backup tries again.", UiTheme.Soft, ui.Small);
        if (view.WithKeys && view.Code.Length > 0)
        {
            ui.Value("Your code", view.Code, UiTheme.Strong, "You need it on a new PC. Do not keep it on this one alone.");
            if (ui.Button("Copy the code"))
            {
                ui.Host.WriteClipboard(view.Code);
                ui.Toast("The code is copied");
            }
        }
        if (view.To != BackupTo.Nowhere && ui.RowButton("A page for your drawer", $"Where your backup is, {(view.WithKeys ? "your code, " : "")}and what to do on a new PC. Print it, or put it on your phone.", view.KeepsCode ? "Save it again" : "Save the page")) SaveSheet(ui, desk);
        if (_note.Length > 0) ui.Notice(_note, UiTheme.Warn, Shapes.Warning);
        if (view.SignIn.Count > 0) ui.Paragraph($"After a crash you sign in again yourself at {Format.List(view.SignIn)}: Windows ties these sign-ins to this PC.", UiTheme.Soft, ui.Small);
        if (view.SignedIn && ui.RowButton("Google Drive on this PC", "What is kept there stays, and your other PCs stay signed in.", "Sign out")) desk.SignOut();
    }

    private void SaveSheet(Ui ui, IBackupDesk desk)
    {
        if (ui.Host.PickFolder("Where shall the page go?") is not { } folder) return;
        _note = desk.SaveSheet(folder);
        if (_note.Length == 0) ui.Toast("The page is saved", "Open the folder", () => ui.Host.OpenLink(folder));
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
