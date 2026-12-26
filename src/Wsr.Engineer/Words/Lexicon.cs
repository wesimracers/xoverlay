using System.Collections.Concurrent;
using System.Collections.Frozen;

namespace Wsr.Engineer.Words;

/// <summary>
/// The words of one language, read from Data/english.txt, portuguese.txt or spanish.txt. One file serves both variants of a
/// language: all their words are understood, only the right ones are spoken.
/// </summary>
internal sealed class Lexicon
{
    private static readonly Lazy<Lexicon>[] Loaded = [.. new[] { "english", "portuguese", "spanish" }.Select(name => new Lazy<Lexicon>(() => new Lexicon(name + ".txt")))];
    private readonly Dictionary<string, string[]> _lists = [];

    /// <summary>Other ways to write a word: "tá" is "está".</summary>
    public FrozenDictionary<string, string> Same { get; }
    /// <summary>One word that is two: "pro" is "para o".</summary>
    public FrozenDictionary<string, string> Apart { get; }
    /// <summary>Small words that hang on a verb: "-lo" of "apanhá-lo", "te" of "alcanzarte".</summary>
    public FrozenSet<string> Pronouns { get; }
    /// <summary>The word that makes a verb the running form, "a chegar", or empty.</summary>
    public string Progressive { get; }
    public NumberWords Numbers { get; }
    /// <summary>Short forms and what is said for them: "vs" is "against".</summary>
    public FrozenDictionary<string, string> Spelled { get; }
    public PatternSet<Subject> Subjects { get; }
    public PatternSet<Claim> Claims { get; }
    private readonly ConcurrentDictionary<string, Pattern[]> _patterns = new();
    private readonly Lazy<HashSet<string>> _words, _heardWords, _garageWords;
    private readonly Lazy<FrozenSet<string>> _little, _passing;

    private Lexicon(string file)
    {
        var name = "";
        foreach (var line in Lines(file))
        {
            var equals = char.IsWhiteSpace(line[0]) ? -1 : line.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0) name = line[..equals].Trim();
            var items = line[(equals + 1)..].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).SelectMany(Each).ToArray();
            _lists[name] = _lists.TryGetValue(name, out var known) ? [.. known, .. items] : items;
        }
        Same = Pairs("same");
        Apart = Pairs("apart");
        Pronouns = this["pronouns"].ToFrozenSet();
        Progressive = this["progressive"].FirstOrDefault() ?? "";
        Numbers = new NumberWords(this);
        Spelled = Pairs("spell");
        // The lists "car." hold what may stand around a word of the driver's own, and have no meaning themselves.
        _words = new Lazy<HashSet<string>>(() => WordsOf(_lists.Where(list => list.Key != "hear.slips" && !list.Key.StartsWith("car.", StringComparison.Ordinal))));
        _heardWords = new Lazy<HashSet<string>>(() => WordsOf(_lists.Where(list => list.Key.StartsWith("hear.", StringComparison.Ordinal) && list.Key != "hear.slips")));
        _garageWords = new Lazy<HashSet<string>>(() => [.. WordsOf(_lists.Where(list => list.Key.StartsWith("garage.", StringComparison.Ordinal))).Where(word => word.Length > 6)]);
        _little = new Lazy<FrozenSet<string>>(() => this["little"].ToFrozenSet());
        _passing = new Lazy<FrozenSet<string>>(() => this["passing"].ToFrozenSet());
        Subjects = new PatternSet<Subject>(Named<Subject>("no-subject"));
        Claims = new PatternSet<Claim>(Named<Claim>("no-claim"));

        // "<gaps> * down" is one item for each word of the list "gaps".
        IEnumerable<string> Each(string item) => item.Split('<', '>') is [var before, var list, var after] ? _lists[list].Select(word => before + word + after) : [item];
        static HashSet<string> WordsOf(IEnumerable<KeyValuePair<string, string[]>> lists) =>
            [.. lists.SelectMany(list => list.Value).SelectMany(item => item.Split(' ', '=', '/')).Select(word => word.TrimEnd('~')).Where(word => word.Length > 1 && char.IsLetter(word[0]))];
        FrozenDictionary<string, string> Pairs(string list) => this[list].Select(item => item.Split('=')).ToFrozenDictionary(pair => pair[0], pair => pair[1]);
        // Each list whose name is one of these meanings, and one for what means nothing.
        IEnumerable<(T, string)> Named<T>(string nothing) where T : struct, Enum => this[nothing].Select(item => (default(T), item)).Concat(
            from list in _lists where Enum.TryParse<T>(list.Key.Replace("-", "", StringComparison.Ordinal), ignoreCase: true, out _) from item in list.Value
            select (Enum.Parse<T>(list.Key.Replace("-", "", StringComparison.Ordinal), ignoreCase: true), item));
    }

    public string[] this[string name] => _lists[name];

    /// <summary>Every word the driver's short questions are made of.</summary>
    public IReadOnlyCollection<string> HeardWords => _heardWords.Value;

    /// <summary>The longer words of what he says about his car: short ones are too easily mistaken.</summary>
    public IReadOnlyCollection<string> GarageWords => _garageWords.Value;

    /// <summary>An ordinary word of this language, as far as our lists go.</summary>
    public bool Knows(string word) => _words.Value.Contains(word);

    /// <summary>In an order for the stop no word is passed over: "can we just do fuel" leaves the tyres on.</summary>
    public Pattern[] Patterns(string name) => _patterns.GetOrAdd(name, list => [.. this[list].Select(item => new Pattern(item, _little.Value, list.StartsWith("pit.", StringComparison.Ordinal) ? null : _passing.Value))]);

    public static Lexicon For(Language language) => Loaded[language == Language.English ? 0 : language.IsPortuguese() ? 1 : 2].Value;

    /// <summary>"Freada / travagem": the first is for Brazil and Spain, the second for Portugal and Latin America.</summary>
    public static string Variant(string item, Language language)
    {
        var variants = item.Split('/');
        return variants[language is Language.Portugal or Language.LatinAmerica ? variants.Length - 1 : 0].Trim();
    }

    /// <summary>The lines of a file in Data, without comments and empty lines.</summary>
    public static IEnumerable<string> Lines(string file)
    {
        using var stream = typeof(Lexicon).Assembly.GetManifestResourceStream(file) ?? throw new InvalidOperationException($"{file} is missing from the app.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#') yield return line;
    }
}
