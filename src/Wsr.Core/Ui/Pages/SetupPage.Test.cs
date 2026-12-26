using Wsr.Core.Drawing;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>A running test: one thing to do or one question, large, and everything else small below it.</summary>
public sealed partial class SetupPage
{
    private static void DrawTest(Ui ui, IAppModel app, SetupLab lab, LabView view, TestView test)
    {
        using (ui.Card())
        {
            var top = ui.Take(ui.Px(24));
            ui.List.Text(top, test.IsByFeel ? "One thing after the other, by feel" : test.Phase == TestPhase.Done ? $"{Format.Count(test.Runs.Count, "run")} driven" : $"Run {test.At + 1} of {test.Runs.Count}", ui.Body, UiTheme.Soft);
            if (test is { IsByFeel: false, Phase: not TestPhase.Done }) ui.List.Text(top, test.EndsAt - lab.Clock is >= 60 and var left ? $"{left / 60:0} min left" : "Time is up", ui.Body, UiTheme.Soft, TextAlign.Right);
            switch (test.Phase)
            {
                case TestPhase.Load: DrawLoad(ui, test); break;
                case TestPhase.Drive: DrawDrive(ui, test); break;
                case TestPhase.Choose when !test.IsByFeel: DrawFound(ui, test); break;
                case TestPhase.Done: DrawEnd(ui, view, test); break;
                default:
                    Headline(ui, test.Question);
                    ui.Paragraph(test.IsByFeel ? "What feels better stays, everything else comes off again." : "First how it feels, then the times.", UiTheme.Soft);
                    break;
            }
            DrawAnswers(ui, lab, test);
        }
        if (test.StopChanging) ui.Notice("Three changes, and the problem is as large as before. Stop changing the car: go back to the first setup and look at the driving.", UiTheme.Warn, Shapes.Info);
        if (ui.Width < ui.Px(700))
        {
            DrawEvening(ui, lab, test);
            DrawSoFar(ui, test);
        }
        else
        {
            var columns = ui.Split(1, 1);
            using (columns.Next()) DrawEvening(ui, lab, test);
            using (columns.Next()) DrawSoFar(ui, test);
            columns.Done();
        }
        DrawWheelHint(ui, app);
    }

    // ---- what to do now ----

    private static void DrawLoad(Ui ui, TestView test)
    {
        // A complete setup is loaded by its name. For a change the list says what to do.
        var isChange = test.Now.Changes.Count > 0;
        Headline(ui, isChange ? test.Now.Name : $"Load {test.Now.Name}");
        foreach (var (change, done) in test.ToDo)
            if (isChange || change.SettingId == SetupDifference.Fuel) DrawToDo(ui, change, done, test.Now.Name.EndsWith(change.Words, StringComparison.Ordinal) ? "" : change.Words);
        if (isChange) ui.Paragraph("Save it under a new name, so that you can come back to it.", UiTheme.Soft);
        else if (test.At > 0 && test.ToDo.Where(item => item.Change.SettingId != SetupDifference.Fuel).ToList() is { Count: > 0 and < 6 } other && !other.Exists(item => SetupDifference.IsPressure(item.Change)))
            ui.Paragraph($"Or change it by hand: {string.Join(", ", other.Select(item => $"{SettingNames.InSentence(item.Change.Name)} {item.Change.To}"))}.", UiTheme.Soft);
        DrawAlso(ui, test);
        if (test.LapNote.Length > 0) ui.Paragraph($"That lap was not for this run: {test.LapNote}.", UiTheme.Warn, ui.Heading);
        else ui.Paragraph($"Then {LapsOf(test)}.", UiTheme.Text, ui.Heading);
    }

    /// <summary>For what he feels every lap is good enough.</summary>
    private static string LapsOf(TestView test) => Format.Count(test.Wanted, test.IsByFeel ? "lap" : "clean lap");

    /// <summary>One change, large enough to be read from the seat.</summary>
    private static void DrawToDo(Ui ui, SettingChange change, bool done, string words)
    {
        var line = ui.Take(ui.Px(40));
        var font = ui.Big(22);
        var tick = Circle(ui, line, 0, 22, done);
        if (done) ui.List.Shape(tick.Inset(ui.Px(4)), Shapes.Check, UiTheme.OnAccent);
        var text = Box.FromEdges(tick.Right + ui.Px(12), line.Y, line.Right, line.Bottom);
        var name = text with { Width = Math.Min((int)font.Measure(change.Name) + ui.Px(2), text.Width / 2) };
        ui.List.Text(name, change.Name, font, done ? UiTheme.Soft : UiTheme.Strong);
        var way = Box.FromEdges(name.Right + ui.Px(18), line.Y, line.Right, line.Bottom);
        ui.List.Text(way, WayOf(change), font, done ? UiTheme.Soft : UiTheme.Text);
        if (font.Measure(WayOf(change)) + ui.Body.Measure(words) + ui.Px(20) < way.Width) ui.List.Text(way, words, ui.Body, UiTheme.Soft, TextAlign.Right);
    }

    /// <summary>"7 to 8" with an arrow, or "until the ride height shows 40.2 mm".</summary>
    private static string WayOf(SettingChange change) => change.From.Length == 0 || change.To.StartsWith("until", StringComparison.Ordinal) ? change.To : $"{change.From} \u2192 {change.To}";

    /// <summary>One of the round marks for laps and things to do.</summary>
    private static Box Circle(Ui ui, Box line, int number, float size, bool full, Rgba? color = null)
    {
        var box = new Box(line.X + (number * ui.Px(size + 8)), line.Y + ((line.Height - ui.Px(size)) / 2), ui.Px(size), ui.Px(size));
        if (full) ui.List.Fill(box, color ?? UiTheme.Accent, box.Width / 2f);
        else ui.List.Stroke(box, color ?? UiTheme.InputBorder, Math.Max(1, ui.Px(1.5f)), box.Width / 2f);
        return box;
    }

    private static void DrawAlso(Ui ui, TestView test)
    {
        if (test.Also.Count > 0) ui.Paragraph($"Also different on the car: {string.Join(", ", test.Also.Take(4).Select(change => SettingNames.InSentence(change.Name)))}{(test.Also.Count > 4 ? " and more" : "")}. It is tested along with the rest.", UiTheme.Warn);
    }

    private static void DrawDrive(Ui ui, TestView test)
    {
        Headline(ui, $"Drive {LapsOf(test)}");
        ui.List.Text(ui.Take(ui.Px(26)), $"with {test.Now.Name}", ui.Heading, UiTheme.Text);
        var line = ui.Take(ui.Px(40));
        for (var i = 0; i < test.Wanted; i++) Circle(ui, line, i, 18, i < test.Laps);
        if (test.LapNote.Length > 0) ui.List.Text(Box.FromEdges(line.X + (test.Wanted * ui.Px(26)) + ui.Px(8), line.Y, line.Right, line.Bottom), $"Not counted: {test.LapNote}.", ui.Heading, UiTheme.Soft);
        if (test.At > 0) ui.Paragraph(test.Now.Feel.Length > 0 ? test.Now.Feel : "Where is it better than before, and where worse?", UiTheme.Text, ui.Heading);
        DrawAlso(ui, test);
    }

    private static void DrawFound(Ui ui, TestView test)
    {
        var found = test.Found!;
        var who = test.Now == test.First ? test.Runs[test.At - 1] : test.Now;
        Headline(ui, WordsOf(found.Verdict));
        ui.List.Text(ui.Take(ui.Px(26)), $"{who.Name}, against {test.First.Name}", ui.Heading, UiTheme.Text);
        DrawFinding(ui, found);
        ui.Space(6);
        ui.List.Text(ui.Take(ui.Px(30)), test.Question, ui.Heading, UiTheme.Strong);
    }

    /// <summary>A result with its range, its size in words and what is missing.</summary>
    private static void DrawFinding(Ui ui, Evidence found, bool isCorner = false)
    {
        if (!float.IsNaN(found.Gain))
        {
            var most = MostOf([found]);
            DrawRange(ui, ui.Take(ui.Px(30)), found, most);
            DrawScale(ui, ui.Take(ui.Px(22)), most);
        }
        ui.Paragraph(SizeOf(found, isCorner));
        if (WhyOf(found) is { Length: > 0 } why) ui.Paragraph(why, UiTheme.Soft);
    }

    /// <summary>What came out of the evening: the setup to go on with, and how it differs from the one it began with.</summary>
    private static void DrawEnd(Ui ui, LabView view, TestView test)
    {
        var began = test.Runs[0];
        var hasKept = began != test.First;
        Headline(ui, $"{(hasKept ? "Go on with" : "Stay with")} {test.First.Name}");
        if (test.ToDo.Count is > 0 and < 10)
        {
            foreach (var (change, done) in test.ToDo) DrawToDo(ui, change, done, change.Words);
            ui.Paragraph($"{(test.Loaded ? "It is on the car." : "Put this on the car again.")}{(hasKept ? " Then save it under a new name." : "")}", UiTheme.Text, ui.Heading);
        }
        else if (hasKept)
            foreach (var change in SetupDifference.Between(began.Sheet, test.First.Sheet, view.Facts, Proposals.StepsOf(view)).Where(SetupDifference.IsSetting).Take(6)) DrawToDo(ui, change, done: true, change.Words);
        ui.Paragraph(test.Results.Count == 0 ? "Nothing was compared this time. The laps still count." : "Every lap of today counts again when you drive the same another evening.", UiTheme.Soft);
    }

    // ---- answers ----

    private static void DrawAnswers(Ui ui, SetupLab lab, TestView test)
    {
        ui.Space(8);
        if (test.Answers.Count > 0)
        {
            // The question about better and worse says the same as the buttons themselves.
            var hasNames = test.Phase != TestPhase.Ask;
            var line = ui.Take(ui.Px(hasNames ? 78 : 58));
            var gap = ui.Px(10);
            var width = (line.Width - (gap * (test.Answers.Count - 1))) / test.Answers.Count;
            for (var i = 0; i < test.Answers.Count; i++)
            {
                var (command, text) = test.Answers[i];
                var box = new Box(line.X + (i * (width + gap)), line.Y, width, ui.Px(48));
                if (ui.ButtonAt(box, text, test.Phase == TestPhase.Choose && command == test.Suggested ? ButtonLook.Primary : ButtonLook.Normal)) Ask(ui, () => lab.Handle(new AppCommand(command)));
                if (hasNames) ui.List.Text(new Box(box.X, box.Bottom + ui.Px(4), width, ui.Px(20)), $"\"{ButtonName(command)}\"", ui.Body, UiTheme.Soft, TextAlign.Center);
            }
        }
        if (test.Phase == TestPhase.Done && ui.Button("Plan the next test", ButtonLook.Primary)) Ask(ui, lab.Stop);
        if (test.Next.Length > 0 && ui.Button(test.Next, test.Phase == TestPhase.Load ? ButtonLook.Normal : ButtonLook.Quiet)) Ask(ui, () => lab.Handle(new AppCommand(CommandKind.NextTestStep)));
    }

    /// <summary>As the page with the buttons calls them.</summary>
    private static string ButtonName(CommandKind command) => command switch { CommandKind.BetterThanBefore => "Feels better", CommandKind.SameAsBefore => "Feels the same", CommandKind.WorseThanBefore => "Feels worse", _ => "Next test step" };

    /// <summary>Only as long as one of the four commands is on no button.</summary>
    private static void DrawWheelHint(Ui ui, IAppModel app)
    {
        var buttons = app.Settings.Buttons;
        var known = buttons.Always.Concat(buttons.Profiles.SelectMany(profile => profile.Mappings)).Where(mapping => mapping.On).Select(mapping => AppCommand.Parse(mapping.Action.Command).Kind).ToHashSet();
        var missing = new[] { CommandKind.BetterThanBefore, CommandKind.SameAsBefore, CommandKind.WorseThanBefore, CommandKind.NextTestStep }.Where(command => !known.Contains(command)).Select(command => $"\"{ButtonName(command)}\"").ToList();
        if (missing.Count > 0) ui.Notice($"Nobody has to touch the mouse for this: put {string.Join(", ", missing)} on buttons of your wheel. The page Buttons has them under \"Setup tests\".", UiTheme.Soft, Shapes.Info);
    }

    // ---- small print ----

    private static void DrawEvening(Ui ui, SetupLab lab, TestView test)
    {
        // By feel the setup that it began with is not driven again.
        var first = test.IsByFeel ? 1 : 0;
        using (ui.Card(test.IsByFeel ? "What the engineer brings" : "This evening", $"{LapsOf(test)} in every run.")) DrawRuns(ui, [.. test.Runs.Skip(first)], test.First, (test.Phase == TestPhase.Done ? test.Runs.Count : test.At) - first);
        if (test.Phase != TestPhase.Done && ui.Button("End the test", ButtonLook.Quiet)) Ask(ui, lab.Stop);
    }

    private static void DrawSoFar(Ui ui, TestView test)
    {
        // Two laps by feel are no comparison.
        if (test.Results.Count == 0 || test.IsByFeel) return;
        using var card = ui.Card("So far");
        var most = MostOf(test.Results.Select(result => result.Found));
        foreach (var (who, found) in test.Results)
        {
            var line = ui.Take(ui.Px(24));
            var word = (int)ui.Body.Measure(WordsOf(found.Verdict)) + ui.Px(2);
            ui.List.Text(line with { Width = line.Width - word - ui.Px(12) }, who.Name, ui.Body, UiTheme.Strong);
            ui.List.Text(line, WordsOf(found.Verdict), ui.Body, UiTheme.Text, TextAlign.Right);
            DrawRange(ui, ui.Take(ui.Px(28)), found, most);
            ui.Space(4);
        }
        DrawScale(ui, ui.Take(ui.Px(20)), most);
    }

    // ---- one corner ----

    private static void DrawTrial(Ui ui, SetupLab lab, LabView view, TrialView trial)
    {
        var (plan, result) = (trial.Plan, trial.Result);
        // Once it is clear there is no reason to go on, but he may.
        var isClear = result.Verdict is Verdict.ProvenBetter or Verdict.ProvenWorse or Verdict.NoRealDifference;
        using (ui.Card())
        {
            ui.List.Text(ui.Take(ui.Px(24)), view.Corners.GetValueOrDefault(plan.Corner, ""), ui.Body, UiTheme.Soft);
            Headline(ui, isClear ? result.Verdict switch { Verdict.ProvenBetter => $"From now on: {WayOf(plan, second: true)}", Verdict.ProvenWorse => $"Stay with {WayOf(plan, second: false)}", _ => "No real difference" }
                : trial.IsOver ? WordsOf(result.Verdict) : $"Next lap: {WayOf(plan, trial.WantsSecond)}");
            if (!trial.IsOver)
            {
                var line = ui.Take(ui.Px(40));
                for (var i = 0; i < CornerTrial.Round; i++) Circle(ui, line, i, 18, i < trial.Done % CornerTrial.Round, i is >= 2 and < 6 ? UiTheme.Accent : UiTheme.Text);
                if (!trial.LastCounted) ui.List.Text(Box.FromEdges(line.X + (CornerTrial.Round * ui.Px(26)) + ui.Px(8), line.Y, line.Right, line.Bottom), "The last one did not count: another car, or not as planned.", ui.Body, UiTheme.Warn);
            }
            if (!float.IsNaN(result.Gain))
            {
                ui.Space(6);
                ui.List.Text(ui.Take(ui.Px(28)), $"{Format.Capital(WayOf(plan, second: true))}: {WordsOf(result.Verdict).ToLowerInvariant()}", ui.Heading, UiTheme.Strong);
                DrawFinding(ui, Evidence.Nothing with { Verdict = result.Verdict, Gain = result.Gain, Low = result.Low, High = result.High, LapsMissing = result.LapsMissing, Doubt = isClear ? Doubt.None : Doubt.TooFewLaps }, isCorner: true);
                if (result.FirstMistakes + result.SecondMistakes > 0) ui.Paragraph($"Mistakes, not in these times: {result.FirstMistakes} the old way, {result.SecondMistakes} the new way.", UiTheme.Soft);
            }
        }
        if (ui.Button(trial.IsOver ? "Plan the next test" : "End the test", trial.IsOver ? ButtonLook.Primary : ButtonLook.Quiet)) Ask(ui, () => lab.Handle(new AppCommand(CommandKind.NextTestStep)));
    }

    private static string WayOf(TrialPlan plan, bool second)
    {
        var value = second ? plan.Second : plan.First;
        return plan.Kind switch
        {
            TrialKind.Gear => $"gear {value:0}",
            TrialKind.BrakePoint => $"brake {value:0} m before the corner",
            _ => $"{ControlName(plan.Control)} {value:0.##}",
        };
    }
}
