using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>The ticks before a corner, for the page that switches them on.</summary>
public interface ICueDesk
{
    /// <summary>What is wrong with the speaker and what to do. Empty when all is well.</summary>
    string Problem { get; }
    /// <summary>The id of the speaker that is used now. Each has its own delay, see <see cref="EngineerSettings.SpeakerDelays"/>.</summary>
    string Speaker { get; }
    /// <summary>Milliseconds that this kind of speaker usually needs.</summary>
    int UsualDelay { get; }
    /// <summary>Plays one countdown with the settings of this moment. Returns when its last tick is heard, on the clock of <see cref="IUiHost.Clock"/>.</summary>
    double LetMeHear();
}

/// <summary>
/// Driving against another lap: which one and why, help on the screen and by sound, and where the time is. The corners stand there
/// by what they are worth, and one of them is open as a graph.
/// </summary>
public sealed partial class TargetPage : Page
{
    /// <summary>Seconds. A corner worth less than this is not worth a line.</summary>
    private const float Little = 0.02f;
    /// <summary>Seconds of the countdown that are shown before and after the line while it plays.</summary>
    private const float HeardAhead = 1.6f, HeardBehind = 0.8f;

    /// <summary>Where the corner begins that is open, and the one that another page has asked for.</summary>
    private float _open = float.NaN, _asked = float.NaN;
    /// <summary>The name in the box, and which corner it belongs to with which name.</summary>
    private string _name = "";
    private (float From, string Own) _named = (float.NaN, "");
    private double _heardAt = double.NegativeInfinity, _drawnAt = double.NegativeInfinity;
    private bool _isAskingBought;

    /// <summary>The place on the lap whose corner another page wants to see open, with the cursor in the box for its name. Lives with the window, see <see cref="Ui.Kept"/>.</summary>
    internal sealed class Wish
    {
        public float Place = float.NaN;
    }

    public const string Name = "Target lap";
    public override string Title => Name;
    public override IReadOnlyList<(string What, string Words)> Topics => [("Your own names for corners", "corner turn curve bend call rename")];
    public override int Icon => Shapes.Stopwatch;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var (laps, view, settings) = (app.Service<ITargetLaps>(), app.Service<TargetWatch>().Now, app.Settings.Race.Target);
        // Whoever comes back to the page may have put a file into the folder meanwhile.
        if (ui.Host.Clock - _drawnAt > 3 * RefreshEvery) laps.Look();
        _drawnAt = ui.Host.Clock;
        if (ui.Filter.Length == 0)
        {
            ui.PageTitle(Title, view.Car.Length > 0 ? $"{view.Car}, {view.Track}" : "");
            if (view.Car.Length == 0)
            {
                ui.Paragraph(HasFiles(app) ? "Get into a car once. The app then finds the lap files for this car and track by itself, and the fastest one becomes your target. Without a file it is your own best lap."
                    : "Get into a car once. Your best clean lap there becomes your target.");
                ui.Space();
            }
        }
        DrawLap(ui, app, laps, view, settings);
        // As soon as he has driven, the comparison is what he comes for. Before that he looks for the switches.
        if (view.IsCompared) DrawCorners(ui, app, laps, view);
        DrawHelp(ui, app, settings, view);
        if (!view.IsCompared) DrawCorners(ui, app, laps, view);
    }

    // ---- which lap ----

    /// <summary>Only iRacing has lap files.</summary>
    private static bool HasFiles(IAppModel app) => app.Status.Sim is not (Sim.LeMansUltimate or Sim.RFactor2);

    private void DrawLap(Ui ui, IAppModel app, ITargetLaps laps, TargetView view, TargetSettings settings)
    {
        using var card = ui.Card(ui.Filter.Length > 0 ? "The lap" : "");
        var (now, fitting) = (laps.Now, laps.Fitting);
        if (ui.Filter.Length == 0 && view.Car.Length > 0) DrawNow(ui, now, fitting, view, settings, HasFiles(app));
        if (ui.Filter.Length == 0 && laps.Problem.Length > 0) ui.Notice(laps.Problem, UiTheme.Warn, Shapes.Info);
        // What was chosen for another car or track is not in this list: there the fastest one counts.
        var lap = settings.Lap == TargetSettings.None || fitting.Any(one => one.Id == settings.Lap) ? settings.Lap : "";
        IReadOnlyList<(string, string)> choices = [("", "Always the fastest lap"), .. fitting.Select(one => (one.Id, NameOf(one))), (TargetSettings.None, "No target")];
        if (ui.Choice("Drive against", ref lap, choices))
        {
            settings.Lap = lap;
            app.Save();
        }
        if (now is { Bought: true } || (ui.Filter.Length > 0 && settings.BoughtAllowed)) DrawBought(ui, app, settings);
        if (!HasFiles(app)) return;
        if (ui.RowButton("A lap file from somewhere else", "A best lap of iRacing (.blap) or a telemetry file (.ibt). Files in iRacing's own folders are found without this.", "Add a file") && ui.Host.PickFile("Add a lap", "Laps|*.blap;*.ibt") is { } file) laps.Add(file);
    }

    private static void DrawNow(Ui ui, TargetChoice? now, IReadOnlyList<TargetChoice> fitting, TargetView view, TargetSettings settings, bool hasFiles)
    {
        if (now is null)
        {
            ui.Paragraph(settings.Lap == TargetSettings.None ? "You drive without a target." : "There is no lap to drive against yet.", UiTheme.Strong, ui.Title);
            if (settings.Lap != TargetSettings.None) ui.Paragraph(hasFiles ? "Drive one clean lap, or put a lap file into the folder of this car, below Documents\\iRacing\\setups. It is found the next time you get into the car." : "Drive one clean lap.");
            ui.Space();
            return;
        }
        Span<char> buffer = stackalloc char[16];
        var large = ui.Big(44);
        var time = Format.LapTime(buffer, now.Time).ToString();
        var left = (int)MathF.Ceiling(large.Measure(time)) + ui.Px(24);
        var columns = ui.Split(left, Math.Max(1, ui.Width - ui.Px(16) - left));
        using (columns.Next())
        {
            var place = ui.Take(ui.Px(56));
            ui.List.Text(place, time, large, UiTheme.Strong);
            ui.Describe(ui.Id("time"), UiRole.Text, $"The target lap: {time}", place, focusable: false);
        }
        using (columns.Next())
        {
            ui.Space(6);
            ui.Paragraph(now.Source == TargetSource.OwnBest ? "Your own best lap here" : now.Driver.Length > 0 ? now.Driver : now.Name, UiTheme.Strong, ui.Heading);
            ui.Paragraph(WhyThis(now, fitting, settings, hasFiles) + (view.IsWet ? " It is a lap in the dry, so it says nothing while the road is wet." : ""), UiTheme.Soft);
        }
        columns.Done();
        ui.Space();
    }

    private static string WhyThis(TargetChoice now, IReadOnlyList<TargetChoice> fitting, TargetSettings settings, bool hasFiles)
    {
        var files = fitting.Count(one => one.Source != TargetSource.OwnBest);
        var why = settings.Lap == now.Id ? "You have chosen it."
            : now.Source == TargetSource.OwnBest ? files switch { 0 => hasFiles ? "There is no lap file for this car and track." : "Every faster clean lap takes its place.", 1 => "It is faster than the only lap file for this car and track.", _ => $"It is faster than all {files} lap files for this car and track." }
            : files > 1 ? $"The fastest of {files} lap files for this car and track." : "The only lap file for this car and track.";
        return now.Build is { } build ? $"{why} Driven with iRacing of {build:d MMM yyyy}." : why;
    }

    private static string NameOf(TargetChoice lap)
    {
        Span<char> buffer = stackalloc char[16];
        return $"{Format.LapTime(buffer, lap.Time)}  {(lap.Source == TargetSource.OwnBest ? "Your own best lap" : string.Join(", ", new[] { lap.Driver, lap.Name }.Where(part => part.Length > 0)))}";
    }

    /// <summary>A lap that somebody sells is like a bought setup: the first time it is switched on the rules of the shop come first.</summary>
    private void DrawBought(Ui ui, IAppModel app, TargetSettings settings)
    {
        var on = settings.BoughtAllowed;
        if (ui.Toggle("An AI may know what it shows", ref on, on ? "What this lap does better than you can go to the AI of your engineer." : "This lap is not yours, so nothing of it goes to an AI. The engineer still tells you about it, in fixed sentences and with the voice of Windows: they stay on this PC."))
        {
            _isAskingBought = on;
            if (!on) Allow(false);
        }
        if (!_isAskingBought) return;
        ui.Notice("The service you have it from may forbid this. Read its rules first. If you are not sure, leave it off.", UiTheme.Warn, Shapes.Warning);
        var answer = ui.Buttons(("Leave it off", ButtonLook.Normal), ("I have read them, allow it", ButtonLook.Quiet));
        if (answer < 0) return;
        _isAskingBought = false;
        if (answer == 1) Allow(true);
        ui.Changed();

        void Allow(bool allowed)
        {
            settings.BoughtAllowed = allowed;
            app.Save();
        }
    }

    // ---- help while driving ----

    private void DrawHelp(Ui ui, IAppModel app, TargetSettings settings, TargetView view)
    {
        using var card = ui.Card("While you drive");
        DrawGraphSwitch(ui, app);
        var changed = ui.Toggle("Ticks before the braking point", ref settings.Sound, "Three ticks and a fourth one exactly where you brake. Silent in the pits, on the lap out of them, behind another car and under yellow. A button of your wheel can do this too: \"Braking sound on or off\".");
        if (settings.Sound && !view.IsCompared) ui.Paragraph("You hear them after three clean laps: first the app has to see how you brake.", UiTheme.Soft);
        if (settings.Sound || ui.Filter.Length > 0)
        {
            changed |= ui.Segments("Where to brake", ref settings.Pace, [(CuePace.StepByStep, "Step by step"), (CuePace.LikeTheTarget, "Like the target")], settings.Pace == CuePace.StepByStep
                ? "It begins where you brake now and comes a little later each time you manage it, never later than the target." : "At once where the target brakes. Earlier only where you brake less hard, or your car needs more room today.");
            changed |= ui.Toggle("Only where it is worth most", ref settings.OnlyTheWorst, "In the corners that cost you most, three at the most. Off = in every corner.");
            changed |= ui.Toggle("Two notes when the foot goes down", ref settings.ThrottleSound, "Where the target is on the throttle again.");
            changed |= ui.Toggle("Also in races", ref settings.SoundInRaces, "The rules of the games do not mention sounds like these. If you are not sure, ask who organises your race.");
            var volume = (int)MathF.Round(settings.Volume * 100);
            if (ui.Slider("Volume of the ticks", ref volume, 0, 100, "%", "At 50 % a little quieter than your engineer."))
            {
                settings.Volume = volume / 100f;
                changed = true;
            }
        }
        if (changed) app.Save(ui.SameStep);
        DrawLetMeHear(ui, app);
    }

    private static void DrawGraphSwitch(Ui ui, IAppModel app)
    {
        // var overlay = app.Overlays.First(one => one.Spec.Id == "inputs");  // 261226-134130 CLA
        var overlay = app.Overlays.First(one => one.Spec.Id == InputsOverlay.Id);  // 261226-134130 CLA
        // var usual = overlay.Spec.Options.OfType<NumberOption>().First(option => option.Id == InputsOverlay.Ahead);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        var now = app.Settings.Overlay(overlay.Spec, null, app.Status.Sim);
        // var isAhead = !now.Options.TryGetValue(usual.Id, out var written) || !float.TryParse(written, out var seconds) || seconds > 0;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var on = now.On && isAhead;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Another one that shows Inputs in itself will do.
        var isThere = now.On || app.Overlays.Any(one => app.Settings.Overlay(one.Spec, null, app.Status.Sim) is { On: true } its && one.Holds(its).Contains(InputsOverlay.Id));
        var on = isThere && now.Options.GetValueOrDefault(InputsOverlay.Compare) != InputsOverlay.Nothing;
        // if (!ui.Toggle("In the overlay Inputs", ref on, "Under your own pedals what the target did at the same place. Its next braking point runs towards you, with the gear for the corner.")) return;  // 261226-134130 CLA
        if (!ui.Toggle("In the overlay Inputs", ref on, "Beside your own lines what the target did at the same place. Its next braking point runs towards you, with the gear for the corner.")) return;  // 261226-134130 CLA
        var options = app.Settings.EditOverlay(overlay.Spec).Options;
        if (on)
        {
            // options.Remove(usual.Id);  // 261226-134130 CLA
            options.Remove(InputsOverlay.Compare);  // 261226-134130 CLA
            // app.Settings.Switch(overlay.Spec, true);  // 261226-160929 CLA
            if (!isThere) app.Settings.Switch(overlay.Spec, true);  // 261226-160929 CLA
        }
        // else options[usual.Id] = "0";  // 261226-134130 CLA
        // removed  261226-134130 CLA
        else options[InputsOverlay.Compare] = InputsOverlay.Nothing;
        app.Save();
    }

    /// <summary>One countdown to listen to, and a picture of it that runs along: ears and eyes together tell whether the headphones are late.</summary>
    private void DrawLetMeHear(Ui ui, IAppModel app)
    {
        var desk = app.Service<ICueDesk>();
        if (ui.Filter.Length > 0)
        {
            DrawDelay(ui, app, desk);
            return;
        }
        ui.Space(6);
        var line = ui.Take(ui.Px(40));
        var button = new Box(line.X, line.Y + ui.Px(3), ui.ButtonWidth("Let me hear it", Shapes.Play), ui.Px(34));
        if (ui.ButtonAt(button, "Let me hear it", icon: Shapes.Play)) _heardAt = desk.LetMeHear();
        DrawCountdown(ui, Box.FromEdges(button.Right + ui.Px(16), button.Y, line.Right, button.Bottom));
        if (desk.Problem.Length > 0) ui.Notice(desk.Problem, UiTheme.Warn, Shapes.Warning);
        if (ui.More("The last tick comes too late?")) DrawDelay(ui, app, desk);
    }

    private static void DrawDelay(Ui ui, IAppModel app, ICueDesk desk)
    {
        var delays = app.Settings.Engineer.SpeakerDelays;
        var delay = delays.TryGetValue(desk.Speaker, out var known) ? known : desk.UsualDelay;
        if (!ui.Slider("Your headphones need", ref delay, 0, 500, "ms", "Wireless headphones are late, most of those with Bluetooth by a quarter of a second. Move this until the last tick comes exactly when the red reaches the line. In doubt more: too early is safe. Every speaker keeps its own number.")) return;
        delays[desk.Speaker] = delay;
        app.Save(ui.SameStep);
    }

    /// <summary>What the overlay will look like: the braking runs to the line, a mark for every tick before it.</summary>
    private void DrawCountdown(Ui ui, Box box)
    {
        var wait = (float)(_heardAt - ui.Host.Clock);
        var plays = wait > -HeardBehind && wait < 60;
        if (plays) ui.WakeIn(1 / 30.0);
        // At rest it stands where the first tick is heard.
        else wait = (float)CueCaller.Lead;
        var (perSecond, theme) = (box.Width / (HeardAhead + HeardBehind), Theme.Standard);
        var now = box.X + (int)(HeardBehind * perSecond);
        var clip = ui.List.Clip;
        ui.List.Fill(box, UiTheme.Input, ui.Px(6));
        ui.List.Clip = clip.Intersect(box);
        var brakes = now + (int)(wait * perSecond);
        ui.List.Fill(new Box(brakes, box.Y + (box.Height / 4), (int)(0.9f * perSecond), box.Height * 3 / 4), theme.Brake.WithAlpha(0.7f));
        for (var tick = 1; tick <= CueCaller.Ticks; tick++) ui.List.Fill(new Box(brakes - (int)(tick * CueCaller.Beat * perSecond), box.Bottom - ui.Px(10), ui.Px(2), ui.Px(10)), UiTheme.Soft);
        ui.List.Fill(new Box(now, box.Y, ui.Px(2), box.Height), UiTheme.Strong);
        ui.List.Clip = clip;
    }
}
