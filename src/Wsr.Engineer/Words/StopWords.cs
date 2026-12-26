using System.Buffers;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>How much fuel he wants.</summary>
public enum StopFuel : byte
{
    Unsaid, Nothing,
    /// <summary><see cref="StopWish.Amount"/> of <see cref="StopWish.Unit"/>.</summary>
    Amount,
    ToTheEnd, FullTank,
    /// <summary>"Fuel and tyres": how much he has not said.</summary>
    Some,
}

/// <summary>Own = he has named no unit: then it is the one he reads on his screen.</summary>
public enum StopUnit : byte { Own, Litres, Gallons, Laps, Percent }

/// <summary>
/// What the driver wants at his next stop, as he has said it. What he does not name stays as it is. Whether it can be so, and what "five
/// more" comes to, only <see cref="Talk.StopOrder"/> knows. The form of a brain ends in one of these too.
/// </summary>
public sealed record StopWish
{
    public StopFuel Fuel { get; init; }
    public float Amount { get; init; } = float.NaN;
    public StopUnit Unit { get; init; }
    /// <summary>1 = so much more than before, -1 = so much less, 0 = the amount itself.</summary>
    public int Change { get; init; }
    /// <summary>Null = not named, none = they stay on.</summary>
    public PitService? Tyres { get; init; }
    /// <summary>"Not the rears."</summary>
    public PitService Keeps { get; init; }
    /// <summary>"Two tyres": which ones he has not said.</summary>
    public bool IsTwo { get; init; }
    /// <summary>As in <see cref="TyreMark"/>, '\0' = not named.</summary>
    public char Kind { get; init; }
    public bool? Windscreen { get; init; }
    public bool? FastRepair { get; init; }
    /// <summary>"Cancel the stop."</summary>
    public bool Nothing { get; init; }
    /// <summary>His yes or no, null = he has said neither.</summary>
    public bool? Agrees { get; init; }
    /// <summary>"Right." One side for whoever was asked which, and else a yes that is not clear.</summary>
    public bool MayBeYes { get; init; }

    /// <summary>It names something for the stop. "Thirty" and "the left ones" do so only for whoever speaks of the stop already.</summary>
    public bool Names => Fuel != StopFuel.Unsaid || Tyres is not null || Keeps != 0 || IsTwo || Kind != '\0' || Windscreen is not null || FastRepair is not null || Nothing;

    /// <summary>It is an order all by itself.</summary>
    public bool IsOrder { get; init; }
}

/// <summary>
/// Understands what a driver orders for his next stop: the lists "pit." of Words/Data. Every word must make sense, as in <see cref="Hearing"/>: he hears
/// it read back and has to say yes, but a question of his must never be answered with an order.
/// </summary>
internal static class StopWords
{
    /// <summary>What the words are about. The lists are called "pit." and the name. What stands in "pit.filler" says nothing here.</summary>
    [Flags]
    private enum Word : long
    {
        Filler = 0, Fuel = 1,
        /// <summary>"Add", "refuel": a number behind it is fuel. Refuel says it all alone.</summary>
        Fill = 2, Refuel = 4, End = 8, Full = 0x10,
        Tyres = 0x20, New = 0x40, Left = 0x80, Right = 0x100, Front = 0x200, Rear = 0x400, Wet = 0x800, Dry = 0x1000, Soft = 0x2000, Medium = 0x4000, Hard = 0x8000,
        Screen = 0x1_0000, Repair = 0x2_0000,
        /// <summary>"No" may answer him or deny what comes next, "without" can only deny.</summary>
        No = 0x4_0000, Without = 0x8_0000, Keep = 0x10_0000, Or = 0x20_0000,
        Only = 0x40_0000, More = 0x80_0000, Less = 0x100_0000,
        /// <summary>"Cancel the stop", and the bare "nothing" that can be the answer to many questions.</summary>
        Nothing = 0x200_0000, Naught = 0x400_0000,
        /// <summary>"Change", "use": what comes behind it is wanted and not asked about. "Could you ...?" is no question, and "could we ...?" may be one.</summary>
        Do = 0x800_0000, Ask = 0x1000_0000, Maybe = 0x1_0000_0000,
        Yes = 0x2000_0000, Leave = 0x4000_0000,
        /// <summary>"Do I have ...": he wants to know something, or speaks of a car.</summary>
        Other = 0x8000_0000,
        /// <summary>"All": of the tyres, when he says so or was asked. "Do all that" is no order.</summary>
        All = 0x2_0000_0000,
        /// <summary>"But", "and", "wait": he was not through yet, or has thought better of it. Behind a yes that is no yes.</summary>
        Open = 0x4_0000_0000,
        /// <summary>"The tyres off."</summary>
        Off = 0x8_0000_0000,
        /// <summary>"Change the right front, it's gone": why he wants it. Without a comma he only tells that it is gone.</summary>
        Why = 0x10_0000_0000,
    }

    private const Word Sides = Word.Left | Word.Right | Word.Front | Word.Rear, Kinds = Word.Wet | Word.Dry | Word.Soft | Word.Medium | Word.Hard, OfTyres = Word.Tyres | Word.New | Word.All | Sides | Kinds, AboutFuel = Word.Fuel | Word.Fill | Word.Refuel,
        Things = OfTyres | Word.Fuel | Word.Refuel | Word.Full | Word.End | Word.Screen | Word.Repair;

    private static readonly (Word Word, string List)[] Lists = [.. Enum.GetValues<Word>().Select(word => (word, "pit." + word.ToString().ToLowerInvariant()))];

    private static readonly (Word Word, PitService Wheels)[] Wheels =
        [(Word.Left, PitService.LeftFront | PitService.LeftRear), (Word.Right, PitService.RightFront | PitService.RightRear), (Word.Front, PitService.LeftFront | PitService.RightFront), (Word.Rear, PitService.LeftRear | PitService.RightRear)];

    /// <summary>What stands behind one of these is a thing of its own.</summary>
    private static readonly SearchValues<char> Cuts = SearchValues.Create(",.;:!?");

    /// <param name="Number">Null for words.</param>
    /// <param name="IsCut">There is a comma or a full stop before it.</param>
    /// <param name="IsNext">Not even a small word stands between it and the one before.</param>
    /// <param name="IsOpen">One of <see cref="Word.Open"/> stands behind it.</param>
    private readonly record struct Part(Word Word, FoundNumber? Number, bool IsCut, bool IsNext, bool IsOpen = false)
    {
        public bool Is(Word words) => (Word & words) != 0;
    }

    /// <param name="language">The engineer's. English is tried too: many drivers mix it in.</param>
    /// <returns>Null when it says nothing about a stop, or something that we do not understand to the last word.</returns>
    public static StopWish? Read(string said, Language language) =>
        Read(said, Lexicon.For(language)) ?? (language != Language.English ? Read(said, Lexicon.For(Language.English)) : null);

    private static StopWish? Read(string said, Lexicon lexicon) => PartsOf(said, lexicon) is { } parts ? new Reader(parts).Read(isQuestion: said.AsSpan().TrimEnd() is [.., '?']) : null;

    /// <summary>Goes through one sentence from left to right.</summary>
    private sealed class Reader(List<Part> parts)
    {
        private StopWish _wish = new();
        private readonly List<(int At, PitService Wheels)> _wheels = [];
        /// <summary>All words of the sentence together.</summary>
        private Word _all;
        /// <summary>What comes next is denied, and the last thing was; or it stays as it is: "keep the tyres".</summary>
        private bool _isDenied, _wasDenied, _isKept;
        /// <summary>It can mean nothing but an order.</summary>
        private bool _isStrong;
        /// <summary>He speaks of tyres: true = new ones, false = the old ones stay on.</summary>
        private bool? _tyres;
        private bool _keepsFuel;
        /// <summary>The thing he has named last, -1 = none.</summary>
        private int _last = -1;

        private Part At(int i) => (uint)i < (uint)parts.Count ? parts[i] : default;

        public StopWish? Read(bool isQuestion)
        {
            SortOutRight();
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part.IsCut) (_isDenied, _isKept) = (false, false);
                _all |= part.Word;
                if (part.Number is { } number)
                {
                    if (!TakeNumber(number, i)) return null;
                }
                // "No tyres" denies them. "No, tyres", "no thirty" and "no the left ones" put us right.
                else if (part.Is(Word.No)) (_isDenied, _wish) = At(i + 1) is { IsCut: false, IsNext: true, Number: null } next && next.Is(Things | Word.Do | Word.Fill) ? (true, _wish) : (false, _wish with { Agrees = false });
                // "Forget the repairs" denies them, and "forget it" is a no.
                else if (part.Is(Word.Without | Word.Or) && !(part.Is(Word.Leave) && (i == parts.Count - 1 || parts[i + 1].IsCut))) _isDenied = part.Is(Word.Without) || _wasDenied;
                else if (part.Is(Word.Off))
                {
                    // "Take the wets off": and what goes on?
                    if (_last < 0 || parts[_last].Is(Kinds)) return null;
                    _isDenied = true;
                    TakeWord(parts[_last], _last);
                }
                else TakeWord(part, i);
            }
            // "Twenty or thirty litres?"
            if (Has(Word.Other) || (Has(Word.Or) && parts.Count(part => part.Number is not null) > 1)) return null;
            var wish = Finish(isQuestion);
            if (wish?.Agrees == true && IsUnfinished) wish = wish.Names ? wish with { Agrees = null } : null;
            return wish is not null && parts is [var only] && only.Is(Word.Right) && only.Is(Word.Yes) ? wish with { MayBeYes = true } : wish;
        }

        /// <summary>"Yes, but", "yes, wait", "yes, change": the button went up too early, or he has thought better of it. That is no yes to anything.</summary>
        private bool IsUnfinished => parts[^1] is var last && (last.IsOpen || (!last.Is(Word.Yes) && (!_wish.Names || (!last.Is(Things) && last.Is(Word.Do | Word.Fill | Word.Without | Word.Or | Word.Keep | Word.Ask | Word.Maybe)))));

        /// <summary>
        /// "Right" is a side beside "front", "tyres" or "only". "Right, twenty litres" has nothing to do with any side, "yes, right" is a yes, and "right" all
        /// alone can be both.
        /// </summary>
        private void SortOutRight()
        {
            const Word beside = (OfTyres & ~Word.All) | Word.Only | Word.Do | Word.Keep | Word.No | Word.Without;
            for (var i = parts.Count - 1; i >= 0 && parts.Count > 1; i--)
            {
                if (!parts[i].Is(Word.Right) || !parts[i].Is(Word.Yes)) continue;
                var isPutRight = At(i - 1).Is(Word.No) && i == parts.Count - 1;
                if (isPutRight || (!parts[i].IsCut && At(i - 1).Is(beside)) || (!At(i + 1).IsCut && At(i + 1).Is(beside))) parts[i] = parts[i] with { Word = Word.Right };
                else parts.RemoveAt(i);
            }
        }

        /// <summary>An amount of fuel, or how many tyres.</summary>
        /// <returns>False for a number of something else.</returns>
        private bool TakeNumber(FoundNumber number, int i)
        {
            if (AmountOf(number) is not var (amount, unit)) return false;
            var isBare = unit == StopUnit.Own;
            // In Portuguese "cem" and "sem" sound the same, and nobody has a hundred tyres.
            if (isBare && amount == 100 && At(i + 1) is { IsCut: false } next && next.Is(Things)) return _isDenied = true;
            // "The left ones": there that is a number.
            if (isBare && amount == 1) return true;
            // "Three tyres": which?
            if (isBare && amount == 3 && At(i + 1).Is(OfTyres)) return false;
            var isBeside = ((At(i + 1).Word | At(i - 1).Word) & OfTyres) != 0;
            var isLess = At(i - 1).Is(Word.Less) || At(i + 1) is { Word: Word.Less, IsCut: false };
            if (isBare && amount is 2 or 4 && (isBeside || !parts.Exists(part => part.Is(AboutFuel))))
            {
                // "Four tyres or two?", "four to five". And a lone "two" is a misheard "sim" more often than it is an order.
                if (!isBeside && (parts.Count == 1 ? amount == 2 : parts.Count(part => part.Number is not null) > 1)) return false;
                (_tyres, _all, _wish) = (true, _all | Word.New, _wish with { IsTwo = amount == 2 });
            }
            // "Thirty, not twenty." But "take out five litres" is five less.
            else if (!_isDenied || isLess)
            {
                var isMore = number.More || At(i - 1).Word == Word.More || At(i + 1) is { Word: Word.More, IsCut: false };
                _wish = _wish with { Fuel = amount > 0 ? StopFuel.Amount : StopFuel.Nothing, Amount = (float)amount, Unit = unit, Change = isMore ? 1 : isLess ? -1 : 0 };
                _isStrong |= unit is StopUnit.Litres or StopUnit.Gallons;
            }
            _isDenied = false;
            return true;
        }

        private void TakeWord(Part part, int i)
        {
            _isKept |= part.Is(Word.Keep);
            // "Not sure", "not quite right".
            if (part.Is(Word.Leave) || (part.Is(Word.Yes) && _isDenied)) _wish = _wish with { Agrees = false };
            else if (part.Is(Word.Yes)) _wish = _wish with { Agrees = _wish.Agrees ?? true };
            if (part.Is(Word.Nothing | Word.Naught)) (_wish, _isStrong) = (_wish with { Nothing = true }, _isStrong || part.Is(Word.Nothing));
            if (!part.Is(Things)) return;
            _last = i;
            _isStrong |= _wasDenied = _isDenied;
            var stays = _isDenied || _isKept;
            if (part.Is(Word.Fuel | Word.Refuel) && _isDenied) _wish = _wish with { Fuel = StopFuel.Nothing };
            else if (part.Is(Word.Fuel) && _isKept) _keepsFuel = true;
            else if (part.Is(Word.Refuel) && _wish.Fuel == StopFuel.Unsaid) _wish = _wish with { Fuel = StopFuel.Some };
            if (part.Is(Word.Full | Word.End) && !_isDenied && _wish.Fuel != StopFuel.Amount) (_wish, _isStrong) = (_wish with { Fuel = part.Is(Word.Full) ? StopFuel.FullTank : StopFuel.ToTheEnd }, _isStrong || part.Is(Word.Full));
            if (part.Is(Word.Screen)) (_wish, _isStrong) = (_wish with { Windscreen = !_isDenied }, true);
            if (part.Is(Word.Repair)) (_wish, _isStrong) = (_wish with { FastRepair = !stays }, _isStrong || _isKept);
            if (part.Is(OfTyres)) TakeTyres(part, At(i + 1), i, stays);
            // "No new tyres" and "not the left front ones": the words belong together.
            if (!part.Is(OfTyres) || !At(i + 1).Is(OfTyres) || At(i + 1).IsCut) (_isDenied, _isKept) = (false, false);
        }

        private void TakeTyres(Part part, Part next, int i, bool stays)
        {
            if (part.Is(Sides))
            {
                var side = Array.Find(Wheels, side => part.Is(side.Word)).Wheels;
                // "Left front" is one wheel, "the left and the front" are three.
                if (_wheels is [.., var before] && before.At == i - 1 && part is { IsNext: true, IsCut: false } && (before.Wheels & side) is not PitService.None and var both && both != before.Wheels) _wheels[^1] = (i, both);
                else _wheels.Add((i, side));
                if (stays) _wish = _wish with { Keeps = _wish.Keeps | _wheels[^1].Wheels };
            }
            // "Slicks, not wets": that says which ones it shall not be, and no more.
            if (part.Is(Kinds) && _isDenied) return;
            if (part.Is(Kinds) && !stays) _wish = _wish with { Kind = part.Is(Word.Wet) ? 'W' : part.Is(Word.Dry) ? 'D' : part.Is(Word.Soft) ? 'S' : part.Is(Word.Medium) ? 'M' : 'H' };
            // "Keep the tyres", "no new tyres". But "not the rears" says nothing about the others, and a new windscreen is no tyre. "No tyres. Actually, new ones": his last word counts.
            if (part.Is(Word.Tyres | Kinds)) (_tyres, _isStrong) = (!stays ? true : _wish.Keeps == 0 ? false : _tyres, _isStrong || stays);
            else if (part.Is(Word.New | Word.All) && !stays && !(next is { IsNext: true, IsCut: false } && next.Is(Word.Screen | Word.Repair | Word.Fuel))) _tyres = part.Is(Word.New) ? true : _tyres ?? true;
        }

        private StopWish? Finish(bool isQuestion)
        {
            var wheels = _wheels.Aggregate(PitService.None, (all, one) => all | one.Wheels) & ~_wish.Keeps;
            var isNamed = wheels != 0 || _tyres == true;
            if (wheels != 0) _wish = _wish with { Tyres = wheels, IsTwo = false };
            else if (_tyres is { } wanted) _wish = _wish with { Tyres = !wanted ? PitService.None : _wish.IsTwo ? null : PitService.AllTyres };
            var isBeside = isNamed || _wish is not { Tyres: null, Keeps: 0, Windscreen: null, FastRepair: null, Nothing: false };
            // "Add fuel", and the word beside something else or in "just fuel": what is needed.
            if (Has(Word.Fuel) && _wish.Fuel == StopFuel.Unsaid && (isBeside || Has(Word.Only | Word.Fill)) && !_keepsFuel) _wish = _wish with { Fuel = StopFuel.Some };
            // "Fuel only", "just tyres", "only the windscreen": everything else goes. "Only the left ones" speaks of tyres and nothing else.
            if (Has(Word.Only) && _wish.Change == 0)
            {
                if (_wish.Fuel is not (StopFuel.Unsaid or StopFuel.Nothing) && !isNamed && _wish.Tyres is null) _wish = _wish with { Tyres = PitService.None };
                else if (isNamed && wheels == 0 && _wish.Fuel == StopFuel.Unsaid) _wish = _wish with { Fuel = StopFuel.Nothing };
                else if ((_wish.Windscreen == true || _wish.FastRepair == true) && _wish.Fuel == StopFuel.Unsaid && !isNamed) _wish = _wish with { Fuel = StopFuel.Nothing, Tyres = PitService.None };
            }
            if (!_wish.Names) return _wish.Agrees is null ? null : _wish;
            var isWanted = Has(Word.Do | Word.Only | Word.Ask);
            _isStrong |= (_wish.Keeps != 0 && Has(Word.Tyres)) || _wish.Fuel switch { StopFuel.Amount => Has(AboutFuel) || isBeside || (isWanted && _wish.Unit == StopUnit.Percent), StopFuel.ToTheEnd => Has(AboutFuel) || isWanted || isBeside, StopFuel.Nothing => Has(AboutFuel), StopFuel.Some => true, _ => false }
                || (isNamed && ((isWanted && Has(OfTyres & ~Word.All)) || Has(AboutFuel | Kinds) || (Has(Word.New) && Has(Word.Tyres | Word.All | Word.Do | Word.Only)) || (wheels != 0 && Has(Word.Tyres)))) || (_wish.FastRepair == true && (isWanted || Has(Word.Fill) || _wish.Fuel != StopFuel.Unsaid || _wish is not { Tyres: null, Windscreen: null }));
            // "New tyres?", "fuel to the end?", "slicks?": he may just want to know it. With an amount, a "no" or a "could you" it is an order all the same.
            var isPlain = _wish.Fuel is StopFuel.Amount or StopFuel.Nothing || _wish.Nothing
                || ((!Has(Word.Maybe) || Has(Word.Only)) && _wish.Kind == '\0' && (Has(Word.Ask) || _wish is { Tyres: PitService.None } or { Windscreen: false } or { FastRepair: false }));
            return _wish with { IsOrder = _isStrong && (isPlain || !isQuestion) };
        }

        private bool Has(Word words) => (_all & words) != 0;
    }

    /// <summary>What he has said, without the words that say nothing here. Null when one of them means nothing to us.</summary>
    private static List<Part>? PartsOf(string said, Lexicon lexicon)
    {
        var items = new Sentence(said, lexicon, whole: true).Clauses.SelectMany(clause => clause.Items).ToList();
        var (parts, isCut, isNext) = (new List<Part>(), false, true);
        for (var at = 0; at < items.Count;)
        {
            isCut |= IsCutBefore(at);
            // "Oh, no tyres": that is no zero.
            var isOh = items[at] is { End: var end, Start: var start } && end - start <= 2 && char.IsLetter(said[start]);
            if (items[at].Number is { } number && !(isOh && number is { Bare: true, Meanings: [{ Value: 0 }, ..] }))
            {
                parts.Add(new Part(Word.Filler, number, isCut, isNext));
                (at, isCut, isNext) = (at + 1, false, true);
                continue;
            }
            var (word, longest) = (Word.Filler, items[at].Number is null ? 0 : 1);
            foreach (var (name, list) in Lists)
                foreach (var pattern in lexicon.Patterns(list))
                {
                    var length = pattern.Match(items, at, []) - at;
                    // "Não, pode trocar": no phrase goes on behind a comma.
                    if (length <= 0 || length < longest || (length > 1 && Enumerable.Range(at + 1, length - 1).Any(IsCutBefore))) continue;
                    word = length > longest ? name : word | name;
                    longest = length;
                }
            if (longest == 0 || (word == Word.Why && !isCut)) return null;
            var isSmall = word is Word.Filler or Word.Open or Word.Why;
            if (!isSmall) parts.Add(new Part(word, null, isCut, isNext));
            else if (word == Word.Open && parts.Count > 0) parts[^1] = parts[^1] with { IsOpen = true };
            (at, isCut, isNext) = (at + longest, isSmall && isCut, !isSmall);
        }
        return parts;

        bool IsCutBefore(int at) => at > 0 && said.AsSpan(items[at - 1].End, Math.Max(0, items[at].Start - items[at - 1].End)).ContainsAny(Cuts);
    }

    /// <summary>"Twenty litres", "ten laps", "half a tank", "twenty". Null for a number of something else.</summary>
    private static (double Amount, StopUnit Unit)? AmountOf(FoundNumber number)
    {
        // "One twenty" is 1.2, 1:20 and 120: of fuel it is the whole one.
        NumberMeaning? As(FactKind? kind) => number.Meanings.Where(meaning => meaning.Kind == kind).OrderByDescending(meaning => meaning.Step >= 1).Select(meaning => (NumberMeaning?)meaning).FirstOrDefault();
        // "Ten gallons and four": the unit is lent to it.
        if (number.To - number.From == 1) return (number.Meanings.MaxBy(meaning => meaning.Step >= 1) is var said ? said.Value : 0, StopUnit.Own);
        return As(FactKind.Litres) is { } fuel ? (fuel.Value, fuel.Measure == Measure.Imperial ? StopUnit.Gallons : StopUnit.Litres)
            : As(FactKind.Laps) is { } laps ? (laps.Value, StopUnit.Laps) : As(FactKind.Percent) is { } share ? (share.Value, StopUnit.Percent) : As(null) is { } bare ? (bare.Value, StopUnit.Own) : null;
    }
}
