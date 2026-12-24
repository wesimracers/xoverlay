using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// The driver against his target lap. There every number has a neighbour that is easily taken for it: the whole lap and one corner, the
/// brake and the throttle, earlier and later, his gear and the other one. So the words around each of them are read once more.
/// </summary>
public sealed partial class SentenceCheck
{
    private const string WholeLap = "against_target.", OneCorner = "target_corner";

    private void CheckTarget(Sentence read, int at, List<Use> used, List<Problem> problems)
    {
        if (!_facts.Entries.Exists(IsOfTarget)) return;
        var clause = read.Clauses[at].Items;
        for (var i = 0; i < clause.Count; i++)
        {
            var item = clause[i];
            if (used.FindIndex(use => use.Start == item.Start && use.End == item.End) is not (>= 0 and var found)) continue;
            var entry = used[found].Entry;
            // "One second to the target" is no gap to a car. And of several numbers with the same value another one may be meant.
            if (IsOfTarget(entry) ? _facts.Entries.Exists(other => IsOfTarget(other) && IsSame(item, entry, other) && IsSaidOf(other, read, at, i)) : entry.Fact.Kind != FactKind.Seconds || !IsAgainstTarget(clause)) continue;
            problems.Add(new Problem(ProblemKind.Number, read.Text[item.Start..item.End], $"This is {entry.Fact.Path}, and the sentence says something else about it."));
        }
    }

    private static bool IsOfTarget(FactEntry entry) => !float.IsNaN(entry.Fact.Value)
        && (entry.Fact.Path.StartsWith(WholeLap, StringComparison.Ordinal) || entry.Fact.Path.StartsWith(OneCorner, StringComparison.Ordinal));

    /// <summary>The words speak of the target lap, not of a fuel target.</summary>
    private bool IsAgainstTarget(List<Item> clause) => Find(clause, "the-target") is not null && !SubjectsOf(clause).HasFlag(Subject.Target);

    private static bool IsSame(Item item, FactEntry entry, FactEntry other) => entry.Fact.Kind == other.Fact.Kind
        && (item.Number is { } number ? number.Meanings.Any(meaning => Matching.Fits(meaning, other.Fact, number.Limit, out _)) : entry.Fact.Value == other.Fact.Value);

    private bool IsSaidOf(FactEntry entry, Sentence read, int at, int item)
    {
        var (clause, sentence) = (read.Clauses[at].Items, SentenceAround(read, at));
        var dot = entry.Fact.Path.IndexOf('.', StringComparison.Ordinal);
        var (block, name) = (entry.Fact.Path[..dot], entry.Fact.Path[(dot + 1)..]);
        if (name == "lost_everywhere_s") return sentence.Exists(part => Find(part.Items, "whole-lap") is not null);
        // "In turn three you lose two tenths, and the target brakes later": it is still turn three. What the whole lap costs is lost in no corner.
        var isCorner = block.StartsWith(OneCorner, StringComparison.Ordinal);
        var corner = clause.FindLast(IsCorner) is { End: > 0 } here ? here : isCorner ? read.Clauses.Take(at).SelectMany(part => part.Items).LastOrDefault(IsCorner) : default;
        if (corner.End > 0 && name != "lap_time" && !(isCorner && _facts.Entries.Exists(where => where.Fact.Path == block + ".where" && IsCalled(corner, where.Fact)))) return false;
        if (entry.Fact.Kind == FactKind.Metres)
        {
            var isBrake = name.StartsWith("brake", StringComparison.Ordinal);
            if (Nearest(clause, isBrake ? "on-throttle" : "on-brake", item) < Nearest(clause, isBrake ? "on-brake" : "on-throttle", item)) return false;
            var (later, earlier) = (Nearest(clause, "later", item), Nearest(clause, "earlier", item));
            return later == earlier || later < earlier == (name.Contains("later", StringComparison.Ordinal) != IsOfHimself(sentence, clause, item));
        }
        if (entry.Fact.Kind == FactKind.Gear) return name == "my_gear" == IsOfHimself(sentence, clause, item) || (name == "gear" && !_facts.Entries.Exists(his => his.Fact.Path == block + ".my_gear"));
        return true;
    }

    private static bool IsCorner(Item item) => item.Fact?.Fact.Kind == FactKind.Where || item.Number?.Can(FactKind.Corner) == true;

    private static bool IsCalled(Item corner, Fact where) => corner.Fact is { } put ? put.Fact.Text == where.Text : corner.Number!.Meanings.Any(meaning => Matching.Fits(meaning, where, Limit.Exactly, out _));

    /// <summary>
    /// "You brake ten metres earlier" says the same as "the target brakes ten metres later", and so does "earlier than on your best lap". But
    /// "you braked later on your best lap" speaks of the target.
    /// </summary>
    private bool IsOfHimself(List<Clause> sentence, List<Item> clause, int item)
    {
        for (var at = item - 1; at >= 0; at--)
        {
            if (_lexicon["the-target"].Contains(clause[at].Word)) return false;
            if (_lexicon["i-am"].Contains(clause[at].Word))
                return !sentence.Take(sentence.FindIndex(part => part.Items == clause) + 1).Any(part => Find(part.Items, "best") is var (best, _) && !part.Items.Take(best).Any(word => _lexicon["than"].Contains(word.Word)));
        }
        return false;
    }

    /// <summary>How many words away the nearest of a list is, a very large number when there is none.</summary>
    private int Nearest(List<Item> clause, string list, int item)
    {
        var nearest = int.MaxValue;
        foreach (var pattern in _lexicon.Patterns(list))
            for (var at = 0; at < clause.Count; at++)
                if (pattern.Match(clause, at, _otherCar) is var end && end > at) nearest = Math.Min(nearest, at > item ? at - item : Math.Max(0, item - end + 1));
        return nearest;
    }
}
