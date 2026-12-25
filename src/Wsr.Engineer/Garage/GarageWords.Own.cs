using Wsr.Core.Setup;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The driver's own words for his car. One that he has explained is read as the word of ours that it stands for. One that means nothing to us, but
/// is said of his car, is a puzzle: he can be asked. The lists "car." in Words/Data know what may stand around such a word.
/// </summary>
public sealed partial record GarageWords
{
    /// <summary>More words that mean nothing to us than this, and a brain understands the sentence better.</summary>
    internal const int TooManyUnknown = 3;

    /// <summary>What he says of his car and nobody understands, "sleepy" of "it feels sleepy". Empty when there is no such word, or too much in the sentence that is strange.</summary>
    internal string Puzzle { get; init; } = "";
    /// <summary>Nothing says that the word is about his car now: "sleepy" alone, or "with sleepy I mean ...".</summary>
    internal bool IsBare { get; init; }
    /// <summary>The word of his own that was understood in this sentence.</summary>
    internal OwnWord? Own { get; init; }
    /// <summary>"With sleepy I mean no grip": the word that he explains himself. What it means is the complaint.</summary>
    internal string Defines { get; init; } = "";
    /// <summary>A brain has understood it so.</summary>
    internal bool FromBrain { get; init; }

    /// <summary>The same sentence as if he had said it in our words.</summary>
    internal GarageWords As(Feeling means, FeelingPhase where) =>
        this with { Complaint = means, Where = Where == FeelingPhase.Everywhere ? where : Where, Denies = false, Puzzle = "", Defines = "", IsBare = false, Own = null, FromBrain = false };

    /// <summary>What he answers when he was asked what a word means: there "the front" and "both" say enough. Good = it is no answer.</summary>
    internal Feeling Meant => HasComplaint ? Complaint : Any(Says.Both) || (Any(Says.Front) && Any(Says.Rear)) ? Feeling.NoGrip : Any(Says.Front) ? Feeling.Understeer : Any(Says.Rear) ? Feeling.Oversteer : Feeling.Good;

    /// <summary>Of whom a word is said. Nobody: it stands alone. Near: "the front splitter" and "the tyres are done" stand beside the car, and are more often no complaint.</summary>
    private enum Of : byte { Others, Nobody, Near, Car }

    /// <summary>Between two parts of a sentence.</summary>
    private static readonly Item Break = new("|", 0, 0);

    /// <summary>The sentence with a word of ours in the place of each of his own, and of an English one in another language.</summary>
    private static (string Text, GarageWords Words) InOurWords(string said, Lexicon lexicon, IReadOnlyList<OwnWord> own)
    {
        var (words, english, line, changes) = (new GarageWords(), Lexicon.For(Language.English), new List<Item>(), new List<(int Start, int End, string Text)>());
        foreach (var clause in new Sentence(said, lexicon).Clauses)
        {
            var items = clause.Items;
            if (clause.Starts) line.Clear();
            else line.Add(Break);
            var start = line.Count;
            line.AddRange(items);
            // "The guy ahead is sleepy" says nothing about his car.
            if (AnyOf("garage.others", items, lexicon)) continue;
            for (var at = 0; at < items.Count; at++)
            {
                if (items[at].Word.Length == 0) continue;
                var (says, length) = Longest(items, at, lexicon);
                if (OwnAt(items, at, own, lexicon) is var (word, count) && (SaidOf(line, start + at, count, lexicon) != Of.Others || ComplaintIn(says) != Feeling.Good))
                {
                    changes.Add((items[at].Start, items[at + count - 1].End, NameOf(word.Means, lexicon)));
                    words = words with { Own = words.Own ?? word };
                    at += count - 1;
                }
                else if (length == 1 && lexicon["car.half"].Contains(items[at].Word) && at + 1 < items.Count && (OwnAt(items, at + 1, own, lexicon) is not null || ComplaintIn(Longest(items, at + 1, lexicon).Says) != Feeling.Good || IsStrange(items[at + 1], lexicon)))
                    changes.Add((items[at].Start, items[at].End, lexicon["garage.little"][0]));
                // "The rear is loose" is one of ours, unless he has explained the "loose" in it.
                else if (length > 0) at = Enumerable.Range(at + 1, length - 1).FirstOrDefault(later => OwnAt(items, later, own, lexicon) is not null, at + length) - 1;
                else if (lexicon["garage.filler"].Contains(items[at].Word)) continue;
                else if (lexicon != english && Longest(items, at, english) is var (foreign, size) && ComplaintIn(foreign) is not Feeling.Good and var known)
                {
                    changes.Add((items[at].Start, items[at + size - 1].End, NameOf(known, lexicon)));
                    at += size - 1;
                }
                else if (words.Puzzle.Length == 0 && IsStrange(items[at], lexicon) && !IsName(said, items[at], line, start + at))
                {
                    var of = SaidOf(line, start + at, 1, lexicon);
                    // "It was an incredible race" is not about the car, and of two strange words in a row the first says of whom it is.
                    var isOther = at + 1 < items.Count && (lexicon["car.plain"].Contains(items[at + 1].Word) || (of == Of.Nobody && IsStrange(items[at + 1], lexicon)));
                    if (of is Of.Car or Of.Nobody && !isOther) words = words with { Puzzle = said[items[at].Start..items[at].End].ToLowerInvariant(), IsBare = of == Of.Nobody };
                }
            }
        }
        foreach (var (from, to, text) in Enumerable.Reverse(changes)) said = string.Concat(said.AsSpan(0, from), text, said.AsSpan(to));
        return (said, words);
    }

    /// <summary>"With sleepy I mean ...", "sleepy means ...", "it feels sleepy, I mean ...". A word that we know too has to be named as one: "with loose I mean ...".</summary>
    private static GarageWords? Definition(string said, Lexicon lexicon, IReadOnlyList<OwnWord> own)
    {
        if (new Sentence(said, lexicon, whole: true).Clauses is not [{ Items: var items }]) return null;
        for (var at = 1; at < items.Count - 1; at++)
        {
            var length = lexicon.Patterns("garage.mean").Max(pattern => pattern.Match(items, at, []) - at);
            if (length <= 0 || at + length >= items.Count) continue;
            var (word, before) = (items[at - 1], items[..(at - 1)]);
            var isNamed = AnyOf("car.define", before, lexicon);
            if (!IsStrange(word, lexicon) && !(isNamed && (OwnAt(items, at - 1, own, lexicon) is not null || ComplaintIn(Longest(items, at - 1, lexicon).Says) != Feeling.Good))) return null;
            var isOfCar = SaidOf(items, at - 1, 1, lexicon) == Of.Car;
            // "Dude, I mean, the rear slides."
            if (!isNamed && !isOfCar && said[word.End..items[at].Start].Contains(',', StringComparison.Ordinal)) return null;
            return Read(said[items[at + length].Start..], lexicon, own) is { Meant: not Feeling.Good and var means } meaning
                ? meaning with { Text = said, Defines = said[word.Start..word.End].ToLowerInvariant(), Complaint = means, Denies = false, Puzzle = "", Own = null, IsBare = isNamed || !isOfCar } : null;
        }
        return null;
    }

    /// <summary>A word of his that starts here, and how many words it takes. The one that he has explained last comes first. "Car" and "the" are none, even when he has written them on the page.</summary>
    private static (OwnWord Word, int Length)? OwnAt(List<Item> items, int at, IReadOnlyList<OwnWord> own, Lexicon lexicon)
    {
        for (var i = own.Count - 1; i >= 0; i--)
        {
            var parts = own[i].Word.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (at + parts.Length <= items.Count && parts.Index().All(part => IsSame(items[at + part.Index].Word, part.Item)) && !items[at..(at + parts.Length)].TrueForAll(item => IsAround(item, lexicon))) return (own[i], parts.Length);
        }
        return null;
    }

    /// <summary>"Nervioso" is "nerviosa", and nobody hears an accent.</summary>
    internal static bool IsSame(string one, string other)
    {
        return Stem(Token.Fold(one)) == Stem(Token.Fold(other));

        static string Stem(string word) => word.Length < 4 ? word : word.TrimEnd('s') is [.. var stem, 'a' or 'o'] ? stem : word;
    }

    /// <summary>"It feels a bit ...", "the rear is ..." and "it has a ... rear" are said of the car, "I feel ..." and "he is ..." are not.</summary>
    /// <param name="line">All words of the sentence so far.</param>
    private static Of SaidOf(List<Item> line, int at, int length, Lexicon lexicon)
    {
        var isBeforePart = Is("car.part", at + length);
        var i = at - 1;
        while (Is("car.so", i)) i--;
        // An "and" parts the sentence. In English a "so" does too, and there it goes on: "it feels so ...".
        if (i > 0 && line[i] == Break && Is("car.feels", i - 1)) i--;
        if (i < 0 || line[i] == Break) return Of.Nobody;
        if (!Is("car.feels", i) && !(isBeforePart && Is("car.aux", i)))
        {
            // "Sinto o carro ...", "the change made the car ...".
            if (Is("car.part", i) && (Is("car.feels", i - 1) || Is("car.feels", i - 2))) return Of.Car;
            return isBeforePart || Is("car.part", i) || Is("car.tyres", i) ? Of.Near : Of.Others;
        }
        while (Is("car.feels", i) || Is("car.so", i) || Is("car.aux", i)) i--;
        return i < 0 || line[i] == Break || Is("car.part", i) ? Of.Car : Is("car.tyres", i) ? Of.Near : Of.Others;

        bool Is(string list, int here) => here >= 0 && here < line.Count && lexicon[list].Contains(line[here].Word);
    }

    /// <summary>A word that none of our lists knows, or only of something else. Those that everybody understands and that help nobody are not strange, and what is rude he does not say after him.</summary>
    private static bool IsStrange(Item item, Lexicon lexicon) => item.Word.Length > 2 && item.Word.All(char.IsLetter) && (lexicon["car.vague"].Contains(item.Word) || (!lexicon.Knows(item.Word) && !AnyOf("rude", [item], lexicon)))
        && !lexicon["car.plain"].Contains(item.Word) && !IsAround(item, lexicon);

    /// <summary>One of the small words that stand around a word for the car.</summary>
    private static bool IsAround(Item item, Lexicon lexicon) => Array.Exists(["car.so", "car.part", "car.feels", "car.aux", "garage.filler"], list => lexicon[list].Contains(item.Word));

    /// <summary>In the middle of a sentence only names begin with a capital.</summary>
    private static bool IsName(string said, Item item, List<Item> line, int at) => char.IsUpper(said[item.Start]) && at > 0 && line[at - 1] != Break;

    private static Feeling ComplaintIn(Says says) => Array.Find(Complaints, pair => (says & pair.Said) != 0) is { Said: not Says.None } known ? known.Feeling : Feeling.Good;

    /// <summary>The first entry of the list that belongs to it.</summary>
    private static string NameOf(Feeling feeling, Lexicon lexicon) => lexicon[Array.Find(Lists, list => list.Name == Array.Find(Complaints, pair => pair.Feeling == feeling).Said).List][0].Replace("~", "", StringComparison.Ordinal);

    private static bool AnyOf(string list, Sentence sentence, Lexicon lexicon) => sentence.Clauses.Exists(clause => AnyOf(list, clause.Items, lexicon));

    private static bool AnyOf(string list, List<Item> items, Lexicon lexicon) => Array.Exists(lexicon.Patterns(list), pattern => items.Index().Any(item => pattern.Match(items, item.Index, []) > item.Index));
}
