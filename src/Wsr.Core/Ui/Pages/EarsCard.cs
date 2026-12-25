using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

public enum EarsStep : byte
{
    Missing, Fetching,
    /// <summary>It goes on by itself.</summary>
    Waiting,
    /// <summary>It does not.</summary>
    Stopped,
    Ready,
}

/// <param name="Text">What it waits for or why it has stopped, for the driver.</param>
/// <param name="Share">How much of it is here, 0..1.</param>
/// <param name="Size">All of it, in bytes.</param>
public sealed record EarsState(EarsStep Step, string Text = "", float Share = 0, long Size = 0);

/// <summary>The free ears of this PC, as the page needs them. The app implements it; everything returns at once.</summary>
public interface IEarsDesk
{
    /// <summary>MB that the app needs with them at most. Usually it is 800, more after a long sentence.</summary>
    const int NeedsMb = 1000;

    EarsState State { get; }

    /// <summary>Bytes that have to be made free on the drive first, 0 = there is room.</summary>
    long Lacks { get; }

    void Get();

    /// <summary>Ends the download or takes them away again. Nothing of them stays.</summary>
    void Remove();

    /// <summary>To try them: they listen while this is on.</summary>
    void Listen(bool on);

    bool IsListening { get; }

    /// <summary>What they have heard at the last try, or why they have not. Empty = nobody has tried yet, or they are still thinking.</summary>
    string Heard { get; }
}

/// <summary>The free ears on the page of the engineer: what they are and what they cost, one button, and a try.</summary>
internal sealed class EarsCard
{
    /// <summary>How the crew on the page calls them.</summary>
    public const string Name = "This PC";
    public const string Title = "Talk with him for free";
    private const string Hold = "Hold and speak";
    private bool _isHeld;

    /// <returns>True when a setting was changed.</returns>
    public bool Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IEarsDesk>();
        if (desk.State.Step == EarsStep.Ready) return DrawReady(ui, app, desk);
        DrawMissing(ui, app, desk, desk.State);
        return false;
    }

    private static void DrawMissing(Ui ui, IAppModel app, IEarsDesk desk, EarsState state)
    {
        using var card = ui.Card(Title, "Hold a button and ask him about your fuel, the gaps or your stop. He hears you on this PC, without a key and without internet, and your voice stays here. It costs nothing but a download of 680 MB and about 800 MB of memory while you drive.");
        var limit = app.Settings.Limits.MaxMemoryMb;
        if (state.Step is EarsStep.Fetching or EarsStep.Waiting)
        {
            const int mb = 1_000_000;
            ui.Meter("On its way", state.Share, $"{(int)(state.Share * state.Size / mb)} of {state.Size / mb} MB", UiTheme.Accent);
            ui.Paragraph(state.Text.Length > 0 ? state.Text : "You can go on with everything else. While a game runs it waits.", UiTheme.Soft, ui.Small);
            ui.Space(6);
            if (ui.Button("Cancel")) desk.Remove();
            return;
        }
        if (state.Text.Length > 0) ui.Notice(state.Text, UiTheme.Warn, Shapes.Warning);
        if (limit < IEarsDesk.NeedsMb)
        {
            ui.Notice($"Your limit for memory on the page General is {limit} MB. With his ears the app needs up to {IEarsDesk.NeedsMb} MB, so he could not use them.", UiTheme.Warn, Shapes.Info);
            if (!ui.Button("Raise the limit to 2 GB")) return;
            app.Settings.Limits.MaxMemoryMb = 2048;
            app.Save();
        }
        else if (desk.Lacks is > 0 and var lacks) ui.Notice($"There is not enough room on the drive. Please make {Math.Ceiling(lacks / 1e6):F0} MB free first.", UiTheme.Warn, Shapes.Info);
        else if (ui.Button(state.Step == EarsStep.Stopped ? "Try again" : "Get his free ears", ButtonLook.Primary)) desk.Get();
        if (state is { Step: EarsStep.Stopped, Share: > 0 } && ui.Button("Remove what has arrived")) desk.Remove();
    }

    private bool DrawReady(Ui ui, IAppModel app, IEarsDesk desk)
    {
        using var card = ui.Card("His free ears");
        var changed = false;
        if (app.Service<IEngineerDesk>().Crew.Ears is { Length: > 0 } other && other != Name)
        {
            changed = ui.RowButton($"{other} hears you now", "His ears on this PC are free, and your voice stays here.", "Use them");
            if (changed) app.Settings.Engineer.Ears = new() { Provider = "pc" };
        }
        if (!app.Settings.Buttons.Has(CommandKind.Talk) && ui.RowButton("You have no button to talk with him yet", "He listens only while you hold it.", "Choose a button")) ui.GoTo = "Buttons";
        if (ui.RowButton("They are on this PC", "Ask him about fuel, gaps, laps, tyres, stops or rain. They take about 800 MB of memory while you drive.", "Remove"))
        {
            desk.Remove();
            // Nobody else may have been chosen: then whoever can listen does it, or nobody.
            if (app.Settings.Engineer.Ears.Provider == "pc") (changed, app.Settings.Engineer.Ears.Provider) = (true, "");
            ui.Toast("Removed. You can get them again at any time.");
        }
        DrawTry(ui, desk);
        return changed;
    }

    /// <summary>With the mouse the button is held; with the keyboard, or read aloud by a screen reader, one press begins and the next one ends.</summary>
    private void DrawTry(Ui ui, IEarsDesk desk)
    {
        var help = desk.IsListening ? "Speak now, then let go." : desk.Heard.Length > 0 ? desk.Heard : "Hold the button and say something, for example \"How is my fuel?\"";
        if (!ui.Row("Try them", help, 190, out var place)) return;
        var isPressed = ui.ButtonAt(place.Inset(0, (place.Height - ui.Px(34)) / 2), Hold, icon: Shapes.Microphone);
        var isHeld = ui.IsHeld(Hold);
        if (isHeld != _isHeld) desk.Listen(_isHeld = isHeld);
        else if (isPressed) desk.Listen(!desk.IsListening);
        else return;
        ui.Changed();
    }
}
