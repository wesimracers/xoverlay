using Wsr.Core.Drawing;
using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the app knows about one car and how sure it is, what the driver knows better, and the manuals.</summary>
public sealed class CarPanel
{
    /// <summary>What a higher number does to the car, by the last word of the id. "More" alone could mean anything.</summary>
    private static readonly (string Ids, string More, string Less)[] Ways =
    [
        ("wing flap planes gurney", "more downforce", "less downforce"), ("bar size spring bump rebound damping slope", "stiffer", "softer"), ("height perch pushrod turns", "a higher car", "a lower car"),
        ("preload ramps plates coast drive", "more locking", "less locking"), ("camber", "more camber", "less camber"), ("toe", "more toe-in", "more toe-out"), ("bias target migration", "more to the front", "more to the rear"),
        ("abs control slip steering", "more help", "less help"), ("duct radiator", "more closed", "more open"), ("pressure", "more pressure", "less pressure"),
        ("pads", "more friction", "less friction"), ("cylinder", "a larger one", "a smaller one"),
    ];

    /// <summary>More of them do not fit into the table.</summary>
    private const int FewChoices = 3;

    /// <summary>The setting that is explained in the table.</summary>
    private SettingFacts? _open;
    private Task<string>? _adding;
    private string _trouble = "";

    /// <param name="path">As the game writes the car. Empty = no car yet: only his file and the manuals.</param>
    /// <param name="name">What the game shows, for a car we do not know.</param>
    public void Draw(Ui ui, IAppModel app, Sim sim, string path, string name)
    {
        var cars = app.Service<CarLibrary>();
        cars.LookAgain();
        var facts = path.Length == 0 ? null : cars.Find(path);
        if (path.Length > 0) DrawFacts(ui, facts, name);
        DrawOwn(ui, cars);
        // DrawManuals(ui, app, sim, facts?.Name ?? name);  // 261226-201731 CLA
        DrawManuals(ui, app, sim, path.Length > 0 ? app.Service<ManualShelf>().NameOf(path, name) : name);  // 261226-201731 CLA
    }

    // ---- what is known ----

    private void DrawFacts(Ui ui, CarFacts? facts, string name)
    {
        if (ui.Filter.Length > 0) return;
        using var card = ui.Card(facts?.Name ?? name, facts is null ? "" : Sureness(facts));
        if (facts is null)
        {
            ui.Paragraph("Nothing is known about this car yet. Your own test laps tell which way a setting works, and you can write down what you know.", UiTheme.Soft);
            return;
        }
        if (facts.RideHeight is { } height)
            ui.Value("Best ride height on track", Both(", ", Millimetres(height.Front, " front"), Millimetres(height.Rear, " rear")), help: $"{(height.Checked ? "" : "Probably. ")}{height.Note}".Trim());
        if (facts.Wing is { } wing) DrawWing(ui, wing);
        if (facts.TestOrder.Count > 0) ui.Row("Worth testing first", Names(facts, facts.TestOrder.Take(5)), 0, out _);
        if (facts.InCockpit.Count > 0) ui.Row("You can change it while driving", Names(facts, facts.InCockpit), 0, out _);
        if (facts.Notes.Count > 0)
        {
            ui.Space(6);
            ui.Document(string.Join('\n', facts.Notes.Select(note => $"- {note}")));
        }
        if (facts.Settings.Count > 0 && ui.More($"All {facts.Settings.Count} settings")) DrawSettings(ui, facts);
    }

    private static void DrawWing(Ui ui, WingRule wing)
    {
        var (up, down) = (Both(" or ", Moved("front", wing.FrontPerStepUp), Moved("rear", wing.RearPerStepUp)), Both(" or ", Moved("front", wing.FrontPerStepDown), Moved("rear", wing.RearPerStepDown)));
        if (up.Length > 0) ui.Value("Rear wing up by 1", up, help: $"Keeps the balance in fast corners{(wing.Checked ? "" : ", probably")}.{(float.IsNaN(wing.MostDownforceWing) ? "" : $" Above {wing.MostDownforceWing:0.#} more wing only costs speed.")}");
        // Most cars go back the same way, LMP2 cars do not.
        if (wing.FrontPerStepUp + wing.FrontPerStepDown is not (0 or float.NaN) || wing.RearPerStepUp + wing.RearPerStepDown is not (0 or float.NaN)) ui.Value("Rear wing down by 1", down);
    }

    private static string Sureness(CarFacts facts)
    {
        var (sure, all) = (facts.Settings.Count(setting => setting.Checked), facts.Settings.Count);
        var from = facts.ManualUrl.Length > 0 ? "From its official manual, in our own words." : "It has no official manual: this comes from the game and from cars of its kind.";
        var numbers = sure == all ? "All numbers are checked." : sure == 0 ? "No number is checked yet, so take them as probable." : $"{sure} of {all} settings are checked, take the others as probable.";
        return $"{from} {numbers} What you measure yourself counts more.";
    }

    /// <summary>One end of the car is often known without the other.</summary>
    private static string Both(string between, string front, string rear) => front.Length > 0 && rear.Length > 0 ? front + between + rear : front + rear;

    private static string Millimetres(float number, string end) => float.IsNaN(number) ? "" : $"{number:0.#} mm{end}";

    /// <summary>"front 3 mm lower".</summary>
    private static string Moved(string end, float millimetres) => float.IsNaN(millimetres) || millimetres == 0 ? "" : $"{end} {MathF.Abs(millimetres):0.#} mm {(millimetres < 0 ? "lower" : "higher")}";

    private static string Names(CarFacts facts, IEnumerable<string> ids) => string.Join(", ", ids.Select(id => facts.Settings.First(setting => setting.Id == id).Name));

    private void DrawSettings(Ui ui, CarFacts facts)
    {
        ReadOnlySpan<ListColumn> columns = [new("Setting", 4.1f), new("A higher number is", 3), new("Range", 4.1f), new("", 1.8f, TextAlign.Right)];
        var all = facts.Settings;
        ui.Paragraph("Click one to read what it does.", UiTheme.Soft, ui.Small);
        var about = _open is null ? "" : $"{_open.Effect}{(_open.Note.Length > 0 ? $" {_open.Note}" : "")}{(_open.Choices.Count > FewChoices ? $" To choose from: {string.Join(", ", _open.Choices)}." : "")}";
        var clicked = ui.Table(facts.Name, columns, all.Count, _open is null ? -1 : all.ToList().IndexOf(_open), (row, column) => column switch
        {
            0 => (all[row].Name, UiTheme.Strong),
            1 => (HigherIs(all[row]), all[row].Amount == Direction.Unknown ? UiTheme.Soft : UiTheme.Text),
            2 => (RangeOf(all[row]), UiTheme.Text),
            _ => (all[row].Checked ? "checked" : "", UiTheme.Soft),
        }, note: about);
        if (clicked >= 0) (_open, _) = (all[clicked] == _open ? null : all[clicked], ui.Changed());
    }

    private static string HigherIs(SettingFacts it)
    {
        if (it.Amount == Direction.Unknown) return "not known";
        var isMore = it.Amount == Direction.HigherIsMore;
        // LMP2 cars have a gap where the others have a perch.
        if (it.Name.EndsWith("gap", StringComparison.Ordinal)) return isMore ? "a wider gap" : "a smaller gap";
        var word = it.Id[(it.Id.LastIndexOf('-') + 1)..];
        foreach (var (ids, more, less) in Ways)
            if (ids.Split(' ').Contains(word)) return isMore ? more : less;
        return isMore ? "more" : "less";
    }

    /// <summary>"6 to 10 degrees, step 0.5".</summary>
    private static string RangeOf(SettingFacts it)
    {
        var unit = it.Unit is "" or "clicks" ? "" : $" {it.Unit}";
        if (it.Choices.Count > 0) return $"{(it.Choices.Count > FewChoices ? $"{it.Choices[0]} to {it.Choices[^1]}" : string.Join(", ", it.Choices))}{unit}";
        var parts = new List<string>();
        var hasRange = !float.IsNaN(it.Min + it.Max);
        if (hasRange) parts.Add($"{it.Min:0.##} to {it.Max:0.##}{unit}");
        if (!float.IsNaN(it.Step) && it.Step != 1) parts.Add($"step {it.Step:0.##}{(hasRange ? "" : unit)}");
        if (!float.IsNaN(it.Off)) parts.Add($"{it.Off:0.##} is off");
        return string.Join(", ", parts);
    }

    // ---- what he knows better ----

    private static void DrawOwn(Ui ui, CarLibrary cars)
    {
        using var card = ui.Card("Your own facts", "What you write down wins over everything the app knows, and you can add cars that are missing. The file explains itself.");
        foreach (var problem in cars.Problems) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
        if (!ui.Button("Open my car file")) return;
        try
        {
            ui.Host.OpenFile(cars.PrepareOwn());
            ui.Toast("Save it and come back: it counts at once");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ui.Toast("The file could not be made. Is the disk full?");
        }
    }

    // ---- manuals ----

    private void DrawManuals(Ui ui, IAppModel app, Sim sim, string car)
    {
        var (shelf, lab) = (app.Service<ManualShelf>(), app.Settings.SetupLab);
        using var card = ui.Card("Manuals", "They stay on this PC. An AI gets a passage only when you ask what the manual says.");
        if (_adding is { IsCompleted: true } done)
        {
            (_adding, _trouble) = (null, done.IsCompletedSuccessfully ? done.Result : "The PDF could not be read.");
            if (_trouble.Length == 0) ui.Toast("Added");
        }
        if (_trouble.Length > 0) ui.Notice(_trouble, UiTheme.Warn, Shapes.Warning);
        var newest = shelf.All.Reverse().ToList();
        if (ui.Filter.Length == 0)
        {
            foreach (var manual in newest.Where(manual => manual.Car == car)) DrawManual(ui, shelf, manual, "");
            if (car.Length > 0 && !newest.Exists(manual => manual.Car == car))
                ui.Paragraph(sim == Sim.IRacing && lab.CheckManuals ? "None for this car yet. When iRacing has one, it comes by itself while you are in the garage." : "None for this car yet.", UiTheme.Soft);
        }
        if (_adding is not null)
        {
            ui.Paragraph("Reading the PDF. One moment.", UiTheme.Soft);
            ui.WakeIn(0.2);
        }
        else if (car.Length > 0 && ui.Button("Add a PDF") && ui.Host.PickFile($"A manual or guide for the {car}", "PDF|*.pdf") is { } file) (_adding, _trouble, _) = (shelf.AddAsync(file, car), "", ui.Changed());
        // if (ui.Toggle("Look for new manuals once a week", ref lab.CheckManuals, "On iRacing's website, only for cars you drive, and never while you drive.")) app.Save();  // 261226-201731 CLA
        if (ui.Toggle("Look for new manuals once a week", ref lab.CheckManuals, "On iRacing's website, for every car that you have setups of, one after the other while no game runs.")) app.Save();  // 261226-201731 CLA
        var others = newest.Where(manual => manual.Car != car).ToList();
        if (others.Count == 0 || ui.Filter.Length > 0 || !ui.More($"Of other cars ({others.Count})")) return;
        foreach (var manual in others) DrawManual(ui, shelf, manual, $"{manual.Car}. ");
    }

    private static void DrawManual(Ui ui, ManualShelf shelf, Manual manual, string whose)
    {
        using var scope = ui.Scope(manual.Car);
        var help = $"{whose}{(manual.Address.Length > 0 ? "From iRacing" : "Added by you")}, {manual.Added.ToLocalTime():d MMMM yyyy}. {manual.Problem}".TrimEnd();
        if (ui.RowButton(manual.File, help, "Open")) ui.Host.OpenFile(shelf.PathOf(manual));
        if (manual.Changes.Count == 0) return;
        ui.Paragraph("Changed since the version before:", UiTheme.Soft, ui.Small);
        ui.Document(string.Join('\n', manual.Changes.Select(change => $"- {change}")));
        ui.Space(6);
    }
}
