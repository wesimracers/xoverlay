using System.Numerics;
using System.Text;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

public enum ProblemKind : byte
{
    /// <summary>A {path} that does not exist or cannot be said.</summary>
    Slot,
    /// <summary>A number no fact supports, or that belongs to something else than the sentence says.</summary>
    Number,
    /// <summary>A direction, an order or a condition the facts do not show, or show the other way round.</summary>
    Claim,
    /// <summary>A driver or car that was not given.</summary>
    Name,
    TooSure, Pressure, Crash,
    /// <summary>Who is beside the driver, and orders for the next second: from the pits nobody sees that.</summary>
    Spotter,
    Blame,
    /// <summary>He says that he has done or will do something only the driver or the app can do.</summary>
    Pretends,
}

/// <param name="Words">The part of the sentence that is wrong.</param>
/// <param name="Reason">Plain English: for the AI that has to repair it, and for the log.</param>
public sealed record Problem(ProblemKind Kind, string Words, string Reason)
{
    public override string ToString() => $"\"{Words}\": {Reason}";
}

/// <param name="Text">Ready for the voice, words only. Empty when something is wrong that could not be put right.</param>
/// <param name="Facts">What the sentence rests on, for "Prove it".</param>
/// <param name="Problems">What was wrong with it, also when it has been put right.</param>
public sealed record Checked(string Text, IReadOnlyList<Fact> Facts, IReadOnlyList<Problem> Problems)
{
    public bool Ok => Problems.Count == 0;

    /// <summary>For the log, and for the one chance the AI gets to say it better.</summary>
    public string Complaint => string.Join(" ", Problems);
}

/// <summary>
/// Reads a sentence as the driver will. An AI may say everything that the facts do not prove wrong, see SentenceCheck.Brain. Of our own phrases the tests want
/// more: every number must belong to a fact with the same subject, kind and rounding, every direction and order must be what the facts say. One object per
/// answer, its sentences in order: "Six point one." is about the car behind when the driver asked about it or the sentence before was.
/// </summary>
public sealed partial class SentenceCheck
{
    /// <summary>What a clause is about: by its own words, and with what the clauses before it were about.</summary>
    /// <param name="Named">It names a car, or the gap itself: it is about now, whatever was asked.</param>
    /// <param name="Names">The cars it calls by name, number or class.</param>
    /// <param name="Me">It speaks of the driver.</param>
    /// <param name="If">It claims nothing: "if he gets close".</param>
    /// <param name="Not">It says that something is not so.</param>
    /// <param name="WrongEdge">The edges of the window a lap after "until" cannot be.</param>
    /// <param name="FuelSaid">The laps in the tank have been said: in "good for twelve laps, and fifteen left" the second number is of the race.</param>
    /// <param name="PerLap">The words next to a number make it a rate: "three tenths faster".</param>
    /// <param name="Answers">It is the first thing said after a question: a bare number is about what was asked.</param>
    private readonly record struct View(Subject Own, Subject About, Subject OwnCars, bool Named, Subject Names, bool Me, bool If, bool Not, bool PerLap,
        Subject WrongEdge = Subject.None, bool FuelSaid = false, bool Answers = false)
    {
        public Subject Cars => About & Meaning.Who;
    }

    /// <summary>Words between two numbers that belong together.</summary>
    private const int MostBetween = 5;

    private readonly record struct Use(FactEntry Entry, int Start, int End, Limit Limit)
    {
        public Filled Filled => new(Start, End, Entry);
    }

    private readonly Language _language;
    private readonly Speaker _speaker;
    private readonly Lexicon _lexicon;
    private readonly Pattern[] _otherCar;
    private readonly FactIndex _all;
    private readonly FactSheet _sheet;
    /// <summary>What this sentence is held against: the facts, and of a list of cars those it names.</summary>
    private FactIndex _facts;
    private readonly List<FoundNumber> _asked = [];
    private readonly double _lapSeconds;
    private readonly bool _isOurs, _hasChange;
    private Subject _before;
    /// <summary>The rows of the class that were spoken of last, by the driver too: "he" is one of them.</summary>
    private HashSet<string> _spokenOf = [];
    /// <summary>The first sentence still answers the question, the next ones may start something new.</summary>
    private bool _answers = true;
    /// <summary>The last one spoken of was described and not named: "the second car behind you".</summary>
    private bool _isOther;
    /// <summary>"Who is quicker, he or I?": then "You." claims something.</summary>
    private readonly bool _askedWhoIsFaster;
    /// <summary>"What is the gap?": then "it is two seconds" is one.</summary>
    private readonly bool _asksGap;
    /// <summary>"Is he getting away?": then "eight seconds" are the gap too, and "in three" are laps.</summary>
    private readonly bool _asksTrend;
    /// <summary>"Explain the undercut to me": the answer is about nobody in this race.</summary>
    private readonly bool _isLesson;
    /// <summary>"If I stop now, where do I come out?", "what's my real place?": then "P14" is the place of then, and not wrong because he is P11 now.</summary>
    private readonly bool _asksWhatIf;
    /// <summary>"And if I stop now?": only of a stop on this lap somebody has worked out where it leads.</summary>
    private readonly bool _asksAboutNow;
    /// <summary>"Five more laps like that, and then?": the whole answer is about later.</summary>
    private readonly bool _asksLater;
    /// <summary>"What's the limit in the pits?": then "sixty" is a speed there.</summary>
    private readonly bool _asksPitSpeed;
    /// <summary>"How many laps of fuel do I have?": then "six" are laps of that.</summary>
    private readonly bool _asksLaps;
    /// <summary>He asked for a gear: "third" is one then, and no place.</summary>
    private readonly bool _asksGear;
    /// <summary>He asked what he may do: "no, then you are out" is no news then.</summary>
    private readonly bool _asksMay;
    /// <summary>Who the question was about: "Rossi?" is, and "am I catching him?" is about the driver.</summary>
    private readonly Actor _askedActor;
    /// <summary>The one car the question names.</summary>
    private readonly Subject _askedCar;
    private readonly string? _askedRow;
    /// <summary>What the question speaks of.</summary>
    private readonly Subject _question;

    /// <param name="question">What the driver asked: it says what a short answer is about.</param>
    /// <param name="isOurs">One of our own phrases: everything in it must be shown by a fact.</param>
    public SentenceCheck(Language language, FactSheet sheet, string question = "", bool isOurs = false)
    {
        (_language, _isOurs) = (language, isOurs);
        _speaker = Speaker.For(language);
        _lexicon = Lexicon.For(language);
        _otherCar = _lexicon.Patterns("him");
        _sheet = sheet;
        _all = _facts = new FactIndex(sheet, _lexicon, isOurs ? null : new HashSet<string>());
        if (!isOurs) _facts = IndexFor(question);
        _hasChange = _facts.HasChange;
        _lapSeconds = sheet.Facts.FirstOrDefault(fact => fact.Kind == FactKind.LapTime && fact.Path.StartsWith("me.", StringComparison.Ordinal)).Value;
        foreach (var clause in new Sentence(question, _lexicon, _facts).Clauses)
        {
            _before |= Look(clause, _before, answers: true).About;
            _askedWhoIsFaster |= Find(clause.Items, "hear.who") is not null && ClaimsOf(clause.Items).Exists(claim => claim.Meaning == Claim.FasterNow);
            _isLesson |= !isOurs && Find(clause.Items, "explains") is not null && Find(clause.Items, "the-target") is null && Find(clause.Items, "penalty") is null;
            _asksGap |= clause.Items.Exists(item => _lexicon["gaps"].Contains(item.Word));
            _asksTrend |= ClaimsOf(clause.Items).Exists(claim => claim.Meaning is Claim.Closing or Claim.Growing);
            _question |= SubjectsOf(clause.Items);
            // "Am I going to run out?" asks about the fuel without a word for it.
            if (!isOurs && ClaimsOf(clause.Items).Exists(claim => claim.Meaning == Claim.ShortNow) && (_question & (Subject.Fuel | Subject.Energy)) == 0) (_question, _before) = (_question | Subject.Fuel, _before | Subject.Fuel);
            _isOther |= !isOurs && SomebodyElse(clause, false).IsOther;
            _asksWhatIf |= (IsCondition(clause.Items) && Find(clause.Items, "asks.when") is null) || _question.HasFlag(Subject.AfterStop);
            _asksLater |= Find(clause.Items, "asks.later") is not null;
            _asksPitSpeed |= Find(clause.Items, "asks.pit-speed") is not null;
            _asksLaps |= Find(clause.Items, "asks.laps") is not null;
            _asksMay |= Find(clause.Items, "asks.may") is not null;
            if (_askedActor == Actor.Nobody) _askedActor = FirstActor(clause.Items);
            _askedCar |= CarsIn(clause.Items);
            _asksGear |= clause.Items.Exists(item => _lexicon["label.gear"].Contains(item.Word));
            _asksAboutNow |= _asksWhatIf && Find(clause.Items, "asks.now") is not null;
            foreach (var item in clause.Items) if (item.Number is { } number) _asked.Add(number);
        }
        if (!isOurs) Remember(_before);
        if (_isOther || !IsOneCar(_askedCar)) _askedCar = Subject.None;
        // Every index gives the cars of the list other names.
        if (_facts.RowsOf(_askedCar) is { Count: > 0 } rows) (_askedRow, _askedCar) = (rows.First(), Subject.None);
    }

    /// <summary>The facts for one sentence: of the list of the class only those it names, and those who were spoken of before.</summary>
    private FactIndex IndexFor(string sentence)
    {
        var rows = FactIndex.RowsNamed(_sheet, sentence, _lexicon);
        rows.UnionWith(_spokenOf);
        return rows.Count > 0 ? new FactIndex(_sheet, _lexicon, rows) : _all;
    }

    /// <summary>What the next sentence follows. A car from the list is kept by its row, because every index gives it another name.</summary>
    private void Remember(Subject about)
    {
        _spokenOf = _facts.RowsOf(about);
        _before = about & ~_facts.CarsIn(_spokenOf);
    }

    /// <param name="sentence">May contain {paths}. Usually one sentence; several are fine.</param>
    /// <param name="brief">Lap times without the minute.</param>
    public Checked Check(string sentence, bool brief = false)
    {
        if (!_isOurs) return CheckFreely(sentence, brief);
        var problems = new List<Problem>();
        var (text, filled) = Slots.Fill(sentence, _facts, _speaker, _lexicon, problems, brief);
        if (problems.Count > 0) return new Checked("", [], problems);
        var read = new Sentence(text, _lexicon, _facts, filled);
        var used = new List<Use>();
        var proofs = new List<Fact>();
        var said = _before;
        foreach (var (items, _) in read.Clauses) said |= SubjectsOf(items) | CarsIn(items) | CarsByAction(items);
        var before = _before;
        var answers = _answers;
        var actor = Actor.Nobody;
        for (var at = 0; at < read.Clauses.Count; at++)
        {
            var clause = read.Clauses[at];
            var isFuelSaid = used.Exists(use => use.Entry.Fact.Kind == FactKind.Laps && (use.Entry.Subject & (Subject.Fuel | Subject.Energy)) != 0);
            var view = Look(clause, before, answers) with { FuelSaid = isFuelSaid };
            CheckSide(read, at, before, problems);
            (before, answers) = (view.About, false);
            for (var i = 0; i < clause.Items.Count; i++) CheckItem(text[clause.Items[i].Start..clause.Items[i].End], clause.Items[i], Near(view, clause.Items, i), said, used, problems);
            CheckTarget(read, at, used, problems);
            // "Ruiz is 3.7 behind and losing ground": the one the sentence began with still does it.
            if (clause.Starts) actor = Actor.Nobody;
            if (!view.If) CheckClaims(read, at, view, said, actor, _askedWhoIsFaster && _answers && at == 0, used, proofs, problems);
            if (actor == Actor.Nobody) actor = FirstActor(clause.Items);
            CheckForbidden(text, clause.Items, problems);
        }
        CheckPressure(read, problems);
        CheckNames(read, problems);
        if (problems.Count > 0) return new Checked("", [], problems);
        // What was refused is not said, so the next sentence follows the one before it.
        (_before, _answers) = (before, false);
        return new Checked(SpeechText.Clean(Honest(read, used, brief), _language), [.. used.Select(use => use.Entry.Fact).Concat(proofs).Distinct()], problems);
    }

    /// <summary>For our own phrases, which a test has checked: fills and marks only. Null when a fact is missing.</summary>
    internal (string Text, IReadOnlyList<Fact> Facts)? Say(string phrase, bool brief)
    {
        var problems = new List<Problem>();
        var (text, filled) = Slots.Fill(phrase, _facts, _speaker, _lexicon, problems, brief);
        if (problems.Count > 0) return null;
        var used = filled.Select(part => new Use(part.Fact, part.Start, part.End, Limit.Exactly)).ToList();
        return (SpeechText.Clean(Honest(new Sentence(text, _lexicon, _facts, filled), used, brief), _language), [.. filled.Select(part => part.Fact.Fact).Distinct()]);
    }

    // What the words are about

    /// <param name="answers">It is the answer: everything the question was about still holds.</param>
    private View Look(Clause part, Subject before, bool answers)
    {
        var clause = part.Items;
        var own = SubjectsOf(clause);
        // "Three tenths behind the target": the target lap is no car on the road.
        if (Find(clause, "the-target") is not null && CarsIn(clause) == 0 && !own.HasFlag(Subject.Target)) (own, before) = (own & ~Meaning.Who, before & ~Meaning.Who);
        if (clause.Exists(item => IsKind(item, FactKind.Percent) || IsKind(item, FactKind.Share)) && CarsIn(clause) == 0 && Wheels(own, before) is not Subject.None and var wheels)
            (own, before) = ((own & ~(Subject.Ahead | Subject.Behind | Meaning.Wheel)) | wheels | Subject.Tyres, before & ~Meaning.Who);
        var ownCars = CarsOf(clause, own, before);
        own = (own & ~Meaning.Who) | ownCars;
        // Only tyres "last" when nobody speaks of fuel, and only a stop brings you back out.
        if (own.HasFlag(Subject.GoodFor) && ((own | before) & (Subject.Fuel | Subject.Energy)) == 0) own |= Subject.Tyres;
        if (own.HasFlag(Subject.AfterStop)) own |= Subject.Stop;
        if ((own & (Subject.Save | Subject.Target)) != 0 && ((own | before) & (Subject.Energy | Subject.Tyres)) == 0) own |= Subject.Fuel;

        // Who and what it is about lives on in the next clause and the next sentence, the rest not so long.
        if (!answers) before &= part.Starts ? Meaning.Who | Meaning.Topic | Meaning.WhichLap | Meaning.Wheel : ~Meaning.Edge;
        // "Cabem 89, e agora tem 64": now is not what fits in, nor what comes after a stop.
        if (Find(clause, "present") is not null) before &= ~(Meaning.WhichPlace | Meaning.Amount);
        // "We are 33 laps short" is never the stop.
        if ((own & (Subject.Short | Subject.Spare)) != 0 && (own & Meaning.Topic) == 0) before &= ~Subject.Stop;
        // A new topic starts afresh; only what goes in at a stop is still about the stop.
        if ((own & Meaning.Topic) != 0 && (before & own & Meaning.Topic) == 0)
            before &= Meaning.Who | Meaning.WhichLap | Subject.AfterStop | ((own & (Subject.Fuel | Subject.Energy | Subject.Tyres)) != 0 ? Subject.Stop : Subject.None);
        foreach (var group in Meaning.Groups) if ((own & group) != 0) before &= group == Meaning.Topic ? ~group | Subject.Stop : ~group;

        // Units say what a number is about, whatever the words do.
        if (clause.Exists(item => IsKind(item, FactKind.Litres) || IsKind(item, FactKind.LitresPerLap))) own |= Subject.Fuel;
        if (clause.Exists(item => IsKind(item, FactKind.Points))) own |= Subject.Incidents;
        if (ClaimsOf(clause).Exists(claim => (claim.Meaning & (Claim.BoxNow | Claim.StayOut | Claim.StopAgain | Claim.NoMoreStops)) != 0)) own |= Subject.Stop;
        if (clause.Exists(item => item.Number?.Counts == Counted.Stops || (item.Fact is { } count && Meaning.CountedBy(count.Fact.Path) == Counted.Stops))) own |= Subject.Stop;
        var names = CarsIn(clause);
        return new View(own, before | own, ownCars, names != 0 || clause.Exists(item => _lexicon["gaps"].Contains(item.Word)), names, Find(clause, "me") is not null, IsCondition(clause),
            Find(clause, "not") is not null, PerLap: clause.Count == 1 && before.HasFlag(Subject.Faster), Answers: answers);
    }

    /// <summary>
    /// The tyres a percentage belongs to. "Left" is one of those spoken of before: "The fronts? Left at seventy-one". And "atrás" are the rears then,
    /// no car.
    /// </summary>
    private static Subject Wheels(Subject own, Subject before)
    {
        var said = own & Meaning.Wheel;
        var axle = AxleOf(own) is not Subject.None and var known ? known : said is Subject.LeftSide or Subject.RightSide ? AxleOf(before) : Subject.None;
        return axle == 0 ? said : said == 0 ? axle : said & axle;

        static Subject AxleOf(Subject about) => about.HasFlag(Subject.Ahead) ? Subject.Front : about.HasFlag(Subject.Behind) ? Subject.Rear
            : (about & Meaning.Wheel) switch { 0 => Subject.None, var wheels => (wheels & Subject.Rear) == 0 ? Subject.Front : (wheels & Subject.Front) == 0 ? Subject.Rear : Subject.None };
    }

    /// <summary>"Se ele parar" is one, "e se afasta do de trás" is not.</summary>
    private bool IsCondition(List<Item> clause) => Find(clause, "if") is var (from, to)
        && !(clause[from].Word == "se" && Longest(clause, _lexicon.Claims, null).Exists(claim => claim.From == to && (claim.Meaning & Meaning.Opposites[0]) != 0));

    /// <summary>The cars a clause names, or the side it speaks of.</summary>
    private Subject CarsOf(List<Item> clause, Subject own, Subject before)
    {
        var (side, named, known) = (SideOf(own), CarsIn(clause), before & Meaning.Who);
        if (named == 0 && clause.Exists(item => IsGap(item) || item.Number?.Bare == true)) // "3.8 to P3"
            foreach (var item in clause) if (item.Number is { } place) named |= _facts.CarsPlaced(place);
        if (named != 0) return named;
        // "The leader is Weber, 43 seconds up the road", "an LMP2, 6.5 back, lapped traffic": the side is still that of the car before.
        if (Find(clause, "side-car") is null && (known & (own.HasFlag(Subject.Road) && side == 0 ? Subject.Road : side)) is not Subject.None and var same) return same;
        // "The next one is Silva, fourteen seconds ahead": of a car from the list too.
        if (!_isOurs && Find(clause, "side-car") is null && (known & Meaning.OtherCars) is not Subject.None and var listed && (_facts.SidesOf(listed) & side) != 0) return listed;
        // "Dubois, 1.7 behind him": it is still about Dubois.
        if (!_isOurs && (known & Meaning.OtherCars) != 0 && Find(clause, "says.apart-him") is not null && FirstActor(clause) != Actor.Me) return known & Meaning.OtherCars;
        if (own.HasFlag(Subject.Leader)) return Subject.Leader;
        if (own.HasFlag(Subject.Road)) return side == 0 ? Subject.Road : side & Subject.Road;
        if (side != 0) return _facts.HasRivals ? own & (Subject.Ahead | Subject.Behind) : side & Subject.Road;
        if (known != 0) return Subject.None;
        var acting = CarsByAction(clause);
        if (acting != 0) return acting;
        if (((before | own) & (Meaning.Topic | Meaning.Move)) == 0) foreach (var item in clause) if (item.Fact is { } gap && IsGap(item)) acting |= gap.Cars;
        if (acting != 0) return acting;
        // "You did a forty-four two, he did a forty-three four": he can be either.
        if (Find(clause, "he") is not null) return _facts.HasRivals ? Subject.Ahead | Subject.Behind : Subject.Road;
        return Subject.None;
    }

    private static bool IsGap(Item item) => IsKind(item, FactKind.Seconds) || IsKind(item, FactKind.SecondsPerLap);

    private static Subject SideOf(Subject own) =>
        (own.HasFlag(Subject.Ahead) ? Subject.Ahead | Subject.RoadAhead | Subject.Leader : 0) | (own.HasFlag(Subject.Behind) ? Subject.Behind | Subject.RoadBehind : 0);

    private static Subject CarsIn(List<Item> clause)
    {
        var cars = Subject.None;
        foreach (var item in clause) cars |= item.Cars;
        return cars;
    }

    private Subject SubjectsOf(List<Item> clause)
    {
        var (subject, axle, side) = (Subject.None, Subject.None, Subject.None);
        foreach (var match in Longest(clause, _lexicon.Subjects, Meaning.Group))
            if (match.Meaning is Subject.Front or Subject.Rear) axle |= match.Meaning;
            else if (match.Meaning is Subject.LeftSide or Subject.RightSide) side |= match.Meaning;
            else subject |= match.Meaning;
        if (clause.Exists(item => item.Number?.More == true)) subject |= Subject.Left;
        return subject | (axle != 0 && side != 0 ? axle & side : axle | side);
    }

    /// <summary>
    /// Of patterns that compete for the same words the longest wins: "1.8 behind Moreau" is ahead of us, "behind" alone is behind.
    /// Without groups, short ones inside a longer one never count: "wet tyres" says nothing about the track. The list "none" beats
    /// all: "por volta da volta 71" is no "por volta".
    /// </summary>
    private List<Found<T>> Longest<T>(List<Item> clause, PatternSet<T> patterns, Func<T, T>? group) where T : struct, Enum
    {
        var found = patterns.Find(clause, _otherCar);
        return found.FindAll(weak => !found.Exists(strong => strong.Beats(weak) && !strong.Meaning.Equals(weak.Meaning) && (group is null
            ? strong.From <= weak.From && strong.To >= weak.To
            : strong.From < weak.To && weak.From < strong.To && (strong.Meaning.Equals(default(T)) || group(strong.Meaning).Equals(group(weak.Meaning))))));
    }

    private (int From, int To)? Find(List<Item> clause, string list)
    {
        foreach (var pattern in _lexicon.Patterns(list))
            for (var at = 0; at < clause.Count; at++)
                if (pattern.Match(clause, at, _otherCar) is var to && to > at) return (at, to);
        return null;
    }

    // Numbers

    private void CheckItem(string words, in Item item, View view, Subject said, List<Use> used, List<Problem> problems)
    {
        if (item.Fact is { } filled)
        {
            used.Add(new Use(filled, item.Start, item.End, Limit.Exactly));
            if (!float.IsNaN(filled.Fact.Value) && IsMisplaced(filled, view with { PerLap = false }, said)) problems.Add(new Problem(ProblemKind.Number, words, Misplaced(filled, view)));
        }
        if (item.Number is not { } number) return;
        if (number.Can(FactKind.Name) && _facts.CarsNumbered(number.Digits) is not null) return;
        if (number.Meanings is [{ Kind: FactKind.Name }, ..] || (number.Parts is [var car, ..] && car.Can(FactKind.Name)))
        {
            // "Car seventy-seven two point four behind" are two numbers.
            if (number.Parts.Count == 0 || _facts.CarsNumbered(number.Parts[0].Digits) is null) problems.Add(new Problem(ProblemKind.Name, words, "This car is not in the facts."));
            else foreach (var other in number.Parts.Skip(1)) CheckItem(words, item with { Number = other }, view, said, used, problems);
        }
        else if ((Support(number, view, said) ?? Unsaid(number, view, said)) is { } entry) used.Add(new Use(entry, item.Start, item.End, number.Limit));
        else if ((number.Parts.Count == 0 || !number.Parts.All(part => Support(part with { Limit = number.Limit }, view, said) is not null))
            && !IsDifference(number, view, said, used) && !IsRepeated(number, view))
        {
            // "I need a clean lap" and "no lap yet" count nothing; "a lap left" does.
            if (number.Vague && !Counts(number, view)) return;
            problems.Add(new Problem(ProblemKind.Number, words, Explain(number, view, said)));
        }
    }

    /// <summary>Facts the sentence can be about, whatever their value.</summary>
    private IEnumerable<FactEntry> Meant(FoundNumber number, View view, Subject said) => _facts.Entries.Where(entry => !float.IsNaN(entry.Fact.Value) && !Conflicts(entry, view)
        && number.Meanings.Any(meaning => Matching.SameKind(meaning, entry.Fact) && Missing(entry, meaning.Kind, view, said) == 0));

    private FactEntry? Support(FoundNumber number, View view, Subject said)
    {
        FactEntry? best = null;
        var nearest = double.MaxValue;
        foreach (var meaning in number.Meanings)
            foreach (var entry in _facts.Entries)
                if (Matching.Fits(meaning, entry.Fact, number.Limit, out var off) && off < nearest && CountsSame(number, entry)
                    && !Conflicts(entry, view) && Missing(entry, meaning.Kind, view, said) == 0)
                    (best, nearest) = (entry, off);
        return best;
    }

    /// <summary>
    /// The value is right and nothing speaks against it, only the sentence does not say exactly which one it is: "with 27 laps to do
    /// it". Of all facts it could be about, those with the least left unsaid count: one of them must have this value. Never when it is
    /// not even clear whose or what.
    /// </summary>
    private FactEntry? Unsaid(FoundNumber number, View view, Subject said)
    {
        var possible = (from meaning in number.Meanings
                        from entry in _facts.Entries
                        where !float.IsNaN(entry.Fact.Value) && Matching.SameKind(meaning, entry.Fact) && CountsSame(number, entry) && (view.OwnCars == 0 || entry.Cars != 0)
                            && !Conflicts(entry, view)
                        let missing = Missing(entry, meaning.Kind, view, said)
                        where (missing & (Meaning.Who | Meaning.Topic | Subject.Unknown)) == 0
                        select (Entry: entry, Unsaid: BitOperations.PopCount((ulong)missing), Fits: Matching.Fits(meaning, entry.Fact, number.Limit, out _))).ToList();
        var least = possible.Select(one => one.Unsaid).DefaultIfEmpty().Min();
        var topic = view.About & Meaning.Topic;
        return possible.Find(one => one.Fits && one.Unsaid == least && (topic == 0 || (topic & one.Entry.Subject) != 0)).Entry;
    }

    /// <summary>"Uma volta" and "a lap" are one lap when the words around count.</summary>
    private static bool Counts(FoundNumber number, View view)
    {
        var counting = number.Can(FactKind.Places) ? Subject.Gained | Subject.Lost : number.Can(FactKind.Points) ? Meaning.Counting | Subject.Incidents : Meaning.Counting;
        return !view.Not && ((number.Counts == Counted.Stops && view.Named) || (view.About & counting) != 0);
    }

    /// <summary>Two stops are not two cars.</summary>
    private static bool CountsSame(FoundNumber number, FactEntry entry) =>
        number.Counts == Counted.Something || entry.Fact.Kind != FactKind.Count || Meaning.CountedBy(entry.Fact.Path) == number.Counts;

    /// <summary>For a value put in by its {path}: the driver would take it for something else, and that has another value.</summary>
    private bool IsMisplaced(FactEntry entry, View view, Subject said)
    {
        // Of a path nobody can read only the words tell what it is taken for: "fuel for {me.clean_laps}". A lap may be any lap.
        var isUnread = entry.Subject.HasFlag(Subject.Unknown);
        var conflicts = isUnread ? IsTurnedRound(entry, view) : Conflicts(entry, view);
        if (isUnread ? conflicts || entry.Fact.Kind == FactKind.LapNumber : !conflicts && Missing(entry, entry.Fact.Kind, view, said) == 0) return conflicts;
        var own = view.Answers ? view.About : view.Own;
        own = (own.HasFlag(Subject.Lacking) ? own | Subject.ToGo | Subject.Short : own) & ~(entry.Subject | _facts.Same(entry.Cars));
        var meant = _facts.Entries.FindAll(other => other.Fact.Kind == entry.Fact.Kind && !float.IsNaN(other.Fact.Value)
            && (entry.Fact.Kind != FactKind.Count || Meaning.CountedBy(other.Fact.Path) == Meaning.CountedBy(entry.Fact.Path))
            && (isUnread ? (own & other.Subject) != 0 : other.Subject != 0 && (other.Subject & ~Meaning.Rate) != (entry.Subject & ~Meaning.Rate))
            && !Conflicts(other, view) && Missing(other, other.Fact.Kind, view, said) == 0);
        return meant.Count == 0 ? conflicts : !meant.Exists(other => other.Fact.Value == entry.Fact.Value);
    }

    /// <summary>What was lost is told as won, or the other way round.</summary>
    private static bool IsTurnedRound(FactEntry entry, View view)
    {
        const Subject both = Subject.Gained | Subject.Lost;
        return (entry.Subject & both) is Subject.Gained or Subject.Lost && ((entry.Subject ^ view.About) & both) == both;
    }

    /// <summary>
    /// The fact belongs to one car and the clause is about another. The laps to go are everybody's, and our fuel may follow a word about a rival,
    /// but not our stops: he has his own.
    /// </summary>
    private bool IsOthers(FactEntry entry, View view)
    {
        // "2.9 ahead of Moreau" is not the car that is there after a stop.
        if (view.Names != 0 && (entry.Cars & Meaning.OtherCars) is not Subject.None and var other && (other & view.Names) == 0) return true;
        if (view.Cars == 0 || (view.Cars & entry.Cars) != 0) return false;
        if (entry.Cars != 0) return true;
        if (entry.Subject == Subject.ToGo || Meaning.CountedBy(entry.Fact.Path) == Counted.Cars) return false;
        return !view.Me && (view.OwnCars != 0 || _facts.Entries.Exists(his => (his.Cars & view.Cars) != 0 && his.Fact.Kind == entry.Fact.Kind && Rest(his) == Rest(entry)));

        static Subject Rest(FactEntry fact) => fact.Subject & ~(Meaning.Who | Meaning.Topic);
    }

    private static bool IsKind(Item item, FactKind kind) => item.Number?.Can(kind) == true || item.Fact?.Fact.Kind == kind;

    /// <summary>What the driver and every other car have one of.</summary>
    private static readonly FactKind[] OneEach = [FactKind.LapTime, FactKind.Count, FactKind.Place];

    /// <summary>What the words right next to a number say about it: "from lap 68 to lap 73" has a first and a last lap, "three tenths faster" is a rate.</summary>
    private View Near(View view, List<Item> clause, int at)
    {
        if (clause[at] is { Number: null, Fact: null }) return view;
        // "Nine points out of your twenty-five", "between lap 68 and lap 73": the words between two numbers tell which is which.
        for (var other = Math.Max(0, at - MostBetween); other <= at + MostBetween && other < clause.Count; other++)
        {
            var (first, second) = (clause[Math.Min(other, at)], clause[Math.Max(other, at)]);
            var words = clause.Take(new Range(Math.Min(other, at) + 1, Math.Max(other, at))).Select(item => item.Word).ToList();
            if (words.Exists(word => _lexicon["of"].Contains(word)))
            {
                if (IsKind(first, FactKind.LapNumber) && IsKind(second, FactKind.Laps)) return at < other ? view : Only(view, Subject.Total);
                if (IsPoints(first) && IsPoints(second) && !(first.Number?.Bare == true && second.Number?.Bare == true)) return Only(view, at < other ? Subject.SoFar : Subject.Limit);
            }
            if (IsKind(first, FactKind.LapNumber) && IsKind(second, FactKind.LapNumber) && words.Exists(word => _lexicon["to-word"].Contains(word) || _lexicon["range-word"].Contains(word)))
                return Only(view, at < other ? Subject.Opens : Subject.Closes);
        }
        // "Until lap 73" is the end of the window, "stay out until lap 71" the stop.
        if (IsKind(clause[at], FactKind.LapNumber) && clause[Math.Max(0, at - 3)..at].Exists(item => _lexicon["until"].Contains(item.Word)))
        {
            var isOrder = !view.About.HasFlag(Subject.Closes) && ClaimsOf(clause).Exists(claim => (claim.Meaning & (Claim.StayOut | Claim.Push | Claim.SaveNow)) != 0);
            return view with { About = view.About & ~Subject.Opens, WrongEdge = isOrder ? Meaning.Edge : Subject.Opens };
        }
        // "Moreau did a 45.1 against your 45.4": of two of a kind each belongs to the last one named before it.
        if (view.Me && view.OwnCars != 0 && Array.Exists(OneEach, kind => IsKind(clause[at], kind) && clause.Count(item => IsKind(item, kind)) == 2))
            view = clause.FindLastIndex(at, item => _lexicon["me"].Contains(item.Word)) < clause.FindLastIndex(at, item => item.Cars != 0) ? view with { Me = false }
                : view with { Own = view.Own & ~Meaning.Who, About = view.About & ~Meaning.Who, OwnCars = Subject.None };
        foreach (var pattern in _lexicon.Patterns("rate"))
            for (var from = Math.Max(0, at - MostBetween); from <= at; from++)
                if (pattern.Match(clause, from, _otherCar) > at) return view with { PerLap = true };
        return view;

        static bool IsPoints(Item item) => IsKind(item, FactKind.Points) || item.Number?.Bare == true;
        static View Only(View view, Subject subject) => view with { Own = (view.Own & ~Meaning.Group(subject)) | subject, About = (view.About & ~Meaning.Group(subject)) | subject };
    }

    /// <summary>The clause says it is about something else than this fact is.</summary>
    private bool Conflicts(FactEntry entry, View view)
    {
        var kind = entry.Fact.Kind;
        if (IsOthers(entry, view)) return true;
        // "You did a forty-three five" is not the car behind's lap, even when the clause before was about him.
        if (entry.Cars != 0 && view.Me && view.OwnCars == 0 && kind is FactKind.LapTime or FactKind.Place or FactKind.Laps or FactKind.Count) return true;
        view = view with { About = Plain(view.About, entry, view.FuelSaid) };
        return Clash(Meaning.Topic, false) || IsTurnedRound(entry, view)
            || (kind == FactKind.LapNumber && (Clash(Meaning.Edge, true) || (entry.Subject & view.WrongEdge) != 0))
            // "Rain in ten minutes" is not when it stops, and only the words tell.
            || (kind == FactKind.Minutes && entry.Subject.HasFlag(Subject.Rain) && entry.Subject.HasFlag(Subject.Closes) != view.About.HasFlag(Subject.Closes))
            || (kind == FactKind.Place && (Clash(Meaning.WhichPlace, true) || (entry.Cars & ~view.OwnCars) != 0))
            || (kind is FactKind.Laps or FactKind.Litres or FactKind.LitresPerLap or FactKind.Percent or FactKind.Share or FactKind.Points or FactKind.Count && Clash(Meaning.Amount, true))
            // Laps on the tyres and laps since the stop are two facts when both are given.
            || (entry.Subject == Subject.Stint && view.About.HasFlag(Subject.Tyres) && _facts.Entries.Exists(other => other.Subject == (Subject.Stint | Subject.Tyres)))
            || (kind is FactKind.Seconds or FactKind.Places && (view.Own & Meaning.Move) != 0 && (view.Own & Meaning.Move & entry.Subject) == 0)
            // Time lost in a corner is not the price of a stop, nor a gap, and no gap is time lost; the gap after a stop is not the gap now.
            || (kind == FactKind.Seconds && entry.Cars != 0 && view.Cars == 0 && (view.About & Meaning.Move) != 0)
            || (entry.Subject == Subject.Lost && (view.About & (Meaning.Who | Meaning.Topic)) != 0) || (entry.Subject.HasFlag(Subject.Cost) && SideOf(view.Own) != 0)
            || (kind == FactKind.Seconds && entry.Cars != 0 && view.PerLap)
            || (kind == FactKind.Seconds && entry.Cars != 0 && (view.Named ? view.Own : view.About).HasFlag(Subject.AfterStop) && !entry.Subject.HasFlag(Subject.AfterStop));

        bool Clash(Subject group, bool always)
        {
            var said = view.About & group;
            return said != 0 && (said & entry.Subject) == 0 && (always || (entry.Subject & group) != 0);
        }
    }

    /// <summary>What words mean depends on what they are said of.</summary>
    private Subject Plain(Subject about, FactEntry entry, bool fuelSaid)
    {
        // "P6 once everybody has stopped" speaks of no stop of his.
        if (entry.Subject.HasFlag(Subject.Net)) about &= ~Subject.Stop;
        if (about.HasFlag(Subject.Lacking))
        {
            var isFuel = (about & (Subject.Fuel | Subject.Energy)) != 0 && !about.HasFlag(Subject.ToGo);
            about = (about & ~Subject.Lacking) | (entry.Fact.Kind is FactKind.Count or FactKind.Points ? Subject.Left : !isFuel ? Subject.ToGo : fuelSaid ? Subject.Short | Subject.ToGo : Subject.Short);
        }
        // "So far" are the laps of this stint; only laps have one, and stops and points are left, whatever word says it.
        if (entry.Fact.Kind is not FactKind.Laps) about &= ~(Subject.Stint | Subject.GoodFor);
        else if (about.HasFlag(Subject.SoFar)) about = (about & ~Subject.SoFar) | Subject.Stint;
        if (entry.Fact.Kind is FactKind.Count or FactKind.Points && (about & (Subject.ToGo | Subject.Short | Subject.Spare | Subject.Left)) != 0)
            about = (about & ~(Subject.ToGo | Subject.Short | Subject.Spare | Subject.Limit)) | Subject.Left;
        // Of tyres, "left" and "more" are the laps they are good for, or the tread.
        if (entry.Subject.HasFlag(Subject.Tyres) && entry.Fact.Kind != FactKind.Laps) about &= ~Meaning.Amount;
        else if (entry.Subject.HasFlag(Subject.Tyres) && (about & (Subject.Left | Subject.ToGo)) != 0) about = (about & ~Meaning.Amount) | Subject.GoodFor;
        if (entry.Fact.Kind is FactKind.Litres) about &= ~(Subject.ToGo | Subject.Use);
        if (entry.Fact.Kind is FactKind.LitresPerLap) about &= ~(Meaning.Amount & ~(Subject.Use | Subject.Save | Subject.Target));
        if (entry.Fact.Kind is not FactKind.Points) about &= ~Subject.Limit; // "fuel is the limit"
        if (entry.Fact.Kind is FactKind.Laps) about &= ~(Subject.Use | Subject.Add | Subject.Tank);
        // What is "left" is the race, as long as nobody speaks of fuel; fuel is "good for" the laps that are left in it.
        if (entry.Subject == Subject.ToGo && about.HasFlag(Subject.Left)
            && (fuelSaid || (about & (Subject.Fuel | Subject.Energy | Subject.Tyres | Subject.Stop | Subject.Incidents)) == 0)) about |= Subject.ToGo;
        if ((entry.Subject & (Subject.Fuel | Subject.Energy)) != 0 && about.HasFlag(Subject.GoodFor)) about = (about & ~Subject.GoodFor) | Subject.Left;
        // "You have nine left" is not nine so far.
        if ((about & (Subject.Left | Subject.ToGo | Subject.Limit)) != 0) about &= ~(Subject.SoFar | (entry.Fact.Kind is FactKind.Count or FactKind.Points ? Subject.Stint : Subject.None));
        // "You come out P4" speaks of the present when no forecast is given.
        return _facts.HasRejoin ? about : about & ~Subject.AfterStop;
    }

    /// <summary>What the sentence would have to say before this number is understood as this fact.</summary>
    private Subject Missing(FactEntry entry, FactKind? unit, View view, Subject said)
    {
        var need = entry.Subject;
        if (need.HasFlag(Subject.Unknown)) return Subject.Unknown;
        // What it is about may be said later in the sentence, which of several must be said before: "P4 in class, P7 overall".
        var have = view.About | (said & (Meaning.Who | Meaning.Topic | Subject.Catch));
        if ((need & Meaning.Who & have) != 0) need &= ~Meaning.Who;
        need &= ~(Subject.Now | Subject.InClass);
        // Points are those of now and a lap time is that of the last lap, unless something else is said. Only fuel falls short.
        if (entry.Fact.Kind == FactKind.Points || entry.Cars != 0) need &= ~Subject.SoFar;
        if ((have & Meaning.WhichLap) == 0) need &= ~Subject.Last;
        if ((entry.Subject & have & (Subject.Short | Subject.Spare | Subject.Save)) is not Subject.None and var amount && !have.HasFlag(Subject.ToGo)
            && !_facts.Entries.Exists(other => (other.Subject & amount) != 0 && (other.Subject & Meaning.Topic) != (entry.Subject & Meaning.Topic))) need &= ~Meaning.Topic;
        if (entry.Fact.Kind == FactKind.Laps || view.WrongEdge != 0) need &= ~Meaning.Edge;
        if (entry.Fact.Kind == FactKind.SecondsPerLap)
        {
            if (unit != FactKind.SecondsPerLap && !view.PerLap) return Meaning.Rate;
            need &= ~Meaning.Rate; // "closing by three tenths a lap" and "three tenths a lap faster" say the same
        }
        // "Box this lap, thirty litres" is what goes in, not what is left.
        var filling = have.HasFlag(Subject.Stop) && entry.Fact.Kind == FactKind.Litres && _facts.Entries.Exists(other => other.Subject.HasFlag(Subject.Add));
        if (((need & (Subject.Fuel | Subject.Energy | Subject.Tyres)) != 0 && !filling) || have.HasFlag(Subject.ToGo)) need &= ~Subject.Left;
        if (have.HasFlag(Subject.Penalty)) need &= ~Subject.Incidents;
        if (have.HasFlag(Subject.Stop) && unit == FactKind.Litres) need &= ~Subject.Add;
        if ((need & Meaning.Wheel) != 0) need &= (need & Meaning.Wheel & have) != 0 ? ~(Meaning.Wheel | Subject.Tyres) : ~Subject.Tyres; // the worst has a name too
        if (need.HasFlag(Subject.AfterStop)) need &= ~Subject.Stop;
        return need & ~Plain(have, entry, view.FuelSaid);
    }

    /// <summary>The difference of two lap times the sentence speaks of: "three tenths off your best".</summary>
    private bool IsDifference(FoundNumber number, View view, Subject said, List<Use> used)
    {
        if ((view.Own & Meaning.WhichLap) == 0 && !(view.Own.HasFlag(Subject.Faster) && used.Exists(use => use.Entry.Fact.Kind == FactKind.LapTime))) return false;
        var laps = _facts.Entries.FindAll(entry => entry.Fact.Kind == FactKind.LapTime && (entry.Cars == 0 || (entry.Cars & said) != 0) && (entry.Subject & Meaning.WhichLap & (said | Subject.Last)) != 0);
        foreach (var meaning in number.Meanings)
            if ((meaning.Kind == FactKind.Seconds || (meaning.Kind is null && !number.Can(FactKind.LapTime))) && meaning.Step < 1)
                foreach (var one in laps)
                    foreach (var other in laps)
                        if (one != other && Math.Abs(Math.Abs(one.Fact.Value - other.Fact.Value) - meaning.Value) <= (meaning.Step / 2) + 0.001 && !view.OwnCars.HasFlag(Subject.Leader)) return true;
        return false;
    }

    /// <summary>The driver's own number in an order: "I'll tell you when he is within two seconds".</summary>
    private bool IsRepeated(FoundNumber number, View view) => (view.If || number.Limit != Limit.Exactly)
        && _asked.Exists(asked => asked.Meanings.Any(one => number.Meanings.Any(other => one.Kind == other.Kind && Math.Abs(one.Value - other.Value) < 0.001)));

    // Why not

    private string Explain(FoundNumber number, View view, Subject said)
    {
        var fitting = (from meaning in number.Meanings
                       from entry in _facts.Entries
                       where Matching.Fits(meaning, entry.Fact, number.Limit, out _) && CountsSame(number, entry)
                       select (Entry: entry, Missing: Missing(entry, meaning.Kind, view, said), Wrong: Conflicts(entry, view)))
            .OrderBy(fit => fit.Wrong).ThenBy(fit => BitOperations.PopCount((ulong)fit.Missing)).ToList();
        if (fitting is [var nearest, ..]) return nearest.Wrong ? Misplaced(nearest.Entry, view) : Unclear(nearest.Entry, nearest.Missing);
        var paths = string.Join(", ", Meant(number, view, said).Take(3).Select(entry => $"{entry.Fact.Path} is {entry.Fact.Value:0.###}"));
        return paths.Length > 0 ? $"No fact has this number. {paths}." : "No fact has this number.";
    }

    private static string Misplaced(FactEntry entry, View view) => $"This is {entry.Fact.Path}, but the sentence is about {Name(view.About)}.";

    private static string Unclear(FactEntry entry, Subject missing) =>
        missing.HasFlag(Subject.Unknown) ? $"Say it as {{{entry.Fact.Path}}}." : $"This is {entry.Fact.Path}, but the sentence does not say so. Missing: {Name(missing)}.";

    private static string Name(Subject subject) => subject.ToString().ToLowerInvariant();

    // Honesty

    /// <summary>
    /// Marks what is not measured now. "About" goes before an estimated amount; where that is no English ("about P4") the sentence
    /// ends with ", I think". An old value gets its age.
    /// </summary>
    private string Honest(Sentence read, List<Use> used, bool brief)
    {
        var text = new StringBuilder(read.Text);
        var hedged = read.Clauses.Exists(clause => Find(clause.Items, "hedge") is not null);
        var ending = "";
        foreach (var use in used.OrderByDescending(use => use.Start))
        {
            if (use.Entry.Fact.Trust != Trust.Estimated || hedged || use.Limit != Limit.Exactly) continue;
            if (used.Exists(other => Slots.IsRange(read.Text, use.Filled, other.Filled, _lexicon) || Slots.IsRange(read.Text, other.Filled, use.Filled, _lexicon))) continue; // "four to eight laps" is vague enough
            if (_speaker.SayAbout(use.Entry.Fact, brief) is { } about && about != _speaker.Say(use.Entry.Fact, brief) && !IsAfterArticle(read, use.Start))
                text.Remove(use.Start, use.End - use.Start).Insert(use.Start, char.IsUpper(read.Text[use.Start]) ? Format.Capital(about) : about);
            else ending = _speaker.IThink;
        }
        var age = used.Where(use => use.Entry.Fact.Trust == Trust.Old).Select(use => use.Entry.Fact.AgeSeconds).DefaultIfEmpty().Max();
        if (age > 0 && !read.Clauses.Exists(clause => Find(clause.Items, "aged") is not null)) ending += _speaker.MeasuredAgo(_speaker.Age(age, _lapSeconds));
        var end = text.Length;
        while (end > 0 && text[end - 1] is '.' or '!' or ' ') end--;
        return text.Insert(end, ending).ToString();
    }

    private bool IsAfterArticle(Sentence read, int start) => read.Tokens.FindLastIndex(token => token.End <= start) is >= 0 and var before && _lexicon["the"].Contains(read.Tokens[before].Text);
}
