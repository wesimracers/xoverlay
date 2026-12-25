using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>
/// The first card of the engineer's page: one line that names the next step until the driver has talked with him, with the button for it right there.
/// Ears, a button to hold, a microphone that hears something, and then the try itself, which needs no game. Nothing of it has to be looked for elsewhere.
/// </summary>
internal sealed class TalkCard
{
    /// <summary>What a search finds.</summary>
    public const string Title = "Talk with him";
    public const string Choose = "Choose the button", TakeAnother = "Take another button", TakeIt = "Use it to talk", Hold = "Hold and speak";
    /// <summary>Seconds. The bar shall follow his voice.</summary>
    private const double Quickly = 0.05;

    private static readonly (string, string) Nothing = ("", "");

    /// <summary>He has pressed this one, and it has another job.</summary>
    private (string Button, string Job) _taken = Nothing;
    /// <summary>What was wrong with the last press. Empty = nothing.</summary>
    private string _wrong = "";
    /// <summary>The mouse holds the button on the page, and he talks because of it.</summary>
    private bool _isHeld, _talks;

    private enum Step : byte { Ears, Button, Microphone, Talk }

    /// <summary>Seconds until the page is drawn again.</summary>
    public double RefreshEvery { get; private set; } = 1;

    /// <returns>True when a setting was changed.</returns>
    public bool Draw(Ui ui, IAppModel app)
    {
        var (desk, buttons) = (app.Service<IEngineerDesk>(), app.Service<IButtonDesk>());
        var (talk, line) = (desk.Talk, TalkButton.Of(app.Settings.Buttons, buttons.Now.Profile));
        var step = NextStep(app, desk, talk, line);
        RefreshEvery = talk.Phase == TalkPhase.Listening ? Quickly : 1;
        var isChoosing = buttons.Now.Listening == ListenFor.Input;
        var changed = false;
        using var card = ui.Card(ui.Filter.Length > 0 ? Title : "");
        if (ui.Filter.Length == 0)
        {
            var asksForButton = isChoosing || step == Step.Button || _taken.Button.Length + _wrong.Length > 0;
            if (asksForButton) DrawButtonStep(ui, app, buttons, isChoosing, number: line is null ? 2 : 0);
            else if (step == Step.Ears) changed |= EarsCard.DrawStep(ui, app);
            else DrawTalk(ui, app, buttons, desk, talk, line!);
            // Until he has come so far there is this one line, and nothing beside it.
            if (asksForButton || step == Step.Ears) return changed;
            ui.Space(8);
        }
        // What the steps have set, for whoever wants it otherwise.
        if (line is not null && ui.RowButton($"You talk with {buttons.Now.NameOf(app.Settings.Buttons, line.Input)}", "It stands on the page Buttons too.", TakeAnother, also: "talk button push")) AskForButton(ui, app, buttons);
        changed |= ui.Choice("Microphone", ref app.Settings.Engineer.Microphone, [("", "As in Windows"), .. desk.Microphones], desk.MicrophoneNote);
        return changed | EarsCard.DrawRows(ui, app);
    }

    private static Step NextStep(IAppModel app, IEngineerDesk desk, TalkNow talk, Mapping? line)
    {
        // While they are on their way he can choose his button already.
        if (!EarsCard.Hears(app) && (line is not null || !EarsCard.IsOnTheWay(app))) return Step.Ears;
        return line is null ? Step.Button : desk.Microphone?.Length == 0 || talk.Trouble.Length > 0 ? Step.Microphone : Step.Talk;
    }

    /// <summary>The line itself, in large letters, and below it what belongs to it.</summary>
    /// <param name="number">Of the three steps, 0 = he has done them all.</param>
    internal static void Say(Ui ui, int icon, Rgba color, int number, string title, string text, Action? below = null)
    {
        var side = ui.Px(56);
        var columns = ui.Split(side, ui.Width - side - ui.Px(16));
        using (columns.Next()) ui.Sign(ui.Take(ui.Px(60)), icon, color);
        using (columns.Next())
        {
            if (number > 0) ui.Paragraph($"Step {number} of 3", UiTheme.Soft, ui.Small);
            ui.Paragraph(title, UiTheme.Strong, ui.Title);
            ui.Paragraph(text);
            ui.Space(6);
            below?.Invoke();
        }
        columns.Done();
    }

    // ---- the button ----

    private void DrawButtonStep(Ui ui, IAppModel app, IButtonDesk buttons, bool isChoosing, int number)
    {
        if (isChoosing)
        {
            Say(ui, Shapes.Keys, UiTheme.Accent, number, "Press the button or key now", "Any button of your wheel, a key or a mouse button. The game sees it too, so take a free one.", () =>
            {
                if (ui.Button("Cancel")) buttons.StopListening();
            });
            return;
        }
        if (_taken is { Button.Length: > 0 } taken)
        {
            Say(ui, Shapes.Keys, UiTheme.Warn, number, "This button has a job already", $"{buttons.Now.NameOf(app.Settings.Buttons, taken.Button)}: {taken.Job}. Take another one, or let it do this from now on.", () =>
            {
                switch (ui.Buttons((TakeAnother, ButtonLook.Primary), (TakeIt, ButtonLook.Normal), ("Cancel", ButtonLook.Quiet)))
                {
                    case 0: AskForButton(ui, app, buttons); break;
                    case 1:
                        Set(ui, app, buttons, taken.Button);
                        ui.Toast($"\"{taken.Job}\" has no button now.", "Undo", app.Undo);
                        break;
                    case 2: _taken = Nothing; break;
                }
            });
            return;
        }
        Say(ui, Shapes.Keys, UiTheme.Accent, number, "Choose the button you hold to talk", "He listens only while you hold it. A button of your wheel is best: you can ask him while you race.", () =>
        {
            if (_wrong.Length > 0) ui.Notice(_wrong, UiTheme.Warn, Shapes.Info);
            if (ui.Button(Choose, ButtonLook.Primary, Shapes.Keys)) AskForButton(ui, app, buttons);
            // He has one already and only wanted another.
            if (number == 0 && ui.Button("Keep the one I have", ButtonLook.Quiet)) _wrong = "";
            if (!EarsCard.IsOnTheWay(app)) return;
            ui.Space(6);
            EarsCard.DrawMeter(ui, app);
        });
    }

    private void AskForButton(Ui ui, IAppModel app, IButtonDesk buttons)
    {
        (_taken, _wrong) = (Nothing, "");
        buttons.Listen(ListenFor.Input, button =>
        {
            const string escape = "Key:Escape";
            var settings = app.Settings.Buttons;
            if (button.Length == 0) _wrong = "Nothing came. Is the wheel switched on and connected?";
            else if (button == escape || TalkButton.Of(settings, buttons.Now.Profile)?.Input == button) return;
            else if (TalkButton.Problem(settings, button) is { } problem) _wrong = problem;
            else if (TalkButton.TakenFor(settings, button, ButtonWords.Jobs(app.Overlays.Select(overlay => (overlay.Spec.Id, overlay.Spec.Title)), app.Settings.Layouts.Select(layout => layout.Name))) is { Length: > 0 } job) _taken = (button, job);
            else Set(ui, app, buttons, button);
        });
        ui.Changed();
    }

    private void Set(Ui ui, IAppModel app, IButtonDesk buttons, string button)
    {
        (_taken, _wrong) = (Nothing, "");
        buttons.Now.Remember(app.Settings.Buttons, button);
        TalkButton.Set(app.Settings.Buttons, button, buttons.Now.Profile);
        app.Save();
        ui.Changed();
    }

    // ---- the talk ----

    private void DrawTalk(Ui ui, IAppModel app, IButtonDesk buttons, IEngineerDesk desk, TalkNow talk, Mapping line)
    {
        var name = buttons.Now.NameOf(app.Settings.Buttons, line.Input);
        var isMissing = InputId.TryParse(line.Input, out var input) && buttons.Now.Missing.Contains(input.Device);
        var isAnswered = talk is { Heard.Length: > 0, Answer.Length: > 0, Trouble.Length: 0, Phase: TalkPhase.Silent or TalkPhase.Speaking };
        // An answer that he can only read is no answer in a car.
        var isDone = isAnswered && desk.Mute.Length == 0;
        var (icon, color, title, text) = talk.Phase switch
        {
            TalkPhase.Listening => (Shapes.Microphone, UiTheme.Accent, "Speak now, then let go", "For example \"How is my fuel?\""),
            TalkPhase.Thinking => (Shapes.Microphone, UiTheme.Accent, "One moment", desk.Crew.Ears == EarsCard.Name && talk.Heard.Length == 0 ? "The first time his ears need some seconds to wake up." : "He works it out."),
            _ when desk.Microphone?.Length == 0 => (Shapes.Warning, UiTheme.Warn, "There is no microphone", "Plug one in, or switch it on in the Windows sound settings. Then hold the button again."),
            _ when talk.Trouble.Length > 0 => (Shapes.Warning, UiTheme.Warn, "He does not hear you", talk.Trouble),
            _ when isAnswered && !isDone => (Shapes.Warning, UiTheme.Warn, "He hears you, but you may not hear him", desk.Mute),
            _ when isDone => (Shapes.Check, UiTheme.Good, "He hears you", $"Hold {name} whenever you want to ask him something. It works like this in the car too."),
            _ when isMissing => (Shapes.Warning, UiTheme.Warn, "Your button is not connected", $"It is {name}. Switch the wheel on, or take another button."),
            _ => (Shapes.Microphone, UiTheme.Accent, $"Hold {name} and say something", "For example \"How is my fuel?\" No game has to run. Without the wheel at hand, hold the button here with the mouse."),
        };
        Say(ui, icon, color, isDone ? 0 : 3, title, text, () =>
        {
            DrawLevel(ui, desk);
            if (talk.Heard.Length > 0) ui.Paragraph($"You: \"{talk.Heard}\"", UiTheme.Strong);
            if (talk.Answer.Length > 0) ui.Paragraph($"He: \"{talk.Answer}\"", UiTheme.Strong);
            if (talk.Heard.Length + talk.Answer.Length > 0) ui.Space(6);
            DrawHold(ui, app);
            DrawWayOut(ui, app, desk.Microphone?.Length == 0 ? "No microphone" : talk.Trouble.Length > 0 ? talk.Trouble : isAnswered ? desk.Mute : "");
        });
    }

    /// <summary>The place in Windows where it is put right. Whoever has closed the microphone to all programs would not look there.</summary>
    private static void DrawWayOut(Ui ui, IAppModel app, string trouble)
    {
        if (Speaks(VoicesState.NoVoice))
        {
            VoicesCard.Draw(ui, app);
            return;
        }
        // His ears or a service that have stopped: there Windows cannot help, and he would look for the fault in the wrong place.
        var (name, place) = Speaks("Privacy") ? ("microphone", "privacy-microphone") : Speaks("volume mixer") ? ("volume", "apps-volume")
            : Speaks("microphone") || Speaks("speaker") || Speaks("sound") ? ("sound", "sound") : ("", "");
        if (name.Length > 0 && ui.Link($"Open the {name} settings of Windows")) ui.Host.OpenLink($"ms-settings:{place}");

        bool Speaks(string of) => trouble.Contains(of, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Which microphone it is, and that it hears something.</summary>
    private static void DrawLevel(Ui ui, IEngineerDesk desk)
    {
        if (desk.Microphone is not { Length: > 0 } name) return;
        var row = ui.Take(ui.Px(26));
        const int pieces = 16;
        var (gap, width, lit) = (ui.Px(2), ui.Px(6), (int)MathF.Round(Math.Clamp(desk.Loudness, 0, 1) * pieces));
        for (var i = 0; i < pieces; i++)
            ui.List.Fill(new Box(row.X + (i * (width + gap)), row.Y + ui.Px(6), width, ui.Px(14)), i < lit ? i >= pieces - 2 ? UiTheme.Warn : UiTheme.Good : UiTheme.Border, ui.Px(1.5f));
        ui.List.Text(row with { X = row.X + (pieces * (width + gap)) + ui.Px(10), Width = row.Width - (pieces * (width + gap)) - ui.Px(10) }, name, ui.Small, UiTheme.Soft);
        ui.Space(4);
    }

    /// <summary>With the mouse the button is held; with the keyboard, or read aloud by a screen reader, one press begins and the next one ends.</summary>
    private void DrawHold(Ui ui, IAppModel app)
    {
        var isPressed = ui.Button(Hold, icon: Shapes.Microphone);
        var isHeld = ui.IsHeld(Hold);
        if (isHeld != _isHeld) Talk(_isHeld = isHeld);
        else if (isPressed) Talk(!_talks);
        else return;
        ui.Changed();

        // The same way as the button on the wheel.
        void Talk(bool on)
        {
            _talks = on;
            app.Do(new AppCommand(CommandKind.Talk, Released: !on));
        }
    }
}
