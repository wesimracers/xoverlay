using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>One kind of file that the app keeps, for the list of what lies where.</summary>
/// <param name="What">In a few words what is in it.</param>
/// <param name="Folder">The folder to open for it.</param>
public sealed record FilePlace(string Name, string What, string Folder);

/// <summary>Where everything lies that the app writes after its install, and the way to another folder. The app implements it.</summary>
public interface IFolderDesk
{
    /// <summary>The folder with all of it.</summary>
    string Home { get; }
    /// <summary>False where the place is given: beside a program on a stick, or in a test run.</summary>
    bool CanMove { get; }
    IReadOnlyList<FilePlace> Places { get; }
    /// <summary>Where all of it shall lie. Empty = it stays.</summary>
    string MovesTo { get; }
    /// <summary>Everything is copied there, and the next start uses it.</summary>
    bool WaitsForStart { get; }
    /// <summary>Bytes that are there, and bytes in all, while it copies.</summary>
    (long Done, long All) Copied { get; }
    /// <summary>What the driver has to know about the last move, empty when nothing.</summary>
    string Note { get; }
    /// <returns>Why this folder cannot take it. Empty = the copy begins.</returns>
    string MoveTo(string folder);
    /// <summary>He has changed his mind before the next start.</summary>
    void Stay();
    /// <summary>The folder with what lay in the old place before the last move, and how much that is. Empty = none.</summary>
    (string Folder, long Bytes) Before { get; }
    void DeleteBefore();
}

/// <summary>What lies where, each with a button that opens its folder, and one folder for all of it that the driver may choose.</summary>
internal sealed class FoldersCard
{
    public const string Title = "Where your files are";
    private const string Words = "folder path location directory data settings.json credentials.json backup by hand copy move disk drive save where";
    private string _note = "";
    private bool _asks;

    public void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IFolderDesk>();
        using var card = ui.Card(Title, "Everything that wesimracers has written since its install lies in one folder. Copy that folder, and you have a backup made by hand.");
        if (ui.RowButton("All of it", desk.Home, "Open the folder", also: Words)) ui.Host.OpenLink(desk.Home);
        foreach (var place in desk.Places)
        {
            using var own = ui.Scope(place.Name);
            if (ui.RowButton(place.Name, $"{place.What} {place.Folder}", "Open", also: Words)) ui.Host.OpenLink(place.Folder);
        }
        if (!desk.CanMove) return;
        ui.Space(6);
        if (desk.MovesTo.Length == 0)
        {
            if (ui.RowButton("Another folder for all of it", "On a disk of this PC. Everything is copied there while no game runs, and the next start uses it. What lies here now stays until you delete it.", "Choose a folder", also: Words)
                && ui.Host.PickFolder("Where shall all files of wesimracers lie?") is { } folder) _note = desk.MoveTo(folder);
        }
        else if (desk.WaitsForStart)
        {
            ui.Notice($"Everything is copied to {desk.MovesTo}. From its next start on wesimracers uses that folder.", UiTheme.Accent, Shapes.Info);
            switch (ui.Buttons(("Start again now", ButtonLook.Primary), ("Leave it where it is", ButtonLook.Normal)))
            {
                case 0 when !app.Service<IHelpDesk>().GameRuns: app.Do(new AppCommand(CommandKind.StartAgain)); break;
                case 0: _note = "A game is running. Do this after the race."; break;
                case 1: Stay(desk); break;
            }
        }
        else
        {
            var (done, all) = desk.Copied;
            ui.Value("Copying to", desk.MovesTo, help: all > 0 ? $"{DebugState.InWords(done)} of {DebugState.InWords(all)}. It rests while a game runs." : "It begins when no game runs.");
            if (ui.Button("Leave it where it is")) Stay(desk);
        }
        var note = _note.Length > 0 ? _note : desk.Note;
        if (note.Length > 0) ui.Notice(note, UiTheme.Warn, Shapes.Warning);
        DrawBefore(ui, desk);
    }

    private void Stay(IFolderDesk desk)
    {
        var there = desk.MovesTo;
        desk.Stay();
        _note = $"Everything stays where it is. What was copied to {there} lies there still: delete it when you like.";
    }

    /// <summary>The old content after a move. It is deleted only by his own hand, and only after a second click.</summary>
    private void DrawBefore(Ui ui, IFolderDesk desk)
    {
        var (folder, bytes) = desk.Before;
        if (folder.Length == 0) return;
        using var own = ui.Scope("before");
        var size = bytes < 1 << 20 ? "under 1 MB" : DebugState.InWords(bytes);
        if (!_asks)
        {
            if (ui.RowButton("From before the move", $"{folder}, {size}. Nobody uses it any more.", "Delete it")) _asks = true;
            return;
        }
        switch (ui.Buttons(($"Delete {size} for good", ButtonLook.Danger), ("Keep it", ButtonLook.Normal)))
        {
            case 0:
                _asks = false;
                desk.DeleteBefore();
                ui.Toast("Deleted");
                break;
            case 1: _asks = false; break;
        }
    }
}
