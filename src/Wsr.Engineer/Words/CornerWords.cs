using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>Corners by their names: those that everybody uses, and those that the driver has given them. He names them by voice too.</summary>
internal static class CornerWords
{
    /// <summary>Stands for a corner without a number, and for one that nobody knows. No circuit has so many.</summary>
    public const int WithoutNumber = 99;
    /// <summary>Letters: anything shorter comes up in every second sentence.</summary>
    private const int LeastLetters = 3;

    // ---- a name in what he says ----

    /// <summary>The corner that is named in this text, the longest name first, and where the name stands. Null when none is.</summary>
    public static (Corner Corner, int Start, int End)? Find(string text, TrackModel track)
    {
        var words = Parts(text);
        (Corner Corner, int Start, int End)? found = null;
        foreach (var corner in track.Corners)
            foreach (var name in (ReadOnlySpan<string>)[corner.Own, corner.Name])
            {
                var parts = Parts(name);
                if (parts.Sum(part => part.Text.Length) < LeastLetters) continue;
                for (var at = 0; at + parts.Count <= words.Count; at++)
                    if (parts.Index().All(part => words[at + part.Index].Text == part.Item.Text) && words[at + parts.Count - 1].End - words[at].Start > (found?.End - found?.Start ?? 0))
                        found = (corner, words[at].Start, words[at + parts.Count - 1].End);
            }
        return found;
    }

    /// <summary>The corner that a brain asks for: "5", "turn 5" or a name. Null when there is none.</summary>
    public static Corner? Of(string asked, TrackModel track)
    {
        var turn = OwnText.TurnIn(asked.Trim());
        return turn > 0 ? track.Corners.FirstOrDefault(corner => corner.Official == turn) : Find(asked, track)?.Corner;
    }

    /// <summary>
    /// "What about Karussell?" is understood like "what about turn five?". What makes sense without that stays as it is, but only when it was
    /// said so: a corner called "Gasolinera" is no question about the fuel.
    /// </summary>
    public static Heard WithNumber(Heard heard, TrackModel track, Language language)
    {
        var lexicon = Lexicon.For(language);
        if (heard.Kind == HeardKind.NameCorner || Find(heard.Said, track) is not var (corner, start, end)) return heard;
        if (heard.Kind != HeardKind.Unsure && Parts(heard.Said[start..end]).TrueForAll(part => lexicon.Knows(part.Text))) return heard;
        var number = corner.Official > 0 ? corner.Official : WithoutNumber;
        var again = Hearing.Understand($"{heard.Said[..start]}{lexicon["label.corner"][0]} {number}{heard.Said[end..]}", language);
        if (again.Kind == HeardKind.Unsure) return heard;
        var order = again.Order is { When: OrderWhen.AtTurn } at && corner.Official == 0 ? at with { Value = corner.Apex } : again.Order;
        return again with { Corner = corner.Official, At = corner.Apex, Order = order, Said = heard.Said, Car = heard.Car };
    }

    private static List<(string Text, int Start, int End)> Parts(string text)
    {
        var parts = new List<(string, int, int)>();
        for (var at = 0; at < text.Length; at++)
        {
            if (!char.IsLetterOrDigit(text[at])) continue;
            var start = at;
            while (at < text.Length && char.IsLetterOrDigit(text[at])) at++;
            parts.Add((Token.Fold(text.AsSpan(start, at - start)), start, at));
        }
        return parts;
    }

    // ---- he gives a corner a name ----

    /// <summary>"Call this corner Karussell", "turn five is Karussell".</summary>
    /// <param name="language">The engineer's. English is tried too.</param>
    /// <returns>The number of the corner, 0 = the one he has just driven, and its name. Null when it is nothing of that.</returns>
    public static (int Turn, string Name)? Naming(string said, Language language) => Naming(said, Lexicon.For(language)) ?? (language == Language.English ? null : Naming(said, Lexicon.For(Language.English)));

    private static (int Turn, string Name)? Naming(string said, Lexicon lexicon)
    {
        if (new Sentence(said, lexicon, whole: true).Clauses is not [{ Items: var items }]) return null;
        foreach (var (list, isPlain) in (ReadOnlySpan<(string, bool)>)[("corner.call", true), ("corner.is", false)])
            foreach (var pattern in lexicon.Patterns(list).OrderByDescending(pattern => pattern.Parts))
                for (var at = 0; at < items.Count; at++)
                {
                    var end = pattern.Match(items, at, []);
                    if (end <= at || end >= items.Count) continue;
                    // "Don't call it so", but "no, call it so".
                    if (at > 0 && lexicon["garage.denies"].Contains(items[at - 1].Word) && !said[items[at - 1].End..items[at].Start].Contains(',', StringComparison.Ordinal)) return null;
                    var turn = items[at..end].Find(item => item.Number is not null).Number?.Meanings.FirstOrDefault(meaning => meaning.Kind == FactKind.Corner).Value ?? 0;
                    // "Call this corner turn five."
                    var number = items[end..^1].TrueForAll(item => lexicon["label.corner"].Contains(item.Word)) && items[^1].Number is { } last ? last.Digits : "";
                    var name = number.Length > 0 ? number : NameIn(said[items[end].Start..], lexicon);
                    // "Turn five is tricky" gives no name, however that is written. A name begins with a capital, and there is a word in it that we do not know, or only from the names of corners.
                    var isName = isPlain || (number.Length == 0 && name.Length > 0 && !char.IsLower(name[0]) && !said.Contains('?', StringComparison.Ordinal) && Parts(name).Exists(part => IsOfNames(part.Text, lexicon)));
                    return name.Length > 0 && isName ? ((int)turn, name) : null;
                }
        return null;
    }

    private static bool IsOfNames(string word, Lexicon lexicon) => !(lexicon.Knows(word) || lexicon["car.plain"].Contains(word)) || lexicon["feminine-place"].Contains(word) || lexicon["masculine-place"].Contains(word) || lexicon["plural-place"].Contains(word);

    /// <summary>Up to the end of the sentence, without an article before it and a "please" behind it. Empty when it is too long: then somebody has understood it wrong.</summary>
    private static string NameIn(string rest, Lexicon lexicon)
    {
        var name = rest.Split([',', ';', '?', '!'])[0].TrimEnd(' ', '.');
        foreach (var article in lexicon["corner.article"])
            if (name.StartsWith(article + " ", StringComparison.Ordinal)) name = name[(article.Length + 1)..];
        foreach (var end in lexicon["corner.end"])
            if (Token.EndsWith(name, end)) name = name[..^end.Length].TrimEnd(' ', '.');
        return name.Length <= OwnText.Longest ? OwnText.Clean(name) : "";
    }
}
