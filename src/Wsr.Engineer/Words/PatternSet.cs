namespace Wsr.Engineer.Words;

/// <summary>A pattern found in a clause.</summary>
/// <param name="Parts">Of two that cover the same words the more exact one is right: "pista * mais seca", not "pista * seca".</param>
internal readonly record struct Found<T>(T Meaning, int From, int To, int Parts)
{
    public bool Beats(Found<T> other) => (To - From, Parts).CompareTo((other.To - other.From, other.Parts)) > 0;
}

/// <summary>Patterns with a meaning each, kept by the first letters of their first word: every clause is held against a few thousand of them.</summary>
internal sealed class PatternSet<T> where T : struct, Enum
{
    private const int KeyLength = 3;
    private readonly Dictionary<string, List<(T Meaning, Pattern Pattern)>> _byStart = [];
    /// <summary>Those that do not start with a word of three letters or more.</summary>
    private readonly List<(T Meaning, Pattern Pattern)> _others = [];

    public PatternSet(IEnumerable<(T Meaning, string Text)> patterns)
    {
        foreach (var (meaning, text) in patterns)
        {
            var first = text.Split(' ')[0].TrimEnd('~');
            var list = first.Length < KeyLength || first[0] is '#' or '^' or '@' or '*' ? _others : _byStart.TryGetValue(first[..KeyLength], out var known) ? known : _byStart[first[..KeyLength]] = [];
            list.Add((meaning, new Pattern(text)));
        }
    }

    public List<Found<T>> Find(List<Item> clause, Pattern[] otherCar)
    {
        var found = new List<Found<T>>();
        for (var at = 0; at < clause.Count; at++)
        {
            Try(_others, at);
            if (clause[at].Word.Length >= KeyLength && _byStart.TryGetValue(clause[at].Word[..KeyLength], out var patterns)) Try(patterns, at);
        }
        return found;

        void Try(List<(T Meaning, Pattern Pattern)> patterns, int at)
        {
            foreach (var (meaning, pattern) in patterns) if (pattern.Match(clause, at, otherCar) is var to && to > at) found.Add(new Found<T>(meaning, at, to, pattern.Parts));
        }
    }
}
