using Wsr.Core.Backup;
using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>The way back: choose, look what would change, then bring it back.</summary>
public sealed partial class BackupPage
{
    private string _code = "";
    /// <summary>He has clicked "Take it back", and hears what that does.</summary>
    private bool _takesBack;

    private void DrawBack(Ui ui, IAppModel app, IBackupDesk desk, BackupView view)
    {
        using var card = ui.Card("Bring it back", view.LastGood is null && view.Pcs is { Count: > 0 } ? "There is a backup here already." : "On a new PC, or when something was lost.");
        if (view.Brought is { } brought) DrawBrought(ui, desk, brought);
        if (!_isOfTwo && view.WantsStart && ui.RowButton("The settings of wesimracers are ready", "They take their places when it starts again.", "Start again now", ButtonLook.Primary, enabled: !app.Service<IHelpDesk>().GameRuns)) app.Do(new AppCommand(CommandKind.StartAgain));
        if (!_isOfTwo) foreach (var word in view.After) ui.Notice(word, UiTheme.Accent, Shapes.Info);
        if (view.To == BackupTo.Nowhere)
        {
            ui.Paragraph("Choose above where your backup lies: the same folder, or the same Google Drive.", UiTheme.Soft);
            return;
        }
        if (view.Pcs is null)
        {
            if (ui.Button("Look for my backups", enabled: !_isBusy)) desk.FindBackups();
            return;
        }
        if (view.Pcs.Count == 0)
        {
            ui.Paragraph("There is no backup at this place yet.", UiTheme.Soft);
            return;
        }
        if (view.Pcs.Count > 1)
        {
            var chosen = ui.Chips("pcs", [.. view.Pcs.Select(static pc => $"{pc.Name}, {Moment(pc.Newest)}")], i => view.Pcs[i].Name == view.From);
            if (chosen >= 0 && !_isBusy) desk.From(view.Pcs[chosen].Name);
        }
        else ui.Paragraph($"From \"{view.From}\"", UiTheme.Soft);
        foreach (var row in view.Back)
        {
            if (row.IsLocked) DrawLock(ui, desk, row);
            else DrawRow(ui, desk, row);
        }
        if (view.Back.Count == 0) return;
        ui.Space(6);
        if (view.Work is BackupWork.Fetching or BackupWork.BringingBack)
        {
            ui.Meter(view.Doing.Length > 0 ? $"{(view.Work == BackupWork.Fetching ? "Fetching" : "Bringing back")} {view.Doing}" : "One moment", view.Share, $"{view.Share * 100:F0} %", UiTheme.Accent);
            if (ui.Button("Stop")) desk.Stop();
            return;
        }
        var chosenRows = view.Back.Where(static row => row is { Chosen: not null, IsLocked: false }).ToList();
        if (chosenRows.Count == 0) ui.Paragraph("Choose a day for everything that you want back.", UiTheme.Soft);
        else if (chosenRows.Exists(static row => row.Plan is null))
        {
            if (ui.Button("Look what would change", ButtonLook.Primary, enabled: !_isBusy)) desk.Compare();
            ui.Paragraph("This only looks. Nothing changes on your PC yet.", UiTheme.Soft, ui.Small);
        }
        else
        {
            if (ui.Button($"Bring {(chosenRows.Count == 1 ? chosenRows[0].Name : $"{chosenRows.Count} programs")} back", ButtonLook.Primary, enabled: !_isBusy) && !ui.Doubled) {
                _isOfTwo = false;
                desk.BringBack();
            }
            ui.Paragraph("What is there now is kept, so you can take it back.", UiTheme.Soft, ui.Small);
        }
    }

    private void DrawBrought(Ui ui, IBackupDesk desk, BroughtBack brought)
    {
        var what = brought.Names.Count > 0 ? Format.List(brought.Names) : "Files of your backup";
        if (brought.Trouble.Length > 0) ui.Notice(brought.Trouble, UiTheme.Warn, Shapes.Warning);
        if (brought.Names.Contains(BackupDesk.OwnId) && !_takesBack) ui.Paragraph("Buttons that can start something, scripts, add-ons and what your engineer shall always know wait for your yes, each on its page.", UiTheme.Soft);
        if (!_takesBack)
        {
            if (!ui.RowButton($"Brought back {Moment(brought.At)}", $"{what}. What was there before is kept.", "Take it back", enabled: !_isBusy)) return;
            _takesBack = true;
            ui.Changed();
            return;
        }
        ui.Notice($"{what}: everything becomes what it was before {Moment(brought.At)}. What you have changed since then is not lost, it goes into a folder of its own.", UiTheme.Warn, Shapes.Warning);
        var answer = ui.Buttons(("Yes, take it back", ButtonLook.Primary), ("Leave it", ButtonLook.Normal));
        if (answer < 0) return;
        _takesBack = false;
        ui.Changed();
        if (answer == 0 && !_isBusy) desk.TakeBack();
    }

    private void DrawRow(Ui ui, IBackupDesk desk, ReturnRow row)
    {
        using var own = ui.Scope($"back {row.Name}");
        var choice = row.Chosen ?? DateTime.MinValue;
        IReadOnlyList<(DateTime, string)> days = [(DateTime.MinValue, "Leave it"), .. row.Versions.Select(static made => (made, Format.Capital(Moment(made))))];
        if (ui.Choice(row.Name, ref choice, days, InWords(row)) && !_isBusy) desk.Pick(row.Name, choice == DateTime.MinValue ? null : choice);
        if (row is not { IsOwn: true, Plan: not null, Result: "" }) return;
        // What a backup says about places counts for nothing. He sees it, and decides.
        if (row.Place.Length > 0)
        {
            if (ui.RowButton("It goes to", row.Place, "Another folder", enabled: !_isBusy) && ui.Host.PickFolder($"Where shall {row.Name} go?") is { } other) desk.Put(row.Name, other);
            return;
        }
        ui.Paragraph($"{row.Name} is a folder that you had added yourself. It was in {row.Was}. Where shall it go?", UiTheme.Text);
        var answer = row.CanGoBack ? ui.Buttons(("There again", ButtonLook.Primary), ("Choose a folder", ButtonLook.Normal)) : ui.Buttons(("Choose a folder", ButtonLook.Primary)) is 0 ? 1 : -1;
        if (_isBusy) return;
        if (answer == 0) desk.Put(row.Name, row.Was);
        else if (answer == 1 && ui.Host.PickFolder($"Where shall {row.Name} go?") is { } place) desk.Put(row.Name, place);
    }

    private static string InWords(ReturnRow row)
    {
        if (row.Result.Length > 0) return row.Result;
        if (row.Plan is not { } plan) return "";
        if (row.Running.Count > 0) return $"Close {Format.List(row.Running)} first.";
        if (row is { IsOwn: true, Place: "" }) return $"{Format.Count(plan.Files.Count, "file")}.";
        List<string> words = [];
        void Add(ReturnKind kind, string what)
        {
            if (plan.Count(kind) is > 0 and var count) words.Add($"{count} {what}");
        }
        Add(ReturnKind.New, "new");
        Add(ReturnKind.Other, "different");
        Add(ReturnKind.Same, "the same");
        if (plan.Count(ReturnKind.NoPlace) is > 0 and var lost) words.Add($"{lost} without a place on this PC{(plan.Program.Folders.Any(static folder => folder.At.StartsWith("{steam", StringComparison.Ordinal)) ? ": install the game first" : "")}");
        return $"{Format.Capital(string.Join(", ", words))}.{(plan.Note.Missed.Count > 0 ? $" {plan.Note.Missed.Count} {(plan.Note.Missed.Count == 1 ? "was" : "were")} open in another program on that day, so look for {(plan.Note.Missed.Count == 1 ? "it" : "them")} in an older one." : "")}";
    }

    private void DrawLock(Ui ui, IBackupDesk desk, ReturnRow row)
    {
        ui.Space(6);
        ui.TextBox(row.Name, ref _code, "Your code", "The code from the page in your drawer opens them.", most: 40, live: true);
        if (_code.Length == 0 || !ui.Button("Open them", enabled: !_isBusy)) return;
        desk.Open(_code);
        _code = "";
        ui.Changed();
    }
}
