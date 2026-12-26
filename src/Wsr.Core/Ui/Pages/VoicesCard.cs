using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

public enum VoicesStep : byte
{
    /// <summary>He has a voice for every language he can speak, or nobody knows yet.</summary>
    Complete,
    Missing,
    /// <summary>Windows asks the driver, or puts them in.</summary>
    Working,
    /// <summary>They are on this PC, but a program that runs already does not see them.</summary>
    NeedsApp,
    NeedsWindows,
    Failed,
}

/// <param name="Languages">Those without a voice, "Portuguese and Spanish".</param>
/// <param name="Megabytes">To download for them, about.</param>
/// <param name="Text">How it has ended, for the driver.</param>
public sealed record VoicesState(VoicesStep Step, string Languages = "", int Megabytes = 0, string Text = "")
{
    /// <summary>What is wrong when he shall speak a language and nobody can: the row with the button stands below it.</summary>
    public const string NoVoice = "Windows has no voice for this language.";
}

/// <summary>The voices of Windows for the languages of the engineer, as the page needs them. The app implements it; everything returns at once.</summary>
public interface IVoiceDesk
{
    VoicesState State { get; }
    /// <summary>Lets Windows put in what is missing. Windows asks the driver first.</summary>
    void Install();
    void OpenSettings();
}

/// <summary>
/// A Windows in English has only English voices, and Portuguese in one of them sounds like a foreigner who reads aloud. One button puts the missing ones in, in one go
/// for all languages.
/// </summary>
internal static class VoicesCard
{
    private const string Words = "voice language accent portuguese spanish english install add";

    public static void Draw(Ui ui, IAppModel app)
    {
        var desk = app.Service<IVoiceDesk>();
        var state = desk.State;
        var title = $"Voices for {state.Languages}";
        switch (state.Step)
        {
            case VoicesStep.Missing:
                var about = $"Windows has none here, so he would read {state.Languages} with a foreign accent. Microsoft's voices are free: about {state.Megabytes} MB to download, and they work without internet. "
                    + "Windows asks once and names \"Dism Image Servicing Utility\", its own part for this: choose Yes. Your Windows language and your keyboard stay as they are.";
                if (ui.RowButton(title, state.Text.Length > 0 ? $"{state.Text} {about}" : about, "Install", ButtonLook.Primary, also: Words)) desk.Install();
                break;
            case VoicesStep.Working: ui.Value(title, "Windows is at work", UiTheme.Accent, "This takes some minutes, on some PCs much longer. You can go on with everything else, and close this window."); break;
            case VoicesStep.NeedsApp:
                if (ui.RowButton("The new voices are on this PC", "wesimracers has to start again to see them.", "Start again", ButtonLook.Primary, also: Words)) app.Do(new AppCommand(CommandKind.StartAgain));
                break;
            case VoicesStep.NeedsWindows: ui.Value(title, "Restart Windows", UiTheme.Warn, state.Text); break;
            case VoicesStep.Failed:
                if (ui.RowButton(title, state.Text, "Try again", also: Words)) desk.Install();
                if (ui.RowButton("Or add them by hand", "In the Windows settings choose Add voices. Type Portuguese and select Brazil and Portugal, type Spanish and select Spain and Mexico, then choose Add and wait some minutes.", "Open settings", also: Words)) desk.OpenSettings();
                break;
            case VoicesStep.Complete when state.Text.Length > 0 && ui.Filter.Length == 0: ui.Notice(state.Text, UiTheme.Good, Shapes.Check); break;
        }
    }
}
