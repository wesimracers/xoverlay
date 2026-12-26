using Wsr.Core.Race;

namespace Wsr.Engineer.Words;

/// <summary>
/// The small words before a place, which agree with it: "into turn five", "na curva cinco", "depois do S do Senna", "hasta la curva
/// cinco". The list "place-article" has them, one item per meaning: "in" first, the article alone second.
/// </summary>
internal sealed class PlaceWords(Lexicon lexicon, string[] articles, Func<Place, string> named)
{
    private const int Share = 4;
    private readonly string[][] _articles = [.. articles.Select(item => item.Split(' ').Select(form => form.Replace('_', ' ').Trim('-')).ToArray())];

    public string At(Place place) => With(0, place);

    /// <summary>A place after what is already said.</summary>
    /// <param name="end">Where the text goes on: small words that did not fit the place are replaced.</param>
    public string After(string text, Place place, out int end)
    {
        var before = text.TrimEnd();
        var name = named(place);
        // "Na curva {where}": the word is there already, and stays only before a name.
        if (lexicon["label.corner"].Append(name.Split(' ')[0]).FirstOrDefault(word => Token.EndsWith(before, word)) is { } corner)
        {
            end = text.Length;
            if (place is { Kind: PlaceKind.Turn, Name.Length: > 0 }) return name;
            before = before[..^corner.Length].TrimEnd();
        }
        var (family, length) = (lexicon["place-bare"].Any(word => Token.EndsWith(before, word)) ? 1 : 0, 0);
        for (var i = 0; i < _articles.Length; i++)
            foreach (var form in _articles[i].Take(Share))
                if (form.Length > length && Token.EndsWith(before, form)) (family, length) = (i, form.Length);
        end = before.Length - length;
        return With(family, place);
    }

    /// <summary>Forms: feminine, masculine, plural, without article, share of the lap.</summary>
    private string With(int family, Place place)
    {
        var name = named(place);
        var first = Token.Fold(name.Split(' ')[0]);
        var form = place.Kind is PlaceKind.FirstCorner or PlaceKind.LastCorner ? 0 : place.Kind is not (PlaceKind.Turn or PlaceKind.StraightAfterTurn) || (place.Turn == 0 && place.Name.Length == 0) ? Share
            : lexicon["feminine-place"].Contains(first) ? 0 : lexicon["masculine-place"].Contains(first) ? 1 : lexicon["plural-place"].Contains(first) ? 2 : 3;
        return $"{_articles[family][form]} {name}".TrimStart();
    }
}
