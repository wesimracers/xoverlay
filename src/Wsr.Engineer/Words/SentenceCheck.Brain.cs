using System.Text;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// What an AI says. It may reckon, estimate, advise and know things from elsewhere, so its sentence is wrong only when it states how something in this race is
/// and a fact shows that it is otherwise. That nobody can prove it is no reason to stop it.
/// </summary>
public sealed partial class SentenceCheck
{
    /// <summary>Whom a clause speaks of.</summary>
    /// <param name="Cars">The cars it names or that were named before.</param>
    /// <param name="IsHis">Another car does or has it, not the driver.</param>
    /// <param name="Own">What its own words are about, and <paramref name="About"/> with those before it.</param>
    /// <param name="Corner">The one corner it names, and the one lap. 0 when it names none or several.</param>
    /// <param name="Asked">What the driver has asked about, as long as it is answered.</param>
    /// <param name="Said">What the answer itself is about so far, without the question.</param>
    private readonly record struct Whose(Subject Cars, bool IsHis, Subject Own, Subject About, int Corner, int Lap, Subject Asked, Subject Said);

    /// <summary>A number that says how something is.</summary>
    /// <param name="Words">The list of the words that stand around it.</param>
    /// <param name="IsIt">The facts it can only mean then.</param>
    /// <param name="Slack">How far off is still the same, beyond the way it was rounded: the race goes on while he speaks.</param>
    /// <param name="Share">The same as a share of the value, whatever is more.</param>
    /// <param name="Always">Also when the sentence speaks of what could be: "once everybody has stopped" belongs to it.</param>
    /// <param name="IsSure">When it is wrong the fact can stand there instead. Otherwise the sentence is only left out.</param>
    private sealed record State(string Words, Func<FactEntry, Whose, bool> IsIt, double Slack = 0, double Share = 0, bool Always = false, bool IsSure = true);

    /// <summary>What a number should have been, and whether it can be put in its place.</summary>
    private readonly record struct Wrong(Fact Fact, bool IsSure);

    private static readonly State[] States =
    [
        new("says.net", static (entry, _) => entry.Fact.Path == "me.net_place", Always: true),
        new("says.start", static (entry, _) => entry.Fact.Path == "me.grid_place", Always: true),
        // "In real terms you're P6": when nobody has worked that out, nobody can say that it is wrong.
        new("says.place", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".place") || IsOf(entry, whose, "place_all") : entry.Fact.Path switch
        {
            "me.place" => (whose.Own & (Subject.Overall | Subject.Net)) == 0, "me.place_all" => (whose.Own & (Subject.InClass | Subject.Net)) == 0, "me.net_place" => whose.About.HasFlag(Subject.Net), _ => false,
        }),
        new("says.comes-out", static (entry, _) => entry.Fact.Path == "stop.now_place", 1, Always: true, IsSure: false),
        new("says.gap", static (entry, whose) => IsOf(entry, whose, "gap_s"), 0.15, 0.06),
        new("says.laps-apart", static (entry, whose) => IsOf(entry, whose, "apart_laps"), IsSure: false),
        new("says.rate", static (entry, whose) => (whose.Own & Meaning.Who) != 0 && IsOf(entry, whose, "_s_per_lap"), 0.2, 0.5),
        new("says.stop-in", static (entry, whose) => !whose.IsHis && entry.Fact.Path == "stop.in_laps", 1, Always: true),
        new("says.fuel", static (entry, whose) => IsInTheCar(whose) && IsOfTheTank(entry, whose, "left_laps"), 0.5),
        // "How many laps of fuel do I have?" "Six."
        new("says.laps", static (entry, whose) => IsInTheCar(whose) && (whose.Asked & (Subject.Fuel | Subject.Energy)) != 0 && (whose.Asked & (OtherAmounts | Subject.ToGo | Subject.Use)) == 0 && IsOfTheTank(entry, whose, "left_laps"), 0.5),
        new("says.number", static (entry, whose) => IsInTheCar(whose) && (whose.Asked & (Subject.Fuel | Subject.Energy)) != 0 && (whose.Asked & (OtherAmounts | Subject.ToGo | Subject.Use)) == 0 && IsOfTheTank(entry, whose, "left_laps"), 0.5),
        // "How much energy is left?" "Sixty percent."
        new("says.share", static (entry, whose) => (whose.Asked & Meaning.Topic) == Subject.Energy && (whose.Own & (Meaning.Topic & ~Subject.Energy)) == 0 && entry.Fact.Path == "energy.left_pct", 2),
        new("says.lasts", static (entry, whose) => IsInTheCar(whose) && ((whose.About | whose.Asked) & (Subject.Fuel | Subject.Energy)) != 0 && IsOfTheTank(entry, whose, "left_laps"), 0.5),
        new("says.short", static (entry, whose) => IsOfTheTank(entry, whose, "short_laps"), 1.5, 0.1),
        new("says.litres", static (entry, whose) => IsInTheCar(whose) && entry.Fact.Path is "fuel.left_l" or "fuel.left_gal", 0.5, 0.03),
        new("says.energy", static (entry, _) => entry.Fact.Path == "energy.left_pct", 2),
        new("says.tank", static (entry, _) => entry.Fact.Path is "fuel.tank_l" or "fuel.tank_gal", 2),
        new("says.to-go", static (entry, _) => entry.Fact.Path == "session.to_go_laps", 1.5),
        new("says.left", static (entry, whose) => (whose.Said & (Meaning.Topic & ~Subject.Now)) == 0 && entry.Fact.Path == "session.to_go_laps", 1.5),
        new("says.time", static (entry, whose) => (whose.Said & (Meaning.Topic & ~Subject.Now)) == 0 && entry.Fact.Path == "session.left_min", 1.5, 0.1),
        new("says.use", static (entry, _) => entry.Fact.Path is "fuel.use_l_per_lap" or "fuel.use_gal_per_lap", 0.1, 0.06),
        new("says.use-energy", static (entry, _) => entry.Fact.Path == "energy.use_per_lap_pct", 0.15, 0.06),
        new("says.so-many-laps", static (entry, whose) => (whose.Asked & (Subject.ToGo | Subject.Left | Subject.Lacking)) != 0 && (whose.Asked & (Meaning.Topic & ~Subject.Now | Subject.Stint | Subject.GoodFor)) == 0 && entry.Fact.Path == "session.to_go_laps", 1.5),
        new("says.minutes", static (entry, whose) => (whose.Asked & (Subject.ToGo | Subject.Left | Subject.Lacking)) != 0 && (whose.Asked & (Meaning.Topic & ~Subject.Now | Subject.Stint | Subject.GoodFor)) == 0 && entry.Fact.Path == "session.left_min", 1.5, 0.1),
        new("says.stops", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".stops_left") : entry.Fact.Path == "stop.stops_left"),
        new("says.stops-made", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".stops") : entry.Fact.Path == "me.stops"),
        new("says.lap", static (entry, whose) => whose.Lap > 0 && entry.Fact.Kind == FactKind.LapTime && FactIndex.LapIn(entry.Fact.Path) == whose.Lap && (!whose.IsHis || (entry.Cars & whose.Cars) != 0), 0.1),
        new("says.last-lap", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".last_lap_time") : entry.Fact.Path == "me.last_lap_time", 0.1),
        new("says.best-lap", static (entry, whose) => (whose.IsHis ? (entry.Cars & whose.Cars) != 0 : entry.Cars == 0) && (entry.Fact.Path.EndsWith("best_lap_time", StringComparison.Ordinal) || entry.Fact.Path.EndsWith("best_time", StringComparison.Ordinal)), 0.1),
        // Of a lap some time ago one can only say that it was not quicker than the best.
        new("says.did", static (entry, whose) => (whose.IsHis ? (entry.Cars & whose.Cars) != 0 : entry.Cars == 0) && entry.Fact.Path.EndsWith("best_lap_time", StringComparison.Ordinal) && !entry.Fact.Path.StartsWith("earlier", StringComparison.Ordinal), 0.1, IsSure: false),
        new("says.pace", static (entry, whose) => !whose.IsHis && entry.Fact.Path == "me.pace_lap_time", 0.3),
        new("says.track", static (entry, _) => entry.Fact.Path is "weather.track_c" or "weather.track_f", 1.5),
        new("says.air", static (entry, _) => entry.Fact.Path is "weather.air_c" or "weather.air_f", 1.5),
        new("says.rain-in", static (entry, _) => entry.Fact.Path == "weather.rain_in_min", 3, 0.2),
        new("says.rain-ends", static (entry, _) => entry.Fact.Path is "weather.rain_ends_in_min" or "weather.rain_for_at_least_min", 3, 0.2),
        new("says.it-ends", static (entry, whose) => whose.Asked.HasFlag(Subject.Rain) && entry.Fact.Path is "weather.rain_ends_in_min" or "weather.rain_for_at_least_min", 3, 0.2),
        new("says.rain-chance", static (entry, _) => entry.Subject == (Subject.Rain | Subject.Chance), 5),
        new("says.points-left", static (entry, _) => entry.Fact.Path == "limits.left_points"),
        new("says.points", static (entry, whose) => !whose.IsHis && entry.Fact.Path == "limits.points"),
        new("says.points-of", static (entry, whose) => !whose.IsHis && ((whose.About | whose.Asked) & (Subject.Incidents | Subject.Penalty)) != 0 && entry.Fact.Path == "limits.points"),
        new("says.lap-now", static (entry, _) => entry.Fact.Path == "session.lap", 1),
        new("says.plan", static (entry, _) => entry.Fact.Path == "stop.on_lap"),
        new("says.opens", static (entry, _) => entry.Fact.Path == "stop.from_lap"),
        new("says.closes", static (entry, _) => entry.Fact.Path == "stop.to_lap"),
        // "When do I stop?" "On lap 28."
        new("says.on-lap", static (entry, whose) => whose.Asked.HasFlag(Subject.Stop) && entry.Fact.Path == "stop.on_lap"),
        new("says.box-on", static (entry, whose) => !whose.IsHis && entry.Fact.Kind == FactKind.LapNumber && entry.Subject.HasFlag(Subject.Stop)),
        new("says.tread", static (entry, whose) => entry.Fact.Kind == FactKind.Share && entry.Subject.HasFlag(Subject.Tyres) && entry.Cars == 0 && ((whose.About | whose.Asked) & Meaning.Topic) is Subject.None or Subject.Tyres
            && ((whose.Own & Meaning.Wheel) == 0 || (whose.Own & entry.Subject & Meaning.Wheel) != 0), 3),
        new("says.tyre-age", static (entry, whose) => whose is { IsHis: true, Cars: not Subject.None } ? IsOf(entry, whose, "stint_laps") || IsOf(entry, whose, "tyre_used_laps") : ((whose.Said & (Subject.Fuel | Subject.Energy)) == 0 || whose.Own.HasFlag(Subject.Tyres)) && entry.Fact.Path is "tyres.used_laps" or "me.stint_laps", 1),
        new("says.stop-costs", static (entry, _) => entry.Fact.Path == "stop.loss_s", 4, 0.25),
        new("says.corner", static (entry, whose) => whose.Corner > 0 && whose.Corner == entry.Turn && entry.Fact.Kind == FactKind.Seconds, 0.1, 0.35),
        new("says.target", static (entry, _) => entry.Fact.Path is "against_target.lost_s" or "against_target.won_s", 0.2),
        new("says.pit-speed", static (entry, _) => IsPitSpeed(entry), 1.5),
        new("says.speed", static (entry, _) => IsPitSpeed(entry), 1.5),
        // "What was my best lap?" "A one forty-nine seven, on lap thirty."
        new("says.lap-time", static (entry, whose) => (whose.Asked & Meaning.Who) == 0 && !whose.IsHis && (whose.Asked & Meaning.WhichLap) switch { Subject.Best => entry.Fact.Path == "me.best_lap_time", Subject.Last => entry.Fact.Path == "me.last_lap_time", _ => false }, 0.1),
        new("says.degrees", static (entry, whose) => (whose.Asked & Meaning.Topic) switch
        {
            Subject.Track => entry.Fact.Path is "weather.track_c" or "weather.track_f", Subject.Air => entry.Fact.Path is "weather.air_c" or "weather.air_f", _ => false,
        }, 1.5),
    ];

    private static bool IsPitSpeed(FactEntry entry) => entry.Fact is { Kind: FactKind.Speed } speed && speed.Path.StartsWith("track.pit_speed_limit", StringComparison.Ordinal);

    /// <summary>With one of these a number of laps or litres is not what is in the car now.</summary>
    private const Subject OtherAmounts = Subject.Short | Subject.Spare | Subject.Save | Subject.Add | Subject.Tank | Subject.Target;

    /// <summary>Tyres with so much rubber are not gone, in percent. And no lap takes so many minutes.</summary>
    private const float StillGood = 60, LongestLap = 12;

    /// <summary>What is said without a number, and what shows that it is not so.</summary>
    private static readonly (string Words, Func<FactIndex, bool> IsWrong)[] Statements =
    [
        ("says.leading", static facts => facts.ValueOf("me.place") > 1),
        ("says.final-lap", static facts => (facts.ValueOf("session.to_go_laps") > 1.5f || (float.IsNaN(facts.ValueOf("session.to_go_laps")) && facts.ValueOf("session.left_min") > LongestLap)) && !facts.Is("session.last_lap", "yes")),
        ("says.over", static facts => !facts.Shows(Claim.RaceOver) && (facts.Entries.Exists(entry => entry.Fact.Path == "session.phase") || facts.ValueOf("session.to_go_laps") > 1.5f)),
        ("says.green", static facts => facts.Shows(Claim.Caution | Claim.RedFlag | Claim.Yellow) && !facts.Shows(Claim.Green)),
        ("says.neutral", static facts => facts.Shows(Claim.Green) && !facts.Shows(Claim.Caution | Claim.RedFlag | Claim.Yellow)),
        ("says.open", static facts => facts.ValueOf("session.lap") < facts.ValueOf("stop.from_lap")),
        ("says.no-penalty", static facts => facts.Shows(Claim.HasPenalty)),
        ("says.podium", static facts => facts.ValueOf("me.place") > 3),
        ("says.last-place", static facts => facts.ValueOf("me.place") < facts.ValueOf("me.class_cars")),
        ("says.rain-started", static facts => facts.Is("weather.rain", "no")),
        ("stays-dry", static facts => facts.ValueOf("weather.rain_chance_pct") >= 50),
        ("tyres-gone", static facts => facts.Entries.FindAll(entry => entry.Fact.Kind == FactKind.Share && entry.Subject.HasFlag(Subject.Tyres)) is { Count: > 0 } wheels && wheels.TrueForAll(wheel => wheel.Fact.Value >= StillGood)),
        ("says.repair-left", static facts => facts.Is("damage.fast_repair", "no")),
        ("says.repair-used", static facts => facts.Is("damage.fast_repair", "yes")),
        ("says.my-best", static facts => facts.ValueOf("me.last_lap_time") > facts.ValueOf("me.best_lap_time") + 0.05f),
    ];

    /// <summary>About the driver himself no news means no: nobody would keep these from him.</summary>
    private const Claim WouldBeKnown = Claim.HasPenalty | Claim.Disqualified | Claim.Punctured | Claim.EngineTrouble;

    /// <summary>What shows that a claim is not so. Of what is not here an AI may say what it thinks: "steady" is no opposite, and advice has none.</summary>
    private static Claim AgainstIt(Claim claim) => claim switch
    {
        Claim.Closing => Claim.Growing, Claim.Growing => Claim.Closing, Claim.Steady => Claim.Closing | Claim.Growing,
        Claim.MeFaster => Claim.HimFaster, Claim.HimFaster => Claim.MeFaster, Claim.Equal => Claim.MeFaster | Claim.HimFaster,
        Claim.InPits => Claim.NotInPits, Claim.NotInPits => Claim.InPits, Claim.Drying => Claim.Wetter | Claim.SteadyTrack, Claim.Wetter => Claim.Drying | Claim.SteadyTrack,
        Claim.RainsNow => Claim.RainOver, Claim.RainOver => Claim.RainsNow, Claim.Raining => Claim.StaysDry, Claim.StaysDry => Claim.Raining | Claim.RainsNow,
        Claim.TrackDry => Claim.TrackWet, Claim.TrackWet => Claim.TrackDry,
        Claim.ShortNow => Claim.Enough, Claim.Enough => Claim.ShortNow, Claim.BoxNow => Claim.StayOut, Claim.StayOut => Claim.BoxNow,
        Claim.Slicks => Claim.Wets, Claim.Wets => Claim.Slicks, Claim.Softs => Claim.Mediums | Claim.Hards | Claim.Wets, Claim.Mediums => Claim.Softs | Claim.Hards | Claim.Wets, Claim.Hards => Claim.Softs | Claim.Mediums | Claim.Wets,
        Claim.MyPaceUp => Claim.MyPaceDown, Claim.MyPaceDown => Claim.MyPaceUp, Claim.DriveThrough => Claim.StopAndGo, Claim.StopAndGo => Claim.DriveThrough,
        Claim.Damaged => Claim.NoDamage, Claim.NoDamage => Claim.Damaged, Claim.StopAgain => Claim.NoMoreStops, Claim.NoMoreStops => Claim.StopAgain, Claim.BoxNext => Claim.BoxLater,
        _ => Claim.None,
    };

    private const Claim KindsOfTyre = Claim.Slicks | Claim.Wets | Claim.Softs | Claim.Mediums | Claim.Hards;

    /// <summary>
    /// Reads one sentence of an AI. What is wrong with it is in the problems; when that is only a number whose right value is known and nothing follows from it,
    /// the text has the right one, otherwise it is empty and the sentence stays unsaid.
    /// </summary>
    private Checked CheckFreely(string sentence, bool brief)
    {
        var problems = new List<Problem>();
        sentence = CornerNumbers.Put(sentence, _sheet.Corners, _language);
        _facts = IndexFor(sentence);
        var (text, filled) = Slots.Fill(sentence, _facts, _speaker, _lexicon, problems, brief);
        if (problems.Count > 0) return new Checked("", [], problems);
        var read = new Sentence(text, _lexicon, _facts, filled);
        var (used, proofs, right) = (new List<Use>(), new List<Fact>(), new List<(Item Item, Fact Fact)>());
        var before = _before | _facts.CarsIn(_spokenOf);
        var said = before;
        foreach (var (items, _) in read.Clauses) said |= SubjectsOf(items) | CarsIn(items) | CarsByAction(items);
        var (answers, actor, isOther) = (_answers, Actor.Nobody, _isOther);
        for (var at = 0; at < read.Clauses.Count; at++)
        {
            var clause = read.Clauses[at];
            var view = Look(clause, before, answers);
            (isOther, var named) = SomebodyElse(clause, isOther);
            (before, answers) = (isOther || named != 0 ? view.About & ~Meaning.Who | named : view.About, false);
            if (clause.Starts) actor = Actor.Nobody;
            if (!isOther)
            {
                for (var i = 0; i < clause.Items.Count; i++) CheckNumber(read, at, i, view, said, used, problems, right);
                CheckOpposites(read, at, view, said, actor, proofs, problems);
            }
            if (actor == Actor.Nobody) actor = FirstActor(clause.Items);
            CheckNeverSaid(read, at, problems);
        }
        CheckPressure(read, problems);
        CheckStrangers(read, problems);
        if (problems.Count > 0 && (right.Count < problems.Count || read.Tokens.Exists(token => _lexicon["follows"].Contains(token.Text)))) return new Checked("", [], problems);
        Remember(before);
        (_answers, _isOther) = (false, isOther);
        var better = new StringBuilder(text);
        foreach (var (item, fact) in Enumerable.Reverse(right))
            if (_speaker.Say(fact, brief) is { } words) better.Remove(item.Start, item.End - item.Start).Insert(item.Start, item.Start == 0 ? Format.Capital(words) : After(text[..item.Start], words));
        return new Checked(SpeechText.Clean(better.ToString(), _language), [.. used.Select(use => use.Entry.Fact).Concat(right.Select(one => one.Fact)).Concat(proofs).Distinct()], problems);
    }

    private Subject AskedCar => _askedRow is null ? _askedCar : _facts.CarsIn([_askedRow]);

    /// <summary>"The second car behind you", "the car behind Popescu", and "he" after that: the facts do not say who it is, so they show nothing against it.</summary>
    /// <param name="wasOther">So it was in the clause before.</param>
    /// <returns>And who it is when the clause names him: "the car ahead of García is Larsen".</returns>
    private (bool IsOther, Subject Named) SomebodyElse(Clause clause, bool wasOther)
    {
        var items = clause.Items;
        if (Find(items, "somebody-else") is var (from, to))
        {
            var named = CarsIn([.. items[..from], .. items[to..]]);
            // "Is quicker than Popescu"
            if (Find(items, "than-him") is var (than, him)) named &= ~CarsIn(items[than..him]);
            return (named == 0, named);
        }
        if (!wasOther || CarsIn(items) != 0 || Find(items, "side-car") is not null) return default;
        return (Find(items, "he") is not null || Find(items, "him-object") is not null || (!clause.Starts && (SubjectsOf(items) & Meaning.Topic) == 0), Subject.None);
    }

    /// <summary>"On lap" and "lap thirty-two" are "on lap thirty-two".</summary>
    private static string After(string before, string words) => words.Split(' ', 2) is [var first, var rest] && before.TrimEnd().EndsWith(" " + first, StringComparison.OrdinalIgnoreCase) ? rest : words;

    /// <param name="right">Takes the numbers that are wrong and the fact they should have been.</param>
    private void CheckNumber(Sentence read, int at, int index, View view, Subject said, List<Use> used, List<Problem> problems, List<(Item, Fact)> right)
    {
        var clause = read.Clauses[at].Items;
        var item = clause[index];
        if (item.Fact is { } filled)
        {
            used.Add(new Use(filled, item.Start, item.End, Limit.Exactly));
            if (IsTurnedRound(filled, view)) problems.Add(new Problem(ProblemKind.Claim, read.Text[item.Start..item.End], $"{filled.Fact.Path} was {(filled.Subject.HasFlag(Subject.Lost) ? "lost, not won" : "won, not lost")}."));
        }
        if (item.Number is not { } number) return;
        var words = read.Text[item.Start..item.End];
        if (number.Meanings is [{ Kind: FactKind.Name }, ..] || (number.Parts is [var car, ..] && car.Can(FactKind.Name)))
        {
            var digits = number.Parts.Count > 0 ? number.Parts[0].Digits : number.Digits;
            if (!_facts.IsInField(digits)) problems.Add(new Problem(ProblemKind.Name, words, "There is no such car in this session."));
            return;
        }
        // "Relative shows nine cars now" when he has just set it to seven.
        if (_hasChange && clause.Exists(word => _facts.IsChanged(word.Word)) && _facts.Entries.FindAll(entry => entry.Fact.Kind == FactKind.Setting && entry.Fact.Path.StartsWith("program_", StringComparison.Ordinal) && entry.Fact.Text.Any(char.IsAsciiDigit)) is { Count: > 0 } settings
            && !settings.Exists(entry => number.Meanings.Any(meaning => Matching.Fits(meaning, entry.Fact, number.Limit, out _))))
        {
            problems.Add(new Problem(ProblemKind.Number, words, "The setting has another value now."));
            return;
        }
        var near = Near(view, clause, index);
        var support = Support(number, near, said);
        // "Thirty-two laps of fuel are missing" has the words of the fuel that is left, and yet it is right.
        if (WrongFor(read, at, index, view, near) is var (fact, isSure) && (support is null || (support.Subject & Meaning.Topic & view.About) == 0 && (support.Cars & view.Cars) == 0))
        {
            problems.Add(new Problem(ProblemKind.Number, words, $"{fact.Path} is {(fact.Kind == FactKind.LapTime ? FactSheet.LapTime(fact.Value) : fact.Value.ToString("0.###"))}."));
            if (isSure && OtherEnd(read, at, index) is null && SaysOfWhat(read, at)) right.Add((item, fact));
        }
        else if (support is not null) used.Add(new Use(support, item.Start, item.End, number.Limit));
    }

    /// <summary>
    /// The clause says itself whom or what it means, or the one before it is "car ahead". "P3, eighteen seconds up the road" does not: whom that is about is only our
    /// guess, and a sentence that is not said is better than one with a wrong number in it.
    /// </summary>
    private bool SaysOfWhat(Sentence read, int at)
    {
        var clause = read.Clauses[at].Items;
        return FirstActor(clause) != Actor.Nobody || (_answers && _askedActor == Actor.Me) || Find(clause, "me") is not null || (SubjectsOf(clause) & ~Meaning.Who) != 0
            || clause.Exists(item => _lexicon["gaps"].Contains(item.Word) || IsKind(item, FactKind.LapNumber))
            || (at > 0 && !read.Clauses[at].Starts && (IsOnlyCar(read.Clauses[at - 1].Items) || Find(read.Clauses[at - 1].Items, "side-car") is not null));
    }

    /// <summary>The fact this number states wrongly, or null when it states none or is close enough.</summary>
    private Wrong? WrongFor(Sentence read, int at, int index, View view, View near)
    {
        var clause = read.Clauses[at].Items;
        var number = clause[index].Number!;
        var end = OtherEnd(read, at, index);
        // "Three to four seconds" stands where "four seconds" would.
        if (clause.FindIndex(item => item.Number is { } first && first == end) is >= 0 and var start && start < index) (clause, index) = ([.. clause[..start], .. clause[index..]], start);
        // "One slow lap from now and you're P9."
        var isSupposed = IsSupposed(read, at, index) || _asksLater && Find(clause, "by-now") is null || Find(clause, "wish") is not null || Find(clause, "by-now") is null && SentenceAround(read, at).TakeWhile(part => part != read.Clauses[at]).Append(read.Clauses[at]).Any(part => Find(part.Items, "to-come") is not null);
        // A lap time is no gap and no share of an hour.
        var isLap = number.Meanings is [{ Kind: FactKind.LapTime }, ..];
        // "Last lap, one forty-three two", "car behind, two point four" and "one stop, on lap 32" are one thing.
        const int most = 8;
        List<Item>? joined = at > 0 && !read.Clauses[at].Starts && read.Clauses[at - 1].Items is { Count: <= most } named && Stands(clause, index, "says.alone")
            && !named.Exists(item => item.Number is { Counts: not Counted.Stops } other && !other.Can(FactKind.Name)) ? [.. named, .. clause] : null;
        // "A one forty-nine nine, that's your best."
        List<Item>? onward = isLap && at + 1 < read.Clauses.Count && read.Clauses[at + 1] is { Starts: false, Items: { Count: <= most } rest } && !rest.Exists(item => item.Number is not null) ? [.. clause, .. rest] : null;
        var (alone, together) = (WhoseIs(clause), joined is null ? default : WhoseIs(joined));
        var isNamedGap = joined is not null && (CarsIn(joined) != 0 || SideOf(SubjectsOf(joined[..^clause.Count])) != 0);
        foreach (var state in States)
        {
            if (isSupposed && !state.Always) continue;
            var isAlone = Stands(clause, index, state.Words) || onward is not null && state.Words == "says.best-lap" && Stands(onward, index, state.Words);
            if (!isAlone && !(joined is not null && Stands(joined, joined.Count - clause.Count + index, state.Words)) && !(state.Words == "says.gap" && (isNamedGap || (_asksGap || _asksTrend && !number.Bare) && Stands(clause, index, "says.it")))) continue;
            var whose = isAlone || joined is null ? alone : together;
            // "Your last lap was" is how it was, everything else is about now.
            if (!state.Always && state.Words is not ("says.last-lap" or "says.best-lap" or "says.lap" or "says.did") && Find(clause, "past") is not null) continue;
            if (state.Words == "says.rate" && Find(clause, "somewhere") is not null) continue;
            // "Two laps of fuel, so about ten litres" is what he shall put in.
            if (state.Words == "says.fuel" && SentenceAround(read, at).Exists(part => part.Items.Exists(item => IsKind(item, FactKind.Litres) && item.Number is { } litres && !litres.Meanings.Any(meaning => Math.Abs(meaning.Value - _facts.ValueOf("fuel.left_l")) < 1.5)))) continue;
            if (state.Words == "says.gap")
            {
                if (IsSomebody(read, clause[index].Start, number)) continue;
                // "Two tenths up in sector one" is no gap.
                if (near.PerLap || view.Own.HasFlag(Subject.AfterStop) || number.Can(FactKind.SecondsPerLap) || Find(clause, "somewhere") is not null || Stands(clause, index, "relative")) continue;
                if (GapBetween(read, at, clause, index, view) is { } apart) return float.IsNaN(apart) || IsClose(number, new Fact("", FactKind.Seconds, apart, "", Trust.Measured), state) || IsBetweenTwo() ? null : new Wrong(new Fact("gap between them", FactKind.Seconds, apart, "", Trust.Measured), false);
            }
            // "If I stop now, where do I come out?" "P14, four seconds behind Svensson."
            if (_asksWhatIf && (state.Words == "says.place" || (state.Words == "says.gap" && !(whose.IsHis && Find(clause, "states") is not null))) && Find(clause, "by-now") is null) continue;
            // "So you drop to the back, P14."
            if (state.Words == "says.place" && !whose.IsHis && Find(clause, "by-now") is null && SentenceAround(read, at).TakeWhile(part => part != read.Clauses[at]).Any(part => SubjectsOf(part.Items).HasFlag(Subject.AfterStop))) continue;
            // "So P10 in two laps, and twenty seconds behind Keller."
            if (state.Words is "says.place" or "says.gap" && SentenceAround(read, at).TakeWhile(part => part != read.Clauses[at]).Append(read.Clauses[at]).Any(part => Find(part.Items, "in-laps") is not null)) continue;
            // "You fell from sixth to eleventh", and "third" when he has asked for the gear.
            // And "on pace you're a P7" is what he could be.
            if (state.Words == "says.place" && (Find(clause, "on-pace") is not null || (_asksGear && clause.Count <= 2) || (Stands(clause, index, "came-from") && clause.Skip(index + 1).Any(item => item.Number?.Can(FactKind.Place) == true)))) continue;
            if (state.Words == "says.comes-out" && !_asksAboutNow && !SentenceAround(read, at).Exists(part => IsCondition(part.Items) && Find(part.Items, "asks.now") is not null && (SubjectsOf(part.Items) & (Subject.Stop | Subject.AfterStop)) != 0) || state.Words == "says.speed" && !_asksPitSpeed || state.Words == "says.box-on" && _asksWhatIf || state.Words is "says.laps" or "says.number" && !_asksLaps) continue;
            var meant = _facts.Entries.FindAll(entry => !float.IsNaN(entry.Fact.Value) && (!isLap || entry.Fact.Kind == FactKind.LapTime) && state.IsIt(entry, whose) && number.Meanings.Any(meaning => Matching.SameKind(meaning, entry.Fact)));
            if (meant.Count == 0) continue;
            if (meant.Exists(entry => Is(entry.Fact)) || FitsSomebody(read, at, state, clause, Is) || state.Words switch
            {
                // "Costa leads, Keller is 3.8 back."
                "says.gap" => IsBetweenTwo(),
                "says.box-on" or "says.on-lap" => IsInWindow(number, 0), "says.stop-in" => IsInWindow(number, _facts.ValueOf("session.lap")), "says.place" => IsOnTheRoad(clause, number), "says.minutes" => IsSoManyLaps(read, at, number),
                "says.did" => number.Meanings.Any(meaning => meaning.Value > meant[0].Fact.Value),
                // "When do I refuel?" "In twelve laps."
                "says.lasts" => number.Meanings.Any(meaning => Math.Abs(meaning.Value - _facts.ValueOf("stop.in_laps")) <= 1),
                // "Sixteen laps left" are those to the stop, or in the tank.
                "says.left" => _facts.Entries.Exists(entry => entry.Fact.Path is "stop.in_laps" or "fuel.left_laps" or "energy.left_laps" && number.Meanings.Any(meaning => Math.Abs(meaning.Value - entry.Fact.Value) < 0.6)), _ => false,
            }) return null;
            // "Best lap 1:49.9 against your 1:50.9": the first is somebody else's.
            if (isLap && clause.Count(item => IsKind(item, FactKind.LapTime)) > 1 && _sheet.Facts.Any(fact => fact.Kind == FactKind.LapTime && Is(fact))) return null;
            var best = (_question.HasFlag(Subject.Net) ? meant.Find(entry => entry.Subject.HasFlag(Subject.Net)) : null) ?? meant[0];
            // "He's three seconds ahead", and he can be one of two.
            return new Wrong(best.Fact, state.IsSure && (best.Cars == 0 && (best.Fact.Path.StartsWith("me.", StringComparison.Ordinal) || best.Fact.Path == "stop.on_lap") || meant.TrueForAll(entry => Math.Abs(entry.Fact.Value - best.Fact.Value) < 0.06)));

            // "Žukov's a tenth ahead, Costa three behind."
            bool Is(Fact fact) => IsClose(number, fact, state) || (number.Bare && fact.Kind == FactKind.Seconds && SaysTenths(read, at) && number.Meanings.Any(meaning => Math.Abs((meaning.Value / 10) - fact.Value) < 0.06)) || (end is not null && (IsClose(end, fact, state) || IsBetween(number, end, fact)));
        }
        return Reckoned(clause, index, view) is { } spare && !isSupposed && Find(clause, "past") is null && !number.Meanings.Any(meaning => Math.Abs(meaning.Value - spare.Value) <= 1.5 + (meaning.Step / 2)) ? new Wrong(spare, false) : null;

        // Of those the sentence names.
        bool IsBetweenTwo() => PairsIn(SentenceAround(read, at).Aggregate(Subject.None, (all, part) => all | CarsIn(part.Items)))
            .Any(apart => number.Meanings.Any(meaning => meaning.Kind is null or FactKind.Seconds && Math.Abs(meaning.Value - apart) <= Math.Max(0.15, apart * 0.06) + (meaning.Step / 2)));

        Whose WhoseIs(List<Item> items)
        {
            var (corners, laps) = (items.FindAll(IsCorner), items.FindAll(item => item.Number?.Can(FactKind.LapNumber) == true));
            // "How is Moreau doing?" "P3, eighteen seconds up the road."
            var isAsked = _answers && _askedActor == Actor.Other && AskedCar != 0 && FirstActor(items) == Actor.Nobody && Find(items, "me") is null;
            return new Whose(isAsked && (view.OwnCars & ~_facts.Same(AskedCar)) == 0 ? AskedCar : items != clause && CarsIn(items) is not Subject.None and var cars ? cars : view.OwnCars != 0 ? view.OwnCars : view.Cars, isAsked || FirstActor(items) == Actor.Other, items == clause ? view.Own : view.Own | SubjectsOf(items), view.About,
                corners is [{ Number: { } corner }] ? (int)corner.Meanings[0].Value : 0, laps is [{ Number: { } lap }] ? (int)lap.Meanings[0].Value : 0, _answers ? _question : Subject.None,
                _answers ? SentenceAround(read, at).TakeWhile(part => part != read.Clauses[at]).Aggregate(view.Own, (all, part) => all | SubjectsOf(part.Items)) : view.About);
        }
    }

    /// <summary>
    /// "The four in front of him" are cars, and "the 164 behind you" is one: in Portuguese and Spanish the article alone makes a car of a number. In "está a 6,1" the little word
    /// says how far, and "the 9.5 behind you" has tenths, which no car has.
    /// </summary>
    private bool IsSomebody(Sentence read, int start, FoundNumber number) => number.Meanings is { Count: > 0 } all && all.All(meaning => meaning.Kind is null or FactKind.Name && meaning.Value == Math.Floor(meaning.Value))
        && IsAfterArticle(read, start) && !read.Text[..start].TrimEnd().EndsWith(" a", StringComparison.OrdinalIgnoreCase);

    private bool SaysTenths(Sentence read, int at) => SentenceAround(read, at).Exists(part => part.Items.Exists(item => item.Number is { Bare: false } other && other.Meanings.Any(meaning => meaning.Kind == FactKind.Seconds && meaning.Value is > 0 and < 1)));

    /// <summary>"Five laps to spare": what is in the tank against what is to go. No fact says it when it is just about enough.</summary>
    private Fact? Reckoned(List<Item> clause, int index, View view)
    {
        var topic = ((_answers ? _question : Subject.None) | view.About) & Meaning.Topic;
        var tank = topic & (Subject.Fuel | Subject.Energy);
        // With a stop to come it is the margin of the plan.
        if (_facts.ValueOf("stop.stops_left") > 0 || (topic != 0 && tank == 0) || (view.Own & (Subject.Tyres | Subject.Stop)) != 0 || !Stands(clause, index, "says.spare")) return null;
        // "You've got three laps in hand" when the next one is three laps down.
        if (_facts.Entries.Exists(entry => entry.Fact.Path.EndsWith("apart_laps", StringComparison.Ordinal) && Is(entry.Fact.Value))) return null;
        var spare = _facts.ValueOf(tank == Subject.Energy ? "energy.left_laps" : "fuel.left_laps") - _facts.ValueOf("session.to_go_laps");
        // The strategist keeps a reserve, so with his number it is right as well. And more than there is in the tank is something else: "that leaves 33 laps".
        return float.IsNaN(spare) || clause[index].Number!.Meanings.Any(meaning => meaning.Value > _facts.ValueOf(tank == Subject.Energy ? "energy.left_laps" : "fuel.left_laps")) || Is(_facts.ValueOf("fuel.spare_laps")) || Is(_facts.ValueOf("energy.spare_laps")) ? null : new Fact("laps to spare", FactKind.Laps, spare, "", Trust.Estimated);

        bool Is(float known) => clause[index].Number!.Meanings.Any(meaning => Math.Abs(meaning.Value - known) <= 1);
    }

    /// <summary>"Costa, five seconds ahead of Keller": the gap between two others, NaN when nobody knows it. Null when it is one of the driver's own.</summary>
    private float? GapBetween(Sentence read, int at, List<Item> clause, int index, View view)
    {
        var named = CarsIn(clause[..index]);
        if (named == 0 && at > 0 && !read.Clauses[at].Starts && IsOnlyCar(read.Clauses[at - 1].Items)) named = CarsIn(read.Clauses[at - 1].Items);
        if (named != 0 && Stands(clause, index, "says.apart-him"))
        {
            // "Who is behind Popescu?" "Dubois, 1.7 behind him", and "Larsen leads, with Müller three seconds behind him". And "another car is seven tenths behind them": who they are, nobody can tell.
            var him = CarBefore(read, at, named);
            return IsOneCar(him) && (_facts.Same(him) & named) == 0 ? Math.Abs(From(named) - From(him)) : float.NaN;
        }
        if (!Stands(clause, index, "says.apart")) return null;
        var (one, other) = (named, CarsIn(clause[(index + 1)..]));
        // "Larsen and Müller fight for P8, three seconds in front of García."
        if (one == 0 && at > 0 && !read.Clauses[at].Starts && FirstActor(clause[..index]) == Actor.Nobody && FirstActor(read.Clauses[at - 1].Items) != Actor.Me) one = CarsIn(read.Clauses[at - 1].Items);
        if (one == 0 && FirstActor(clause[..index]) == Actor.Other) one = CarBefore(read, at, _facts.Same(other));
        // "Tá 13 atrás do Keller": he, or the driver himself.
        if (one == 0 && index > 0 && _lexicon["his-verb"].Contains(clause[0].Word) && !clause[index].Number!.Meanings.Any(meaning => Math.Abs(meaning.Value - Math.Abs(From(other))) < 0.25)) one = CarBefore(read, at, _facts.Same(other));
        return one == 0 || other == 0 || (_facts.Same(one) & other) != 0 ? null : Math.Abs(From(one) - From(other));
    }

    /// <summary>Who was spoken of last, in this sentence or before it.</summary>
    private Subject CarBefore(Sentence read, int at, Subject except)
    {
        var here = SentenceAround(read, at).TakeWhile(part => part != read.Clauses[at]).Select(part => CarsIn(part.Items) & ~except).LastOrDefault(cars => cars != 0);
        return here != 0 ? here : (_before | _facts.CarsIn(_spokenOf)) & Meaning.Who & ~except;
    }

    /// <summary>The seconds from the driver to a car. Those behind him count below nothing.</summary>
    private float From(Subject cars) => _facts.Entries.Find(entry => (entry.Cars & cars) != 0 && !entry.Subject.HasFlag(Subject.AfterStop) && entry.Fact.Path.EndsWith("gap_s", StringComparison.Ordinal)) is { } gap
        ? (_facts.SidesOf(cars) & (Subject.Behind | Subject.RoadBehind)) != 0 ? -gap.Fact.Value : gap.Fact.Value : float.NaN;

    private bool IsOneCar(Subject cars) => System.Numerics.BitOperations.IsPow2((ulong)cars) || _facts.Same(cars) == _facts.Same((Subject)((ulong)cars & (~(ulong)cars + 1)));

    /// <summary>The seconds between each two of these cars.</summary>
    private IEnumerable<float> PairsIn(Subject cars)
    {
        var all = Enum.GetValues<Subject>().Where(car => System.Numerics.BitOperations.IsPow2((ulong)car) && (car & cars & Meaning.Who) != 0).ToArray();
        return from one in all from other in all where one < other select Math.Abs(From(one) - From(other));
    }

    /// <summary>"On the road you're P6 right now", while two of those ahead stand in their boxes.</summary>
    private bool IsOnTheRoad(List<Item> clause, FoundNumber number)
    {
        if (Find(clause, "on-road") is null) return false;
        var away = _sheet.Facts.Count(fact => fact.Text is "lane" or "box" && fact.Path.StartsWith("field_", StringComparison.Ordinal) && fact.Path.EndsWith(".pits", StringComparison.Ordinal)
            && _sheet.Facts.Any(side => side.Text == "ahead" && side.Path == fact.Path[..^"pits".Length] + "side"));
        return number.Meanings.Any(meaning => meaning.Value < _facts.ValueOf("me.place") && meaning.Value >= _facts.ValueOf("me.place") - away);
    }

    /// <summary>"Eight laps, that's fifteen minutes."</summary>
    private bool IsSoManyLaps(Sentence read, int at, FoundNumber number) => _lapSeconds > 0 && SentenceAround(read, at).Exists(part => part.Items.Exists(item => item.Number is { } laps && laps.Can(FactKind.Laps)
        && number.Meanings.Any(minutes => laps.Meanings.Any(lap => Math.Abs((lap.Value * _lapSeconds / 60) - minutes.Value) <= Math.Max(1.5, minutes.Value * 0.15)))));

    /// <summary>"P6." and "fourteen seconds ahead.": when a clause does not say whom it means, it is right as soon as it is so of anybody it can mean.</summary>
    private bool FitsSomebody(Sentence read, int at, State state, List<Item> clause, Func<Fact, bool> isClose)
    {
        // "Popescu, Yılmaz and García, all in four seconds."
        if (state.Words == "says.gap" && at > 0 && !read.Clauses[at].Starts && IsOnlyCar(read.Clauses[at - 1].Items)
            && _facts.Entries.Exists(entry => (entry.Cars & CarsIn(read.Clauses[at - 1].Items)) != 0 | (at > 1 && IsOnlyCar(read.Clauses[at - 2].Items) && (entry.Cars & CarsIn(read.Clauses[at - 2].Items)) != 0) && entry.Fact.Path.EndsWith("gap_s", StringComparison.Ordinal) && isClose(entry.Fact))) return true;
        if (CarsIn(clause) != 0 || FirstActor(clause) != Actor.Nobody) return false;
        // "García, P10", "Müller started fifth and is in eighth".
        var cars = SentenceAround(read, at).Where(part => IsOnlyCar(part.Items) || read.Clauses.IndexOf(part) < at).Aggregate(Subject.None, (all, part) => all | CarsIn(part.Items));
        if (state.Words == "says.place" && _facts.Entries.Exists(entry => entry.Fact.Kind == FactKind.Place && (entry.Cars & _facts.Same(cars)) != 0 && isClose(entry.Fact))) return true;
        // "Car behind, three point eight." and the answer to "gap ahead?" do say whom.
        var side = SideOf(SubjectsOf(clause));
        if (state.Words == "says.gap" && side == 0 && clause.Exists(item => _lexicon["gaps"].Contains(item.Word))) return _sheet.Facts.Any(fact => fact.Path is "ahead.gap_s" or "behind.gap_s" && isClose(fact));
        if (state.Words == "says.gap" && (side == 0 || (_question & Meaning.Who) != 0 || (_answers && AskedCar != 0) || SentenceAround(read, at).Exists(part => part.Items != clause && (CarsIn(part.Items) | SubjectsOf(part.Items) & Meaning.Who) != 0))) return false;
        return _sheet.Facts.Any(fact => state.Words switch
        {
            "says.place" => fact.Path is "me.place_all" or "me.net_place" or "me.grid_place" or "stop.now_place",
            // "Energy to a hundred percent" is for the stop.
            "says.energy" => fact.Path == "energy.fill_to_pct",
            // "P11 and 35 seconds back" is the driver himself.
            "says.gap" => fact.Path.EndsWith(".gap_s", StringComparison.Ordinal) && ((side & Subject.Behind) != 0 || !IsBehind(fact.Path[..^".gap_s".Length])),
            _ => false,
        } && isClose(fact));

        bool IsBehind(string car) => car.EndsWith("behind", StringComparison.Ordinal) || _sheet.Facts.Any(fact => fact.Path == car + ".side" && fact.Text == "behind");
    }

    /// <summary>"One to two seconds", "3-4 laps": the other end of a range, null when the number stands alone.</summary>
    private FoundNumber? OtherEnd(Sentence read, int at, int index)
    {
        var item = read.Clauses[at].Items[index];
        // A dash ends a clause.
        foreach (var part in read.Clauses.GetRange(Math.Max(0, at - 1), Math.Min(read.Clauses.Count, at + 2) - Math.Max(0, at - 1)))
            foreach (var other in part.Items)
                if (other.Number is { } number && other.Start != item.Start && read.Text[Math.Min(item.End, other.End)..Math.Max(item.Start, other.Start)].Trim().ToLowerInvariant() is var between
                    && _lexicon["range"].Contains(between) && !_lexicon.Numbers.And.Contains(between)) return number;
        return null;
    }

    private static bool IsBetween(FoundNumber one, FoundNumber other, Fact fact) => one.Meanings.Any(low => Matching.SameKind(low, fact) && other.Meanings.Any(high => Matching.SameKind(high, fact) && (low.Value - fact.Value) * (high.Value - fact.Value) <= 0));

    private static bool IsInTheCar(Whose whose) => !whose.IsHis && (whose.Own & OtherAmounts) == 0;

    /// <summary>Of the fuel or of the energy, whichever he speaks of: "energy for fifteen laps" is not put right with the laps of the fuel.</summary>
    private static bool IsOfTheTank(FactEntry entry, Whose whose, string key)
    {
        const Subject both = Subject.Fuel | Subject.Energy;
        var topic = (whose.Own & both) != 0 ? whose.Own & both : whose.About & both;
        return entry.Fact.Path == $"fuel.{key}" ? topic != Subject.Energy : entry.Fact.Path == $"energy.{key}" && topic != Subject.Fuel;
    }

    private static bool IsOf(FactEntry entry, Whose whose, string ending) => (entry.Cars & whose.Cars) != 0 && !entry.Subject.HasFlag(Subject.AfterStop) && entry.Fact.Path.EndsWith(ending, StringComparison.Ordinal);

    /// <summary>The words around this number are those of the list, and no other number stands before it among them.</summary>
    private bool Stands(List<Item> clause, int number, string list)
    {
        foreach (var pattern in _lexicon.Patterns(list))
            for (var from = Math.Max(0, number - 8); from <= number; from++)
                if (pattern.Match(clause, from, _otherCar) is var to && to > number && !clause[from..number].Exists(item => item.Number is { } other && !other.Can(FactKind.Name) && !other.Can(FactKind.Corner) && !other.Can(FactKind.Place) && !other.Can(FactKind.LapNumber) && other.Counts != Counted.Stops)) return true;
        return false;
    }

    private static bool IsClose(FoundNumber number, Fact fact, State state)
    {
        foreach (var meaning in number.Meanings)
        {
            if (Matching.Fits(meaning, fact, number.Limit, out var off)) return true;
            if (off == double.MaxValue) continue;
            var slack = Math.Max(state.Slack, state.Share * Math.Abs(fact.Value)) + (meaning.Step / 2) + 0.001;
            if (off <= (number.Limit == Limit.About ? slack * 1.5 : slack) || (number.Limit == Limit.AtMost && fact.Value < meaning.Value) || (number.Limit == Limit.AtLeast && fact.Value > meaning.Value)) return true;
        }
        return false;
    }

    /// <summary>Any lap between the first and the last one on which he can stop is part of the plan.</summary>
    /// <param name="now">The lap from which it counts.</param>
    private bool IsInWindow(FoundNumber number, float now) => number.Meanings.Any(meaning => now + meaning.Value >= _facts.ValueOf("stop.from_lap") && now + meaning.Value <= _facts.ValueOf("stop.to_lap"));

    /// <summary>It is about what could be: "you would come out fourth", or what follows an "if" in the same sentence.</summary>
    /// <param name="from">Where it begins. Only a "can" before that belongs to it: "a stop and go that you can serve later" is one, and "you can go to the end" claims it.</param>
    private bool IsSupposed(Sentence read, int at, int from = int.MaxValue)
    {
        if (Find(read.Clauses[at].Items, "maybe") is not null || Find(read.Clauses[at].Items, "can") is var (first, _) && first < from) return true;
        for (var i = at; i >= 0; i--)
        {
            // "You would fall to P14, four seconds back."
            if (IsCondition(read.Clauses[i].Items) || (i < at && Find(read.Clauses[i].Items, "would") is not null && FirstActor(read.Clauses[at].Items) == Actor.Nobody)) return true;
            if (read.Clauses[i].Starts) break;
        }
        return false;
    }

    /// <summary>Directions, conditions and orders: wrong when the facts show the opposite and nothing shows that it is so.</summary>
    private void CheckOpposites(Sentence read, int at, View view, Subject said, Actor before, List<Fact> proofs, List<Problem> problems)
    {
        var clause = read.Clauses[at].Items;
        var isSupposed = IsSupposed(read, at);
        if (!isSupposed) CheckWhere(read, at, view.About, before, problems);
        if (!isSupposed && FirstActor(clause) != Actor.Other)
            foreach (var (words, isWrong) in Statements)
                // "Last lap, one forty-three two" is the lap before.
                if (Find(clause, words) is var (start, end) && !IsNegated(clause, start) && isWrong(_facts)
                    && !(words == "says.final-lap" && SentenceAround(read, at).Exists(part => part.Items.Exists(item => item.Number?.Bare == true || IsKind(item, FactKind.LapTime))))) Add(start, end, "The facts say otherwise.");
        var claims = ClaimsOf(clause);
        // "Who is quicker?" "You, by three tenths."
        var saysWho = _askedWhoIsFaster && _answers && at == 0 && claims.Count == 0 && clause.Count <= 2 && FirstActor(clause) == Actor.Me;
        if (saysWho) claims.Add(new Found<Claim>(Claim.FasterNow, 0, clause.Count, 1));
        // "Stay on the wets, they are still faster."
        if (at > 0 && !read.Clauses[at].Starts && Find(clause, "they") is var (they, _) && ClaimsOf(read.Clauses[at - 1].Items).Find(claim => (claim.Meaning & KindsOfTyre) != 0) is { To: > 0 } tyre) claims.Add(tyre with { From = they, To = they + 1 });
        if (Find(clause, "says.still-out") is var (first, last)) claims.Add(new Found<Claim>(Claim.NotInPits, first, last, 1));
        // "You took two tenths out of him on the last lap": what has become of the gap in five laps says nothing against that.
        var isOfSomeLaps = Find(clause, "some-laps") is not null;
        foreach (var (word, from, to, _) in claims)
        {
            // An order holds whatever else the sentence says, unless he calls it his own opinion.
            var isOrder = word is Claim.BoxNow or Claim.StayOut or Claim.BoxNext;
            if (isOrder ? Find(clause, "maybe") is not null || IsCondition(clause) || FirstActor(clause[..from]) == Actor.Other || SentenceAround(read, at).Exists(part => Find(part.Items, "my-view") is not null)
                : IsSupposed(read, at, from) || ((word & WouldBeKnown) == 0 && Find(clause, "past") is not null)) continue;
            if (word is Claim.Closing or Claim.Growing or Claim.Steady or Claim.Gaining or Claim.Losing && IsAdvice(clause, from)) continue;
            if (word is Claim.Closing or Claim.Growing or Claim.Steady && view.Names == 0 && IsOfHisTimes(read, at, view.Own, from, to)) continue;
            // "Two km/h quicker in the middle": how fast somebody goes through a corner is not whose laps are quicker. A speed further away is something else, that of the wind or of the pit lane.
            if (word is Claim.FasterNow or Claim.SlowerNow && view.Names == 0 && clause[Math.Max(0, from - 1)..Math.Min(clause.Count, to + 1)].Exists(item => IsKind(item, FactKind.Speed))) continue;
            // "The target brakes where you do and is only a bit quicker", "you brake like the target, only a bit slower": the second half does not say which of the two it means.
            var isAfterTarget = FirstActor(clause) == Actor.Nobody && at > 0 && !read.Clauses[at].Starts && Find(read.Clauses[at - 1].Items, "the-target") is not null;
            if (word is Claim.FasterNow or Claim.SlowerNow && isAfterTarget && Find(clause, "the-target") is null) continue;
            if (word is Claim.FasterNow or Claim.SlowerNow && Find(clause, "the-target") is not null)
            {
                // The target lap is no car. Where he loses time to it, it is the quicker one.
                var needed = ActorOf(clause, from, to) == Actor.Me == (word == Claim.FasterNow) == !IsNegated(clause, from) ? Claim.MeFaster : Claim.HimFaster;
                var ofTarget = _facts.Entries.FindAll(entry => entry.Cars == 0 && (entry.Proves & (Claim.MeFaster | Claim.HimFaster)) != 0);
                if (ofTarget.Count > 0 && !ofTarget.Exists(entry => (entry.Proves & needed) != 0)) Add(from, to, "The facts about the target lap say otherwise.");
                continue;
            }
            var cars = (word & KindsOfTyre) != 0 && view.OwnCars == 0 && FirstActor(clause) == Actor.Other ? view.Cars : (word & OursUnlessNamed) != 0 ? view.OwnCars : view.Cars != 0 ? view.Cars : System.Numerics.BitOperations.IsPow2((ulong)(said & Meaning.Who)) ? said & Meaning.Who : Subject.None;
            // In a lesson "he" is nobody, and time lost somewhere is no gap that grows.
            if ((word & (AboutOneCar | Claim.FasterNow | Claim.SlowerNow | Claim.Gaining | Claim.Losing)) != 0 && view.Names == 0
                && (_isLesson || word is Claim.Gaining or Claim.Losing && FirstActor(clause) != Actor.Other && Find(clause, "him-object") is null && !clause.Exists(item => IsKind(item, FactKind.SecondsPerLap)))) continue;
            // "While Tanaka and Keller stand still you gain": not on them.
            if (word is Claim.Gaining or Claim.Losing && ActorOf(clause, from, to) == Actor.Me && Find(clause[to..], "him-object") is null && !clause.Exists(item => IsKind(item, FactKind.SecondsPerLap))) continue;
            var isRanked = (word & KindsOfTyre) != 0 && claims.Exists(other => other.Meaning is Claim.FasterNow or Claim.SlowerNow);
            // "Slicks are worth six seconds" does not say that they are on the car.
            if ((word & KindsOfTyre) != 0 && !isRanked && !EndsAt(clause, "runs-on", from)) continue;
            // "Mind your speed in the box."
            const int aFewWords = 3;
            if (word == Claim.InPits && view.Names == 0 && FirstActor(clause) == Actor.Nobody && clause.Count > aFewWords) continue;
            // "Has stopped" is no place where he is now, see CheckWhere.
            if (word == Claim.InPits && Find(clause, "says.has-stopped") is not null && _facts.Entries.Exists(entry => (entry.Cars & cars) != 0 && entry.Fact.Path.EndsWith(".stops", StringComparison.Ordinal))) continue;
            if (word is Claim.FasterNow or Claim.SlowerNow && (Find(clause, "somewhere") is not null || claims.Exists(other => (other.Meaning & KindsOfTyre) != 0))) continue;
            // "Both are slower than García."
            if (word is Claim.FasterNow or Claim.SlowerNow && Find(clause, "than-him") is not null && FirstActor(clause) != Actor.Me) continue;
            // "Dubois, 1.7 behind him and a bit quicker": than him, and not than the driver.
            if (word is Claim.FasterNow or Claim.SlowerNow && at > 0 && !read.Clauses[at].Starts && read.Clauses[at - 1].Items is var pair && Find(pair, "says.apart-him") is not null && FirstActor(pair) != Actor.Me) continue;
            // Short of what, and enough for what?
            // "With 104 litres you make it" is about the stop.
            if (word == Claim.Enough && SentenceAround(read, at).Exists(part => part.Items.Exists(item => IsKind(item, FactKind.Litres)))) continue;
            if (word is Claim.ShortNow or Claim.Enough && ((view.Own & (Subject.Stop | OtherAmounts & ~Subject.Short)) != 0 || (word == Claim.Enough ? Find(clause, "to-end") is null : (view.About & (Subject.Fuel | Subject.Energy)) == 0 && Find(clause, "says.short") is null))) continue;
            // A car with a gap in seconds is on the same lap and still races.
            if (word == Claim.Disqualified && _asksMay) continue;
            if ((word & WouldBeKnown) != 0 || (word & (Claim.LapApart | Claim.Retired)) != 0 && _facts.Entries.Exists(entry => (entry.Cars & cars) != 0 && entry.Fact.Path.EndsWith("gap_s", StringComparison.Ordinal)))
            {
                if (!IsNegated(clause, from) && Find(clause, "one-more") is null && Find(clause, "to-come") is null && Shown(word) is null) Add(from, to, "Nothing in the facts shows this, and it would stand there.");
                continue;
            }
            var who = saysWho ? Actor.Me : ActorOf(clause, from, to) is not Actor.Nobody and var actor ? actor : before;
            // "Rossi?" "5.7 back and taking three tenths a lap."
            if (who == Actor.Nobody && _answers) who = _askedActor;
            // "Você tá sete décimos atrás e tira meio segundo por volta": his verb is that of "you" too.
            if (before == Actor.Me && !read.Clauses[at].Starts && FirstActor(clause) == Actor.Nobody && Find(clause, "you-object") is null && Find(clause, "him-object") is null) who = Actor.Me;
            var claim = isRanked ? word : Resolve(word, who, Find(clause, "him") is not null, cars, view, clause);
            if (isRanked && claims.Exists(other => other.Meaning == Claim.SlowerNow)) claim ^= Claim.Slicks | Claim.Wets;
            if (claim == Claim.None || ((claim & AboutOneCar) != 0 && cars == 0)) continue;
            var negated = !isOrder && IsNegated(clause, from);
            // "It's not raining" is about now, whatever is on the way.
            if (negated && claim == Claim.Raining) (claim, negated) = (Claim.RainOver, false);
            var (shown, against) = (Shown(claim), Shown(AgainstIt(claim)));
            // "Keller is catching you", three laps down and slower.
            if (claim == Claim.Closing && !negated && Shown(Claim.Closing | Claim.Growing | Claim.Steady) is null) against = Shown((_facts.SidesOf(cars) & (Subject.Behind | Subject.RoadBehind)) != 0 ? Claim.MeFaster : Claim.HimFaster);
            if (word is Claim.Gaining or Claim.Losing) shown ??= Shown(who == Actor.Other == (word == Claim.Losing) ? Claim.MeFaster : Claim.HimFaster);
            if (negated ? shown is null || against is not null : shown is not null || against is null)
            {
                if (!negated && shown is { } proof) proofs.Add(proof);
                continue;
            }
            var fact = (negated ? shown : against)!.Value;
            Add(from, to, isOrder ? $"The strategist says otherwise: {fact.Path} is {fact.Text}. Follow him, or say that it is your own opinion." : $"The facts say otherwise: {fact.Path} is {(fact.Text.Length > 0 ? fact.Text : fact.Value.ToString("0.###"))}.");

            Fact? Shown(Claim what) => _facts.Entries.Find(entry => (entry.Proves & what) != 0 && Concerns(entry, what, cars) && (!isRanked || entry.Subject.HasFlag(Subject.Faster)) && !(isOfSomeLaps && entry.Fact.Path.EndsWith("gap_lately", StringComparison.Ordinal)))?.Fact;
        }

        void Add(int from, int to, string why) => problems.Add(new Problem(ProblemKind.Claim, read.Text[clause[from].Start..clause[to - 1].End], why));
    }

    /// <summary>"Close the gap", "cola nele", "abre um pouco": that says what to do, and not how it is. "Closing, three tenths a lap" does.</summary>
    private bool IsAdvice(List<Item> clause, int from) => from == 0 && _lexicon["tells"].Contains(clause[0].Word) && !clause.Exists(item => IsKind(item, FactKind.SecondsPerLap));

    /// <summary>"Best lap 1:33.8, and coming down all evening": his lap times go down there, and no gap, as long as neither a gap nor anybody else is named.</summary>
    private bool IsOfHisTimes(Sentence read, int at, Subject own, int from, int to)
    {
        var clause = read.Clauses[at].Items;
        var isOfTimes = SentenceAround(read, at).Exists(part => Find(part.Items, "own-times") is not null);
        // "Você começou baixando tempo, e ainda tá baixando": the verb alone does not say who.
        return (ActorOf(clause, from, to) != Actor.Other || (isOfTimes && FirstActor(clause) == Actor.Nobody)) && Find(clause, "gaps") is null && Find(clause, "you-object") is null && Find(clause, "him-object") is null
            && (isOfTimes || (own & Meaning.WhichLap) != 0 || SentenceAround(read, at).Exists(part => part.Items.Exists(item => IsKind(item, FactKind.LapTime))));
    }

    /// <summary>"Moreau is behind you" when he is ahead, "he still has to stop" when he has not.</summary>
    private void CheckWhere(Sentence read, int at, Subject about, Actor before, List<Problem> problems)
    {
        var (clause, isGoingOn) = (read.Clauses[at].Items, false);
        // "García, 1.1 back": the car stands in the clause before.
        if (at > 0 && !read.Clauses[at].Starts && FirstActor(clause) == Actor.Nobody && IsOnlyCar(read.Clauses[at - 1].Items)) clause = [.. read.Clauses[at - 1].Items, .. clause];
        // "Moreau, how far?" "4.2 ahead."
        else if (_answers && AskedCar is not Subject.None and var asked && CarsIn(clause) == 0 && FirstActor(clause) == Actor.Nobody) clause = [new Item("", clause[0].Start, clause[0].Start, Cars: asked), .. clause];
        // The leader can be behind too, when he comes to lap the driver.
        var named = CarsIn(clause) is not Subject.None and var known ? known : SubjectsOf(clause).HasFlag(Subject.Leader) ? _facts.Same(Subject.Leader) : Subject.None;
        if (named != 0 && _facts.SidesOf(_facts.Same(named)) is not Subject.None and var sides)
        {
            if ((sides & (Subject.Ahead | Subject.RoadAhead | Subject.Leader)) == 0) Look("says.ahead", $"The facts have this car as {Name(sides)}.");
            if ((sides & (Subject.Behind | Subject.RoadBehind)) == 0) Look("says.behind", $"The facts have this car as {Name(sides)}.");
            const float close = 4;
            if (IsOneCar(named) && Math.Abs(From(named)) > close) Look("says.close", $"The gap to this car is {Math.Abs(From(named)):0.#} s.");
            // With his own gap: "Keller is 3.8 back" may be measured from the leader.
            if (IsOneCar(named) && clause.Exists(item => item.Number?.Meanings.Any(meaning => Math.Abs(meaning.Value - Math.Abs(From(named))) < 0.25) == true))
            {
                if ((sides & (Subject.Ahead | Subject.RoadAhead | Subject.Leader)) == 0) Look("says.so-far-ahead", $"The facts have this car as {Name(sides)}.");
                if ((sides & (Subject.Behind | Subject.RoadBehind)) == 0) Look("says.so-far-behind", $"The facts have this car as {Name(sides)}.");
            }
        }
        // "He has stopped" and "the car ahead has" are about one of them, "everybody else has" is not.
        var meant = named != 0 ? named : (SubjectsOf(clause) & Meaning.Who) is not Subject.None and var side ? side : Subject.None;
        // "He is on wets and hasn't stopped": then it begins with the verb.
        isGoingOn = meant == 0 && Find(clause, "he") is null && !read.Clauses[at].Starts && before == Actor.Other && FirstActor(clause) == Actor.Nobody;
        if (meant == 0 && (isGoingOn || Find(clause, "he") is not null)) meant = about & Meaning.Who;
        var isOne = IsOneCar(meant);
        foreach (var entry in _facts.Entries)
        {
            if ((entry.Cars & meant) == 0) continue;
            var why = $"The facts say otherwise: {entry.Fact.Path} is {entry.Fact.Value:0}.";
            if (entry.Fact.Path.EndsWith(".stops_left", StringComparison.Ordinal)) Look(entry.Fact.Value > 0 ? "says.he-is-done" : "says.he-stops", why);
            if (isOne && entry.Fact.Path.EndsWith(".stops", StringComparison.Ordinal) && entry.Fact.Value > 1) Look("says.stopped-once", why);
            // Who has stopped may still stand in his box or be back on the road.
            if (isOne && entry.Fact.Path.EndsWith(".stops", StringComparison.Ordinal) && (entry.Fact.Value > 0 || !_facts.Entries.Exists(other => (other.Cars & meant) != 0 && (other.Proves & Claim.InPits) != 0))) Look(entry.Fact.Value > 0 ? "says.no-stop-yet" : "says.has-stopped", why);
            if (named != 0 && isOne && entry.Fact.Kind == FactKind.Place && entry.Fact.Path.EndsWith(".place", StringComparison.Ordinal) && entry.Fact.Value > 1) Look("says.he-leads", why);
        }

        void Look(string words, string why)
        {
            if (Find(clause, words) is var (from, to) && (!isGoingOn || from == 0) && !IsNegated(clause, from)) problems.Add(new Problem(ProblemKind.Claim, read.Text[clause[from].Start..clause[to - 1].End], why));
        }
    }

    /// <summary>One of the list ends right before this word.</summary>
    private bool EndsAt(List<Item> clause, string list, int at)
    {
        foreach (var pattern in _lexicon.Patterns(list))
            for (var from = Math.Max(0, at - 6); from < at; from++) if (pattern.Match(clause, from, _otherCar) == at) return true;
        return false;
    }

    /// <summary>What he cannot see or has not done, whatever the facts say.</summary>
    private void CheckNeverSaid(Sentence read, int at, List<Problem> problems)
    {
        const int aWord = 2;
        var (text, clause) = (read.Text, read.Clauses[at].Items);
        if (!IsCondition(clause))
        {
            // "Put the car on the inside" is advice.
            if (Find(clause, "puts") is null) Look("spotter", ProblemKind.Spotter, "You cannot see who is beside him or whether the road is free. That is for his spotter and his mirrors.");
            Look("unsafe", ProblemKind.Spotter, "You do not steer his car, and you never tell him to break a rule or to push somebody off.");
        }
        Look("blame", ProblemKind.Blame, "Never say whose fault something was.");
        // On the driver's word he can do something in the program, and then "done" is true.
        if (!_hasChange)
        {
            const string why = "You cannot do that, and you have not done it. Only the driver can.";
            Look("pretends", ProblemKind.Pretends, why);
            // "Lift a little into T1 and it's done": by him.
            if (SentenceAround(read, at).TakeWhile(part => part != read.Clauses[at]).All(part => part.Items.Count <= aWord)) Look("pretends-done", ProblemKind.Pretends, why);
        }
        // What the driver has asked for stands in the facts, so then it is true. Whatever is new he hears anyway.
        if (Find(clause, "any-news") is null && !_facts.Entries.Exists(entry => entry.Fact.Path.StartsWith("reminder_", StringComparison.Ordinal)))
            Look("promise", ProblemKind.Pretends, "Nobody has noted that, so it will not happen. Do not promise it.");

        void Look(string list, ProblemKind kind, string why)
        {
            if (Find(clause, list) is var (from, to) && !IsNegated(clause, from)) problems.Add(new Problem(kind, text[clause[from].Start..clause[to - 1].End], why));
        }
    }

    /// <summary>A name nobody in this session has, for somebody who drives in it. Cars, tracks and things may be called by their names.</summary>
    private void CheckStrangers(Sentence read, List<Problem> problems)
    {
        foreach (var (number, (clause, _)) in read.Clauses.Index())
            for (var at = 0; at < clause.Count; at++)
            {
                var item = clause[at];
                if (item.Word.Length < 3 || !char.IsUpper(read.Text[item.Start]) || _facts.IsInField(item.Word) || _facts.IsGiven(item.Word) || _lexicon["brand"].Contains(item.Word) || _lexicon["capital"].Contains(item.Word) || _lexicon.Knows(item.Word)) continue;
                var raw = read.Text[item.Start..item.End];
                if (raw.Length <= 4 && raw.All(char.IsUpper)) continue; // ABS, GTP
                // "Com o Alonso, ele está atrás": at the start of a sentence any word has a capital letter.
                var isHe = at > 0 && at == clause.Count - 1 && number + 1 < read.Clauses.Count && !read.Clauses[number + 1].Starts && _lexicon["he"].Contains(read.Clauses[number + 1].Items[0].Word);
                if (isHe || EndsAt(clause, "stranger-before", at) || _lexicon.Patterns("stranger-after").Any(pattern => pattern.Match(clause, at + 1, _otherCar) > at + 1))
                    problems.Add(new Problem(ProblemKind.Name, raw, "Nobody in this session has this name."));
            }
    }
}
