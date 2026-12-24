using Wsr.Core.Drawing;
using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the app knows about one car and how sure it is, what the driver knows better, and the manuals.</summary>
public sealed class CarPanel
{
    /// <summary>The setting that is explained below the table.</summary>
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
        DrawManuals(ui, app, sim, facts?.Name ?? name);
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
            ui.Value("Best ride height on track", float.IsNaN(height.Front + height.Rear) ? "" : $"{height.Front:0.#} mm front, {height.Rear:0.#} mm rear", help: $"{(height.Checked ? "" : "Probably. ")}{height.Note}".Trim());
        if (facts.Wing is { } wing)
            ui.Value("One step more rear wing", string.Join(" or ", new[] { Moved("front", wing.FrontPerStepUp), Moved("rear", wing.RearPerStepUp) }.Where(part => part.Length > 0)), help: wing.Checked ? "Keeps the balance in fast corners." : "Keeps the balance in fast corners, probably.");
        if (facts.TestOrder.Count > 0) ui.Value("Worth testing first", "", help: Names(facts, facts.TestOrder.Take(5)));
        if (facts.InCockpit.Count > 0) ui.Value("You can change it while driving", "", help: Names(facts, facts.InCockpit));
        if (facts.Notes.Count > 0)
        {
            ui.Space(6);
            ui.Document(string.Join('\n', facts.Notes.Select(note => $"- {note}")));
        }
        if (facts.Settings.Count > 0 && ui.More($"All {facts.Settings.Count} settings")) DrawSettings(ui, facts);
    }

    private static string Sureness(CarFacts facts)
    {
        var (sure, all) = (facts.Settings.Count(setting => setting.Checked), facts.Settings.Count);
        var from = facts.ManualUrl.Length > 0 ? "From its official manual, in our own words." : "It has no official manual: this comes from the game and from cars of its kind.";
        var numbers = sure == all ? "All numbers are checked." : sure == 0 ? "No number is checked yet, so take them as probable." : $"{sure} of {all} settings are checked, take the others as probable.";
        return $"{from} {numbers} What you measure yourself counts more.";
    }

    /// <summary>"front 3 mm lower".</summary>
    private static string Moved(string end, float millimetres) => float.IsNaN(millimetres) || millimetres == 0 ? "" : $"{end} {MathF.Abs(millimetres):0.#} mm {(millimetres < 0 ? "lower" : "higher")}";

    private static string Names(CarFacts facts, IEnumerable<string> ids) => string.Join(", ", ids.Select(id => facts.Settings.First(setting => setting.Id == id).Name));

    private void DrawSettings(Ui ui, CarFacts facts)
    {
        ReadOnlySpan<ListColumn> columns = [new("Setting", 4), new("A higher number is", 3), new("Range", 5), new("", 2, TextAlign.Right)];
        var all = facts.Settings;
        var clicked = ui.Table(facts.Name, columns, all.Count, _open is null ? -1 : all.ToList().IndexOf(_open), (row, column) => column switch
        {
            0 => (all[row].Name, UiTheme.Strong),
            1 => (HigherIs(all[row]), all[row].Amount == Direction.Unknown ? UiTheme.Soft : UiTheme.Text),
            2 => (RangeOf(all[row]), UiTheme.Text),
            _ => (all[row].Checked ? "checked" : "probably", UiTheme.Soft),
        });
        if (clicked >= 0) (_open, _) = (all[clicked] == _open ? null : all[clicked], ui.Changed());
        if (_open is null || !all.Contains(_open)) return;
        ui.Space(8);
        ui.Paragraph($"{_open.Name}: {_open.Effect} {_open.Note}".TrimEnd());
    }

    /// <summary>What the dial does to the car, because "more" alone could mean anything.</summary>
    private static string HigherIs(SettingFacts it)
    {
        var (more, less) = it.Id[(it.Id.LastIndexOf('-') + 1)..] switch
        {
            "wing" or "flap" or "planes" or "gurney" => ("more downforce", "less downforce"),
            "height" or "perch" or "pushrod" or "turns" => ("a higher car", "a lower car"),
            "bar" or "size" or "spring" or "bump" or "rebound" or "damping" or "slope" => ("stiffer", "softer"),
            "abs" or "control" or "gain" or "slip" or "steering" => ("more help", "less help"),
            "bias" or "target" => ("more to the front", "more to the rear"),
            _ => ("more", "less"),
        };
        return it.Amount switch { Direction.HigherIsMore => more, Direction.HigherIsLess => less, _ => "not known" };
    }

    private static string RangeOf(SettingFacts it)
    {
        var unit = it.Unit is "" or "clicks" ? "" : it.Unit == "%" ? " %" : $" {it.Unit}";
        if (it.Choices.Count > 0) return $"{string.Join(", ", it.Choices)}{unit}";
        var parts = new List<string>();
        if (!float.IsNaN(it.Min + it.Max)) parts.Add($"{it.Min:0.##} to {it.Max:0.##}{unit}");
        if (!float.IsNaN(it.Step) && it.Step != 1) parts.Add($"steps of {it.Step:0.##}{unit}");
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
        using var card = ui.Card("Manuals", "They stay on this PC, and nobody gets their text.");
        if (_adding is { IsCompleted: true } done)
        {
            (_adding, _trouble) = (null, done.IsCompletedSuccessfully ? done.Result : "The PDF could not be read.");
            if (_trouble.Length == 0) ui.Toast("Added");
        }
        if (_trouble.Length > 0) ui.Notice(_trouble, UiTheme.Warn, Shapes.Warning);
        var newest = shelf.All.Reverse().ToList();
        if (ui.Filter.Length == 0)
        {
            foreach (var manual in newest.Where(manual => manual.Car == car)) DrawManual(ui, shelf, manual);
            if (car.Length > 0 && !newest.Exists(manual => manual.Car == car))
                ui.Paragraph(sim == Sim.IRacing && lab.CheckManuals ? "None for this car yet. When iRacing has one, it comes by itself while you are in the garage." : "None for this car yet.", UiTheme.Soft);
        }
        if (_adding is not null)
        {
            ui.Paragraph("Reading the PDF. One moment.", UiTheme.Soft);
            ui.WakeIn(0.2);
        }
        else if (car.Length > 0 && ui.Button("Add a PDF") && ui.Host.PickFile($"A manual or guide for the {car}", "PDF|*.pdf") is { } file) (_adding, _trouble, _) = (shelf.AddAsync(file, car), "", ui.Changed());
        if (ui.Toggle("Look for new manuals once a week", ref lab.CheckManuals, "On iRacing's website, only for cars you drive, and never while you drive.")) app.Save();
        var others = newest.Where(manual => manual.Car != car).ToList();
        if (others.Count == 0 || ui.Filter.Length > 0 || !ui.More($"Of other cars ({others.Count})")) return;
        foreach (var manual in others) DrawManual(ui, shelf, manual);
    }

    private static void DrawManual(Ui ui, ManualShelf shelf, Manual manual)
    {
        using var scope = ui.Scope(manual.Car);
        var help = $"{manual.Car}. {(manual.Address.Length > 0 ? "From iRacing" : "Added by you")}, {manual.Added.ToLocalTime():d MMMM yyyy}. {manual.Problem}".TrimEnd();
        if (ui.RowButton(manual.File, help, "Open")) ui.Host.OpenFile(shelf.PathOf(manual));
        if (manual.Changes.Count == 0) return;
        ui.Paragraph("Changed since the version before:", UiTheme.Soft, ui.Small);
        ui.Document(string.Join('\n', manual.Changes.Select(change => $"- {change}")));
        ui.Space(6);
    }
}
