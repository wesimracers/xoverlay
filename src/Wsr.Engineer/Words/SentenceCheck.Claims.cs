using System.Numerics;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>Everything a sentence can get wrong without a number: direction, order, conditions, names, and what is never said.</summary>
public sealed partial class SentenceCheck
{
    /// <summary>Who does something in a clause: the driver, another car, or nobody is named.</summary>
    private enum Actor : byte { Nobody, Me, Other }

    /// <summary>Free advice: wrong only when a fact says the opposite.</summary>
    private const Claim NeedsNoProof = Claim.Push | Claim.SaveNow;

    /// <summary>True for one car and false for the next.</summary>
    private const Claim AboutOneCar = Claim.Closing | Claim.Growing | Claim.Steady | Claim.MeFaster | Claim.HimFaster | Claim.Equal | Claim.InPits | Claim.NotInPits;

    /// <summary>Of these only the ones in the race may be named.</summary>
    private static readonly string[] Classes = ["gt", "gte", "gtp", "gtd", "lmp", "lmh", "lmdh", "lmgt", "tcr", "hypercar"];

    /// <summary>Things both the driver and others have.</summary>
    private const Claim OursUnlessNamed = Claim.Slicks | Claim.Wets | Claim.PlacesGained | Claim.PlacesLost;

    /// <param name="before">Who the sentence is about so far.</param>
    /// <param name="saysWho">The driver asked who is quicker: "You, by three tenths."</param>
    private void CheckClaims(Sentence read, List<Item> clause, View view, Subject said, Actor before, bool saysWho, List<Problem> problems)
    {
        var subjects = Longest(clause, _lexicon.Subjects, Meaning.Group);
        var claims = ClaimsOf(clause);
        saysWho = saysWho && claims.Count == 0 && FirstActor(clause) != Actor.Nobody;
        if (saysWho) claims.Add(new Found<Claim>(Claim.FasterNow, 0, clause.Count, 1));
        foreach (var (word, from, to, _) in claims)
        {
            // "Last lap, one forty-three two" is the lap before.
            if (word == Claim.FinalLap && read.Clauses.Exists(part => part.Items.Exists(item => item.Number?.Bare == true || IsKind(item, FactKind.LapTime)))) continue;
            var words = read.Text[clause[from].Start..clause[to - 1].End];
            // "He got past, we're down to P6": the place is ours. "You're the leader" names no other car.
            var cars = (word & OursUnlessNamed) != 0 ? view.OwnCars : view.Cars != 0 ? view.Cars : BitOperations.IsPow2((ulong)(said & Meaning.Who)) ? said & Meaning.Who : Subject.None;
            if (word == Claim.Leading && !view.Named && subjects.Exists(match => match.Meaning == Subject.Leader && match.From >= from && match.To <= to)) cars &= ~Subject.Leader;
            var who = saysWho ? FirstActor(clause) : ActorOf(clause, from, to) is not Actor.Nobody and var actor ? actor : before;
            var claim = Resolve(word, who, Find(clause, "him") is not null, cars, view, clause);
            if (claim == Claim.None) continue;
            var negated = IsNegated(clause, from);
            // "You're losing three tenths a lap to Moreau": the gap grows, or he is faster.
            if (word is Claim.Gaining or Claim.Losing && !negated && Proves(who == Actor.Other == (word == Claim.Losing) ? Claim.MeFaster : Claim.HimFaster, cars)) continue;
            var group = GroupOf(claim);
            var evidence = _facts.Entries.Where(entry => (entry.Proves & group) != 0 && Concerns(entry, claim, cars)).ToList();
            var proven = evidence.Exists(entry => (entry.Proves & claim) != 0);
            var opposite = evidence.Find(entry => (entry.Proves & claim) == 0);
            if (negated ? opposite is not null || evidence.Count == 0 && (claim & NeedsNoProof) != 0 : proven && (opposite is null || cars != 0 || (claim & AboutOneCar) == 0)) continue;
            if (evidence.Count == 0 && (claim & NeedsNoProof) != 0) continue;
            var against = (negated ? evidence.Find(entry => (entry.Proves & claim) != 0) : opposite)?.Fact;
            problems.Add(new Problem(ProblemKind.Claim, words, proven && !negated ? "Say which car this is about."
                : against is { } fact ? $"The facts say otherwise: {fact.Path} is {(fact.Text.Length > 0 ? fact.Text : fact.Value.ToString("0.###"))}."
                : "Nothing in the facts shows this."));
        }
    }

    /// <summary>"The window is closing" is no car, "has already stopped" is not in the pits, "alcanza para" catches nobody: there the longer words are about something else.</summary>
    private List<Found<Claim>> ClaimsOf(List<Item> clause)
    {
        var subjects = Longest(clause, _lexicon.Subjects, Meaning.Group);
        return Longest(clause, _lexicon.Claims, null).FindAll(claim => claim.Meaning != Claim.None && !subjects.Exists(match => match.To - match.From > claim.To - claim.From
            && match.From <= claim.From && match.To >= claim.To && (match.Meaning & (Meaning.Edge | Subject.Road | Subject.Net | Meaning.Amount)) != 0));
    }

    private bool Proves(Claim claim, Subject cars) => _facts.Entries.Exists(entry => (entry.Proves & claim) != 0 && Concerns(entry, claim, cars));

    /// <summary>"You're catching him" is about the car ahead, "he's catching you" about the one behind.</summary>
    private Subject CarsByAction(List<Item> clause)
    {
        foreach (var (claim, from, to, _) in ClaimsOf(clause))
            if (claim is Claim.Closing or Claim.Growing && ActorOf(clause, from, to) is not Actor.Nobody and var actor)
                return actor == Actor.Me == (claim == Claim.Closing) ? _facts.HasRivals ? Subject.Ahead : Subject.RoadAhead : _facts.HasRivals ? Subject.Behind : Subject.RoadBehind;
        return Subject.None;
    }

    private static Claim GroupOf(Claim claim)
    {
        foreach (var group in Meaning.Opposites) if ((group & claim) != 0) return group;
        return claim switch
        {
            Claim.FasterNow or Claim.SlowerNow => Claim.FasterNow | Claim.SlowerNow,
            Claim.Gaining or Claim.Losing => Meaning.Opposites[0], // competes with "closing" for the same words
            _ => claim,
        };
    }

    /// <summary>With no car named, traffic does not speak for the rivals.</summary>
    private bool Concerns(FactEntry entry, Claim claim, Subject cars) => (claim & AboutOneCar) != 0
        ? (entry.Cars & cars) != 0 || (cars == 0 && !(_facts.HasRivals && (entry.Cars & Subject.Road) != 0))
        : (claim & OursUnlessNamed) == 0 || (cars == 0 ? entry.Cars == 0 : (entry.Cars & cars) != 0);

    /// <summary>Turns "faster" into who is faster, and "you are gaining" into what the gap does. None when it claims nothing of that kind.</summary>
    private static Claim Resolve(Claim claim, Actor actor, bool other, Subject cars, View view, List<Item> clause)
    {
        var ahead = (cars & (Subject.Ahead | Subject.RoadAhead | Subject.Leader)) != 0;
        switch (claim)
        {
            case Claim.FasterNow or Claim.SlowerNow:
                // Against his own laps, in one corner, or a tyre: that is checked by its number or its own word.
                if ((view.Own & (Meaning.WhichLap & ~Subject.Pace | Subject.Track | Subject.Lost | Subject.Gained)) != 0 || (view.OwnCars == 0 && view.About.HasFlag(Subject.Tyres))) return Claim.None;
                if (actor == Actor.Nobody) return cars == 0 ? Claim.None : claim == Claim.FasterNow ? Claim.HimFaster : Claim.MeFaster;
                return actor == Actor.Me == (claim == Claim.FasterNow) ? Claim.MeFaster : Claim.HimFaster;
            case Claim.Gaining or Claim.Losing:
                if (cars == 0 || (view.Own & (Subject.Fuel | Subject.Tyres | Subject.Stop)) != 0 || clause.Exists(item => IsKind(item, FactKind.Corner) || IsKind(item, FactKind.Where))) return Claim.None;
                var nearer = ahead == (claim == Claim.Gaining);
                return nearer == (actor != Actor.Other) ? Claim.Closing : Claim.Growing;
            case Claim.Leading when cars != 0: // another car leads
            case Claim.PlacesGained or Claim.PlacesLost when view.About.HasFlag(Subject.AfterStop): // "you drop to P15"
            case Claim.Enough when view.About.HasFlag(Subject.Add): // "eighty litres, that gets us home"
                return Claim.None;
            case Claim.Closing or Claim.Growing when actor == Actor.Nobody && (view.Own & Meaning.Edge) != 0 && view.About.HasFlag(Subject.Stop): // "the window opening on lap 68"
                return Claim.None;
            case Claim.Steady when cars == 0 && (view.About & (Subject.Track | Subject.Rain)) != 0:
                return Claim.SteadyTrack;
            case Claim.Steady when view.OwnCars == 0 && view.Own.HasFlag(Subject.Stop): // "no change to the plan"
            case Claim.BoxNow or Claim.StayOut or Claim.StopAgain or Claim.NoMoreStops when view.OwnCars != 0 || other:
            case Claim.InPits when cars == 0 || clause.Exists(item => IsKind(item, FactKind.Count)): // "has pitted twice"
                return Claim.None;
            default:
                return claim;
        }
    }

    /// <summary>Who it is said of: the nearest subject before the words, else the one the object gives away: "faster than you" is the other car.</summary>
    private Actor ActorOf(List<Item> clause, int from, int to)
    {
        for (var at = to - 1; at >= 0; at--)
        {
            if (_lexicon[at < from ? "i-am" : "my-verb"].Contains(clause[at].Word)) return Actor.Me;
            if (at < from && clause[at].Cars != 0) return Actor.Other;
            if (at <= from) foreach (var car in _otherCar) if (car.Match(clause, at, []) is var end && end > at && end <= (at < from ? from : to)) return Actor.Other;
        }
        if (clause.Exists(item => _lexicon["his-verb"].Contains(item.Word)) || Find(clause, "you-object") is not null) return Actor.Other;
        return Find(clause, "him-object") is not null ? Actor.Me : Actor.Nobody;
    }

    private Actor FirstActor(List<Item> clause)
    {
        for (var at = 0; at < clause.Count; at++)
        {
            if (_lexicon["i-am"].Contains(clause[at].Word)) return Actor.Me;
            if (clause[at].Cars != 0 || _otherCar.Any(car => car.Match(clause, at, []) > at)) return Actor.Other;
        }
        return Actor.Nobody;
    }

    private bool IsNegated(List<Item> clause, int from)
    {
        for (var at = Math.Max(0, from - 3); at < from; at++) if (_lexicon["not"].Contains(clause[at].Word)) return true;
        return false;
    }

    /// <summary>"Moreau is behind" when Moreau is ahead.</summary>
    private void CheckSide(string text, List<Item> clause, List<Problem> problems)
    {
        var named = _facts.SideOf(CarsIn(clause));
        var side = SideOf(SubjectsOf(clause));
        if (named != 0 && side != 0 && (named & side) == 0) problems.Add(new Problem(ProblemKind.Claim, text[clause[0].Start..clause[^1].End], $"The facts have this car as {Name(named)}."));
    }

    private void CheckForbidden(string text, List<Item> clause, List<Problem> problems)
    {
        if (Find(clause, "too-sure") is var (from, to) && !IsNegated(clause, from) && !_facts.Entries.Exists(entry => entry.Fact.Text is "proven" or "certain"))
            problems.Add(new Problem(ProblemKind.TooSure, text[clause[from].Start..clause[to - 1].End], "Nobody can be that sure. Leave it out."));
        if (Find(clause, "crash") is var (first, last)) problems.Add(new Problem(ProblemKind.Crash, text[clause[first].Start..clause[last - 1].End], "The engineer does not talk about crashes or who caused them."));
        // "Put pressure on him" is allowed, "put pressure in the tyres" is not.
        if (Find(clause, "pressure") is var (start, end) && Find(clause, "pressure-change") is not null && (Find(clause, "other-pressure") is null || SubjectsOf(clause).HasFlag(Subject.Tyres)))
            problems.Add(new Problem(ProblemKind.Pressure, text[clause[start].Start..clause[end - 1].End], "No advice about tyre pressures."));
    }

    /// <summary>Capital letters inside a sentence are names. At its start only when a verb follows a word we have never seen.</summary>
    private void CheckNames(Sentence read, List<Problem> problems)
    {
        var tokens = read.Tokens;
        for (var at = 0; at < tokens.Count; at++)
        {
            var token = tokens[at];
            if (Classes.Contains(token.Text))
            {
                var number = at + 1 < tokens.Count && tokens[at + 1] is { Kind: TokenKind.Whole } next && next.Start == token.End ? next.Text : "";
                if (!_facts.IsGiven(token.Text + number)) problems.Add(new Problem(ProblemKind.Name, read.Text[token.Start..(token.End + number.Length)], "This class is not in the facts."));
                continue;
            }
            if (token.Kind != TokenKind.Word || !char.IsUpper(read.Text[token.Start]) || token.Text.Length < 3 || _facts.IsGiven(token.Text)) continue;
            var raw = read.Text[token.Start..token.End];
            if (raw.Length <= 4 && raw.All(char.IsUpper)) continue; // ABS, GTP
            var starts = at == 0 || tokens[at - 1].Text is "." or "!" or "?" or ":" or "\u2026";
            if (starts ? !_lexicon.Knows(token.Text) && at + 1 < tokens.Count && _lexicon["after-name"].Contains(tokens[at + 1].Text) : !_lexicon["capital"].Contains(token.Text))
                problems.Add(new Problem(ProblemKind.Name, raw, "This name is not in the facts."));
        }
    }
}
