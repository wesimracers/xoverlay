using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// Some voices change words. Such a clip is written down by a recogniser first, and this compares: numbers by what they mean ("1,8" is
/// "um vírgula oito"), words that turn the sense around one by one, the rest with a little tolerance. How long the clip may be says
/// <see cref="SpeakingTime.IsPlausible"/>.
/// </summary>
public static class ClipCheck
{
    /// <summary>One small word in so many may be misheard: names mostly.</summary>
    private const int WordsPerMistake = 8;

    /// <param name="heard">Never give the recogniser the line as a hint, or it hears what we expect.</param>
    /// <param name="wording">False: other words for the same are fine, for a voice in conversation. Numbers, directions and "not" count all the same.</param>
    /// <returns>Null when the clip says what the line says, else what is wrong with it, for the log.</returns>
    public static string? Compare(string line, string heard, Language language, bool wording = true)
    {
        var lexicon = Lexicon.For(language);
        var (tokens, heardTokens) = (Token.Split(line, lexicon), Token.Split(heard, lexicon));
        var (numbers, heardNumbers) = (new NumberFinder(lexicon, tokens).Find(), new NumberFinder(lexicon, heardTokens).Find());
        for (int at = 0, other = 0; at < numbers.Count || other < heardNumbers.Count;)
        {
            var (said, got) = (at < numbers.Count ? numbers[at] : null, other < heardNumbers.Count ? heardNumbers[other] : null);
            if (said is not null && got is not null && IsSame(said, got)) (at, other) = (at + 1, other + 1);
            else if (said?.Vague == true) numbers.RemoveAt(at); // "uma volta" that came back as "a volta": two words
            else if (got?.Vague == true) heardNumbers.RemoveAt(other);
            else return said is null ? $"A number too many: {Name(got!)}." : $"{Name(said)} is missing{(got is null ? "" : $", heard {Name(got)}")}.";
        }
        var (words, heardWords) = (Words(tokens, numbers), Words(heardTokens, heardNumbers));
        foreach (var word in lexicon["must-hear"])
        {
            var (often, really) = (words.Count(one => one == word), heardWords.Count(one => one == word));
            if (often != really) return really < often ? $"\"{word}\" is missing." : $"\"{word}\" was not in the line.";
        }
        var wrong = wording ? Distance(words, heardWords) : 0;
        return wrong > (words.Count + WordsPerMistake - 1) / WordsPerMistake ? $"{wrong} of {words.Count} words are different." : null;
    }

    /// <summary>
    /// All that counts in it stands in the line too, in the same order, and then it breaks off, even in the middle of a number: nothing was
    /// wrong, only something is missing.
    /// </summary>
    public static bool IsBeginning(string line, string heard, Language language)
    {
        var (all, said) = (Marks(line, language), Marks(heard, language));
        if (said.Count > all.Count) return false;
        for (var i = 0; i < said.Count; i++)
        {
            var ((got, number), (meant, whole)) = (said[i], all[i]);
            if (number is null || whole is null ? got == meant : IsSame(whole, number)) continue;
            return i == said.Count - 1 && meant.StartsWith(got + " ", StringComparison.Ordinal);
        }
        return said.Count < all.Count;
    }

    /// <summary>The numbers, directions and small words that make the sense.</summary>
    private static List<(string Words, FoundNumber? Number)> Marks(string text, Language language)
    {
        var lexicon = Lexicon.For(language);
        var tokens = Token.Split(text, lexicon);
        var numbers = new NumberFinder(lexicon, tokens).Find();
        List<(string, FoundNumber?)> marks = [];
        for (var at = 0; at < tokens.Count; at++)
        {
            if (numbers.Find(number => number.From == at) is { } number)
            {
                if (!number.Vague) marks.Add((string.Join(' ', tokens[at..number.To].Select(token => token.Text)), number));
                at = number.To - 1;
            }
            else if (lexicon["must-hear"].Contains(tokens[at].Text)) marks.Add((tokens[at].Text, null));
        }
        return marks;
    }

    private static List<string> Words(List<Token> tokens, List<FoundNumber> without) =>
        [.. tokens.Where((token, at) => token.Kind == TokenKind.Word && !without.Exists(number => number.From <= at && at < number.To)).Select(token => token.Text)];

    /// <summary>One meaning in common, or the same digits: "one forty-three two" often comes back as "143.2".</summary>
    private static bool IsSame(FoundNumber said, FoundNumber got) =>
        said.Meanings.Any(one => got.Meanings.Any(other => Math.Abs(one.Value - other.Value) < 0.0001
            && (one.Kind is null || other.Kind is null || one.Kind == other.Kind || (IsTime(one.Kind) && IsTime(other.Kind)))))
        || (said.Digits.Length > 2 && Digits(said) == Digits(got));

    private static bool IsTime(FactKind? kind) => kind is FactKind.Seconds or FactKind.SecondsPerLap or FactKind.LapTime or FactKind.Minutes;

    private static string Digits(FoundNumber number) => string.Concat(number.Digits.Where(char.IsAsciiDigit)).TrimEnd('0');

    /// <summary>A row of numbers that means nothing as a whole has only its digits.</summary>
    private static string Name(FoundNumber number) => number.Meanings is [var first, ..] ? first.Value.ToString("0.###") : number.Digits;

    /// <summary>Words to change, add or leave out to get from one sentence to the other; a letter more or less is the same word.</summary>
    private static int Distance(List<string> line, List<string> heard)
    {
        var last = Enumerable.Range(0, heard.Count + 1).ToArray();
        for (var i = 1; i <= line.Count; i++)
        {
            var now = new int[heard.Count + 1];
            now[0] = i;
            for (var j = 1; j <= heard.Count; j++)
            {
                var (a, b) = (line[i - 1], heard[j - 1]);
                var same = a == b || (a.Length > 4 && Fuzzy.Distance(a, b) <= (a.Length > 7 ? 2 : 1));
                now[j] = Math.Min(Math.Min(now[j - 1], last[j]) + 1, last[j - 1] + (same ? 0 : 1));
            }
            last = now;
        }
        return last[^1];
    }
}
