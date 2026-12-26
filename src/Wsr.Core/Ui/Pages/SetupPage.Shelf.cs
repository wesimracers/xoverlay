using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>The setups with their origin, two of them side by side, and what all evenings together have shown.</summary>
public sealed partial class SetupPage
{
    private const string BoughtNote = "bought-setups";

    private static readonly (SetupOrigin, string)[] Origins =
        [(SetupOrigin.Unknown, "Not said yet"), (SetupOrigin.Own, "My own"), (SetupOrigin.Game, "From the game"), (SetupOrigin.Series, "Fixed setup of a series"), (SetupOrigin.Bought, "Bought")];

    private const int MostEntries = 8;

    private long _one, _two, _open;
    private bool _isAskingBought, _showsAll;

    // ---- shelf ----

    private void DrawSetups(Ui ui, IAppModel app, SetupLab lab, LabView view)
    {
        var open = view.Setups.Where(entry => entry.Origin == SetupOrigin.Unknown).ToList();
        using (ui.Card("Setups of this car", open.Count > 0 ? "As long as one could be bought, the engineer does not get to see it." : ""))
        {
            if (view.Setups.Count == 0) DrawNoSetups(ui, lab, view);
            DrawOpen(ui, lab, open);
            foreach (var entry in view.Setups.Take(_showsAll ? view.Setups.Count : MostEntries)) DrawEntry(ui, app.Settings.Look, lab, view, entry);
            if (view.Setups.Count > MostEntries && !_showsAll && ui.Button($"Show all {view.Setups.Count}", ButtonLook.Quiet)) _showsAll = ui.Changed();
        }
        if (view.Setups.Count > 1) DrawComparison(ui, view);
        DrawBought(ui, app, lab);
        DrawKept(ui, app);
    }

    /// <summary>The one question that decides what the engineer may know. The other setups wait until the driver looks at them.</summary>
    private static void DrawQuestion(Ui ui, SetupLab lab, ShelfEntry onCar)
    {
        using var card = ui.Card($"Where is \"{onCar.Title}\" from?", "It is on your car. As long as it could be a bought one, the engineer does not get to see it.");
        var answer = ui.Buttons(("My own", ButtonLook.Normal), ("Bought", ButtonLook.Normal), ("From the game", ButtonLook.Normal));
        if (answer >= 0) Ask(ui, () => lab.Tell([onCar.Setup.Print], answer switch { 0 => SetupOrigin.Own, 1 => SetupOrigin.Bought, _ => SetupOrigin.Game }));
    }

    /// <summary>Old telemetry can bring many at once. Those of one folder are mostly from one place, so one answer is enough for all of them.</summary>
    private static void DrawOpen(Ui ui, SetupLab lab, List<ShelfEntry> open)
    {
        var groups = open.GroupBy(entry => Path.GetDirectoryName(entry.Setup.Name.Replace('\\', '/')) ?? "").Where(group => group.Count() > 1).OrderBy(group => group.Key.Length == 0).ToList();
        foreach (var group in groups)
        {
            var (all, prints, origin) = (group.Count() == 2 ? "Both" : $"All {group.Count()}", group.Select(entry => entry.Setup.Print).ToList(), SetupOrigin.Unknown);
            var name = group.Key.Length > 0 ? $"{all} in {group.Key}" : groups.Count > 1 ? $"The other {group.Count()}" : $"{all} of them";
            if (!ui.Row(name, "Nobody has said yet where they are from. One answer counts for all.", 250, out var place)) continue;
            if (!ui.ChoiceAt(place with { Y = place.Y + ((place.Height - ui.Px(32)) / 2), Height = ui.Px(32) }, $"Where {name.ToLowerInvariant()} are from", ref origin, Origins)) continue;
            Ask(ui, () => lab.Tell(prints, origin));
            ui.Toast($"{Format.Count(prints.Count, "setup")}: {Array.Find(Origins, known => known.Item1 == origin).Item2.ToLowerInvariant()}", "Undo", () => lab.Tell(prints, SetupOrigin.Unknown));
        }
    }

    private static void DrawEntry(Ui ui, LookSettings look, SetupLab lab, LabView view, ShelfEntry entry)
    {
        var name = entry.Title;
        using var scope = ui.Scope(entry.Setup.Print.ToString());
        var words = SetupName.Of(entry.Setup.Name).InWords(look.MetricUnits, look.Celsius);
        // "race_v3" says it itself.
        if (!words.Contains(',') && name.Contains(words.Split(' ')[0], StringComparison.OrdinalIgnoreCase)) words = "";
        if (!ui.Row(name, $"{words}{(words.Length > 0 ? ". " : "")}{AboutOf(entry, view)}", 250, out var place)) return;
        var height = ui.Px(32);
        var line = place with { Y = place.Y + ((place.Height - height) / 2), Height = height };
        var origin = entry.Origin;
        if (ui.ChoiceAt(line with { Width = line.Width - height - ui.Px(6) }, $"Where {name} is from", ref origin, Origins)) Ask(ui, () => lab.Tell([entry.Setup.Print], origin));
        if (!ui.IconAt(new Box(line.Right - height, line.Y, height, height), $"Remove {name}", Shapes.Trash, UiTheme.Soft)) return;
        Ask(ui, () => lab.Remove(entry.Setup.Print));
        ui.Toast($"{name} is off the list", "Undo", () => lab.PutBack(entry.Setup));
    }

    private static string AboutOf(ShelfEntry entry, LabView view)
    {
        var parts = new List<string>();
        if (entry.Setup.Print == view.OnCar) parts.Add("on the car now");
        parts.Add(entry.LapsHere > 0 ? $"{Format.Count(entry.LapsHere, "lap")} on this track" : entry.Setup.Laps > 0 ? $"{Format.Count(entry.Setup.Laps, "lap")} elsewhere" : "not driven yet");
        if (entry.Shop.Length > 0) parts.Add($"from {entry.Shop}");
        if (entry.Restricted) parts.Add("the engineer does not see it");
        return Format.Capital(string.Join(", ", parts));
    }

    /// <summary>Two positions and no middle. The first time it is switched on the shops' rules come first.</summary>
    private void DrawBought(Ui ui, IAppModel app, SetupLab lab)
    {
        var settings = app.Settings.SetupLab;
        var notes = app.Settings.General.NotesRead;
        using (ui.Card("Bought setups"))
        {
            var on = settings.BoughtSetupsAllowed;
            if (ui.Toggle("The engineer may see them", ref on, on ? "Every value of them can go to the AI." : "Nothing of them goes to the AI, not even a difference. The engineer only hears how they feel and how fast they are."))
            {
                _isAskingBought = on && !notes.Contains(BoughtNote);
                if (!_isAskingBought) Allow(on);
            }
            if (!_isAskingBought) return;
            ui.Notice("Many shops do not allow that their setups are passed on to an AI. Read their rules first. If you are not sure, leave it off.", UiTheme.Warn, Shapes.Warning);
            var answer = ui.Buttons(("Leave it off", ButtonLook.Normal), ("I have read them, allow it", ButtonLook.Quiet));
            if (answer < 0) return;
            _isAskingBought = false;
            if (answer == 1)
            {
                notes.Add(BoughtNote);
                Allow(true);
            }
            ui.Changed();
        }

        void Allow(bool allowed)
        {
            settings.BoughtSetupsAllowed = allowed;
            app.Save();
            Ask(ui, () => lab.Apply(settings));
        }
    }

    /// <summary>What the app writes down about a drive besides the laps.</summary>
    private static void DrawKept(Ui ui, IAppModel app)
    {
        var settings = app.Settings.SetupLab;
        using var card = ui.Card("Kept after a drive");
        var changed = ui.Choice("iRacing's telemetry files", ref settings.Telemetry, [(RecordWhen.TestingAndPractice, "In testing and practice"), (RecordWhen.Always, "Always"), (RecordWhen.Ask, "When I press \"Start recording\""), (RecordWhen.Never, "Never")],
            $"They hold every lap with its ride heights: see Laps.{(settings.KeepTelemetryDays > 0 ? $" Files that this app has started go after {Format.Count(settings.KeepTelemetryDays, "day")}." : "")}");
        changed |= ui.Toggle("A summary of every session", ref settings.Summaries, "After more than ten laps: a page of text beside its numbers, by track and car in a folder of their own. When your engineer has an AI, it writes the text.");
        if (changed) app.Save();
    }

    // ---- two side by side ----

    private void DrawComparison(Ui ui, LabView view)
    {
        if (view.Entry(_one) is null) _one = view.Setups[0].Setup.Print;
        if (view.Entry(_two) is null || _two == _one) _two = view.Setups.First(entry => entry.Setup.Print != _one).Setup.Print;
        using var card = ui.Card("Compare two");
        var line = ui.Take(ui.Px(36));
        var half = (line.Width - ui.Px(12)) / 2;
        IReadOnlyList<(long, string)> names = [.. view.Setups.Select(entry => (entry.Setup.Print, entry.Title))];
        ui.ChoiceAt(new Box(line.X, line.Y, half, ui.Px(32)), "First setup", ref _one, names);
        ui.ChoiceAt(new Box(line.Right - half, line.Y, half, ui.Px(32)), "Second setup", ref _two, names);
        ui.Space(8);
        var changes = SetupDifference.Between(view.Entry(_one)!.Setup.Sheet, view.Entry(_two)!.Setup.Sheet, view.Facts, Proposals.StepsOf(view));
        DrawDifferences(ui, "settings", changes.Where(change => !change.IsReading).ToList(), "The same settings.");
        var readings = changes.Where(change => change.IsReading).ToList();
        if (readings.Count == 0) return;
        ui.Space(14);
        ui.Paragraph("The game works these out by itself. Nobody can set them.", UiTheme.Soft);
        DrawDifferences(ui, "readings", readings, "");
    }

    private static void DrawDifferences(Ui ui, string name, List<SettingChange> changes, string empty)
    {
        ReadOnlySpan<ListColumn> columns = [new("", 5), new("First", 4, TextAlign.Right), new("Second", 4, TextAlign.Right), new("The second has", 5)];
        ui.Table(name, columns, changes.Count, -1, (row, column) => column switch
        {
            0 => (changes[row].Name, UiTheme.Strong),
            1 => (changes[row].From.Length > 0 ? changes[row].From : "--", UiTheme.Text),
            2 => (changes[row].To.Length > 0 ? changes[row].To : "--", UiTheme.Text),
            _ => (changes[row].Words, UiTheme.Soft),
        }, empty);
    }

    // ---- results ----

    private void DrawResults(Ui ui, IAppModel app, SetupLab lab, LabView view)
    {
        if (view.Entry(view.Reference) is not { } reference)
        {
            ui.Paragraph("Nothing has been driven here yet. Every clean lap in practice counts, also without a plan.", UiTheme.Soft);
            DrawSuits(ui, view);
            DrawFeeling(ui, app, lab, view);
            return;
        }
        using (ui.Card("What your laps say"))
        {
            var chosen = view.Reference;
            if (ui.Choice("Compared with", ref chosen, [.. view.Setups.Where(entry => entry.LapsHere > 0).Select(entry => (entry.Setup.Print, entry.Title))], $"{Format.Count(reference.LapsHere, "lap")} on this track.")) Ask(ui, () => lab.CompareWith(chosen));
            DrawSaid(ui, view, reference);
            if (view.Results.Count == 0) ui.Paragraph("Drive a second setup, and the two are compared here.", UiTheme.Soft);
            else DrawStandings(ui, view);
            DrawSuits(ui, view);
        }
        DrawClicks(ui, view);
        DrawFeeling(ui, app, lab, view);
    }

    /// <summary>How far his feeling can be trusted, and beside it what his words mean.</summary>
    private void DrawFeeling(Ui ui, IAppModel app, SetupLab lab, LabView view)
    {
        List<Action> cards = view.Scores.Any(score => score.Asked > 0) ? [() => DrawScores(ui, view)] : [];
        // Without the engineer nobody listens to them.
        if (lab.Words is var words && (words.Count > 0 || app.Settings.Engineer.On)) cards.Add(() => DrawWords(ui, lab, words));
        ui.Cards(cards);
    }

    /// <summary>What his comparisons on all tracks say about the balance: worth most on a track where he has not driven yet.</summary>
    private static void DrawSuits(Ui ui, LabView view)
    {
        if (view.Suits is { IsKnown: true } suits) ui.Paragraph($"In this car the setup with {(suits.IsMore ? "more" : "less")} understeer was the better one for a race {suits.Times} of {suits.Of} times, on all your tracks together.");
    }

    /// <summary>Every change in the cockpit that was followed by enough laps, the newest first.</summary>
    private static void DrawClicks(Ui ui, LabView view)
    {
        var known = view.Clicks.Where(click => !float.IsNaN(click.Gain)).Reverse().Take(6).ToList();
        if (known.Count == 0) return;
        using var card = ui.Card("Did that click help?", "Up to eight clean laps before it and after it.");
        foreach (var click in known) ui.Value($"{Format.Capital(ControlName(click.Control))} {click.From:0.##} \u2192 {click.To:0.##}", $"{WordsOf(click.Verdict)}, {Seconds(click.Gain)} {(click.Gain >= 0 ? "faster" : "slower")}", help: $"Lap {click.Lap}");
        if (view.ClicksDoNotHelp) ui.Paragraph("The last four brought nothing. Go back to the settings of your best laps.", UiTheme.Soft);
    }

    private void DrawStandings(Ui ui, LabView view)
    {
        var most = MostOf(view.Results.Select(result => result.Time));
        ui.Divider();
        var head = Parts(ui, ui.Take(ui.Px(24)));
        DrawScale(ui, head.Range, most);
        ui.List.Text(head.Race, "In a race, with mistakes", ui.Small, UiTheme.Soft, TextAlign.Right);
        foreach (var result in view.Results)
        {
            var name = view.Entry(result.Setup.Print)?.Title ?? result.Setup.Name;
            var line = ui.Take(ui.Px(58));
            var (above, below) = (Parts(ui, line with { Y = line.Y + ui.Px(6), Height = ui.Px(22) }), Parts(ui, line with { Y = line.Y + ui.Px(28), Height = ui.Px(22) }));
            var isOpen = _open == result.Setup.Print;
            if (ui.IconAt(new Box(line.X, line.Y + ui.Px(15), ui.Px(28), ui.Px(28)), $"More about {name}", isOpen ? Shapes.ChevronDown : Shapes.ChevronRight, UiTheme.Soft)) (_open, _) = (isOpen ? 0 : result.Setup.Print, ui.Changed());
            // A name can say what was changed, and then it is long.
            ui.List.Text(Box.FromEdges(above.Name.X, above.Name.Y, above.Range.Right, above.Name.Bottom), name, ui.BodyBold, UiTheme.Strong);
            ui.List.Text(below.Name, WordsOf(result.Time.Verdict), ui.Body, UiTheme.Text);
            DrawRange(ui, below.Range, result.Time, most);
            var isKnown = !float.IsNaN(result.Time.Gain);
            ui.List.Text(above.Race, isKnown ? $"{Seconds(result.RaceGain)} {(result.RaceGain >= 0 ? "faster" : "slower")}" : "--", ui.Body, isKnown ? UiTheme.Strong : UiTheme.Off, TextAlign.Right);
            if (isKnown) ui.List.Text(below.Race, WordsOf(result.Race.Verdict), ui.Body, UiTheme.Text, TextAlign.Right);
            if (isOpen) DrawDetails(ui, view, result);
        }

        static (Box Name, Box Range, Box Race) Parts(Ui ui, Box line)
        {
            var (name, race) = (line.Width * 32 / 100, ui.Px(150));
            return (Box.FromEdges(line.X + ui.Px(36), line.Y, line.X + name, line.Bottom), Box.FromEdges(line.X + name + ui.Px(8), line.Y, line.Right - race - ui.Px(8), line.Bottom), line with { X = line.Right - race, Width = race });
        }
    }

    private static void DrawDetails(Ui ui, LabView view, SetupResult result)
    {
        var time = result.Time;
        ui.Paragraph(SizeOf(time));
        if (WhyOf(time) is { Length: > 0 } why) ui.Paragraph(why, UiTheme.Soft);
        // Another balance shows long before another lap time does. What only leans is left out.
        var signs = new[] { SureOf(result.Balance) is { Length: > 0 } balance ? $"It has {(result.Balance.Gain > 0 ? "less" : "more")} understeer ({balance})." : "", SureOf(result.Slides) is { Length: > 0 } slides ? $"It slides {(result.Slides.Gain > 0 ? "less" : "more")}, by {Seconds(result.Slides.Gain)} a lap ({slides})." : "" }.Where(sign => sign.Length > 0).ToList();
        if (signs.Count > 0) ui.Paragraph(string.Join(" ", signs));
        // Only what stands out of its own noise and matters beside the largest.
        var most = time.Corners.Select(corner => MathF.Abs(corner.Gain)).DefaultIfEmpty(0).Max();
        var corners = time.Corners.Where(corner => view.Corners.ContainsKey(corner.Corner) && MathF.Abs(corner.Gain) > Math.Max(corner.Noise, Math.Max(0.02f, most / 4))).OrderByDescending(corner => MathF.Abs(corner.Gain)).Take(4).ToList();
        if (corners.Count > 0) ui.Paragraph($"Mostly here: {string.Join(", ", corners.Select(corner => $"{view.Corners[corner.Corner]} ({Seconds(corner.Gain)} {(corner.Gain > 0 ? "faster" : "slower")})"))}.");
        if (Math.Max(result.Race.Mistakes, result.Other.Mistakes) >= 0.01f) ui.Paragraph($"Mistakes cost {result.Race.Mistakes:0.00} s a lap with it, and {result.Other.Mistakes:0.00} s with the other one.");
        DrawSaid(ui, view, view.Entry(result.Setup.Print));
        ui.Paragraph($"From {Format.Count(time.Laps, "lap")} on {Format.Count(time.Sessions, "evening")}, changed over {Format.Count(time.Switches, "time")}.", UiTheme.Soft);
        ui.Space(12);
    }

    /// <summary>"likely" or "proven", empty for anything weaker.</summary>
    private static string SureOf(Evidence found) => found.IsProven ? "proven" : found.Verdict is Verdict.LikelyBetter or Verdict.LikelyWorse ? "likely" : "";

    /// <summary>His own words beside the numbers.</summary>
    private static void DrawSaid(Ui ui, LabView view, ShelfEntry? entry)
    {
        foreach (var note in entry?.Said ?? []) ui.Paragraph($"You said{(view.Corners.TryGetValue(note.Corner, out var corner) ? $" about {corner}" : "")}: \"{note.Words}\"");
    }

    private static void DrawScores(Ui ui, LabView view)
    {
        using var card = ui.Card("Your feeling", "How often it and the numbers said the same, before you had seen them.");
        foreach (var score in view.Scores.Where(score => score.Asked > 0).OrderByDescending(score => score.Asked)) ui.Value(PhaseName(score.Phase), score.Missing == 0 ? $"{score.Right} of {score.Asked} times" : $"Known after {Format.Count(score.Missing, "more answer")}");
    }

    // ---- his own words ----

    private (string Word, Feeling Means, FeelingPhase Where) _newWord = ("", Feeling.NoGrip, FeelingPhase.Everywhere);

    private static readonly (FeelingPhase, string)[] Parts =
    [
        (FeelingPhase.Everywhere, "Everywhere"), (FeelingPhase.Braking, "On the brakes"), (FeelingPhase.Entry, "Turning in"), (FeelingPhase.Middle, "In the middle"), (FeelingPhase.Exit, "On exit"), (FeelingPhase.Kerbs, "On kerbs"),
        (FeelingPhase.Straight, "On the straight"),
    ];

    /// <summary>What the engineer takes his words for. He asks when he does not know one, so nobody has to come here for it.</summary>
    private void DrawWords(Ui ui, SetupLab lab, IReadOnlyList<OwnWord> words)
    {
        using var card = ui.Card("Your words", "What you call it when your car does something. The engineer asks once when he does not know a word.");
        foreach (var word in words)
            if (ui.RowRemove($"{word.Word}: {Small(TitleOf(Complaints, word.Means))}{(word.Where == FeelingPhase.Everywhere ? "" : $", {Small(TitleOf(Parts, word.Where))}")}", "")) Ask(ui, () => lab.ForgetWord(word.Word));
        if (!ui.More("Add a word")) return;
        ui.TextBox("Your word", ref _newWord.Word, "sleepy", most: Util.OwnText.Longest, live: true);
        ui.Choice("What the car does then", ref _newWord.Means, [.. Complaints.Where(one => OwnWord.CanMean(one.Item1))]);
        ui.Choice("Where in the corner", ref _newWord.Where, Parts);
        if (!ui.Button("Add", enabled: Util.OwnText.Clean(_newWord.Word).Length > 0)) return;
        var (added, means, where) = _newWord;
        Ask(ui, () => lab.LearnWord(added, means, where));
        _newWord.Word = "";

        static string TitleOf<T>((T, string)[] all, T one) where T : struct => Array.Find(all, title => title.Item1.Equals(one)).Item2;
        static string Small(string title) => char.ToLowerInvariant(title[0]) + title[1..];
    }

    private static string PhaseName(FeelingPhase phase) => phase switch
    {
        FeelingPhase.Everywhere => "Better or worse",
        FeelingPhase.Braking => "Braking",
        FeelingPhase.Entry => "Turning in",
        FeelingPhase.Middle => "Middle of the corner",
        FeelingPhase.Exit => "Out of the corner",
        FeelingPhase.Kerbs => "Kerbs",
        _ => "Straights",
    };
}
