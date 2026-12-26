using System.Diagnostics;
using System.Text;
using Wsr.Core.Manuals;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;

namespace Wsr.Lab;

/// <summary>
/// Reads a folder full of official manuals and tells how well that went, and whether the numbers we call checked stand
/// where the manual speaks of that setting. The manuals and their text stay outside of this repository.
/// </summary>
internal static class ManualReport
{
    /// <summary>What the headings of a setting contain. The first part of an id that fits counts.</summary>
    private static readonly (string Id, string[] Headings)[] Places =
    [
        ("-bar", ["ARB", "ANTI-ROLL"]), ("traction-control", ["TRACTION", "TC "]), ("abs", ["ABS", "ANTI-LOCK"]), ("stability-control", ["DSC", "ABS", "TRACTION", "ESC"]),
        ("bump-gap", ["BUMP RUBBER"]), ("bump", ["COMP", "BUMP"]), ("rebound", ["REBOUND", "RBD"]), ("throttle-shape", ["THROTTLE", "RED ROTARY"]), ("engine-map", ["ENGINE MAP", "FDS"]),
        ("power-steering", ["POWER STEERING", "EPAS"]), ("brake-bias", ["BRAKE PRESSURE BIAS", "BRAKE BIAS"]), ("master-cylinder", ["MASTER CYL"]),
    ];
    private static readonly string[] Words = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    /// <param name="output">Folder for the texts, empty = keep none.</param>
    public static int Run(string folder, string output)
    {
        var texts = new Dictionary<string, PdfText>(StringComparer.OrdinalIgnoreCase);
        var time = Stopwatch.StartNew();
        foreach (var path in Directory.GetFiles(folder, "*.pdf").Order(StringComparer.Ordinal))
        {
            var one = Stopwatch.StartNew();
            var read = PdfText.Read(File.ReadAllBytes(path));
            texts[Path.GetFileName(path)] = read;
            Console.WriteLine($"{Path.GetFileName(path),-48} {read.Outcome,-8} {read.Pages,3} pages {read.Text.Length / 1000,4} thousand letters {one.ElapsedMilliseconds,5} ms");
            if (output.Length > 0) File.WriteAllText(Path.Combine(Directory.CreateDirectory(output).FullName, Path.GetFileName(path) + ".txt"), read.Text);
        }
        Console.WriteLine($"{texts.Count} manuals in {time.Elapsed.TotalSeconds:0.0} s, most memory {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MB");
        Console.WriteLine();
        foreach (var car in new CarLibrary().All)
            if (texts.TryGetValue(car.ManualUrl[(car.ManualUrl.LastIndexOf('/') + 1)..], out var manual)) Check(car, manual.Text);
        return texts.Values.All(read => read.Outcome == PdfOutcome.Good) ? 0 : 1;
    }

    /// <summary>A line about a number does not have to be a mistake: the game may have changed after the manual was written.</summary>
    private static void Check(CarFacts car, string manual)
    {
        var (missing, found) = (new StringBuilder(), 0);
        if (car.Checked) Look("size", manual, ("wheelbase", car.Wheelbase * 1000, "mm"), ("weight", car.WeightKg, "kg"));
        if (car.RideHeight is { Checked: true } height) Look("ride height", manual, ("front", height.Front, "mm"), ("rear", height.Rear, "mm"));
        if (car.Wing is { Checked: true } wing)
            Look("wing", manual, ("front up", wing.FrontPerStepUp, "mm"), ("rear up", wing.RearPerStepUp, "mm"), ("front down", wing.FrontPerStepDown, "mm"), ("rear down", wing.RearPerStepDown, "mm"));
        var sections = ManualText.Sections(manual);
        foreach (var setting in car.Settings.Where(setting => setting.Checked))
        {
            var headings = Places.FirstOrDefault(place => setting.Id.Contains(place.Id, StringComparison.Ordinal)).Headings ?? [];
            var about = string.Join('\n', sections.Where(section => headings.Any(heading => section.Title.Contains(heading, StringComparison.Ordinal))).Select(section => section.Text));
            Look(about.Length > 0 ? setting.Id : $"{setting.Id} (no heading)", about, ("least", setting.Min, ""), ("most", setting.Max, ""), ("off", setting.Off, ""));
        }
        Console.WriteLine($"{car.Name,-32} {found,3} numbers found{(missing.Length == 0 ? "" : $", not found: {missing}")}");

        void Look(string what, string text, params ReadOnlySpan<(string Name, float Number, string Unit)> numbers)
        {
            foreach (var (name, number, unit) in numbers)
            {
                if (float.IsNaN(number)) continue;
                if (StandsIn(text, MathF.Abs(number), unit)) found++;
                else missing.Append($"{what} {name} {number:0.##}; ");
            }
        }
    }

    private static bool StandsIn(string text, float number, string unit)
    {
        // "2,700mm", "2700 mm" and "2700.0 mm" are the same.
        text = string.Join(' ', text.Replace(",", "", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var written = number.ToString("0.##");
        for (var at = text.IndexOf(written, StringComparison.Ordinal); at >= 0; at = text.IndexOf(written, at + 1, StringComparison.Ordinal))
        {
            var after = text.AsSpan(at + written.Length);
            if (after.StartsWith(".0")) after = after[2..];
            if ((at == 0 || !char.IsAsciiDigit(text[at - 1])) && (after.IsEmpty || !char.IsAsciiDigit(after[0])) && after.TrimStart().StartsWith(unit)) return true;
        }
        return unit.Length == 0 && number < Words.Length && number == (int)number && text.Contains(Words[(int)number], StringComparison.OrdinalIgnoreCase);
    }
}
