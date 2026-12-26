using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Gives a job its button right on the card that explains the job. It is one line of the table on the page Buttons, like all others.</summary>
internal sealed class ButtonRow(CommandKind job)
{
    public const string Choose = "Choose the button", TakeAnother = "Take another button", TakeIt = "Use it for this";
    private static readonly (string, string) Nothing = ("", "");
    /// <summary>He has pressed this one, and it has another job.</summary>
    private (string Button, string Job) _taken = Nothing;
    /// <summary>What was wrong with the last press. Empty = nothing.</summary>
    private string _wrong = "";
    /// <summary>This row waits for a press, and the part that reads the wheel has begun to listen for it.</summary>
    private bool _asks, _isHeard;

    /// <param name="what">What it does, as the beginning of a sentence: "You save a clip with".</param>
    /// <param name="without">What stands there as long as there is none.</param>
    public void Draw(Ui ui, IAppModel app, string what, string without)
    {
        var buttons = app.Service<IButtonDesk>();
        // Another card may ask too, or stop it.
        if (buttons.Now.Listening == ListenFor.Input) _isHeard = _asks;
        else if (_isHeard) _asks = _isHeard = false;
        if (_asks)
        {
            ui.Notice("Press the button or key now. Any button of your wheel, a key or a mouse button. The game sees it too, so take a free one.", UiTheme.Accent, Shapes.Keys);
            if (!ui.Button("Cancel")) return;
            buttons.StopListening();
            _asks = _isHeard = false;
            return;
        }
        if (_taken is { Button.Length: > 0 } taken)
        {
            ui.Notice($"This button has a job already. {buttons.Now.NameOf(app.Settings.Buttons, taken.Button)}: {taken.Job}. Take another one, or let it do this from now on.", UiTheme.Warn, Shapes.Keys);
            switch (ui.Buttons((TakeAnother, ButtonLook.Primary), (TakeIt, ButtonLook.Normal), ("Cancel", ButtonLook.Quiet)))
            {
                case 0: Ask(ui, app, buttons); break;
                case 1:
                    Set(ui, app, buttons, taken.Button);
                    ui.Toast($"\"{taken.Job}\" has no button now.", "Undo", app.Undo);
                    break;
                case 2: _taken = Nothing; break;
            }
            return;
        }
        if (_wrong.Length > 0) ui.Notice(_wrong, UiTheme.Warn, Shapes.Info);
        var line = TalkButton.Of(app.Settings.Buttons, buttons.Now.Profile, job);
        if (line is null ? ui.RowButton(without, "A button of your wheel is best, or a key.", Choose, ButtonLook.Primary) : ui.RowButton($"{what} {buttons.Now.NameOf(app.Settings.Buttons, line.Input)}", "It stands on the page Buttons too.", TakeAnother)) Ask(ui, app, buttons);
    }

    private void Ask(Ui ui, IAppModel app, IButtonDesk buttons)
    {
        (_taken, _wrong, _asks, _isHeard) = (Nothing, "", true, false);
        buttons.Listen(ListenFor.Input, button =>
        {
            const string escape = "Key:Escape";
            var settings = app.Settings.Buttons;
            _asks = _isHeard = false;
            if (button.Length == 0) _wrong = "Nothing came. Is the wheel switched on and connected?";
            else if (button == escape || TalkButton.Of(settings, buttons.Now.Profile, job)?.Input == button) return;
            else if (TalkButton.Problem(settings, button, job) is { } problem) _wrong = problem;
            else if (TalkButton.TakenFor(settings, button, ButtonWords.Jobs(app.Overlays.Select(overlay => (overlay.Spec.Id, overlay.Spec.Title)), app.Settings.Layouts.Select(layout => layout.Name)), job) is { Length: > 0 } other) _taken = (button, other);
            else Set(ui, app, buttons, button);
        });
        ui.Changed();
    }

    private void Set(Ui ui, IAppModel app, IButtonDesk buttons, string button)
    {
        (_taken, _wrong) = (Nothing, "");
        buttons.Now.Remember(app.Settings.Buttons, button);
        TalkButton.Set(app.Settings.Buttons, button, buttons.Now.Profile, job);
        app.Save();
        ui.Changed();
    }
}
