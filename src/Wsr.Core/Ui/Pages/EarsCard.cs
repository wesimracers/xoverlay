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
}

/// <summary>The free ears on the page of the engineer: what they are and what they cost, and one button. Belongs to <see cref="TalkCard"/>.</summary>
internal static class EarsCard
{
    /// <summary>How the crew on the page calls them.</summary>
    public const string Name = "This PC";
    private const string Get = "Get his free ears", Use = "Use his free ears";

    /// <summary>Somebody hears the driver when he holds the button: a service with his key, or this PC.</summary>
    public static bool Hears(IAppModel app) => app.Service<IEngineerDesk>().Crew.Ears.Length > 0
        // Whoever has just got them is not told a second later that they are missing.
        || (app.Service<IEarsDesk>().State.Step == EarsStep.Ready && app.Settings.Engineer.Ears.Provider is "" or "pc");

    public static bool IsOnTheWay(IAppModel app) => app.Service<IEarsDesk>().State.Step is EarsStep.Fetching or EarsStep.Waiting;

    /// <summary>Nobody hears him yet: the first step.</summary>
    /// <returns>True when a setting was changed.</returns>
    public static bool DrawStep(Ui ui, IAppModel app)
    {
        var desk = app.Service<IEarsDesk>();
        var changed = false;
        if (IsOnTheWay(app))
        {
            TalkCard.Say(ui, Shapes.Microphone, UiTheme.Accent, 1, "His ears are on their way", desk.State.Text.Length > 0 ? desk.State.Text : "You can go on with everything else. While a game runs the download waits.", () =>
            {
                DrawMeter(ui, app);
                if (ui.Button("Cancel")) desk.Remove();
            });
            return false;
        }
        // Whoever has just pasted a key would take it for an answer to everything.
        var brain = AiService.All.FirstOrDefault(service => !service.Listens && app.Service<ISecretStore>().Has(service.Id));
        TalkCard.Say(ui, Shapes.Microphone, UiTheme.Accent, 1, "He cannot hear you yet: get his free ears",
            (brain is null ? "" : $"{brain.Name} lets him think, but it cannot hear. ") + "With them you hold a button and ask him about your fuel, the gaps or your stop. He hears you on this PC, without a key and without internet, and your voice stays here. "
            + "It costs nothing but a download of 680 MB and about 800 MB of memory while you drive.", () =>
            {
                changed = DrawGet(ui, app, desk);
                ui.Paragraph("Or paste a key for ChatGPT, Gemini or Grok below: then that service hears you.", UiTheme.Soft, ui.Small);
            });
        return changed;
    }

    /// <summary>The button, or what stands in its way.</summary>
    private static bool DrawGet(Ui ui, IAppModel app, IEarsDesk desk)
    {
        var (state, limit) = (desk.State, app.Settings.Limits.MaxMemoryMb);
        if (state.Text.Length > 0) ui.Notice(state.Text, UiTheme.Warn, Shapes.Warning);
        if (limit < IEarsDesk.NeedsMb)
        {
            ui.Notice($"Your limit for memory on the page General is {limit} MB. With his ears the app needs up to {IEarsDesk.NeedsMb} MB, so he could not use them.", UiTheme.Warn, Shapes.Info);
            if (!ui.Button("Raise the limit to 2 GB", ButtonLook.Primary)) return false;
            app.Settings.Limits.MaxMemoryMb = 2048;
            return true;
        }
        if (state.Step != EarsStep.Ready && desk.Lacks is > 0 and var lacks) ui.Notice($"There is not enough room on the drive. Please make {Math.Ceiling(lacks / 1e6):F0} MB free first.", UiTheme.Warn, Shapes.Info);
        else if (ui.Button(state.Step switch { EarsStep.Ready => Use, EarsStep.Stopped => "Try again", _ => Get }, ButtonLook.Primary, Shapes.Microphone))
        {
            if (state.Step != EarsStep.Ready) desk.Get();
            // He had chosen a service that has no key: it would go on being asked, and he would stay deaf.
            if (app.Service<IEngineerDesk>().Crew.Ears.Length > 0 || app.Settings.Engineer.Ears.Provider is "" or "pc") return false;
            app.Settings.Engineer.Ears = new();
            return true;
        }
        if (state is { Step: EarsStep.Stopped, Share: > 0 } && ui.Button("Remove what has arrived")) desk.Remove();
        return false;
    }

    public static void DrawMeter(Ui ui, IAppModel app)
    {
        const int mb = 1_000_000;
        var state = app.Service<IEarsDesk>().State;
        ui.Meter("His free ears", state.Share, $"{(int)(state.Share * state.Size / mb)} of {state.Size / mb} MB", UiTheme.Accent);
    }

    /// <summary>He can be heard already: where they are, and how they go away again. Or that they would be free, for whoever pays a service.</summary>
    /// <returns>True when a setting was changed.</returns>
    public static bool DrawRows(Ui ui, IAppModel app)
    {
        const string words = "free ears speech recognition offline";
        var (desk, engineer, other) = (app.Service<IEarsDesk>(), app.Settings.Engineer, app.Service<IEngineerDesk>().Crew.Ears);
        var isOther = other.Length > 0 && other != Name;
        if (IsOnTheWay(app))
        {
            DrawMeter(ui, app);
            if (ui.RowButton("They are on their way", desk.State.Text.Length > 0 ? desk.State.Text : "While a game runs the download waits.", "Cancel", also: words)) desk.Remove();
            return false;
        }
        if (desk.State.Step != EarsStep.Ready)
        {
            if (!isOther && ui.Filter.Length == 0) return false;
            var isStopped = desk.State.Step == EarsStep.Stopped;
            if (!ui.RowButton(isOther ? $"{other} hears you" : "Free ears", isStopped ? desk.State.Text : "Free ears on this PC cost nothing, and your voice stays here. A download of 680 MB, and about 800 MB of memory while you drive.",
                isStopped ? "Try again" : Get, enabled: app.Settings.Limits.MaxMemoryMb >= IEarsDesk.NeedsMb && desk.Lacks == 0, also: words)) return false;
            desk.Get();
            return false;
        }
        if (isOther && ui.RowButton($"{other} hears you now", "His ears on this PC are free, and your voice stays here.", "Use them", also: words))
        {
            engineer.Ears = new() { Provider = "pc" };
            return true;
        }
        if (!ui.RowButton("His free ears are on this PC", "They take about 800 MB of memory while you drive.", "Remove", also: words)) return false;
        desk.Remove();
        ui.Toast("Removed. You can get them again at any time.");
        // Nobody else may have been chosen: then whoever can listen does it, or nobody.
        if (engineer.Ears.Provider != "pc") return false;
        engineer.Ears.Provider = "";
        return true;
    }
}
