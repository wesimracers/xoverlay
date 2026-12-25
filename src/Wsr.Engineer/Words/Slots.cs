using System.Text;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// The first fence against wrong numbers: the AI writes {fuel.left_laps}, code says the value in the driver's language. A path that
/// does not exist is refused, never guessed.
/// </summary>
internal static class Slots
{
    private static readonly (string Metric, string Imperial)[] Twins = [("_l", "_gal"), ("_l_per_lap", "_gal_per_lap"), ("_c", "_f"), ("_kmh", "_mph")];

    /// <summary>Replaces every {path}. What goes wrong is added to <paramref name="problems"/>.</summary>
    /// <param name="brief">Lap times without the minute.</param>
    public static (string Text, List<Filled> Filled) Fill(string sentence, FactIndex facts, Speaker speaker, Lexicon lexicon, List<Problem> problems, bool brief)
    {
        var filled = new List<Filled>();
        var text = new StringBuilder();
        for (var at = 0; at < sentence.Length;)
        {
            var open = sentence.IndexOf('{', at);
            var close = open < 0 ? -1 : sentence.IndexOf('}', open);
            if (open < 0 || close < 0)
            {
                if (sentence.IndexOfAny(['{', '}'], at) >= 0) problems.Add(new Problem(ProblemKind.Slot, sentence[Math.Max(at, open)..], "This {path} is not complete."));
                text.Append(sentence, at, sentence.Length - at);
                break;
            }
            text.Append(sentence, at, open - at);
            var path = sentence[(open + 1)..close].Trim();
            at = close + 1;
            if (Find(facts, path) is not { } entry)
            {
                problems.Add(new Problem(ProblemKind.Slot, $"{{{path}}}", Missing(facts, path)));
                continue;
            }
            if (speaker.Say(entry.Fact, brief || Meaning.IsWithoutMinute(entry.Fact.Path)) is not { } words)
            {
                problems.Add(new Problem(ProblemKind.Slot, $"{{{path}}}", entry.Fact.Kind == FactKind.NotReported
                    ? "The game does not report this. Say so, or leave it out."
                    : "This word is not for speaking. Say it in your own words."));
                continue;
            }
            if (entry.Fact.Kind == FactKind.Where) words = Meaning.IsOnlyItsName(entry.Fact.Path) ? speaker.Named(entry.Fact.Where) : Place(text, filled, entry.Fact.Where, speaker, lexicon);
            // "Car {ahead.car}" must not become "car car eight", "P{me.place}" not "p primeiro".
            if (words.IndexOf(' ', StringComparison.Ordinal) is > 0 and var first && EndsWith(text, words[..first])) text.Length = text.ToString().TrimEnd().Length - first;
            else if (entry.Fact.Kind == FactKind.Place && EndsWith(text, "p")) text.Length = text.ToString().TrimEnd().Length - 1;
            at += Repeated(sentence[at..(sentence.IndexOf('{', at) is >= 0 and var next ? next : sentence.Length)], words, lexicon);
            if (EndsWith(text, "a") && speaker.Language == Language.English && words.StartsWith("eight", StringComparison.Ordinal) | words.StartsWith("eleven", StringComparison.Ordinal)) text.Append('n');
            if (text.Length > 0 && char.IsLetterOrDigit(text[^1])) text.Append(' ');
            if (IsStart(text)) words = Format.Capital(words);
            filled.Add(new Filled(text.Length, text.Length + words.Length, entry));
            text.Append(words);
            if (filled.Count > 1) JoinRange(text, filled, lexicon);
        }
        return (text.ToString(), filled);
    }

    /// <summary>How much of what follows only repeats the unit: "{fuel.left_laps} laps", "{ahead.gap_change_s_per_lap} a lap".</summary>
    private static int Repeated(string rest, string words, Lexicon lexicon)
    {
        var next = Token.Split(rest, lexicon);
        var said = Token.Split(words, lexicon);
        foreach (var perLap in lexicon.Numbers.PerLap)
            if (Starts(next, perLap) && Starts(said[Math.Max(0, said.Count - perLap.Length)..], perLap)) return next[perLap.Length - 1].End;
        var kinds = said.Where(token => lexicon.Numbers.Units.ContainsKey(token.Text)).Select(token => lexicon.Numbers.Units[token.Text].Kind).ToList();
        if (said.Count > 1 && Starts(said[^2..], ["por", "cento"]) | Starts(said[^2..], ["por", "ciento"])) kinds.Add(FactKind.Percent);
        for (var length = Math.Min(3, next.Count); length > 0; length--)
            if (lexicon.Numbers.Units.TryGetValue(string.Join(' ', next.Take(length).Select(token => token.Text)), out var unit) && kinds.Contains(unit.Kind)) return next[length - 1].End;
        return 0;

        static bool Starts(List<Token> tokens, string[] phrase) => tokens.Count >= phrase.Length && phrase.Index().All(word => tokens[word.Index].Text == word.Item);
    }

    /// <summary>"Four laps to eight laps" becomes "four to eight laps", and "between four laps and four laps" "in four laps". "From lap 28 to lap 32" stays as it is.</summary>
    private static void JoinRange(StringBuilder text, List<Filled> filled, Lexicon lexicon)
    {
        var (first, second) = (filled[^2], filled[^1]);
        if (float.IsNaN(first.Fact.Fact.Value) || !IsRange(text.ToString(), first, second, lexicon)) return;
        var (from, to) = (text.ToString(first.Start, first.End - first.Start), text.ToString(second.Start, second.End - second.Start));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            text.Length = first.End;
            filled.RemoveAt(filled.Count - 1);
            foreach (var word in lexicon["between"].Select(item => item.Split('=')))
            {
                if (!Token.Fold(text.ToString(0, first.Start).TrimEnd()).EndsWith(word[0], StringComparison.Ordinal)) continue;
                var start = text.ToString(0, first.Start).TrimEnd().Length - word[0].Length;
                text.Remove(start, word[0].Length).Insert(start, start == 0 ? Format.Capital(word[1]) : word[1]);
                Move(filled.Count - 1, word[1].Length - word[0].Length);
            }
            return;
        }
        if (first.Fact.Fact.Kind == FactKind.LapNumber) return;
        var units = lexicon.Numbers.Units;
        var words = Token.Split(from, lexicon);
        if (lexicon["half"].Contains(words[0].Text) || words.FindLastIndex(word => units.ContainsKey(word.Text)) is not (>= 0 and var at)
            || !Token.Split(to, lexicon).Exists(word => units.TryGetValue(word.Text, out var unit) && unit == units[words[at].Text])) return;
        var cut = words[at].End - (at > 0 ? words[at - 1].End : 0);
        text.Remove(first.Start + (at > 0 ? words[at - 1].End : 0), cut);
        filled[^2] = first with { End = first.End - cut };
        Move(filled.Count - 1, -cut);

        void Move(int index, int by) => filled[index] = filled[index] with { Start = filled[index].Start + by, End = filled[index].End + by };
    }

    /// <summary>Two values of one kind with nothing but "to" or "and" between them.</summary>
    public static bool IsRange(string text, Filled first, Filled second, Lexicon lexicon) =>
        first.Fact.Fact.Kind == second.Fact.Fact.Kind && first.End < second.Start && lexicon["range-word"].Contains(Token.Fold(text.AsSpan(first.End, second.Start - first.End).Trim()));

    /// <summary>The exact path, or the same value in the units the driver has chosen.</summary>
    public static FactEntry? Find(FactIndex facts, string path) => facts.Entries.Find(entry => entry.Fact.Path == path) ?? facts.Entries.Find(entry => IsTwin(entry.Fact.Path, path));

    /// <summary>"fuel.left_gal" stands for "fuel.left_l".</summary>
    public static bool IsTwin(string a, string b)
    {
        foreach (var (metric, imperial) in Twins)
            if ((a.EndsWith(metric, StringComparison.Ordinal) && b.EndsWith(imperial, StringComparison.Ordinal) && a[..^metric.Length] == b[..^imperial.Length])
                || (b.EndsWith(metric, StringComparison.Ordinal) && a.EndsWith(imperial, StringComparison.Ordinal) && b[..^metric.Length] == a[..^imperial.Length])) return true;
        return false;
    }

    private static string Missing(FactIndex facts, string path)
    {
        if (facts.Entries.Exists(entry => entry.Fact.Kind == FactKind.NotReported && path.StartsWith(entry.Fact.Path, StringComparison.Ordinal))) return "The game does not report this. Say so, or leave it out.";
        var near = facts.Entries.Where(entry => entry.Fact.Kind != FactKind.NotReported).Select(entry => entry.Fact.Path).OrderBy(known => Fuzzy.Distance(known, path)).Take(3);
        return $"There is no such path. Nearest: {string.Join(", ", near)}.";
    }

    /// <summary>A place agrees with what stands before it, and a second one with the first: "da curva cinco e da curva sete".</summary>
    private static string Place(StringBuilder text, List<Filled> filled, Place place, Speaker speaker, Lexicon lexicon)
    {
        var said = text.ToString();
        if (filled is [.., { Fact.Fact.Kind: FactKind.Where } first] && lexicon["and"].Contains(Token.Fold(said.AsSpan(first.End).Trim())))
            return speaker.Places.After(said[..(first.End - speaker.Named(first.Fact.Fact.Where).Length)], place, out _);
        var words = speaker.Places.After(said, place, out var end);
        text.Length = end;
        return words;
    }

    private static bool EndsWith(StringBuilder text, string word) => Token.EndsWith(text.ToString().TrimEnd(), word);

    private static bool IsStart(StringBuilder text)
    {
        var before = text.ToString().TrimEnd();
        return before.Length == 0 || before[^1] is '.' or '!' or '?' or '\u00BF' or '\u00A1';
    }
}
