using Wsr.Core.Backup;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>The backup without a list and without Google: two files that he copies and brings back.</summary>
public sealed partial class BackupPage
{
    private string _codeForTwo = "", _twoNote = "";
    /// <summary>The code that he has typed in for a credentials.json he had put there himself did not fit.</summary>
    private bool _codeIsWrong;
    /// <summary>What was brought back last came out of the two files, so it is said here.</summary>
    private bool _isOfTwo;

    private void DrawTwo(Ui ui, IAppModel app, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("Two files hold it all", $"{WholeSettings.FileName}: everything that you have set or chosen in this app. {CredentialFile.FileName}: your keys and sign-ins, locked. Copy both to any place you like. Laps, races and recordings are not in them.");
        if (view.KeysWait)
        {
            // One thing after the other.
            DrawWaiting(ui, desk);
            return;
        }
        if (_isOfTwo) foreach (var word in view.After) ui.Notice(word, UiTheme.Accent, Shapes.Info);
        if (_isOfTwo && view.WantsStart && ui.RowButton("Your settings are ready", "They take their places when wesimracers starts again.", "Start again now", ButtonLook.Primary, enabled: !app.Service<IHelpDesk>().GameRuns)) app.Do(new AppCommand(CommandKind.StartAgain));
        if (view.AsksCodeFor.Length > 0)
        {
            DrawCode(ui, desk, view);
            return;
        }
        switch (ui.Buttons(("Save a copy", ButtonLook.Primary), ("Bring them back", ButtonLook.Normal), ("Show the files", ButtonLook.Normal)))
        {
            case 0 when !_isBusy && ui.Host.PickFolder("Where shall the two files go?") is { } to:
                var (folder, trouble) = desk.SaveTwo(to);
                _twoNote = trouble;
                ui.Changed();
                if (trouble.Length == 0) ui.Toast("Both files are saved", "Open the folder", () => ui.Host.OpenLink(folder));
                break;
            case 1 when !_isBusy && ui.Host.PickFolder($"The folder with {WholeSettings.FileName} and {CredentialFile.FileName}") is { } from:
                (_twoNote, _isOfTwo) = ("", true);
                desk.BringTwo(from);
                ui.Changed();
                break;
            case 2: ui.Host.OpenLink(desk.Home); break;
        }
        if (_twoNote.Length > 0) ui.Notice(_twoNote, UiTheme.Warn, Shapes.Warning);
        if (view.Code.Length == 0) return;
        ui.Value("Your code", view.Code, UiTheme.Strong, $"Another PC asks for it once to open {CredentialFile.FileName}. Write it down: without it nobody can open your keys there, and you neither.");
        if (!ui.Button("Copy the code")) return;
        ui.Host.WriteClipboard(view.Code);
        ui.Toast("The code is copied");
    }

    /// <summary>He brings back two files, and the keys are from another PC.</summary>
    private void DrawCode(Ui ui, IBackupDesk desk, BackupView view)
    {
        ui.Notice("The keys and sign-ins come from another PC. Type in the code of that one: it stands there on this page.", UiTheme.Accent, Shapes.Info);
        ui.TextBox("Code", ref _codeForTwo, "7KQF2-9M2XA-...", "", most: 40, live: true);
        var answer = ui.Buttons(("Open them", ButtonLook.Primary), ("Only the settings", ButtonLook.Normal));
        if (answer < 0 || _isBusy || (answer == 0 && _codeForTwo.Length == 0)) return;
        desk.BringTwo(view.AsksCodeFor, answer == 0 ? _codeForTwo : "", withKeys: answer == 0);
        _codeForTwo = "";
        ui.Changed();
    }

    /// <summary>He has copied credentials.json himself.</summary>
    private void DrawWaiting(Ui ui, IBackupDesk desk)
    {
        ui.Notice($"{CredentialFile.FileName} comes from another PC. Type in the code of that one to open your keys and sign-ins.", UiTheme.Warn, Shapes.Warning);
        ui.TextBox("Code of the other PC", ref _codeForTwo, "7KQF2-9M2XA-...", _codeIsWrong ? "This code does not open it. Is it the one from that PC?" : "", most: 40, live: true);
        switch (ui.Buttons(("Open it", ButtonLook.Primary), ("I sign in again myself", ButtonLook.Normal)))
        {
            case 0 when _codeForTwo.Length > 0: _codeIsWrong = !desk.EnterCode(_codeForTwo); break;
            case 1: desk.EnterCode(""); break;
            default: return;
        }
        _codeForTwo = "";
        ui.Changed();
    }
}
