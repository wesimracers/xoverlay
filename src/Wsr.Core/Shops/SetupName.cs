using System.Text.RegularExpressions;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

public enum SetupKind : byte { Unknown, Qualifying, Race, Endurance }

/// <summary>What a setup is made for, as far as the name of its file says it. What it does not say is unknown or false.</summary>
public sealed record SetupName
{
    public SetupKind Kind { get; init; }
    public bool Wet { get; init; }
    /// <summary>Surely for a dry track: it says so, or its name is built in a way in which a wet one would say so.</summary>
    public bool Dry { get; init; }
    /// <summary>Easier to drive.</summary>
    public bool Safe { get; init; }
    /// <summary>The fastest and hardest to drive, "Esport".</summary>
    public bool Fast { get; init; }
    public bool Fixed { get; init; }
    /// <summary>For cars whose weight and power the series has adjusted.</summary>
    public bool Bop { get; init; }
    public bool OneLap { get; init; }
    public bool FullTank { get; init; }
    public float Litres { get; init; } = float.NaN;
    /// <summary>1 when it does not say.</summary>
    public int Number { get; init; } = 1;
    /// <summary>The Tuesday of its race week.</summary>
    public DateOnly? Week { get; init; }
    /// <summary>Year and month of the version of the game it is made for, "2026.09" for 26S4. Empty when it does not say.</summary>
    public string Version { get; init; } = "";
    /// <summary>The weather it was made in.</summary>
    public SetupWeather? Weather { get; init; }

    /// <summary>What the name of a setup file tells, with or without its ending.</summary>
    public static SetupName Of(string file) => NameFacts.Of(StemOf(file)).Setup;

    /// <summary>"race.v2" for "race.v2.sto": a point in the name is no ending.</summary>
    internal static string StemOf(string file) => Path.GetExtension(file).ToLowerInvariant() is ".sto" or ".svm" or ".blap" or ".olap" ? Path.GetFileNameWithoutExtension(file) : file;

    /// <summary>"Endurance, week of 15 December, made for 19 °C, 56 % humidity". Empty when the name says nothing.</summary>
    public string InWords(bool metric, bool celsius)
    {
        var parts = new List<string>();
        if (Kind != SetupKind.Unknown) parts.Add($"{Kind}{(Number > 1 ? $" {Number}" : "")}");
        if (Fixed) parts.Add("fixed setup");
        if (Wet) parts.Add("wet");
        if (Safe) parts.Add("safe");
        if (Fast) parts.Add("fastest");
        if (OneLap) parts.Add("one lap");
        if (FullTank) parts.Add("full tank");
        if (Litres > 0) parts.Add(metric ? $"{Litres:0} litres" : $"{new Model.Units(metric, celsius).Volume(Litres):0.0} gallons");
        if (Bop) parts.Add("BOP");
        if (Week is { } week) parts.Add($"week of {week:d MMMM}");
        if (Weather is { } weather) parts.Add($"made for {(celsius ? $"{(weather.AirF - 32) / 1.8f:0} °C" : $"{weather.AirF} °F")}, {weather.Humidity} % humidity");
        var words = string.Join(", ", parts);
        return Format.Capital(words);
    }

    /// <summary>
    /// The short name of the driver's own way: R_261222_F67_MOSTLY_CLOUDY_H71_W10. Kind, W for wet, the Tuesday of the race week, and the weather when it is known. Behind that only SAFE: he wants one setup of
    /// every kind and its safe one, not R1, R2, BOP and FULL beside each other. Null when it is not known what it is for.
    /// </summary>
    public string? Short(DateOnly week)
    {
        if (Kind == SetupKind.Unknown) return null;
        // With a full tank or a number of litres it is for a long race.
        var letter = Kind == SetupKind.Race && (FullTank || Litres > 0) ? 'E' : Kind.ToString()[0];
        var weather = Weather is { } known ? $"_F{known.AirF}_{known.Sky}_H{known.Humidity}_{known.Wind}{known.WindMph}" : "";
        // return $"{letter}{(Wet ? "W" : "")}_{Week ?? week:yyMMdd}{weather}{(Number > 1 ? $"_{Number}" : "")}{(Fixed ? "_FIXED" : "")}{(Bop ? "_BOP" : "")}{(OneLap ? "_1LAP" : "")}{(Fast ? "_FAST" : "")}{(Safe ? "_SAFE" : "")}";  // 261226-174142 CLA
        return $"{letter}{(Wet ? "W" : "")}_{Week ?? week:yyMMdd}{weather}{(Safe ? "_SAFE" : "")}";  // 261226-201731 CLA
    }

    /// <summary>R, RW, E, EW, Q and QW alone are what he calls his own setups when what comes from a shop gets a short name.</summary>
    /// <param name="stem">Without its ending.</param>
    public static bool IsHisOwn(string stem) => stem.ToUpperInvariant() is "R" or "RW" or "E" or "EW" or "Q" or "QW";
}

/// <param name="AirF">Degrees Fahrenheit, as the names have it.</param>
/// <param name="Sky">"PARTLY_CLOUD".</param>
/// <param name="Wind">Where it comes from, "NNE".</param>
// public sealed record SetupWeather(int AirF, string Sky, int Humidity, string Wind, int WindMph)  // 261226-174142 CLA
public sealed partial record SetupWeather(int AirF, string Sky, int Humidity, string Wind, int WindMph)  // 261226-174142 CLA
{
    private static readonly string[] Skies = ["clear", "mostly_clear", "partly_cloud", "partly_cloudy", "mostly_cloudy", "cloudy", "overcast", "heavy_overcast", "fog"];
    private static readonly string[] Winds = ["n", "nne", "ne", "ene", "e", "ese", "se", "sse", "s", "ssw", "sw", "wsw", "w", "wnw", "nw", "nnw"];

    /// <summary>f66, partly, cloud, h56, s7. Null when it is anything else.</summary>
    internal static SetupWeather? Of(ReadOnlySpan<string> words)
    {
        for (var sky = 1; sky <= 2 && sky + 2 < words.Length; sky++)
        {
            var name = string.Join('_', words.Slice(1, sky)!);
            var wind = words[sky + 2].TrimEnd("0123456789").ToString();
            if (words[0][0] == 'f' && int.TryParse(words[0][1..], out var air) && Skies.Contains(name) && words[sky + 1][0] == 'h' && int.TryParse(words[sky + 1][1..], out var humidity) && humidity <= 100
                && Winds.Contains(wind) && int.TryParse(words[sky + 2][wind.Length..], out var speed))
                return new SetupWeather(air, (name == "partly_cloudy" ? "partly_cloud" : name).ToUpperInvariant(), humidity, wind.ToUpperInvariant(), speed);
        }
        return null;
    }

    [GeneratedRegex(@"(-?\d+(?:[.,]\d+)?)\s*°?\s*(C|F|%|mph|km/h|kph|m/s)(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex Amounts();

    /// <summary>
    /// What VRS writes into the notes of a setup below "VRS CONDITIONS": lines like "Air Temperature: 19.44 °C | 67.00 °F" and "Humidity | Clouds: 69 % | MOSTLY_CLOUDY". Null when one of the five things is missing.
    /// </summary>
    internal static SetupWeather? InNotes(string notes)
    {
        const int most = 16;
        var lines = notes.Split('\n', StringSplitOptions.TrimEntries);
        var from = Array.FindIndex(lines, static line => line.Replace("\u00ae", "", StringComparison.Ordinal).Equals("VRS CONDITIONS", StringComparison.OrdinalIgnoreCase));
        if (from < 0) return null;
        var (air, humidity, speed, sky, wind) = (float.NaN, float.NaN, float.NaN, "", "");
        foreach (var line in lines.Skip(from + 1).Take(most))
        {
            if (line.IndexOfAny([':', '=']) is not (> 0 and var at)) continue;
            var (label, value) = (line[..at].ToUpperInvariant(), line[(at + 1)..].Trim());
            if (label.StartsWith("AIR", StringComparison.Ordinal) && Amount(value.Split('/')[0], "F", "C") is var (degrees, scale) && scale.Length > 0) air = scale == "C" ? (degrees * 1.8f) + 32 : degrees;
            if (label.Contains("HUMIDITY", StringComparison.Ordinal) && Amount(value, "%") is ({ } share, "%")) humidity = share;
            if (label.Contains("CLOUD", StringComparison.Ordinal) || label.StartsWith("SKY", StringComparison.Ordinal)) sky = value.Split('|')[^1].Trim();
            if (!label.StartsWith("WIND", StringComparison.Ordinal)) continue;
            if (Amount(value, "MPH", "KM/H", "KPH", "M/S") is var (fast, unit) && unit.Length > 0) speed = fast * unit switch { "MPH" => 1, "M/S" => 2.2369363f, _ => 0.6213712f };
            if (Bearing(Amounts().Replace(value, "").Trim(' ', ',', '-', '/', '|')) is { Length: > 0 } name) wind = name;
        }
        return float.IsNaN(air + humidity + speed) ? null : Of(air, sky, humidity, wind, speed);

        // In the first of these units that is there.
        static (float Number, string Unit) Amount(string text, params string[] units)
        {
            foreach (var unit in units)
                foreach (Match found in Amounts().Matches(text))
                    if (found.Groups[2].Value.Equals(unit, StringComparison.OrdinalIgnoreCase)) return (float.Parse(found.Groups[1].Value.Replace(',', '.')), unit);
            return (float.NaN, "");
        }

        // "NNW", or 337.5°.
        static string Bearing(string text) => float.TryParse(text.TrimEnd('°', ' ').Replace(',', '.'), out var degrees) ? degrees is >= 0 and <= 360 ? Winds[(int)MathF.Round(degrees / 22.5f) % Winds.Length] : "" : Winds.Contains(text.ToLowerInvariant()) ? text : "";
    }

    /// <summary>What another program tells, checked: it becomes part of a file name.</summary>
    internal static SetupWeather? Of(float airF, string sky, float humidity, string wind, float windMph)
    {
        sky = sky.Trim().Replace(' ', '_').Replace('-', '_').ToLowerInvariant();
        return airF is > -100 and < 180 && humidity is >= 0 and <= 100 && windMph is >= 0 and < 200 && Skies.Contains(sky) && Winds.Contains(wind.Trim().ToLowerInvariant())
            ? new SetupWeather((int)MathF.Round(airF), (sky == "partly_cloudy" ? "partly_cloud" : sky).ToUpperInvariant(), (int)MathF.Round(humidity), wind.Trim().ToUpperInvariant(), (int)MathF.Round(windMph)) : null;
    }
}
