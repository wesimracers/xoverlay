using System.Text.RegularExpressions;

namespace Wsr.Engineer.Words;

/// <summary>
/// The driver hears corners by their numbers. An AI knows real tracks and slips into names now and then: "in Eau Rouge" becomes "in T2" before anything
/// else is done with the sentence.
/// </summary>
internal static partial class CornerNumbers
{
    /// <summary>The words before a name, and what they are before "curva 2".</summary>
    private static readonly Dictionary<string, string>
        Portuguese = new(StringComparer.OrdinalIgnoreCase) { ["em"] = "na", ["no"] = "na", ["de"] = "da", ["do"] = "da", ["ao"] = "à", ["a"] = "à", ["o"] = "a", ["pelo"] = "pela", ["por"] = "pela" },
        Spanish = new(StringComparer.OrdinalIgnoreCase) { ["en"] = "en la", ["en el"] = "en la", ["de"] = "de la", ["del"] = "de la", ["a"] = "a la", ["al"] = "a la", ["el"] = "la", ["por"] = "por la", ["por el"] = "por la" };

    /// <param name="corners">The names of this track, each with the number of its corner.</param>
    public static string Put(string sentence, IReadOnlyList<(string Name, int Turn)> corners, Language language)
    {
        var lexicon = Lexicon.For(language);
        foreach (var (name, turn) in corners.OrderByDescending(corner => corner.Name.Length))
        {
            // "Primeira" and "Hairpin" are words as well: then nobody can tell which one is meant.
            if (name.Length < 4 || !sentence.Contains(name, StringComparison.Ordinal) || (!name.Contains(' ', StringComparison.Ordinal) && Token.Split(name, lexicon) is [var word] && lexicon.Knows(word.Text))) continue;
            sentence = Regex.Replace(sentence, $@"(?<![\p{{L}}\d])(?:(?<before>\p{{L}}+(?: el)?) )?(?<name>{Regex.Escape(name)})(?![\p{{L}}\d])", found => With(found.Groups["before"], turn, language));
        }
        // "T2, Eau Rouge" and "Eau Rouge (T2)" have become "T2, T2".
        return Twice().Replace(sentence, "$1");
    }

    private static string With(Group before, int turn, Language language)
    {
        var number = language == Language.English ? $"T{turn}" : $"curva {turn}";
        if (!before.Success) return language == Language.English ? number : (language.IsPortuguese() ? "a " : "la ") + number;
        if (language == Language.English) return before.Value.Equals("the", StringComparison.OrdinalIgnoreCase) ? number : $"{before.Value} {number}";
        if (!(language.IsPortuguese() ? Portuguese : Spanish).TryGetValue(before.Value, out var better)) return $"{before.Value} {number}";
        return char.IsUpper(before.Value[0]) ? $"{char.ToUpperInvariant(better[0])}{better[1..]} {number}" : $"{better} {number}";
    }

    [GeneratedRegex(@"\b((?:T|(?:curva|turn) )(\d+))\b,? \(?(?:(?:a|la) )?(?:T|(?:curva|turn) )\2\b\)?")]
    private static partial Regex Twice();
}
