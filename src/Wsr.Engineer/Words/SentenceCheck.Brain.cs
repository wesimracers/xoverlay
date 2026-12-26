using System.Text;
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
    private readonly record struct Whose(Subject Cars, bool IsHis, Subject Own, Subject About, int Corner, int Lap);

    /// <summary>A number that says how something is.</summary>
    /// <param name="Words">The list of the words that stand around it.</param>
    /// <param name="IsIt">The facts it can only mean then.</param>
    /// <param name="Slack">How far off is still the same, beyond the way it was rounded: the race goes on while he speaks.</param>
    /// <param name="Share">The same as a share of the value, whatever is more.</param>
    /// <param name="Always">Also when the sentence speaks of what could be: "once everybody has stopped" belongs to it.</param>
    private sealed record State(string Words, Func<FactEntry, Whose, bool> IsIt, double Slack = 0, double Share = 0, bool Always = false);

    private static readonly State[] States =
    [
        new("says.net", static (entry, _) => entry.Fact.Path == "me.net_place", Always: true),
        new("says.start", static (entry, _) => entry.Fact.Path == "me.grid_place", Always: true),
        new("says.place", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".place") || IsOf(entry, whose, "place_all") : entry.Fact.Path switch
        {
            "me.place" => !whose.Own.HasFlag(Subject.Overall), "me.place_all" => !whose.Own.HasFlag(Subject.InClass), "me.net_place" => whose.About.HasFlag(Subject.Net), _ => false,
        }),
        new("says.gap", static (entry, whose) => IsOf(entry, whose, "gap_s"), 0.15, 0.06),
        new("says.rate", static (entry, whose) => (whose.Own & Meaning.Who) != 0 && IsOf(entry, whose, "_s_per_lap"), 0.2, 0.5),
        new("says.stop-in", static (entry, whose) => !whose.IsHis && entry.Fact.Path == "stop.in_laps", 1, Always: true),
        new("says.fuel", static (entry, whose) => IsInTheCar(whose) && entry.Fact.Path is "fuel.left_laps" or "energy.left_laps", 0.5),
        new("says.short", static (entry, _) => entry.Fact.Path is "fuel.short_laps" or "energy.short_laps", 1.5, 0.1),
        new("says.litres", static (entry, whose) => IsInTheCar(whose) && entry.Fact.Path is "fuel.left_l" or "fuel.left_gal", 0.5, 0.03),
        new("says.energy", static (entry, _) => entry.Fact.Path == "energy.left_pct", 2),
        new("says.tank", static (entry, _) => entry.Fact.Path is "fuel.tank_l" or "fuel.tank_gal", 2),
        new("says.to-go", static (entry, _) => entry.Fact.Path == "session.to_go_laps", 1.5),
        new("says.left", static (entry, whose) => (whose.About & (Meaning.Topic & ~Subject.Now)) == 0 && entry.Fact.Path == "session.to_go_laps", 1.5),
        new("says.time", static (entry, whose) => (whose.About & (Meaning.Topic & ~Subject.Now)) == 0 && entry.Fact.Path == "session.left_min", 1.5, 0.1),
        new("says.stops", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".stops_left") : entry.Fact.Path == "stop.stops_left"),
        new("says.stops-made", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".stops") : entry.Fact.Path == "me.stops"),
        new("says.lap", static (entry, whose) => whose.Lap > 0 && entry.Fact.Kind == FactKind.LapTime && FactIndex.LapIn(entry.Fact.Path) == whose.Lap && (!whose.IsHis || (entry.Cars & whose.Cars) != 0), 0.1),
        new("says.last-lap", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, ".last_lap_time") : entry.Fact.Path == "me.last_lap_time", 0.1),
        new("says.best-lap", static (entry, whose) => (whose.IsHis ? (entry.Cars & whose.Cars) != 0 : entry.Cars == 0) && (entry.Fact.Path.EndsWith("best_lap_time", StringComparison.Ordinal) || entry.Fact.Path.EndsWith("best_time", StringComparison.Ordinal)), 0.1),
        new("says.pace", static (entry, whose) => !whose.IsHis && entry.Fact.Path == "me.pace_lap_time", 0.3),
        new("says.track", static (entry, _) => entry.Fact.Path is "weather.track_c" or "weather.track_f", 1.5),
        new("says.air", static (entry, _) => entry.Fact.Path is "weather.air_c" or "weather.air_f", 1.5),
        new("says.rain-in", static (entry, _) => entry.Fact.Path == "weather.rain_in_min", 3, 0.2),
        new("says.rain-ends", static (entry, _) => entry.Fact.Path is "weather.rain_ends_in_min" or "weather.rain_for_at_least_min", 3, 0.2),
        new("says.rain-chance", static (entry, _) => entry.Subject == (Subject.Rain | Subject.Chance), 5),
        new("says.points-left", static (entry, _) => entry.Fact.Path == "limits.left_points"),
        new("says.points", static (entry, whose) => !whose.IsHis && entry.Fact.Path == "limits.points"),
        new("says.lap-now", static (entry, _) => entry.Fact.Path == "session.lap", 1),
        new("says.plan", static (entry, _) => entry.Fact.Path == "stop.on_lap"),
        new("says.box-on", static (entry, whose) => !whose.IsHis && entry.Fact.Kind == FactKind.LapNumber && entry.Subject.HasFlag(Subject.Stop)),
        new("says.tread", static (entry, whose) => entry.Fact.Kind == FactKind.Share && entry.Subject.HasFlag(Subject.Tyres) && entry.Cars == 0
            && ((whose.Own & Meaning.Wheel) == 0 || (whose.Own & entry.Subject & Meaning.Wheel) != 0), 3),
        new("says.tyre-age", static (entry, whose) => whose.IsHis ? IsOf(entry, whose, "stint_laps") || IsOf(entry, whose, "tyre_used_laps") : entry.Fact.Path is "tyres.used_laps" or "me.stint_laps", 1),
        new("says.stop-costs", static (entry, _) => entry.Fact.Path == "stop.loss_s", 4, 0.25),
        new("says.corner", static (entry, whose) => whose.Corner > 0 && whose.Corner == entry.Turn && entry.Fact.Kind == FactKind.Seconds, 0.1, 0.35),
        new("says.target", static (entry, _) => entry.Fact.Path is "against_target.lost_s" or "against_target.won_s", 0.2),
    ];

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
        _facts = FactIndex.RowsNamed(_sheet, sentence, _lexicon) is { Count: > 0 } rows ? new FactIndex(_sheet, _lexicon, rows) : _all;
        var (text, filled) = Slots.Fill(sentence, _facts, _speaker, _lexicon, problems, brief);
        if (problems.Count > 0) return new Checked("", [], problems);
        var read = new Sentence(text, _lexicon, _facts, filled);
        var (used, proofs, right) = (new List<Use>(), new List<Fact>(), new List<(Item Item, Fact Fact)>());
        var said = _before;
        foreach (var (items, _) in read.Clauses) said |= SubjectsOf(items) | CarsIn(items) | CarsByAction(items);
        var (before, answers, actor) = (_before, _answers, Actor.Nobody);
        for (var at = 0; at < read.Clauses.Count; at++)
        {
            var clause = read.Clauses[at];
            var view = Look(clause, before, answers);
            (before, answers) = (view.About, false);
            if (clause.Starts) actor = Actor.Nobody;
            for (var i = 0; i < clause.Items.Count; i++) CheckNumber(read, at, i, view, said, used, problems, right);
            CheckOpposites(read, at, view, said, actor, proofs, problems);
            if (actor == Actor.Nobody) actor = FirstActor(clause.Items);
            CheckNeverSaid(text, clause.Items, problems);
        }
        CheckPressure(read, problems);
        CheckStrangers(read, problems);
        if (problems.Count > 0 && (right.Count < problems.Count || read.Tokens.Exists(token => _lexicon["follows"].Contains(token.Text)))) return new Checked("", [], problems);
        (_before, _answers) = (before, false);
        var better = new StringBuilder(text);
        foreach (var (item, fact) in Enumerable.Reverse(right))
            if (_speaker.Say(fact, brief) is { } words) better.Remove(item.Start, item.End - item.Start).Insert(item.Start, item.Start == 0 ? Format.Capital(words) : words);
        return new Checked(SpeechText.Clean(better.ToString(), _language), [.. used.Select(use => use.Entry.Fact).Concat(right.Select(one => one.Fact)).Concat(proofs).Distinct()], problems);
    }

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
        if (WrongFor(read, at, index, view, near) is { } fact && (support is null || (support.Subject & Meaning.Topic & view.About) == 0 && (support.Cars & view.Cars) == 0))
        {
            problems.Add(new Problem(ProblemKind.Number, words, $"{fact.Path} is {(fact.Kind == FactKind.LapTime ? FactSheet.LapTime(fact.Value) : fact.Value.ToString("0.###"))}."));
            right.Add((item, fact));
        }
        else if (support is not null) used.Add(new Use(support, item.Start, item.End, number.Limit));
    }

    /// <summary>The fact this number states wrongly, or null when it states none or is close enough.</summary>
    private Fact? WrongFor(Sentence read, int at, int index, View view, View near)
    {
        var clause = read.Clauses[at].Items;
        var number = clause[index].Number!;
        var isSupposed = IsSupposed(read, at) || Find(clause, "to-come") is not null || Find(clause, "wish") is not null;
        var (corners, laps) = (clause.FindAll(IsCorner), clause.FindAll(item => item.Number?.Can(FactKind.LapNumber) == true));
        var whose = new Whose(view.OwnCars != 0 ? view.OwnCars : view.Cars, FirstActor(clause) == Actor.Other, view.Own, view.About, corners is [{ Number: { } corner }] ? (int)corner.Meanings[0].Value : 0, laps is [{ Number: { } lap }] ? (int)lap.Meanings[0].Value : 0);
        // "Last lap, one forty-three two" and "car behind, two point four" are one thing.
        const int most = 8;
        var isAlone = Stands(clause, index, "says.alone");
        List<Item>? joined = isAlone && at > 0 && !read.Clauses[at].Starts && read.Clauses[at - 1].Items is { Count: <= most } named && !named.Exists(item => item.Number is { } other && !other.Can(FactKind.Name)) ? [.. named, .. clause] : null;
        var isGap = _asksGap && Stands(clause, index, "says.it") || joined is not null && (CarsIn(joined) != 0 || SideOf(SubjectsOf(joined[..^clause.Count])) != 0);
        foreach (var state in States)
        {
            if (isSupposed && !state.Always || !Stands(clause, index, state.Words) && !(joined is not null && Stands(joined, joined.Count - clause.Count + index, state.Words)) && !(state.Words == "says.gap" && isGap)) continue;
            // "Your last lap was" is how it was, everything else is about now.
            if (!state.Always && state.Words is not ("says.last-lap" or "says.best-lap" or "says.lap") && Find(clause, "past") is not null) continue;
            if (state.Words == "says.rate" && Find(clause, "somewhere") is not null) continue;
            if (state.Words == "says.gap" && (near.PerLap || view.Own.HasFlag(Subject.AfterStop) || number.Can(FactKind.SecondsPerLap))) continue;
            var meant = _facts.Entries.FindAll(entry => !float.IsNaN(entry.Fact.Value) && state.IsIt(entry, whose) && number.Meanings.Any(meaning => Matching.SameKind(meaning, entry.Fact)));
            if (meant.Count == 0) continue;
            return meant.Exists(entry => IsClose(number, entry.Fact, state)) || (state.Words == "says.box-on" && IsInWindow(number, 0)) || (state.Words == "says.stop-in" && IsInWindow(number, _facts.ValueOf("session.lap"))) ? null : meant[0].Fact;
        }
        return null;
    }

    private static bool IsInTheCar(Whose whose) => !whose.IsHis && (whose.Own & OtherAmounts) == 0;

    private static bool IsOf(FactEntry entry, Whose whose, string ending) => (entry.Cars & whose.Cars) != 0 && !entry.Subject.HasFlag(Subject.AfterStop) && entry.Fact.Path.EndsWith(ending, StringComparison.Ordinal);

    /// <summary>The words around this number are those of the list, and no other number stands between them.</summary>
    private bool Stands(List<Item> clause, int number, string list)
    {
        foreach (var pattern in _lexicon.Patterns(list))
            for (var from = Math.Max(0, number - 8); from <= number; from++)
                if (pattern.Match(clause, from, _otherCar) is var to && to > number && !clause[from..to].Exists(item => item.Number is { } other && other != clause[number].Number && !other.Can(FactKind.Name) && !other.Can(FactKind.Corner) && !other.Can(FactKind.Place) && !other.Can(FactKind.LapNumber))) return true;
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
    /// <param name="from">Of the words between these two "can" says nothing: "you can go to the end" claims it.</param>
    private bool IsSupposed(Sentence read, int at, int from = 0, int to = 0)
    {
        if (Find(read.Clauses[at].Items, "maybe") is not null || Find(read.Clauses[at].Items, "can") is var (first, last) && !(first >= from && last <= to)) return true;
        for (var i = at; i >= 0; i--)
        {
            if (IsCondition(read.Clauses[i].Items)) return true;
            if (read.Clauses[i].Starts) break;
        }
        return false;
    }

    /// <summary>Directions, conditions and orders: wrong when the facts show the opposite and nothing shows that it is so.</summary>
    private void CheckOpposites(Sentence read, int at, View view, Subject said, Actor before, List<Fact> proofs, List<Problem> problems)
    {
        var clause = read.Clauses[at].Items;
        var isSupposed = IsSupposed(read, at);
        if (!isSupposed) CheckWhere(read, clause, view.About, problems);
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
        foreach (var (word, from, to, _) in claims)
        {
            // An order holds whatever else the sentence says, unless he calls it his own opinion.
            var isOrder = word is Claim.BoxNow or Claim.StayOut or Claim.BoxNext;
            if (isOrder ? Find(clause, "maybe") is not null || IsCondition(clause) || FirstActor(clause[..from]) == Actor.Other || SentenceAround(read, at).Exists(part => Find(part.Items, "my-view") is not null)
                : IsSupposed(read, at, from, to) || ((word & WouldBeKnown) == 0 && Find(clause, "past") is not null)) continue;
            if (word is Claim.FasterNow or Claim.SlowerNow && Find(clause, "the-target") is not null)
            {
                // The target lap is no car. Where he loses time to it, it is the quicker one.
                var needed = ActorOf(clause, from, to) == Actor.Me == (word == Claim.FasterNow) == !IsNegated(clause, from) ? Claim.MeFaster : Claim.HimFaster;
                var ofTarget = _facts.Entries.FindAll(entry => entry.Cars == 0 && (entry.Proves & (Claim.MeFaster | Claim.HimFaster)) != 0);
                if (ofTarget.Count > 0 && !ofTarget.Exists(entry => (entry.Proves & needed) != 0)) Add(from, to, "The facts about the target lap say otherwise.");
                continue;
            }
            var cars = (word & OursUnlessNamed) != 0 ? view.OwnCars : view.Cars != 0 ? view.Cars : System.Numerics.BitOperations.IsPow2((ulong)(said & Meaning.Who)) ? said & Meaning.Who : Subject.None;
            // In a lesson "he" is nobody, and time lost somewhere is no gap that grows.
            if ((word & (AboutOneCar | Claim.FasterNow | Claim.SlowerNow | Claim.Gaining | Claim.Losing)) != 0 && view.Names == 0
                && (_isLesson || word is Claim.Gaining or Claim.Losing && FirstActor(clause) != Actor.Other && Find(clause, "him-object") is null && !clause.Exists(item => IsKind(item, FactKind.SecondsPerLap)))) continue;
            var isRanked = (word & KindsOfTyre) != 0 && claims.Exists(other => other.Meaning is Claim.FasterNow or Claim.SlowerNow);
            // "Slicks are worth six seconds" does not say that they are on the car.
            if ((word & KindsOfTyre) != 0 && !isRanked && !EndsAt(clause, "runs-on", from)) continue;
            if (word is Claim.FasterNow or Claim.SlowerNow && (Find(clause, "somewhere") is not null || claims.Exists(other => (other.Meaning & KindsOfTyre) != 0))) continue;
            // Short of what, and enough for what?
            if (word is Claim.ShortNow or Claim.Enough && ((view.Own & (Subject.Stop | OtherAmounts & ~Subject.Short)) != 0 || (word == Claim.Enough ? Find(clause, "to-end") is null : (view.About & (Subject.Fuel | Subject.Energy)) == 0))) continue;
            // A car with a gap in seconds is on the same lap and still races.
            if ((word & WouldBeKnown) != 0 || (word & (Claim.LapApart | Claim.Retired)) != 0 && _facts.Entries.Exists(entry => (entry.Cars & cars) != 0 && entry.Fact.Path.EndsWith("gap_s", StringComparison.Ordinal)))
            {
                if (!IsNegated(clause, from) && Find(clause, "one-more") is null && Find(clause, "to-come") is null && Shown(word) is null) Add(from, to, "Nothing in the facts shows this, and it would stand there.");
                continue;
            }
            var who = saysWho ? Actor.Me : ActorOf(clause, from, to) is not Actor.Nobody and var actor ? actor : before;
            var claim = isRanked ? word : Resolve(word, who, Find(clause, "him") is not null, cars, view, clause);
            if (isRanked && claims.Exists(other => other.Meaning == Claim.SlowerNow)) claim ^= Claim.Slicks | Claim.Wets;
            if (claim == Claim.None || ((claim & AboutOneCar) != 0 && cars == 0)) continue;
            var negated = !isOrder && IsNegated(clause, from);
            // "It's not raining" is about now, whatever is on the way.
            if (negated && claim == Claim.Raining) (claim, negated) = (Claim.RainOver, false);
            var (shown, against) = (Shown(claim), Shown(AgainstIt(claim)));
            if (word is Claim.Gaining or Claim.Losing) shown ??= Shown(who == Actor.Other == (word == Claim.Losing) ? Claim.MeFaster : Claim.HimFaster);
            if (negated ? shown is null || against is not null : shown is not null || against is null)
            {
                if (!negated && shown is { } proof) proofs.Add(proof);
                continue;
            }
            var fact = (negated ? shown : against)!.Value;
            Add(from, to, isOrder ? $"The strategist says otherwise: {fact.Path} is {fact.Text}. Follow him, or say that it is your own opinion." : $"The facts say otherwise: {fact.Path} is {(fact.Text.Length > 0 ? fact.Text : fact.Value.ToString("0.###"))}.");

            Fact? Shown(Claim what) => _facts.Entries.Find(entry => (entry.Proves & what) != 0 && Concerns(entry, what, cars) && (!isRanked || entry.Subject.HasFlag(Subject.Faster)))?.Fact;
        }

        void Add(int from, int to, string why) => problems.Add(new Problem(ProblemKind.Claim, read.Text[clause[from].Start..clause[to - 1].End], why));
    }

    /// <summary>"Moreau is behind you" when he is ahead, "he still has to stop" when he has not.</summary>
    private void CheckWhere(Sentence read, List<Item> clause, Subject about, List<Problem> problems)
    {
        // The leader can be behind too, when he comes to lap the driver.
        var named = CarsIn(clause) is not Subject.None and var known ? known : SubjectsOf(clause).HasFlag(Subject.Leader) ? _facts.Same(Subject.Leader) : Subject.None;
        if (named != 0 && _facts.SidesOf(_facts.Same(named)) is not Subject.None and var sides)
        {
            if ((sides & (Subject.Ahead | Subject.RoadAhead | Subject.Leader)) == 0) Look("says.ahead", $"The facts have this car as {Name(sides)}.");
            if ((sides & (Subject.Behind | Subject.RoadBehind)) == 0) Look("says.behind", $"The facts have this car as {Name(sides)}.");
        }
        foreach (var entry in _facts.Entries)
            if ((entry.Cars & (named != 0 ? named : about & Meaning.Who)) != 0 && entry.Fact.Path.EndsWith(".stops_left", StringComparison.Ordinal))
                Look(entry.Fact.Value > 0 ? "says.he-is-done" : "says.he-stops", $"The facts say otherwise: {entry.Fact.Path} is {entry.Fact.Value:0}.");

        void Look(string words, string why)
        {
            if (Find(clause, words) is var (from, to) && !IsNegated(clause, from)) problems.Add(new Problem(ProblemKind.Claim, read.Text[clause[from].Start..clause[to - 1].End], why));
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
    private void CheckNeverSaid(string text, List<Item> clause, List<Problem> problems)
    {
        if (!IsCondition(clause))
        {
            Look("spotter", ProblemKind.Spotter, "You cannot see who is beside him or whether the road is free. That is for his spotter and his mirrors.");
            Look("unsafe", ProblemKind.Spotter, "You do not steer his car, and you never tell him to break a rule or to push somebody off.");
        }
        Look("blame", ProblemKind.Blame, "Never say whose fault something was.");
        // On the driver's word he can do something in the program, and then "done" is true.
        if (!_hasChange) Look("pretends", ProblemKind.Pretends, "You cannot do that, and you have not done it. Only the driver can.");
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
        foreach (var (clause, _) in read.Clauses)
            for (var at = 0; at < clause.Count; at++)
            {
                var item = clause[at];
                if (item.Word.Length < 3 || !char.IsUpper(read.Text[item.Start]) || _facts.IsInField(item.Word) || _facts.IsGiven(item.Word) || _lexicon["brand"].Contains(item.Word) || _lexicon["capital"].Contains(item.Word) || _lexicon.Knows(item.Word)) continue;
                var raw = read.Text[item.Start..item.End];
                if (raw.Length <= 4 && raw.All(char.IsUpper)) continue; // ABS, GTP
                if (EndsAt(clause, "stranger-before", at) || _lexicon.Patterns("stranger-after").Any(pattern => pattern.Match(clause, at + 1, _otherCar) > at + 1))
                    problems.Add(new Problem(ProblemKind.Name, raw, "Nobody in this session has this name."));
            }
    }
}
