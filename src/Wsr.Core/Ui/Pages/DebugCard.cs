using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What "Debug" has saved so far.</summary>
/// <param name="PerHour">Bytes that an hour in a game takes, by what was really written. 0 = nobody knows yet.</param>
/// <param name="Problem">Why nothing is saved although it should be, for the driver. Empty = all is well.</param>
public sealed record DebugState(long Bytes, double PerHour = 0, string Problem = "")
{
    public static readonly DebugState Nothing = new(0);

    public string Size => Bytes == 0 ? "nothing yet" : InWords(Bytes);

    /// <summary>"120 MB", "1.2 GB".</summary>
    public static string InWords(double bytes) => bytes / 1048576 is < 999.5 and var mb ? $"{Math.Max(1, mb):F0} MB" : $"{bytes / 1048576 / 1000:F1} GB";
}

/// <summary>The files that "Debug" writes. The app implements it.</summary>
public interface IDebugDesk
{
    DebugState State { get; }

    string Folder { get; }

    /// <summary>All of them, for good. What is written while a session runs goes on.</summary>
    void Delete();
}

/// <summary>The switch that keeps everything for finding a fault, how much that is by now, and the way to be rid of it.</summary>
internal sealed class DebugCard
{
    private const string Delete = "Delete", Words = "debug=enabled log recording saved saving microphone audio sound transcription telemetry data storage stutter";
    /// <summary>Megabytes. Until his own hours say it better.</summary>
    private const double UsualHour = 100;
    private static readonly (int, string)[] Most = [(1000, "1 GB"), (2000, "2 GB"), (5000, "5 GB"), (10000, "10 GB"), (20000, "20 GB"), (50000, "50 GB")];
    /// <summary>He has switched it off, or wants to delete the files: is he sure?</summary>
    private bool _asks;

    /// <returns>True when a setting was changed.</returns>
    public bool Draw(Ui ui, IAppModel app)
    {
        var (limits, desk) = (app.Settings.Limits, app.Service<IDebugDesk>());
        var state = desk.State;
        using var card = ui.Card("Debug");
        var hour = DebugState.InWords(state.PerHour > 0 ? state.PerHour : UsualHour * 1048576);
        var changed = ui.Toggle("Keep everything for finding a fault", ref limits.Debug, "The game's own data with the names of all drivers, your voice and what was understood of it, every word of your engineer and why he kept quiet, "
            + $"what an AI was asked, what the overlays showed, and the log. Never keys, never the chat. It stays on this PC. An hour in a game takes about {hour}, so switch it off when you have what you need.", Words);
        if (changed) _asks = !limits.Debug;
        if (limits.Debug && state.Problem.Length > 0) ui.Notice(state.Problem, UiTheme.Warn, Shapes.Warning);
        if (state.Bytes > 0 && _asks) Ask(ui, desk, state);
        else if (state.Bytes > 0 || limits.Debug) DrawFiles(ui, desk, state);
        if (limits.Debug) changed |= ui.Choice("Use at most", ref limits.DebugMaxMb, Ui.OrNow(Most, limits.DebugMaxMb, "0 MB"), "The oldest sessions go first.");
        return changed;
    }

    private void DrawFiles(Ui ui, IDebugDesk desk, DebugState state)
    {
        switch (TwoButtons(ui, $"Saved so far: {state.Size}", "One folder for each session. Begin with talk.txt in it.", "Open the folder", ButtonLook.Normal, Delete, enabled: state.Bytes > 0))
        {
            case 0: ui.Host.OpenLink(desk.Folder); break;
            case 1: _asks = true; break;
        }
    }

    /// <summary>In the place of "Delete" stands "Keep" now: a second click by mistake costs nothing.</summary>
    private void Ask(Ui ui, IDebugDesk desk, DebugState state)
    {
        using var other = ui.Scope("sure");
        var answer = TwoButtons(ui, $"Delete what was saved ({state.Size})?", "For good. The recordings of your races stay.", Delete, ButtonLook.Danger, "Keep");
        if (answer < 0) return;
        _asks = false;
        if (answer > 0) return;
        desk.Delete();
        ui.Toast("Deleted");
    }

    /// <returns>The number of the one that was pressed, or -1.</returns>
    private static int TwoButtons(Ui ui, string title, string help, string left, ButtonLook look, string right, bool enabled = true)
    {
        var (gap, first, second) = (ui.Px(8), ui.ButtonWidth(left, -1), ui.ButtonWidth(Delete, -1));
        if (!ui.Row(title, help, (int)MathF.Ceiling((first + gap + second) / ui.Scale), out var place, Words)) return -1;
        var box = new Box(place.Right - second - gap - first, place.Y + ((place.Height - ui.Px(34)) / 2), first, ui.Px(34));
        var pressed = ui.ButtonAt(box, left, look, enabled: enabled) ? 0 : -1;
        return ui.ButtonAt(new Box(place.Right - second, box.Y, second, box.Height), right, enabled: enabled) ? 1 : pressed;
    }
}
