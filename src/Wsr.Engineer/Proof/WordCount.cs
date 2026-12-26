using Wsr.Engineer.Words;

namespace Wsr.Engineer.Proof;

/// <summary>Counts how many words of what was said the ears have got wrong. "5" and "five" are the same word, and so are "tá" and "está".</summary>
internal static class WordCount
{
    /// <returns>The words that were said, and how many of them have to be changed, put in or taken out to get from one text to the other.</returns>
    public static (int Words, int Wrong) Of(string said, string heard, Language language)
    {
        var (wanted, got) = (WordsOf(said, language), WordsOf(heard, language));
        var row = Enumerable.Range(0, got.Count + 1).ToArray();
        for (var i = 1; i <= wanted.Count; i++)
        {
            var before = row[0]++;
            for (var j = 1; j <= got.Count; j++) (before, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, before + (wanted[i - 1] == got[j - 1] ? 0 : 1)));
        }
        return (wanted.Count, row[^1]);
    }

    private static List<string> WordsOf(string text, Language language)
    {
        var lexicon = Lexicon.For(language);
        return [.. Token.Split(SpeechText.Clean(text, language), lexicon).Where(token => token.Kind == TokenKind.Word).Select(token => token.Text)];
    }
}
