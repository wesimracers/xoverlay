using System.Globalization;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>A fact as the panel shows it: "gap ahead 6.4 s", "~stop on lap 31". Estimates carry a "~", old values their age.</summary>
internal static class ProofLine
{
    /// <summary>What the value says itself: its unit, or what it is.</summary>
    private static readonly string[] Endings = ["_s_per_lap", "_l_per_lap", "_gal_per_lap", "_laps", "_lap", "_time", "_min", "_pct", "_kmh", "_mph", "_deg", "_gal", "_mm", "_s", "_l", "_c", "_f", "_m", "points", "place", "where", "kind", "name"];

    public static string Of(in Fact fact)
    {
        if (fact.Kind == FactKind.NotReported) return "";
        var dot = fact.Path.IndexOf('.', StringComparison.Ordinal);
        var (block, name) = (fact.Path[..Math.Max(0, dot)].Replace('_', ' '), fact.Path[(dot + 1)..]);
        if (Array.Find(Endings, name.EndsWith) is { } ending) name = name[..^ending.Length];
        name = name.Replace('_', ' ').Trim();
        var label = block switch
        {
            // "gap ahead", but "fuel left".
            "ahead" or "behind" or "road ahead" or "road behind" or "leader" => $"{name} {block}",
            "goal" => $"net gap {name}",
            // Of him, of what has just happened, or of a thing whose name says enough.
            "me" or "event" or "session" or "missed" or "review" or "bill" or "limits" or "weather" or "corner" or "trap" or "spot" or "cheap" => name,
            _ => name.StartsWith(block, StringComparison.Ordinal) ? name : $"{block} {name}",
        };
        var age = fact.Trust == Trust.Old && fact.AgeSeconds >= 60 ? $" ({fact.AgeSeconds / 60:F0} min old)" : "";
        return $"{(fact.Trust == Trust.Estimated ? "~" : "")}{$"{label.Trim()} {ValueOf(fact)}".Trim()}{age}";
    }

    private static string ValueOf(in Fact fact)
    {
        var number = fact.Value.ToString("0.##", CultureInfo.InvariantCulture);
        var imperial = fact.Path.Contains("_gal", StringComparison.Ordinal) || fact.Path.EndsWith("_mph", StringComparison.Ordinal) || fact.Path.EndsWith("_f", StringComparison.Ordinal);
        return fact.Kind switch
        {
            FactKind.Seconds => $"{number} s", FactKind.SecondsPerLap => $"{number} s a lap", FactKind.Laps => $"{number} laps", FactKind.LapNumber => $"lap {number}", FactKind.Place => $"P{number}", FactKind.Points => $"{number} points",
            FactKind.Litres => $"{number} {(imperial ? "gal" : "L")}", FactKind.LitresPerLap => $"{number} {(imperial ? "gal" : "L")} a lap", FactKind.Celsius => $"{number} {(imperial ? "F" : "C")}", FactKind.Speed => $"{number} {(imperial ? "mph" : "km/h")}",
            FactKind.Metres => $"{number} m", FactKind.Percent or FactKind.Share => $"{number}%", FactKind.Minutes => $"{number} min", FactKind.Angle => $"{number} deg",
            FactKind.LapTime => $"{(int)(fact.Value / 60)}:{fact.Value % 60:00.0}", _ => float.IsNaN(fact.Value) ? fact.Text.Replace('_', ' ') : number,
        };
    }
}
