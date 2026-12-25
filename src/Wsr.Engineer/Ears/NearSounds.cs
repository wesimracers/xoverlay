using System.Text;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Ears;

/// <summary>
/// The recogniser on this PC knows 25 languages but not what we talk about: "ten laps" can come out as "ten lots". Where a sentence makes no
/// sense to us, words that sound alike take the place of others, as few as possible, and stay only when every word makes sense then.
/// So a sentence that is clear is never touched, and one that nobody understands goes to the brain as it was heard.
/// </summary>
internal static class NearSounds
{
    private const int MostChanges = 3, MostPlaces = 9;
    /// <summary>What we know by heart is shorter. And in a long story the search would keep a core busy for seconds, beside a game.</summary>
    private const int MostWords = 20;
    /// <summary>In the lists: a number has to follow, and it stays as it is.</summary>
    private const string AnyNumber = "#";

    /// <summary>By the first two letters of the language: the words as they are heard, and what was said.</summary>
    private static readonly Lazy<Dictionary<string, List<(string[] Heard, string Said)>>> Lists = new(Load);

    internal static IReadOnlyList<(string[] Heard, string Said)> For(Language language) => Lists.Value[language.Code()[..2]];

    private readonly record struct Word(string Text, int Start, int End);

    /// <summary>Another reading of the words from one place to another.</summary>
    private readonly record struct Change(int From, int To, string Said);

    /// <param name="names">Of drivers and corners, and his own words for the car. They may sound like anything, and are always what was said.</param>
    public static string Repair(string text, Language language, IReadOnlyList<string> names)
    {
        var words = WordsOf(text);
        if (words.Count > MostWords || IsClear(text, language)) return text;
        var known = names.SelectMany(WordsOf).Select(word => word.Text).ToHashSet();
        var changes = For(language).Where(pair => !pair.Heard.All(known.Contains)).SelectMany(pair => Places(words, pair.Heard, language).Select(at => new Change(at, at + pair.Heard.Count(word => word != AnyNumber), pair.Said))).Take(MostPlaces).ToArray();
        return Enumerable.Range(1, Math.Min(MostChanges, changes.Length)).SelectMany(count => Choose(changes, count)).Select(some => Apply(text, words, some)).FirstOrDefault(tried => IsClear(tried, language)) ?? text;
    }

    /// <summary>Every word of it means something to us.</summary>
    private static bool IsClear(string text, Language language) => Hearing.Understand(text, language).Kind != HeardKind.Unsure || GarageWords.Read(text, language) is { Unknown: 0 };

    private static IEnumerable<int> Places(List<Word> words, string[] heard, Language language)
    {
        var numbers = Lexicon.For(language).Numbers;
        for (var at = 0; at + heard.Length <= words.Count; at++)
        {
            var fits = 0;
            while (fits < heard.Length && Fits(words[at + fits].Text, heard[fits])) fits++;
            if (fits == heard.Length) yield return at;
        }

        bool Fits(string word, string wanted) => wanted == AnyNumber ? char.IsDigit(word[0]) || numbers.Small.ContainsKey(word) || numbers.Tens.ContainsKey(word) : word == wanted;
    }

    /// <summary>Every way to take so many of them that do not touch each other, in the order of the text.</summary>
    private static IEnumerable<Change[]> Choose(Change[] changes, int count, int from = 0)
    {
        for (var first = from; first < changes.Length; first++)
        {
            if (count == 1) yield return [changes[first]];
            else foreach (var rest in Choose(changes, count - 1, first + 1))
                if (rest.All(other => other.From >= changes[first].To || other.To <= changes[first].From)) yield return [.. rest.Append(changes[first]).OrderBy(change => change.From)];
        }
    }

    private static string Apply(string text, List<Word> words, Change[] changes)
    {
        var (all, at) = (new StringBuilder(text.Length + 16), 0);
        foreach (var change in changes)
        {
            var start = words[change.From].Start;
            all.Append(text.AsSpan(at, start - at));
            all.Append(char.IsUpper(text[start]) ? char.ToUpperInvariant(change.Said[0]) : change.Said[0]).Append(change.Said.AsSpan(1));
            at = words[change.To - 1].End;
        }
        return all.Append(text.AsSpan(at)).ToString();
    }

    private static List<Word> WordsOf(string text)
    {
        var words = new List<Word>();
        for (var at = 0; at < text.Length; at++)
        {
            if (!char.IsLetterOrDigit(text[at])) continue;
            var start = at;
            while (at < text.Length && char.IsLetterOrDigit(text[at])) at++;
            words.Add(new Word(Token.Fold(text.AsSpan(start, at - start)), start, at));
        }
        return words;
    }

    private static Dictionary<string, List<(string[], string)>> Load()
    {
        var lists = new Dictionary<string, List<(string[], string)>>();
        var list = new List<(string[], string)>();
        foreach (var line in Lexicon.Lines("sounds.txt"))
        {
            if (!char.IsWhiteSpace(line[0])) lists[line[..2]] = list = [];
            foreach (var pair in line[(char.IsWhiteSpace(line[0]) ? 0 : line.IndexOf('=', StringComparison.Ordinal) + 1)..].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                foreach (var heard in pair[..pair.IndexOf('=', StringComparison.Ordinal)].Split('/')) list.Add(([.. heard.Split(' ').Select(word => Token.Fold(word))], pair[(pair.IndexOf('=', StringComparison.Ordinal) + 1)..]));
        }
        return lists;
    }
}
