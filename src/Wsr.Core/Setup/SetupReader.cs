using System.Globalization;
using System.Runtime.CompilerServices;
using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>One line of the garage, understood.</summary>
/// <param name="Number">NaN when the line is a word ("Medium") or two numbers that mean one thing ("40/65").</param>
/// <param name="Unit">As the game writes it, without the name of a dial: "N/mm", "mm", "%", empty for clicks and dials.</param>
/// <param name="Decimals">Of the number as it is shown.</param>
/// <param name="Position">LMU counts the positions of every setting, -1 elsewhere. One step in the garage is one position.</param>
internal sealed record SetupLine(string Path, LineMeaning Meaning, string Text, float Number, string Unit, int Decimals, int Position, int Lowest, int Highest)
{
    /// <summary>A real unit says by itself what a higher number means. Clicks and dials do not: they run the other way on some cars. Neither does the angle of an anti-roll bar's blade.</summary>
    public bool HasRealUnit => Unit is "N/mm" or "mm" or "cm" or "in" or "deg" or "Nm" or "ft" or "%" or "kPa" or "psi" or "bar" or "lbf/in" or "Turns" or "kW" && !Meaning.Id.EndsWith("-bar", StringComparison.Ordinal) || Meaning.Id == "brake-bias";
}

/// <summary>Turns the garage texts of the games into settings with numbers.</summary>
internal static class SetupReader
{
    /// <summary>Newtons. No car is lighter on one wheel.</summary>
    private const float LeastCornerWeight = 1000;
    /// <summary>Every comparison asks for the same sheets again and again. They never change, and what was read of them goes away with them.</summary>
    private static readonly ConditionalWeakTable<SetupSheet, IReadOnlyList<SetupLine>> Known = [];

    /// <summary>All lines in the order of the garage. A setting that the garage shows on two pages comes once.</summary>
    public static IReadOnlyList<SetupLine> Read(SetupSheet sheet) => Known.GetValue(sheet, ReadNow);

    private static List<SetupLine> ReadNow(SetupSheet sheet)
    {
        var lines = new List<SetupLine>(sheet.Values.Count);
        var seen = new HashSet<(string, Corner4, string)>();
        foreach (var (path, text) in sheet.Values)
        {
            var meaning = SettingNames.Of(path, sheet.Values.ContainsKey);
            var position = sheet.Positions.TryGetValue(path, out var known) ? known : new SettingPosition(-1);
            if (meaning.Kind == LineKind.Setting && meaning.Id != "gears" && position.Now < 0 && !seen.Add((meaning.Id, meaning.Place, text))) continue;
            var (number, unit, decimals) = Number(text);
            lines.Add(new SetupLine(path, meaning, text, number, unit, decimals, position.Now, position.Lowest, position.Highest));
        }
        return lines;
    }

    /// <summary>
    /// The first number of a text and its unit: "-21.5 mm", "+0.1 mm", "51.00%", "4 (TC B)", "9.5°", "D3", "Position 5",
    /// "13.2 mm 82.5 mm". Two answers in one ("40/65", "1-2") are no number, and neither is a word.
    /// </summary>
    public static (float Number, string Unit, int Decimals) Number(string text)
    {
        var none = (float.NaN, "", 0);
        var from = text.AsSpan().IndexOfAnyInRange('0', '9');
        if (from < 0) return none;
        var to = from;
        while (IsDigit(to) || (text[to..].StartsWith('.') && IsDigit(to + 1))) to++;
        if ((text[to..].StartsWith('/') || text[to..].StartsWith('-')) && IsDigit(to + 1)) return none;
        if (!float.TryParse(text.AsSpan(from, to - from), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return none;
        var dot = text.IndexOf('.', from, to - from);
        return (from > 0 && text[from - 1] is '-' or '\u2212' ? -number : number, UnitAfter(text.AsSpan(to).TrimStart()), dot < 0 ? 0 : to - dot - 1);

        bool IsDigit(int at) => at < text.Length && char.IsAsciiDigit(text[at]);
    }

    private static string UnitAfter(ReadOnlySpan<char> rest)
    {
        if (rest.StartsWith("°") || rest.StartsWith("deg")) return "deg";
        if (rest.StartsWith("%")) return "%";
        var end = 0;
        while (end < rest.Length && (char.IsAsciiLetter(rest[end]) || rest[end] == '/')) end++;
        return rest[..end].ToString();
    }

    /// <summary>
    /// The setup by its content: the same number for the same settings, whatever the file is called. What moves by itself,
    /// fuel, tyres and lights are left out. Never 0.
    /// </summary>
    public static long PrintOf(SetupSheet sheet)
    {
        var hash = 14695981039346656037UL;
        foreach (var line in Read(sheet).Where(line => IsPart(line)).OrderBy(line => line.Path, StringComparer.Ordinal))
            foreach (var letter in line.Position >= 0 ? $"{line.Path}={line.Position}\n" : $"{line.Path}={line.Text}\n") hash = (hash ^ letter) * 1099511628211UL;
        return hash == 0 ? 1 : (long)hash;
    }

    /// <summary>Belongs to the setup itself. LMU lists settings that a car does not have at position 0, and leaves them out in its recordings; those have some lines of their own.</summary>
    public static bool IsPart(SetupLine line) => line.Meaning.Kind is LineKind.Setting or LineKind.Unknown && line.Position != 0 && !line.Path.StartsWith("OTHER/", StringComparison.Ordinal);

    /// <summary>
    /// Two lines say the same. With another amount of fuel the car stands a little higher or lower, and iRacing then shows
    /// slightly different heights and angles although nobody has touched them.
    /// </summary>
    public static bool Same(SetupLine? one, SetupLine? two, bool sameFuel)
    {
        if (one is null || two is null) return (one ?? two) is not { } single || !IsPart(single);
        if (one.Position >= 0 && two.Position >= 0) return one.Position == two.Position;
        if (one.Text == two.Text) return true;
        if (one.Unit != two.Unit || float.IsNaN(one.Number) || float.IsNaN(two.Number)) return false;
        var free = sameFuel || one.Meaning.Area is not (Area.RideHeight or Area.Alignment or Area.Springs) ? 0 : one.Unit switch { "deg" => 0.15f, "mm" or "in" when one.Meaning.Id.EndsWith("ride-height", StringComparison.Ordinal) => 1.5f * PerMillimetre(one.Unit), "Turns" => 0.05f, _ => 0 };
        return MathF.Abs(one.Number - two.Number) <= free + 0.0001f;
    }

    public static bool SameFuel(IEnumerable<SetupLine> one, IEnumerable<SetupLine> two) => !(MathF.Abs(FuelOf(one) - FuelOf(two)) > 1);

    /// <summary>NaN when the garage does not show the fuel.</summary>
    public static float FuelOf(IEnumerable<SetupLine> lines) => lines.FirstOrDefault(line => line.Meaning.Id == SetupDifference.Fuel) is { } fuel ? LitresOf(fuel) : float.NaN;

    public static float LitresOf(SetupLine fuel) => fuel.Number * (fuel.Unit.StartsWith("gal", StringComparison.OrdinalIgnoreCase) ? 3.785f : 1);

    /// <summary>One millimetre in the unit of the garage.</summary>
    public static float PerMillimetre(string unit) => unit switch { "cm" => 0.1f, "in" => 1 / 25.4f, _ => 1 };

    /// <summary>False for the first moments in the garage: iRacing then shows a car that hangs in the air.</summary>
    public static bool StandsOnItsWheels(SetupSheet sheet)
    {
        foreach (var (path, text) in sheet.Values)
            if (path.EndsWith("/CornerWeight", StringComparison.Ordinal) && Number(text).Number < LeastCornerWeight) return false;
        return true;
    }
}
