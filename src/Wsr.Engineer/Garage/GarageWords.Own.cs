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

    /// <summary>What he says of his car and nobody understands, "sleepy" of "it feels sleepy". Empty when there is no such word.</summary>
    internal string Puzzle { get; init; } = "";
    /// <summary>How sure it is that the word is about his car now. Nobody: "sleepy" alone, or "with sleepy I mean ...".</summary>
    internal Of About { get; init; }
    /// <summary>The only word that nobody knows, whatever it is said of: what a brain makes of a short sentence rests on it.</summary>
    internal string Strange { get; init; } = "";
    /// <summary>The word of his own that was understood in this sentence.</summary>
    internal OwnWord? Own { get; init; }
    /// <summary>"With sleepy I mean no grip": the word that he explains himself. What it means is the complaint.</summary>
    internal string Defines { get; init; } = "";
    /// <summary>A brain has understood it so.</summary>
    internal bool FromBrain { get; init; }

    /// <summary>The same sentence as if he had said it in our words.</summary>
    internal GarageWords As(Feeling means, FeelingPhase where) =>
        this with { Complaint = means == Feeling.NoGrip ? At(means, Has) : means, Where = Where == FeelingPhase.Everywhere ? where : Where, Denies = false, Puzzle = "", Defines = "", Own = null, FromBrain = false };

    /// <summary>What slides or has no grip, at the end that he names: "the front has no grip" is a front that slides.</summary>
    internal static Feeling At(Feeling feeling, Says has) => (has & Ends) switch { Says.Front => Feeling.Understeer, Says.Rear => Feeling.Oversteer, _ => feeling };

    /// <summary>What he answers when he was asked what a word means: there "the front", "the second one" and "both" say enough. Good = it is no answer.</summary>
    internal Feeling Meant
    {
        get
        {
            if (HasComplaint) return Complaint;
            // "The rear wanders" says it, "I have changed the front wing" is something else. And "later" or "after the apex" is not the second one.
            if (Asks || Unknown > 1 || Any(Says.Done)) return Feeling.Good;
            var one = Unknown > 0 || Where != FeelingPhase.Everywhere || Any(Says.No) ? Says.None : Has & (Says.Before | Says.After);
            if (Any(Says.Both) || (Any(Says.Front) == Any(Says.Rear) && Any(Says.Front | Says.Everywhere))) return Feeling.NoGrip;
            return Any(Says.Front) || (!Any(Says.Rear) && one == Says.Before) ? Feeling.Understeer : Any(Says.Rear) || one == Says.After ? Feeling.Oversteer : Feeling.Good;
        }
    }

    /// <summary>Of whom a word is said, the surest last. Near: "the car sleeps", but "the front splitter" and "the tyres are done" too. Nobody: it stands alone. It: "it was brutal" can be the car or the race.</summary>
    internal enum Of : byte { Others, Near, Nobody, It, Car }

    /// <summary>Between two parts of a sentence.</summary>
    private static readonly Item Break = new("|", 0, 0);

    /// <summary>The sentence with a word of ours in the place of each of his own, and of an English one in another language.</summary>
    private static (string Text, GarageWords Words) InOurWords(string said, Lexicon lexicon, IReadOnlyList<OwnWord> own)
    {
        var (words, english, line, changes, strangers) = (new GarageWords(), Lexicon.For(Language.English), new List<Item>(), new List<(int Start, int End, string Text)>(), 0);
        foreach (var clause in new Sentence(said, lexicon).Clauses)
        {
            var items = clause.Items;
            // "It feels... sleepy" is one sentence.
            var pause = line.Count > 0 ? said[line[^1].End..items[0].Start] : "";
            if (clause.Starts && !pause.Contains("..", StringComparison.Ordinal) && !pause.Contains('\u2026', StringComparison.Ordinal)) line.Clear();
            else line.Add(Break);
            var start = line.Count;
            line.AddRange(items);
            // "The guy ahead is sleepy" says nothing about his car.
            if (IsOfOthers(items, lexicon)) continue;
            for (var at = 0; at < items.Count; at++)
            {
                if (items[at].Word.Length == 0) continue;
                var (says, length) = Longest(items, at, lexicon);
                var isOurs = ComplaintIn(says) != Feeling.Good;
                // "Hard to say" stays what it is, whatever "hard" means of his car, and so does "better", also when he has written that on the page.
                if (OwnAt(items, at, own, lexicon) is var (word, count) && (isOurs || (says is Says.None or Says.Nothing && length <= count && !IsOfAnother(items, at, count, lexicon) && SaidOf(said, line, start + at, count, lexicon) != Of.Others)))
                {
                    changes.Add((items[at].Start, items[at + count - 1].End, NameOf(word.Means, lexicon)));
                    words = words with { Own = words.Own ?? word };
                    at += count - 1;
                }
                // "The rear is loose" is one of ours, unless he has explained the "loose" in it.
                else if (length > 0) at = Enumerable.Range(at + 1, length - 1).FirstOrDefault(later => OwnAt(items, later, own, lexicon) is not null, at + length) - 1;
                else if (lexicon["garage.filler"].Contains(items[at].Word)) continue;
                else if (lexicon != english && Longest(items, at, english) is var (foreign, size) && ComplaintIn(foreign) is not Feeling.Good and var known)
                {
                    changes.Add((items[at].Start, items[at + size - 1].End, NameOf(known, lexicon)));
                    at += size - 1;
                }
                // "Verstappen is ..." says of whom, and only names begin with a capital in the middle of a sentence.
                else if (IsStrange(items[at], lexicon) && !(at + 1 < items.Count && lexicon["car.feels"].Contains(items[at + 1].Word)) && !(char.IsUpper(said[items[at].Start]) && start + at > 0 && line[start + at - 1] != Break))
                {
                    var (strange, of) = (said[items[at].Start..items[at].End].ToLowerInvariant(), SaidOf(said, line, start + at, 1, lexicon));
                    // Of two strange words in a row the first says of whom it is. "It was a mistake" is the race, "it's like a boat" the car.
                    if (IsOfAnother(items, at, 1, lexicon) || (of == Of.Nobody && at + 1 < items.Count && IsStrange(items[at + 1], lexicon)) || (of == Of.It && IsNoun(items, at, lexicon) && !lexicon["car.like"].Contains(items[at - 2].Word))) of = Of.Others;
                    words = words with { Strange = strangers++ == 0 ? strange : "" };
                    if (of > words.About) words = words with { Puzzle = strange, About = of };
                }
            }
        }
        foreach (var (from, to, text) in Enumerable.Reverse(changes)) said = string.Concat(said.AsSpan(0, from), text, said.AsSpan(to));
        return (said, words);
    }

    /// <summary>The only word of a short sentence that nobody knows. Empty when there is none, or more than one.</summary>
    internal static string StrangeIn(string said, Language language) =>
        ReadAll(said, Lexicon.For(language), []).Strange is { Length: > 0 } strange ? strange : ReadAll(said, Lexicon.For(Language.English), []).Strange;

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
            var isOfCar = SaidOf(said, items, at - 1, 1, lexicon) is Of.Car or Of.It;
            // "Dude, I mean, the rear slides."
            if (!isNamed && !isOfCar && said[word.End..items[at].Start].Contains(',', StringComparison.Ordinal)) return null;
            return Read(said[items[at + length].Start..], lexicon, own) is { Meant: not Feeling.Good and var means } meaning
                ? meaning with { Text = said, Defines = said[word.Start..word.End].ToLowerInvariant(), Complaint = means, Denies = false, Puzzle = "", Own = null, About = isNamed || !isOfCar ? Of.Nobody : Of.Car } : null;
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

    /// <summary>"Nervioso" is "nerviosa", "sleepier" is "sleepy", and nobody hears an accent.</summary>
    internal static bool IsSame(string one, string other)
    {
        return Stem(Token.Fold(one)) == Stem(Token.Fold(other));

        static string Stem(string word) => word.Length < 4 ? word : word.EndsWith("ier", StringComparison.Ordinal) ? word[..^3] + "y" : word.TrimEnd('s') is [.. var stem, 'a' or 'o'] ? stem : word;
    }

    /// <summary>"It feels a bit ...", "the rear is ..." and "it has a ... rear" are said of the car, "I feel ...", "he is ..." and "the red car is ..." are not.</summary>
    /// <param name="line">All words of the sentence so far.</param>
    private static Of SaidOf(string said, List<Item> line, int at, int length, Lexicon lexicon)
    {
        var isBeforePart = Is("car.part", at + length);
        var i = at - 1;
        while (Is("car.so", i)) i--;
        i = GoesOnFrom(i);
        if (IsStart(i)) return Of.Nobody;
        if (!Is("car.feels", i) && !(isBeforePart && Is("car.aux", i)))
        {
            // "Sinto o carro ...", "the change made the car ...".
            if (Is("car.part", i) && (Is("car.feels", i - 1) || Is("car.feels", i - 2)) && IsHis(i)) return Of.Car;
            while (Is("car.aux", i)) i--;
            return isBeforePart || (Is("car.part", i) && IsHis(i)) ? Of.Near : Of.Others;
        }
        // "Senti dor" is himself, "lo noto torpe" the car.
        if (Is("car.find", i) && !Is("car.him", i - 1)) return Of.Others;
        var isPlain = !isBeforePart;
        for (; !IsStart(i) && (Is("car.feels", i) || Is("car.so", i) || Is("car.aux", i)); i--) isPlain &= !Is("car.feels", i) || Is("car.is", i);
        if (IsStart(i)) return isPlain ? Of.It : Of.Car;
        // "I've got a ... rear", and "na curva três tá ...": there nobody says who.
        if (isBeforePart && Is("car.we", i)) return Of.Car;
        if (!isPlain && Is("car.place", line[i].Word.Length == 0 ? i - 1 : i)) return Of.Car;
        if (Is("car.tyres", i)) return Of.Near;
        return !Is("car.part", i) || !IsHis(i) ? Of.Others : isPlain && Is("car.it", i) ? Of.It : Of.Car;

        // "The red car", "Karen's car" and "the Porsche in front" are somebody else's.
        bool IsHis(int part)
        {
            while (Is("car.part", part - 1) || Is("car.tyres", part - 1)) part--;
            var before = part - 1;
            if (IsStart(before)) return true;
            if (Is("car.of", before) || said[line[before].Start] is '\'' or '\u2019') return IsStart(before - 1) || Is("car.part", before - 1) || Is("car.tyres", before - 1);
            return line[before].Word.Length == 0 || IsAround(line[before], lexicon) || Longest(line, before, lexicon).Length > 0;
        }

        // An "and" parts the sentence. In English a "so" does too, but "it feels so ..." goes on, and so does "it feels kind of, I don't know, ...": there he looks for his word.
        int GoesOnFrom(int cut)
        {
            if (cut <= 0 || line[cut] != Break) return cut;
            var last = cut - 1;
            while (Is("car.so", last)) last--;
            if (Is("car.feels", last)) return last;
            var before = line.FindLastIndex(cut - 1, item => item == Break);
            return Array.Exists(lexicon.Patterns("car.aside"), pattern => pattern.Match(line, before + 1, []) == cut) ? GoesOnFrom(before) : cut;
        }

        // "Eu acho que tá ..." begins anew behind the "que".
        bool IsStart(int here) => here < 0 || line[here] == Break || (Is("car.that", here) && Is("car.find", here - 1));
        bool Is(string list, int here) => here >= 0 && here < line.Count && lexicon[list].Contains(line[here].Word);
    }

    /// <summary>"It was a hard fight" and "light rain" are not about the car.</summary>
    private static bool IsOfAnother(List<Item> items, int at, int length, Lexicon lexicon) =>
        at + length < items.Count && (lexicon["car.noun"].Contains(items[at + length].Word) || (IsNoun(items, at, lexicon) && IsStrange(items[at + length], lexicon)));

    /// <summary>"A" stands before it, and something before that.</summary>
    private static bool IsNoun(List<Item> items, int at, Lexicon lexicon) => at > 1 && lexicon["car.a"].Contains(items[at - 1].Word);

    /// <summary>A word that none of our lists knows, or only of something else. Those that everybody understands and that help nobody are not strange, and what is rude he does not say after him.</summary>
    private static bool IsStrange(Item item, Lexicon lexicon) => item.Word.Length > 2 && item.Word.All(char.IsLetter) && (lexicon["car.vague"].Contains(item.Word) || (!lexicon.Knows(item.Word) && !AnyOf("rude", [item], lexicon)))
        && !lexicon["car.plain"].Contains(item.Word) && !IsAround(item, lexicon);

    /// <summary>One of the small words that stand around a word for the car.</summary>
    private static bool IsAround(Item item, Lexicon lexicon) => Array.Exists(["car.so", "car.part", "car.feels", "car.aux", "garage.filler"], list => lexicon[list].Contains(item.Word));

    /// <summary>Something in it "is good" or "feels really stable".</summary>
    private static bool IsFine(List<Item> items, Lexicon lexicon)
    {
        for (var at = 1; at < items.Count; at++)
        {
            if (!lexicon.Patterns("car.fine").Any(pattern => pattern.Match(items, at, []) > at)) continue;
            var before = at - 1;
            while (before > 0 && lexicon["car.so"].Contains(items[before].Word)) before--;
            if (lexicon["car.feels"].Contains(items[before].Word)) return true;
        }
        return false;
    }

    private static Feeling ComplaintIn(Says says) => Array.Find(Complaints, pair => (says & pair.Said) != 0) is { Said: not Says.None } known ? known.Feeling : Feeling.Good;

    /// <summary>The first entry of the list that belongs to it.</summary>
    private static string NameOf(Feeling feeling, Lexicon lexicon) => lexicon[Array.Find(Lists, list => list.Name == Array.Find(Complaints, pair => pair.Feeling == feeling).Said).List][0].Replace("~", "", StringComparison.Ordinal);

    /// <summary>"The car ahead is nervous", but not "en todos lados": there it is a part of something else.</summary>
    private static bool IsOfOthers(List<Item> items, Lexicon lexicon)
    {
        for (var at = 0; at < items.Count;)
        {
            var (says, length) = Longest(items, at, lexicon);
            if ((says & Says.Others) != 0 || (ComplaintIn(says) != Feeling.Good && AnyOf("garage.others", items[at..(at + length)], lexicon))) return true;
            at += Math.Max(1, length);
        }
        return false;
    }

    private static bool AnyOf(string list, Sentence sentence, Lexicon lexicon) => sentence.Clauses.Exists(clause => AnyOf(list, clause.Items, lexicon));

    private static bool AnyOf(string list, List<Item> items, Lexicon lexicon) => Array.Exists(lexicon.Patterns(list), pattern => items.Index().Any(item => pattern.Match(items, item.Index, []) > item.Index));
}
