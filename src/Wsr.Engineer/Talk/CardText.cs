using System.Globalization;
using System.Text;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// A spoken sentence as something to read: "Gap ahead three point eight" becomes "Gap ahead 3.8". A number in digits is read in
/// the corner of the eye, one in words is not.
/// </summary>
internal static class CardText
{
    private static readonly NumberFormatInfo Comma = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "" };

    /// <param name="facts">For a page that is read in peace: a time among them gets its unit, also where he leaves it out when he speaks.</param>
    public static string Of(string spoken, Language language, IReadOnlyList<Fact>? facts = null)
    {
        try
        {
            var text = Write(spoken, language, facts ?? []);
            // Whoever reads it must understand the same numbers. Otherwise the words stay as they are.
            return ClipCheck.Compare(spoken, text, language, wording: false) is null ? text : spoken;
        }
        catch (Exception error)
        {
            // Nobody knows what a brain may write one day, and he has to be heard all the same.
            Log.Error("card of the engineer", error);
            return spoken;
        }
    }

    private static string Write(string spoken, Language language, IReadOnlyList<Fact> facts)
    {
        var lexicon = Lexicon.For(language);
        var (tokens, words) = (Token.Split(spoken, lexicon), lexicon.Numbers);
        var signs = language is Language.English or Language.LatinAmerica ? NumberFormatInfo.InvariantInfo : Comma;
        var written = new List<(int From, int To, string? Text)>();
        foreach (var number in new NumberFinder(lexicon, tokens).Find()) written.Add((number.From, number.To, Written(spoken, tokens[number.From..number.To], number, words, signs, facts)));
        // "GT three" and "plan two" are names and no numbers for the finder.
        for (var at = 0; at + 1 < tokens.Count; at++)
        {
            if (!words.Models.Contains(tokens[at].Text) || !words.Small.TryGetValue(tokens[at + 1].Text, out var model)) continue;
            var name = spoken[tokens[at].Start..tokens[at].End];
            written.Add((at, at + 2, name.All(char.IsUpper) ? $"{name}{model}" : $"{name} {model}"));
        }
        var (text, from) = (new StringBuilder(spoken.Length), 0);
        foreach (var part in written.Where(part => part.Text is not null).OrderBy(part => part.From))
        {
            text.Append(spoken, from, tokens[part.From].Start - from).Append(part.Text);
            from = tokens[part.To - 1].End;
        }
        return text.Append(spoken, from, spoken.Length - from).ToString();
    }

    /// <param name="own">The words of the number, with its unit.</param>
    /// <returns>Null when it reads better in words.</returns>
    private static string? Written(string spoken, List<Token> own, FoundNumber number, NumberWords words, NumberFormatInfo signs, IReadOnlyList<Fact> facts)
    {
        if (number.Vague || number.Meanings.Count == 0 || own.Exists(token => token.Kind != TokenKind.Word)) return null;
        // The number of a car keeps its zeros.
        if (number.Can(FactKind.Name)) return number.Digits.Length > 0 ? number.Digits : null;
        var (value, kind, step, _) = number.Meanings.FirstOrDefault(meaning => meaning.Kind == FactKind.LapTime, number.Meanings[0]);
        // "One minute ten behind" is no lap time, and "one point five quicker" is 1.5 s.
        var isTime = facts.Any(fact => fact.Kind is FactKind.Seconds or FactKind.SecondsPerLap && Math.Abs(fact.Value - value) <= step / 2);
        if (kind == FactKind.LapTime && !isTime) return $"{(int)value / 60}:{(value % 60).ToString(step < 0.05 ? "00.000" : "00.0", signs)}";
        if (kind == FactKind.Place) return $"P{value:0}";
        // "Second gear" but not "a tenth", "half a lap", "in a row", and rows of numbers that stand for different things.
        if (number.Parts.Count > 0 || value == 0.5 || (value == 1 && words.Articles.Contains(own[0].Text))) return null;
        if (own.Exists(token => words.Ordinals.ContainsKey(token.Text) && !words.Units.ContainsKey(token.Text))) return null;
        var digits = value.ToString(step < 0.05 ? "0.00" : step < 0.3 ? "0.0" : "0.#", signs);
        if (kind is FactKind.Percent or FactKind.Share) return $"{digits}%";
        if (kind == FactKind.Minutes) return value >= 60 ? $"{(int)value / 60} h {value % 60:0} min" : $"{digits} min";
        // "Three tenths a lap": the lap at the end is not the unit, and the "point" of "three point eight" is none either.
        var perLap = words.PerLap.Where(phrase => own.Count > phrase.Length && phrase.SequenceEqual(own.TakeLast(phrase.Length).Select(token => token.Text)))
            .Select(phrase => phrase.Length).DefaultIfEmpty().Max();
        var behind = perLap > 0 ? $" {spoken[own[^perLap].Start..own[^1].End]}" : "";
        var unit = own.FindLastIndex(own.Count - perLap - 1, token => words.Units.ContainsKey(token.Text) && (kind == FactKind.Points || !words.Point.Contains(token.Text)));
        return unit < 0 && !isTime ? digits + behind : $"{digits} {(isTime || kind is FactKind.Seconds or FactKind.SecondsPerLap ? "s" : spoken[own[unit].Start..own[unit].End])}{behind}";
    }
}
