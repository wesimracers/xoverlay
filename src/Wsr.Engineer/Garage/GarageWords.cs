using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>What a driver can say about his car, a test and the race that is over. The lists in Words/Data are called "garage." and the name.</summary>
[Flags]
internal enum Says : ulong
{
    None = 0,
    Yes = 1, No = 2, Better = 4, Same = 8, Worse = 0x10, Unsure = 0x20,
    /// <summary>Nothing bothers him.</summary>
    Nothing = 0x40,
    Understeer = 0x80, Oversteer = 0x100, Snappy = 0x200, Slow = 0x400, Unstable = 0x800, LocksFront = 0x1000, LocksRear = 0x2000, Traction = 0x4000, Bottoms = 0x8000, Bouncy = 0x1_0000,
    Braking = 0x2_0000, Entry = 0x4_0000, Middle = 0x8_0000, Exit = 0x10_0000, Straight = 0x20_0000, Kerbs = 0x40_0000, Everywhere = 0x80_0000,
    /// <summary>The first or the second thing he was asked about: "before or after you touch the throttle?"</summary>
    Before = 0x100_0000, After = 0x200_0000,
    Quick = 0x400_0000, Thorough = 0x800_0000, Keep = 0x1000_0000, Repeat = 0x2000_0000, Back = 0x4000_0000,
    Test = 0x8000_0000, Compare = 0x1_0000_0000, Stop = 0x2_0000_0000, Done = 0x4_0000_0000, Enough = 0x8_0000_0000, Skip = 0x10_0000_0000, Next = 0x20_0000_0000,
    /// <summary>"Did that help?"</summary>
    Helped = 0x40_0000_0000,
    Own = 0x80_0000_0000, Bought = 0x100_0000_0000, Default = 0x200_0000_0000,
    Race = 0x400_0000_0000, Manual = 0x800_0000_0000, Try = 0x1000_0000_0000, Later = 0x2000_0000_0000, Earlier = 0x4000_0000_0000,
    /// <summary>He wants to know something: that is for a brain, when there is one.</summary>
    Question = 0x8000_0000_0000,
    Not = 0x1_0000_0000_0000, Little = 0x2_0000_0000_0000, Much = 0x4_0000_0000_0000,
    /// <summary>Only an answer to "what bothers you most?". Anywhere else it is a car ahead or behind.</summary>
    Front = 0x8_0000_0000_0000, Rear = 0x10_0000_0000_0000,
    /// <summary>He speaks of another car: "the guy ahead is sliding around" says nothing about his own.</summary>
    Others = 0x20_0000_0000_0000,
    /// <summary>"Leave it like that": what is on the car now, new or old.</summary>
    Stay = 0x40_0000_0000_0000,
    /// <summary>"One moment."</summary>
    Wait = 0x80_0000_0000_0000,
    /// <summary>"All evening": longer than any plan.</summary>
    Long = 0x100_0000_0000_0000,
    Grip = 0x200_0000_0000_0000,
    /// <summary>Front and rear alike: "it slides on all four".</summary>
    Both = 0x400_0000_0000_0000,
    /// <summary>He explains or corrects himself: "no, I mean ...".</summary>
    Mean = 0x800_0000_0000_0000,
    /// <summary>He does not want to talk about it now: "I'll tell you later", "it doesn't matter", "I'm going out".</summary>
    Leave = 0x1000_0000_0000_0000,
    /// <summary>"Not now", "another time": not this change or that one, but none of it today.</summary>
    NotNow = 0x2000_0000_0000_0000,
    /// <summary>"I'm coming in."</summary>
    Coming = 0x4000_0000_0000_0000,
    /// <summary>"Take it off": an order, where <see cref="Back"/> alone may only speak of the one before. What is ordered off is always Back too.</summary>
    Undo = 0x8000_0000_0000_0000,
}

/// <summary>
/// What the driver has said about his car, a test or the race that is over, taken apart. Nothing in it is decided: what "before" or "back"
/// means depends on what he was asked, and only <see cref="SetupTalk"/> knows that. The form of a brain ends in one of these too.
/// GarageWords.Own.cs: his own words for the car.
/// </summary>
public sealed partial record GarageWords
{
    private static readonly (Says Said, Feeling Feeling)[] Complaints =
    [
        (Says.Understeer, Feeling.Understeer), (Says.Oversteer, Feeling.Oversteer), (Says.Snappy, Feeling.Snappy), (Says.Slow, Feeling.SlowToReact), (Says.Unstable, Feeling.UnstableBraking), (Says.LocksFront, Feeling.LocksFront),
        (Says.LocksRear, Feeling.LocksRear), (Says.Traction, Feeling.NoTraction), (Says.Bottoms, Feeling.Bottoms), (Says.Bouncy, Feeling.Bouncy), (Says.Grip, Feeling.NoGrip),
    ];

    private static readonly (Says Said, FeelingPhase Phase)[] Phases =
    [
        (Says.Braking, FeelingPhase.Braking), (Says.Entry, FeelingPhase.Entry), (Says.Middle, FeelingPhase.Middle), (Says.Exit, FeelingPhase.Exit), (Says.Kerbs, FeelingPhase.Kerbs), (Says.Straight, FeelingPhase.Straight),
    ];

    /// <summary>In his own words.</summary>
    public string Text { get; init; } = "";
    internal Says Has { get; init; }
    /// <summary>What bothers him, <see cref="Feeling.Good"/> when he has named nothing.</summary>
    internal Feeling Complaint { get; init; } = Feeling.Good;
    internal FeelingPhase Where { get; init; } = FeelingPhase.Everywhere;
    /// <summary>"In the slow corners", "in the fast stuff". Null when he has not said it, or both.</summary>
    internal CornerSpeed? Speed { get; init; }
    /// <summary>What a brain has told him to change and he wants to try, more of it or less.</summary>
    internal (string Setting, int More)? Chosen { get; init; }
    /// <summary>1 a little, 2, 3 a lot.</summary>
    internal int Strength { get; init; } = 2;
    /// <summary>He says that something is not so, or not any more: "it does not push there".</summary>
    internal bool Denies { get; init; }
    /// <summary>"It's not the front", or "the front is fine".</summary>
    internal bool DeniesSide { get; init; }
    /// <summary>NaN when he has said none. Bare: a number without a unit.</summary>
    internal float Minutes { get; init; } = float.NaN;
    internal float Bare { get; init; } = float.NaN;
    internal float Metres { get; init; } = float.NaN;
    /// <summary>"Twenty laps", 0 when he has said none.</summary>
    internal float Laps { get; init; }
    /// <summary>0 when he has named none. The other one: "second or third gear".</summary>
    internal int Gear { get; init; }
    internal int OtherGear { get; init; }
    /// <summary>Number of the turn, 0 when he has named none.</summary>
    internal int Turn { get; init; }
    /// <summary>Words that mean nothing to us.</summary>
    internal int Unknown { get; init; }
    /// <summary>He wants to know something: "how are the fronts?". Not "the front?", and not "que es el morro".</summary>
    internal bool Asks { get; init; }
    /// <summary>"Something else": to "one step more?" that is a yes to going on, and a no to the same.</summary>
    internal bool WantsOther { get; init; }

    internal bool Any(Says says) => (Has & says) != 0;

    /// <summary>"Thirty laps" alone answers how long he has, and "turn five" where. With words around it that mean nothing to us it is about something else.</summary>
    internal bool HasNumber => !float.IsNaN(Minutes) || !float.IsNaN(Bare) || !float.IsNaN(Metres) || Gear > 0 || ((Laps > 0 || Turn > 0) && Unknown == 0);

    /// <summary>He has said something about the car itself.</summary>
    internal bool HasComplaint => Complaint != Feeling.Good && !Denies;

    /// <summary>"Better on entry, worse on exit."</summary>
    internal bool IsTorn => (Has & (Says.Better | Says.Worse)) == (Says.Better | Says.Worse);

    /// <summary>
    /// How the run feels that he has just driven: better, the same or worse than the one before. "The old one was better" and "it was better
    /// before" speak of the other one. Null when he has said none of the three, more than one, or that he cannot tell.
    /// </summary>
    /// <param name="isOldOnCar">He has just driven the first setup again, and the new one before it.</param>
    internal Feeling? Compares(bool isOldOnCar)
    {
        var feels = (Has & (Says.Better | Says.Same | Says.Worse | Says.Unsure)) switch { Says.Better => Feeling.Better, Says.Same => Feeling.Same, Says.Worse => Feeling.Worse, _ => (Feeling?)null };
        // "Worse, take it off": that is about what he has just driven. Only "the old one was worse" says that the new one is better.
        if (feels is Feeling.Better or Feeling.Worse && Any(Says.Undo) && !isOldOnCar) return Feeling.Worse;
        var isAboutOld = Any(Says.Back | Says.Before);
        if (feels is null or Feeling.Same || isAboutOld == Any(Says.Keep) || isAboutOld == isOldOnCar) return feels;
        return feels == Feeling.Better ? Feeling.Worse : Feeling.Better;
    }

    /// <param name="language">The engineer's. English is tried too: many drivers mix it in.</param>
    /// <param name="own">What his own words for the car mean.</param>
    /// <returns>Null when nothing in it has to do with the garage.</returns>
    public static GarageWords? Read(string said, Language language, IReadOnlyList<OwnWord>? own = null)
    {
        var words = Read(said, Lexicon.For(language), own ?? []);
        if (language == Language.English || words is { Puzzle: "" } or { About: Of.It or Of.Car }) return words;
        // Many mix it in, but one English word in a sentence of another language proves nothing.
        return Read(said, Lexicon.For(Language.English), own ?? []) is { } english && (english.Unknown == 0 || english is { Puzzle.Length: > 0, Strange.Length: > 0, About: Of.It or Of.Car }) ? english : words;
    }

    private static GarageWords? Read(string said, Lexicon lexicon, IReadOnlyList<OwnWord> own) => ReadAll(said, lexicon, own) is { IsEmpty: false } words ? words : null;

    /// <summary>Nothing in it has to do with the garage.</summary>
    private bool IsEmpty { get; init; }

    private static GarageWords ReadAll(string said, Lexicon lexicon, IReadOnlyList<OwnWord> own)
    {
        if (Definition(said, lexicon, own) is { } defined) return defined;
        var (has, unknown, complaint, where, denies) = (Says.None, 0, Feeling.Good, FeelingPhase.Everywhere, false);
        var (ours, words) = InOurWords(Repair(said, lexicon, own), lexicon, own);
        words = words with { Text = said };
        // "It slides": at the end that he names with it. And "no" was the last thing he said: what comes now takes the place of what was before it.
        var (isOpen, sides, isTakenBack) = (false, Says.None, false);
        foreach (var clause in new Sentence(ours, lexicon).Clauses)
        {
            var (part, items) = (ReadPart(clause.Items, lexicon, ref words), clause.Items);
            var (here, found, isClear) = (part.Here, part.Found, part.Unknown == 0);
            unknown += part.Unknown;
            if (found == Feeling.Good && (here & Ends) != 0)
            {
                // "The rear is fine, it's the front." "A frente não, a traseira." But "a frente tá boa, a traseira não" is the rear.
                var isFine = (here & Says.Not) == 0 && IsFine(items, lexicon);
                if (isFine || (!words.DeniesSide && lexicon["garage.no"].Contains(items[^1].Word))) (here, words) = (here & ~Ends, words with { DeniesSide = true });
                if (isFine) continue;
            }
            // "The guy in front was slow": that front is no end of his car.
            if (IsOfOthers(items, lexicon))
            {
                has |= (here & ~Ends) | Says.Others;
                continue;
            }
            // "The rear, no, the front", "it slides, I mean the front": the last word counts. "El morro, ¿no?" takes nothing back.
            var (isNew, isSlip) = (found != Feeling.Good || (here & Ends) != 0, (here & Says.Mean) != 0 || AnyOf("car.slip", items, lexicon));
            if (isNew && (isTakenBack || isSlip))
                (has, complaint, denies, isOpen, sides) = (has & ~Ends, found == Feeling.Good && complaint is Feeling.Understeer or Feeling.Oversteer or Feeling.NoGrip ? At(complaint, here) : Feeling.Good, false, false, Says.None);
            isTakenBack = !isNew && (isSlip || ((here & Says.No) != 0 && (here & ~(Says.No | Says.Not | Says.Wait)) == 0 && isClear));
            has |= here;
            var isFirst = complaint == Feeling.Good && found != Feeling.Good;
            if (isFirst) (complaint, denies, isOpen) = (found, !part.IsTwice && (here & (Says.Not | Says.No)) != 0, part.IsLoose || found == Feeling.NoGrip);
            // "It slides, but only the front." Not "with more front wing it slides", and not "the front bites, but it slides".
            if (isFirst && (isClear || found == Feeling.NoGrip)) sides |= here;
            else if (isClear && found == Feeling.Good) sides |= part.Last;
            var phase = Array.Find(Phases, pair => (here & pair.Said) != 0) is { Said: not Says.None } named ? named.Phase : FeelingPhase.Everywhere;
            // "Fine on entry, but it pushes on exit": what stands beside the complaint counts.
            if (phase != FeelingPhase.Everywhere && (isFirst || (where == FeelingPhase.Everywhere && (here & Says.Nothing) == 0))) where = phase;
        }
        if (said.AsSpan().TrimEnd() is [.., '?']) (has, words) = (has | Says.Question, words with { Asks = (has & Says.Question) != 0 || unknown > 0 });
        // "The front and the rear slide." And what his own word stands for has a place of its own, unless he names another one.
        var whole = new Sentence(ours, lexicon, whole: true);
        if (AnyOf("garage.both", whole, lexicon)) has |= Says.Both;
        if (AnyOf("garage.else", whole, lexicon)) words = words with { WantsOther = true };
        var (isSlow, isFast) = (AnyOf("garage.slow-corners", whole, lexicon), AnyOf("garage.fast-corners", whole, lexicon));
        if (isSlow != isFast) words = words with { Speed = isSlow ? CornerSpeed.Slow : CornerSpeed.Fast };
        // "In the quick corners" asks for no quick test.
        if (isFast) has &= ~Says.Quick;
        if (isOpen) complaint = At(complaint, sides);
        if ((has & Says.Both) != 0 && complaint is Feeling.Understeer or Feeling.Oversteer) complaint = Feeling.NoGrip;
        if (words.Own is { } his && where == FeelingPhase.Everywhere && complaint != Feeling.Good) where = his.Where;
        // A complaint about braking says where by itself.
        if (where == FeelingPhase.Braking && complaint is Feeling.UnstableBraking or Feeling.LocksFront or Feeling.LocksRear) where = FeelingPhase.Everywhere;
        // "It's sleepy on exit" is the car, and so is "the car sleeps on exit" when that is the only strange word.
        var isPlaced = where != FeelingPhase.Everywhere;
        if (words.About switch { Of.It => isPlaced || (has & Ends) != 0, Of.Near => isPlaced && words.Strange.Length > 0, _ => false }) words = words with { About = Of.Car };
        if (unknown > TooManyUnknown) words = words with { Strange = "" };
        if (words.About == Of.Near) words = words with { Puzzle = "" };
        words = words with { Has = has, Unknown = unknown, Complaint = complaint, Where = where, Denies = denies, Strength = (has & Says.Much) != 0 ? 3 : (has & Says.Little) != 0 ? 1 : 2 };
        // "Let me try third in turn five."
        if (words is { Gear: 0, OtherGear: > 0, Turn: > 0 } && (has & (Says.Try | Says.Test)) != 0) words = words with { Gear = words.OtherGear };
        return words with { IsEmpty = !words.HasNumber && !words.DeniesSide && !words.WantsOther && words.Puzzle.Length == 0 && (has & ~(Says.Question | Says.Not | Says.Little | Says.Much | Says.Others)) == 0 };
    }

    /// <summary>The two ends of the car.</summary>
    private const Says Ends = Says.Front | Says.Rear;

    /// <summary>What stands in one clause.</summary>
    /// <param name="Last">The last thing in it.</param>
    /// <param name="IsTwice">"It has no grip any more" and "it doesn't turn any more" say it twice. "It doesn't push any more" says that it is over.</param>
    /// <param name="IsLoose">It slides, and that alone does not say where.</param>
    /// <param name="Unknown">Words that mean nothing to us.</param>
    private readonly record struct Part(Says Here, Says Last, Feeling Found, bool IsTwice, bool IsLoose, int Unknown);

    /// <summary>Numbers, and an end that he denies, go into the words at once.</summary>
    private static Part ReadPart(List<Item> items, Lexicon lexicon, ref GarageWords words)
    {
        var part = new Part { Found = Feeling.Good };
        // Where he says "not", and whether what comes next is still denied.
        var (deniedAt, isDenied) = (-1, false);
        for (var at = 0; at < items.Count;)
        {
            if (items[at].Number is { } number)
            {
                words = words.With(number);
                at++;
                continue;
            }
            var (says, length) = Longest(items, at, lexicon);
            if ((says & Says.Undo) != 0) says |= Says.Back;
            if (lexicon.Numbers.Ordinals.TryGetValue(items[at].Word, out var ordinal) && ordinal < 9) words = words with { OtherGear = ordinal };
            else if (length == 0 && !lexicon["garage.filler"].Contains(items[at].Word)) part = part with { Unknown = part.Unknown + 1 };
            var last = isDenied ? Denied(says) : says;
            part = part with { Here = part.Here | last, Last = last };
            // "Not the front, the rear": only the first of them is meant. "Not the front or the rear" is both.
            if (isDenied && (says & Ends) != 0) (isDenied, words) = (false, words with { DeniesSide = true });
            else if (words.DeniesSide && lexicon["car.or"].Contains(items[at].Word)) isDenied = true;
            if (ComplaintIn(says) is var complains && complains != Feeling.Good)
            {
                if (part.Found == Feeling.Good)
                    part = part with { Found = complains, IsTwice = deniedAt <= 0 && items[at..(at + length)].Exists(item => lexicon["garage.not"].Contains(item.Word)), IsLoose = complains == Feeling.Oversteer && lexicon["car.loose"].Contains(items[at].Word) };
            }
            else if (lexicon["garage.denies"].Contains(items[at].Word)) (isDenied, deniedAt) = (true, at);
            at += Math.Max(1, length);
        }
        return part;
    }

    /// <summary>What it means behind a "not": "it does not feel better", "I do not want to keep it", "it is not mine".</summary>
    private static Says Denied(Says says) => says switch
    {
        _ when (says & (Says.Better | Says.Worse)) != 0 => Says.Same,
        _ when (says & (Says.Keep | Says.Repeat | Says.Back | Says.Stay | Says.Yes | Says.Test | Says.Compare | Says.Stop | Says.Next | Says.Try)) != 0 => Says.No,
        // It decides what may leave this PC.
        _ when (says & (Says.Own | Says.Bought | Says.Default)) != 0 => Says.Unsure,
        _ => says & ~(Says.Same | Says.Done | Says.Enough | Says.Nothing | Says.Front | Says.Rear),
    };

    private GarageWords With(FoundNumber number)
    {
        if (number.Can(FactKind.Minutes) && float.IsNaN(Minutes)) return this with { Minutes = ValueOf(number, FactKind.Minutes) };
        if (number.Can(FactKind.Metres)) return this with { Metres = ValueOf(number, FactKind.Metres) };
        if (number.Can(FactKind.Corner)) return this with { Turn = (int)ValueOf(number, FactKind.Corner) };
        if (number.Can(FactKind.Gear)) return this with { Gear = (int)ValueOf(number, FactKind.Gear) };
        if (number.Can(FactKind.Laps)) return this with { Laps = ValueOf(number, FactKind.Laps) };
        return !number.Vague && float.IsNaN(Bare) && number.Meanings.FirstOrDefault(meaning => meaning.Kind is null) is { Value: > 0 } bare ? this with { Bare = (float)bare.Value } : this;
    }

    private static float ValueOf(FoundNumber number, FactKind kind) => (float)number.Meanings.First(meaning => meaning.Kind == kind).Value;

    /// <summary>All lists whose longest pattern starts here, and how many words it takes.</summary>
    private static (Says Says, int Length) Longest(List<Item> items, int at, Lexicon lexicon)
    {
        var (says, longest) = (Says.None, 0);
        foreach (var (name, list) in Lists)
            foreach (var pattern in lexicon.Patterns(list))
            {
                var length = pattern.Match(items, at, []) - at;
                if (length <= 0 || length < longest) continue;
                says = length > longest ? name : says | name;
                longest = length;
            }
        return (says, longest);
    }

    private static readonly (Says Name, string List)[] Lists = [.. Enum.GetValues<Says>().Where(name => name != Says.None).Select(name => (name, "garage." + name switch { Says.LocksFront => "locks-front", Says.LocksRear => "locks-rear", _ => name.ToString().ToLowerInvariant() }))];

    /// <summary>What recognisers get wrong: a word one or two letters away from one of ours.</summary>
    private static string Repair(string said, Lexicon lexicon, IReadOnlyList<OwnWord> own)
    {
        var text = said;
        foreach (var token in Enumerable.Reverse(Token.Split(said, lexicon)))
        {
            if (token.Kind != TokenKind.Word || token.Text.Length < 7 || token.End - token.Start != token.Text.Length || lexicon.Knows(token.Text)) continue;
            // Names, "salvando" beside "saltando", and what he calls it himself.
            if ((token.Start > 0 && char.IsUpper(said[token.Start])) || lexicon["car.plain"].Contains(token.Text) || own.Any(one => Token.Fold(one.Word).Contains(token.Text, StringComparison.Ordinal))) continue;
            // A slip begins alike: "understear", "andersteer". "Shopping" is no "hopping".
            var near = lexicon.GarageWords.Where(known => BeginAlike(known[0], token.Text[0])).Select(known => (Word: known, Distance: Fuzzy.Distance(known, token.Text))).DefaultIfEmpty((Word: "", Distance: int.MaxValue)).MinBy(match => match.Distance);
            if (near.Distance <= (token.Text.Length > 9 ? 2 : 1)) text = string.Concat(text.AsSpan(0, token.Start), near.Word, text.AsSpan(token.End));
        }
        return text;

        static bool BeginAlike(char one, char other) => one == other || ("aeiou".Contains(one) && "aeiou".Contains(other));
    }
}
