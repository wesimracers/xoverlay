using System.Collections.Frozen;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>A word, a number or a fact in its place in a sentence.</summary>
/// <param name="Word">Empty for numbers and facts.</param>
/// <param name="Start">In the text.</param>
/// <param name="Fact">The fact a {path} was replaced with, or whose text stands here.</param>
/// <param name="Cars">Names or numbers one or more cars of the sheet.</param>
/// <param name="Hangs">A pronoun that hangs on the verb before it: patterns look past it.</param>
internal readonly record struct Item(string Word, int Start, int End, FoundNumber? Number = null, FactEntry? Fact = null, Subject Cars = Subject.None, bool Hangs = false);

/// <summary>
/// A few words to look for: "word~" any ending, "~word" any beginning, "=tirar" any form of a regular Portuguese or Spanish verb, "*" up to three and
/// "**" up to eight other words, ".." up to four that change nothing, "still about", "#" a number, "#laps" a number of laps, "#more" one of more laps,
/// "#turn" that of a corner, "#sec" seconds or no unit, "#rate" seconds and "#use" litres per lap, "@" another car, "^" and "$" the start and the end of
/// the clause.
/// </summary>
internal sealed class Pattern
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> Endings = new Dictionary<string, FrozenSet<string>>
    {
        ["ar"] = Set("ar a as amos am an ando ou o aste aram aron ado ados ada adas ara aras arao aran aria arias ava avas avam aba abas aban e es em en"),
        ["er"] = Set("er o e es emos em en endo iendo eu io este iste eram ieron ido idos ida idas era eras erao eran eria erias ia ias iam ian a as am an"),
        ["ir"] = Set("ir o e es imos em en indo iendo iu io iste iram ieron ido idos ida idas ira iras irao iran iria irias ia ias iam ian a as am an"),
    }.ToFrozenDictionary();
    private readonly string[] _parts;
    private readonly FrozenSet<string> _little, _passing;
    /// <summary>Of a pattern that starts with a word: nearly all are ruled out by it.</summary>
    private readonly char? _letter;

    /// <param name="little">The words that change nothing where ".." stands.</param>
    /// <param name="passing">Those that change nothing anywhere: "you're already fourth".</param>
    public Pattern(string text, FrozenSet<string>? little = null, FrozenSet<string>? passing = null)
    {
        (_little, _passing) = (little ?? FrozenSet<string>.Empty, passing ?? FrozenSet<string>.Empty);
        _parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var first = _parts[0].TrimStart('=');
        if (char.IsLetter(first[0])) _letter = first[0];
    }

    private static FrozenSet<string> Set(string endings) => endings.Split(' ').ToFrozenSet();

    /// <summary>The letters its first word surely starts with, empty when it starts with something else.</summary>
    public string Start => _parts[0] switch { ['=', .. var verb] => verb[..^2], [var letter, ..] when char.IsLetter(letter) => _parts[0].TrimEnd('~'), _ => "" };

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
        if (wanted == "..")
        {
            const int most = 4;
            for (var skip = 0; skip <= most && at + skip <= items.Count && (skip == 0 || _little.Contains(items[at + skip - 1].Word)); skip++)
                if (Match(part + 1, items, at + skip, otherCar) is >= 0 and var end) return end;
            return -1;
        }
        if (at >= items.Count) return -1;
        if (wanted == "@")
        {
            // "Behind the next car", "atrás do carro 19": the little words belong to the car.
            if (at + 1 < items.Count && items[at].Word is "the" or "o" or "do" or "ao" or "de" or "el" or "del" or "al" or "a" or "car" or "carro" or "coche" or "auto"
                && Match(part, items, at + 1, otherCar) is >= 0 and var after) return after;
            if (items[at].Cars != Subject.None) return Match(part + 1, items, at + 1, otherCar);
            foreach (var car in otherCar)
                if (car.Match(items, at, []) is >= 0 and var end && Match(part + 1, items, end, otherCar) is >= 0 and var done) return done;
            return -1;
        }
        if (Fits(wanted, items[at]) && Match(part + 1, items, at + 1, otherCar) is >= 0 and var found) return found;
        return part > 0 && (items[at].Hangs || _passing.Contains(items[at].Word)) ? Match(part, items, at + 1, otherCar) : -1;
    }

    private static bool Fits(string wanted, in Item item)
    {
        if (wanted == "#") return IsNumber(item);
        if (wanted == "#more") return item.Number is { More: true } laps && laps.Can(FactKind.Laps);
        if (wanted[0] == '#')
            return KindOf(wanted) is var kind && ((item.Fact is { } entry && entry.Fact.Kind == kind && !float.IsNaN(entry.Fact.Value))
                || (item.Number is { } number && (number.Can(kind) || (kind == FactKind.Seconds && (number.Bare || number.Can(FactKind.Minutes))))));
        if (wanted[0] == '=') return item.Word.AsSpan().StartsWith(wanted.AsSpan(1, wanted.Length - 3)) && Endings[wanted[^2..]].Contains(item.Word[(wanted.Length - 3)..]);
        if (wanted[0] == '~') return item.Word.Length >= wanted.Length && item.Word.EndsWith(wanted.AsSpan(1), StringComparison.Ordinal);
        return wanted[^1] == '~' ? item.Word.StartsWith(wanted.AsSpan(0, wanted.Length - 1), StringComparison.Ordinal) : item.Word == wanted;
    }

    private static bool IsNumber(in Item item) => item.Number is not null || (item.Fact is { } entry && !float.IsNaN(entry.Fact.Value));

    private static FactKind KindOf(string wanted) => wanted switch
    {
        "#sec" => FactKind.Seconds, "#rate" => FactKind.SecondsPerLap, "#use" => FactKind.LitresPerLap, "#laps" => FactKind.Laps, "#lap" => FactKind.LapNumber,
        "#places" => FactKind.Places, "#place" => FactKind.Place, "#litres" => FactKind.Litres, "#points" => FactKind.Points,
        "#turn" => FactKind.Corner, "#min" => FactKind.Minutes, "#pct" => FactKind.Percent, "#stops" => FactKind.Count, "#time" => FactKind.LapTime, "#deg" => FactKind.Celsius, "#speed" => FactKind.Speed,
        _ => throw new FormatException($"{wanted} is no kind of number."),
    };
}
