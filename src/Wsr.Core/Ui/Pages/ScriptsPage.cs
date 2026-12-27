using Wsr.Core.Drawing;
using Wsr.Core.Scripts;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>His own scripts and programs at the right moment, and the links between his folders.</summary>
public sealed class ScriptsPage : Page
{
    public const string Name = "Scripts";
    private const int Most = 200;
    private static readonly int Picture = Shapes.Add("M3 5 L21 5 L21 19 L3 19 Z M6.5 9 L10 12 L6.5 15 M12 15.5 L17 15.5", stroked: true);
    private static readonly (ScriptWhen, string)[] Moments =
        [(ScriptWhen.ByHand, "Only when I say so"), (ScriptWhen.WindowsStarts, "When Windows starts"), (ScriptWhen.GameStarts, "When a game starts"), (ScriptWhen.GameEnds, "When a game has ended"), (ScriptWhen.OnceADay, "Once a day"), (ScriptWhen.OnceAWeek, "Once a week"), (ScriptWhen.StreamStarts, "When I start my stream")];
    private static readonly (DayOfWeek, string)[] Days = [.. Enumerable.Range(1, 7).Select(static day => ((DayOfWeek)(day % 7), ((DayOfWeek)(day % 7)).ToString()))];
    private string _open = "", _note = "", _linkNote = "", _place = "";
    private bool _hasLooked;

    public override string Title => Name;
    public override int Icon => Picture;
    public override double RefreshEvery => 1;
    public override IReadOnlyList<(string What, string Words)> Topics =>
        [("Run a script", "powershell ps1 cmd bat vbs python autohotkey ahk start program autostart startup task schedule"), ("Links between folders", "symlink junction mklink symbolic link another disk")];

    public override void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IScriptDesk>();
        if (!_hasLooked)
        {
            _hasLooked = true;
            desk.LookAtLinks();
        }
        desk.Watch();
        ui.PageTitle(Name, "Your own scripts and programs at the right moment: when Windows starts, when a game starts or ends, once a day, or on a button of your wheel.");
        var rows = desk.Rows;
        DrawList(ui, desk, rows);
        if (rows.FirstOrDefault(row => row.Entry.Id == _open) is { } open) DrawOne(ui, desk, open);
        DrawLinks(ui, desk);
    }

    // ---- the list ----

    private void DrawList(Ui ui, IScriptDesk desk, IReadOnlyList<ScriptRow> rows)
    {
        using var card = ui.Card("Scripts and programs", rows.Count > 1 ? "Those with the same moment start one after the other, from top to bottom. Drag them into your order." : "");
        if (rows.Count == 0) ui.Paragraph("Add a script, or a program that you always need beside your games. Your backup takes the scripts along. They run with your rights, and no AI can add or start one.", UiTheme.Soft);
        var order = rows.Select(static row => row.Entry.Id).ToList();
        if (ui.Filter.Length == 0 && ui.Reorder("scripts", order, 52, (box, i) => DrawRow(ui, desk, box, rows.First(row => row.Entry.Id == order[i])))) desk.Arrange(order);
        ui.Space(6);
        switch (ui.Buttons(("Add a script or a program", rows.Count == 0 ? ButtonLook.Primary : ButtonLook.Normal), ("Add all scripts of a folder", ButtonLook.Normal)))
        {
            case 0 when ui.Host.PickFile("Which script or program?", ScriptFile.Filter) is { } file:
                _note = desk.Add(file);
                if (_note.Length == 0) _open = desk.Rows[^1].Entry.Id;
                break;
            case 1 when ui.Host.PickFolder("The folder with your scripts") is { } folder:
                (var added, _note) = desk.AddFolder(folder);
                if (added > 0) ui.Toast($"{Format.Count(added, "script")} added. {(added == 1 ? "It runs" : "They run")} when you say so: choose the moment for each.");
                break;
        }
        if (_note.Length > 0) ui.Notice(_note, UiTheme.Warn, Shapes.Warning);
    }

    private void DrawRow(Ui ui, IScriptDesk desk, Box box, ScriptRow row)
    {
        var (entry, room) = (row.Entry, box.Inset(0, ui.Px(2)));
        var bin = new Box(room.Right - ui.Px(44), room.Y + ((room.Height - ui.Px(34)) / 2), ui.Px(36), ui.Px(34));
        var pause = bin with { X = bin.X - ui.Px(42) };
        var button = pause with { X = pause.X - ui.Px(42) };
        if (ui.SurfaceAt(room, entry.Name, entry.Id == _open, spare: ui.Px(136)))
        {
            _open = entry.Id == _open ? "" : entry.Id;
            ui.Changed();
        }
        var (words, color) = InWords(row);
        var text = Box.FromEdges(room.X + ui.Px(12), room.Y, button.X - ui.Px(8), room.Bottom);
        ui.List.Text(text with { Y = text.Y + ui.Px(5), Height = ui.Px(20) }, entry.Name, ui.BodyBold, entry.Paused ? UiTheme.Soft : UiTheme.Strong);
        ui.List.Text(text with { Y = text.Y + ui.Px(25), Height = ui.Px(18) }, words, ui.Small, color);
        if (row.IsRunning && !entry.IsProgram)
        {
            if (ui.IconAt(button, $"Stop {entry.Name}", Shapes.Cross, UiTheme.Warn)) desk.Stop(entry.Id);
        }
        else if (ui.IconAt(button, $"Run {entry.Name}", Shapes.Play, UiTheme.Accent, enabled: row is { IsAllowed: true, IsThere: true, IsRunning: false })) desk.Run(entry.Id);
        if (ui.IconAt(pause, entry.Paused ? $"Let {entry.Name} go on" : $"Pause {entry.Name}", Shapes.Pause, entry.Paused ? UiTheme.Warn : null)) desk.Pause(entry.Id, !entry.Paused);
        if (ui.IconAt(bin, $"Remove {entry.Name}", Shapes.Trash)) Remove(ui, desk, entry);
    }

    private static void Remove(Ui ui, IScriptDesk desk, ScriptEntry entry)
    {
        desk.Remove(entry.Id);
        ui.Toast($"{entry.Name} is off the list", "Undo", desk.PutBack);
    }

    private static (string Words, Rgba Color) InWords(ScriptRow row)
    {
        var (entry, state) = (row.Entry, row.State);
        if (!row.IsThere) return ("Its file is not there any more", UiTheme.Bad);
        if (!row.IsAllowed) return ("Waits until you have looked at it", UiTheme.Warn);
        if (row.IsRunning) return ("Running", UiTheme.Accent);
        if (entry.Paused) return ($"Paused, it does not start. It is set to: {Array.Find(Moments, moment => moment.Item1 == entry.When).Item2}", UiTheme.Warn);
        var when = Array.Find(Moments, moment => moment.Item1 == entry.When).Item2 + (entry.Wait > 0 && entry.When != ScriptWhen.ByHand ? $", {entry.Wait} s later" : "");
        var next = row.Next is { } day ? $". Next: {Named(day)}" : "";
        if (state.Last is not { } last) return (when + next, UiTheme.Soft);
        return state.Code == 0 ? ($"{when}. Last time {BackupPage.Moment(last)}, all well{next}", UiTheme.Soft) : ($"{when}. {Format.Capital(BackupPage.Moment(last))}: {Reason(state)}{next}", UiTheme.Bad);
    }

    private static string Named(DateOnly day) => (day.DayNumber - DateOnly.FromDateTime(DateTime.Now).DayNumber) switch { <= 0 => "today, while no game runs", 1 => "tomorrow", _ => $"{day:dddd, d MMMM}" };

    /// <summary>In one line. All of it stands below.</summary>
    private static string Reason(ScriptState state) => state.Code == -1 && state.Said.Length > 0 ? state.Said.Split('\n')[^1].Trim() : $"it ended with {state.Code}";

    // ---- one of them ----

    private void DrawOne(Ui ui, IScriptDesk desk, ScriptRow row)
    {
        var entry = row.Entry;
        using var card = ui.Card(entry.Name, entry.IsProgram ? entry.File : entry.StaysThere ? $"{entry.File}. It uses files beside it, so it stays there. Your backup takes its folder along." : $"{entry.File}, in the folder of this app. Your backup takes it along.");
        using var own = ui.Scope(entry.Id);
        if (!row.IsAllowed && row.IsThere)
        {
            ui.Notice(entry.IsProgram ? "It came with your backup, or something in its folder did. Do you want it to start on this PC?" : "Its file or one beside it has changed, or it came with your backup. Look at it, and let it run when it is what you want.", UiTheme.Warn, Shapes.Warning);
            var pressed = entry.IsProgram ? ui.Buttons(("Let it run", ButtonLook.Primary)) + 1 : ui.Buttons(("Look at it", ButtonLook.Primary), ("Let it run", ButtonLook.Normal));
            if (pressed == 0 && !entry.IsProgram) ui.Host.OpenFile(row.Place);
            else if (pressed == 1 && !ui.Doubled) desk.Allow(entry.Id);
        }
        var changed = ui.TextBox("Name", ref entry.Name, most: 60);
        changed |= ui.Choice("When", ref entry.When, Moments, entry.When == ScriptWhen.ByHand ? $"Here, or on a button: page Buttons, \"Run {entry.Name}\"." : entry.When == ScriptWhen.OnceADay ? "While no game runs." : "");
        if (entry.When == ScriptWhen.OnceAWeek)
            changed |= ui.Choice("From", ref entry.Day, Days, "Its turn is the first day from then on that you use this PC, while no game runs. Once it has ended well it rests until that day comes again, also when you have run it yourself. After a failure it tries again on the next day, three times a week at most.");
        if (entry.When != ScriptWhen.ByHand) changed |= ui.Slider("Wait first", ref entry.Wait, 0, 300, "s", "Counted from that moment, or from the one before it in the list.");
        changed |= ui.TextBox("Words behind it", ref entry.Arguments, "None", entry.IsProgram ? "What stands behind the program in a shortcut, for example --minimize-to-tray. It starts only when it does not run yet." : "Its arguments.", most: Most);
        if (!entry.IsProgram)
        {
            changed |= ui.Toggle("Show its window", ref entry.ShowsWindow, "Off: it works in the background, and you find here what it has said.");
            changed |= ui.Slider("Stop it after", ref entry.Limit, 0, 120, "min", "0 = never.");
        }
        if (changed && entry.Name.Trim().Length > 0) desk.Change(entry);
        if (row.State.Said.Length > 0)
        {
            ui.Space(6);
            ui.Paragraph("What it said last", UiTheme.Soft, ui.Small);
            foreach (var line in row.State.Said.Split('\n').TakeLast(8)) ui.Paragraph(line.Length > 0 ? line : " ", UiTheme.Text, ui.Small);
        }
        ui.Space(6);
        switch (entry.IsProgram ? ui.Buttons(("Take it off the list", ButtonLook.Normal)) + 1 : ui.Buttons(("Open it in the editor", ButtonLook.Normal), ("Take it off the list", ButtonLook.Normal)))
        {
            case 0 when !entry.IsProgram: ui.Host.OpenFile(row.Place); break;
            case 1 when !ui.Doubled: Remove(ui, desk, entry); break;
        }
    }

    // ---- links ----

    private void DrawLinks(Ui ui, IScriptDesk desk)
    {
        using var card = ui.Card("Links between folders", "A game writes into one folder, and the files lie in another, for example on a larger disk. The app remembers the links of your games and programs, says when one leads to nowhere, and makes them again on a new PC.");
        foreach (var row in desk.Links)
        {
            using var own = ui.Scope(row.Link.At);
            var name = row.Link.At.Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal);
            var (words, isWrong) = row.Health switch
            {
                LinkHealth.Good => ($"Leads to {row.Goes}", false),
                LinkHealth.Broken => ($"Leads to {row.Goes}, and that folder is gone. What is written there gets lost.", true),
                LinkHealth.Elsewhere => ($"Leads to {row.Goes} now, before to {row.Link.Target}", true),
                LinkHealth.Missing => ($"Not on this PC. It led to {row.Goes}", true),
                LinkHealth.Covered => ($"A folder stands in its place. The link led to {row.Goes}", true),
                _ => ("This PC has no such folder yet. Is the game installed?", false),
            };
            var first = row.Health == LinkHealth.Broken ? "Make the folder" : "Make the link";
            var (one, bin) = (isWrong ? ui.ButtonWidth(first, -1) + ui.Px(6) : 0, ui.Px(44));
            if (!ui.Row(name, words, (int)MathF.Ceiling((one + bin) / ui.Scale), out var place)) continue;
            var y = place.Y + ((place.Height - ui.Px(34)) / 2);
            if (isWrong && ui.ButtonAt(new Box(place.Right - bin - one, y, one - ui.Px(6), ui.Px(34)), first, ButtonLook.Primary)) _linkNote = desk.Make(row.Link);
            if (!ui.IconAt(new Box(place.Right - bin, y, ui.Px(36), ui.Px(34)), $"Remove {name}", Shapes.Trash)) continue;
            desk.Forget(row.Link);
            ui.Toast($"{name} is off the list. The folder stays as it is.", "Undo", () => desk.PutBack(row.Link));
        }
        if (desk.Links.Count == 0) ui.Paragraph("None found.", UiTheme.Soft);
        if (_linkNote.Length > 0) ui.Notice(_linkNote, UiTheme.Warn, Shapes.Warning);
        ui.Space(6);
        if (!ui.Button("Make a new link", icon: Shapes.Plus)) return;
        if (ui.Host.PickFolder("The folder in which the link shall stand, for example Documents\\iRacing") is not { } inside || ui.Host.PickFolder("The folder it shall lead to. The link gets its name.") is not { } target) return;
        _place = Path.Combine(inside, Path.GetFileName(Path.TrimEndingDirectorySeparator(target)));
        _linkNote = desk.AddLink(_place, target);
        if (_linkNote.Length == 0) ui.Toast($"{_place} leads to {target} now");
    }
}
