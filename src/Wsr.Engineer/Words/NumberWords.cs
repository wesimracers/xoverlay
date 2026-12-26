using System.Collections.Frozen;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

internal enum Measure : byte { Any, Metric, Imperial }

/// <param name="Counts">Stops and cars are both only counted.</param>
internal readonly record struct Unit(FactKind Kind, double Scale, Measure Measure, Counted Counts = Counted.Something);

/// <summary>The words numbers are made of in one language, and the words that stand around them.</summary>
internal sealed class NumberWords
{
    private static readonly (string List, Unit Unit)[] AllUnits =
    [
        ("seconds", new(FactKind.Seconds, 1, 0)), ("tenths", new(FactKind.Seconds, 0.1, 0)), ("hundredths", new(FactKind.Seconds, 0.01, 0)), ("thousandths", new(FactKind.Seconds, 0.001, 0)),
        ("laps", new(FactKind.Laps, 1, 0)), ("litres", new(FactKind.Litres, 1, Measure.Metric)), ("gallons", new(FactKind.Litres, 1, Measure.Imperial)), ("percent", new(FactKind.Percent, 1, 0)),
        ("degrees", new(FactKind.Celsius, 1, 0)), ("celsius", new(FactKind.Celsius, 1, Measure.Metric)), ("fahrenheit", new(FactKind.Celsius, 1, Measure.Imperial)),
        ("kmh", new(FactKind.Speed, 1, Measure.Metric)), ("mph", new(FactKind.Speed, 1, Measure.Imperial)), ("metres", new(FactKind.Metres, 1, 0)), ("kilometres", new(FactKind.Metres, 1000, 0)),
        ("millimetres", new(FactKind.Millimetres, 1, 0)), ("points", new(FactKind.Points, 1, 0)), ("minutes", new(FactKind.Minutes, 1, 0)), ("hours", new(FactKind.Minutes, 60, 0)),
        ("stops", new(FactKind.Count, 1, 0, Counted.Stops)), ("cars", new(FactKind.Count, 1, 0, Counted.Cars)), ("places", new(FactKind.Places, 1, 0)),
    ];

    private static readonly (string Name, FactKind Kind)[] AllLabels =
    [
        ("lap", FactKind.LapNumber), ("car", FactKind.Name), ("corner", FactKind.Corner), ("place", FactKind.Place), ("gear", FactKind.Gear), ("sector", FactKind.Sector), ("setting", FactKind.Setting),
    ];

    /// <summary>0 to 19, in Spanish to 29; round tens; hundreds as one word ("duzentos"); first, second...</summary>
    public readonly FrozenDictionary<string, int> Small, Tens, Hundreds, Ordinals;
    public readonly FrozenDictionary<string, Unit> Units;
    /// <summary>Words before a number that make it the name of something: "lap" 12, "car" 63.</summary>
    public readonly FrozenDictionary<string, FactKind> Labels;
    /// <summary>What an ordinal belongs to: third "gear", second "stop". Null = no fact of ours.</summary>
    public readonly FrozenDictionary<string, FactKind?> OrdinalNouns;
    public readonly FrozenDictionary<string, Limit> Limits;
    public readonly FrozenSet<string> Hundred, Thousand, And, Point, Half, Articles, Double, Minus, Fillers, Range, Quarters, Thirds, Flat, Low, High, InPlace, BeforePlace, Models, MayBeOrdinary, BeforeCar, BeforeLap, OrdinalEndings;
    /// <summary>Phrases with a number word that mean no number, and phrases that are one.</summary>
    public readonly string[][] NoNumbers, PerLap;
    /// <summary>After an ordinal they make it a place: first "in class".</summary>
    public readonly string[][] PlaceAfter;
    /// <summary>"Half a dozen", "half the tank": a number, or a share of something.</summary>
    public readonly (string[] Words, int Value, bool IsShare)[] Whole;
    /// <summary>Says 6 digit by digit in Brazil and a half everywhere: "meia".</summary>
    public readonly string? SixOrHalf;
    /// <summary>"Dois e três" is 2.3 or two numbers: only Portuguese joins that way.</summary>
    public readonly bool AndJoins;
    /// <summary>"Trinta e dois", "treinta y dos", and the one may be missing in "segundo e meio": Portuguese and Spanish.</summary>
    public readonly bool TensNeedAnd;

    public NumberWords(Lexicon words)
    {
        Small = Values("small");
        Tens = Values("tens");
        Hundreds = Values("hundreds");
        Ordinals = Values("ordinals");
        Units = AllUnits.SelectMany(unit => words["unit." + unit.List].Select(word => (word, unit.Unit))).ToFrozenDictionary(pair => pair.word, pair => pair.Unit);
        Labels = AllLabels.SelectMany(label => words["label." + label.Name].Select(word => (word, label.Kind))).ToFrozenDictionary(pair => pair.word, pair => pair.Kind);
        OrdinalNouns = AllLabels.SelectMany(label => words["nth." + label.Name].Select(word => (word, (FactKind?)label.Kind)))
            .Concat(words["nth.other"].Select(word => (word, (FactKind?)null))).ToFrozenDictionary(pair => pair.word, pair => pair.Item2);
        Limits = new[] { ("no-limit", Limit.Exactly), ("about", Limit.About), ("at-most", Limit.AtMost), ("at-least", Limit.AtLeast) }
            .SelectMany(list => words[list.Item1].Select(word => (word, list.Item2))).ToFrozenDictionary(pair => pair.word, pair => pair.Item2);
        (Hundred, Thousand, And, Point, Half, Articles, Double, Minus) = (Set("hundred"), Set("thousand"), Set("and"), Set("point"), Set("half"), Set("article"), Set("double"), Set("minus"));
        (Fillers, Range, Quarters, Thirds, Flat, Low, High) = (Set("filler"), Set("range"), Set("quarters"), Set("thirds"), Set("flat"), Set("low"), Set("high"));
        (InPlace, BeforePlace, Models, MayBeOrdinary) = (Set("in-place"), Set("before-place"), Set("model"), Set("often-no-place"));
        (BeforeCar, BeforeLap, OrdinalEndings) = (Set("before-car"), Set("before-lap"), Set("ordinal-ending"));
        NoNumbers = [.. words["no-number"].Select(Split)];
        PerLap = [.. words["per-lap"].Select(Split)];
        PlaceAfter = [.. words["place-after"].Select(Split)];
        Whole = [.. words["whole"].Select(item => item.Split('=')).Select(pair => (Split(pair[0]), int.Parse(pair[1].TrimEnd('%')), pair[1][^1] == '%'))];
        SixOrHalf = words["six-or-half"].FirstOrDefault();
        AndJoins = SixOrHalf is not null;
        TensNeedAnd = Hundreds.Count > 0;

        FrozenSet<string> Set(string name) => words[name].ToFrozenSet();
        FrozenDictionary<string, int> Values(string name) =>
            words[name].Select(item => item.Split('=')).SelectMany(pair => Split(pair[0]).Select(word => (word, Value: int.Parse(pair[1])))).ToFrozenDictionary(pair => pair.word, pair => pair.Value);
        static string[] Split(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
