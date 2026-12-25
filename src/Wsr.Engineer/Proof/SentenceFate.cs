using Wsr.Engineer.Words;

namespace Wsr.Engineer.Proof;

/// <summary>What became of a sentence that an AI has written, seen from outside: what was written beside what was heard.</summary>
/// <param name="Spoken">Empty = the driver has never heard it.</param>
/// <param name="IsChanged">He has heard other words than these, or another number. What stands for a {path} is no other word.</param>
internal sealed record SentenceFate(string Written, string Spoken, bool IsChanged)
{
    /// <summary>So much of the words must be the same, or it is another sentence.</summary>
    private const double Alike = 0.5;

    public bool IsStopped => Spoken.Length == 0;

    /// <param name="written">Every answer that was written, one after the other. Of one that was put right the first try counts too.</param>
    public static IReadOnlyList<SentenceFate> Of(IReadOnlyList<string> written, string said, Language language)
    {
        var heard = Sentences(said).Select(sentence => (Text: sentence, Words: WordsOf(sentence, language))).ToList();
        List<SentenceFate> fates = [];
        foreach (var sentence in written.SelectMany(Sentences))
        {
            var words = WordsOf(sentence, language);
            var best = heard.Count == 0 ? default : heard.MaxBy(other => Likeness(words, other.Words));
            if (best.Text is null || Likeness(words, best.Words) < Alike) fates.Add(new SentenceFate(sentence, "", false));
            else fates.Add(new SentenceFate(sentence, best.Text, sentence.Contains('{', StringComparison.Ordinal) ? words.Except(best.Words).Any() : !LettersOf(SpeechText.Clean(sentence, language)).SequenceEqual(LettersOf(best.Text))));
        }
        return fates;
    }

    private static IReadOnlyList<string> Sentences(string text)
    {
        var stream = new SentenceStream();
        return [.. stream.Add(text).Append(stream.End()).Where(sentence => sentence.Any(char.IsLetterOrDigit))];
    }

    private static IEnumerable<char> LettersOf(string text) => text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant);

    private static double Likeness(HashSet<string> one, HashSet<string> other) => one.Count + other.Count == 0 ? 1 : 2.0 * one.Intersect(other).Count() / (one.Count + other.Count);

    /// <summary>Its words without the numbers.</summary>
    private static HashSet<string> WordsOf(string sentence, Language language)
    {
        var lexicon = Lexicon.For(language);
        var numbers = lexicon.Numbers;
        for (var from = sentence.IndexOf('{', StringComparison.Ordinal); from >= 0 && sentence.IndexOf('}', from) is > 0 and var to; from = sentence.IndexOf('{', StringComparison.Ordinal)) sentence = sentence.Remove(from, to - from + 1);
        return [.. Token.Split(SpeechText.Clean(sentence, language), lexicon).Where(token => token.Kind == TokenKind.Word).Select(token => token.Text)
            .Where(word => !numbers.Small.ContainsKey(word) && !numbers.Tens.ContainsKey(word) && !numbers.Hundreds.ContainsKey(word) && !numbers.Point.Contains(word) && !numbers.And.Contains(word))];
    }
}
