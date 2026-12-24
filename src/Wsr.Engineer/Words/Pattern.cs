using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>A word, a number or a fact in its place in a sentence.</summary>
/// <param name="Word">Empty for numbers and facts.</param>
/// <param name="Start">In the text.</param>
/// <param name="Fact">The fact a {path} was replaced with, or whose text stands here.</param>
/// <param name="Cars">Names or numbers one or more cars of the sheet.</param>
internal readonly record struct Item(string Word, int Start, int End, FoundNumber? Number = null, FactEntry? Fact = null, Subject Cars = Subject.None);

/// <summary>
/// A few words to look for: "word~" any ending, "*" up to three and "**" up to eight other words, "#" a number, "#laps" a number of laps, "#sec" seconds
/// or no unit, "#rate" seconds and "#use" litres per lap, "@" another car, "^" and "$" the start and the end of the clause.
/// </summary>
internal sealed class Pattern
{
    private readonly string[] _parts;
    /// <summary>Of a pattern that starts with a word: nearly all are ruled out by it.</summary>
    private readonly char? _letter;

    public Pattern(string text)
    {
        _parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (char.IsLetter(_parts[0][0])) _letter = _parts[0][0];
    }

    /// <summary>The more it asks for, the more it knows.</summary>
    public int Parts => _parts.Length;

    /// <summary>Where the match that starts here ends, or -1.</summary>
    public int Match(List<Item> items, int at, Pattern[] otherCar) =>
        _letter is { } letter && (at >= items.Count || items[at].Word is not [var first, ..] || first != letter) ? -1 : Match(0, items, at, otherCar);

    private int Match(int part, List<Item> items, int at, Pattern[] otherCar)
    {
        if (part == _parts.Length) return at;
        var wanted = _parts[part];
        if (wanted == "^") return at == 0 ? Match(part + 1, items, at, otherCar) : -1;
        if (wanted == "$") return at == items.Count ? at : -1;
        if (wanted is "*" or "**")
        {
            for (var skip = 0; skip <= (wanted == "*" ? 3 : 8) && at + skip <= items.Count; skip++)
                if (Match(part + 1, items, at + skip, otherCar) is >= 0 and var end) return end;
            return -1;
        }
        if (at >= items.Count) return -1;
        if (wanted == "@")
        {
            // "Behind the next car", "atrás do próximo": the little word belongs to the car.
            if (at + 1 < items.Count && items[at].Word is "the" or "o" or "do" or "ao" or "de" or "el" or "del" or "al" or "a" && Match(part, items, at + 1, otherCar) is >= 0 and var after) return after;
            if (items[at].Cars != Subject.None) return Match(part + 1, items, at + 1, otherCar);
            foreach (var car in otherCar)
                if (car.Match(items, at, []) is >= 0 and var end && Match(part + 1, items, end, otherCar) is >= 0 and var done) return done;
            return -1;
        }
        return Fits(wanted, items[at]) ? Match(part + 1, items, at + 1, otherCar) : -1;
    }

    private static bool Fits(string wanted, in Item item)
    {
        if (wanted[0] == '#')
            return IsNumber(item) && (wanted.Length == 1 || KindOf(wanted) is var kind && (item.Fact?.Fact.Kind == kind || item.Number?.Can(kind) == true || (kind == FactKind.Seconds && item.Number?.Bare == true)));
        return wanted[^1] == '~' ? item.Word.StartsWith(wanted.AsSpan(0, wanted.Length - 1), StringComparison.Ordinal) : item.Word == wanted;
    }

    private static bool IsNumber(in Item item) => item.Number is not null || (item.Fact is { } entry && !float.IsNaN(entry.Fact.Value));

    private static FactKind KindOf(string wanted) => wanted switch
    {
        "#sec" => FactKind.Seconds, "#rate" => FactKind.SecondsPerLap, "#use" => FactKind.LitresPerLap, "#laps" => FactKind.Laps, "#lap" => FactKind.LapNumber,
        "#places" => FactKind.Places, "#place" => FactKind.Place, "#litres" => FactKind.Litres, "#points" => FactKind.Points,
        "#min" => FactKind.Minutes, "#pct" => FactKind.Percent, "#stops" => FactKind.Count,
        _ => throw new FormatException($"{wanted} is no kind of number."),
    };
}
