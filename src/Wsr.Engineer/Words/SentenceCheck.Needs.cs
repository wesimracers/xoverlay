using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// What a single fact has to show: "that was your best lap", "the window is open". A brain likes to say such things, because they fit nearly every
/// answer, and there is no number in them that would give them away.
/// </summary>
public sealed partial class SentenceCheck
{
    /// <summary>The list of the words, and whether the facts show it about these cars.</summary>
    private static readonly (string Words, Func<FactIndex, Subject, bool> IsSo)[] Needed =
    [
        ("needs.best-lap", static (facts, _) => facts.Is("me.last_lap_is_best", "yes")),
        ("needs.lap-void", static (facts, _) => facts.Is("me.last_lap_counts", "no")),
        ("needs.fastest-of-all", static (facts, _) => facts.Is("me.has_fastest_lap", "yes")),
        ("needs.podium", static (facts, _) => facts.ValueOf("me.place") <= Podium),
        ("needs.last-place", static (facts, _) => facts.Is("me.nobody_behind", "yes")),
        ("needs.window-open", static (facts, _) => facts.ValueOf("session.lap") is var lap && lap >= facts.ValueOf("stop.from_lap") && lap <= facts.ValueOf("stop.to_lap")),
        // After a stop now, or after the one he has asked about: "now_air" and "then_air".
        ("needs.clean-rejoin", static (facts, _) => facts.Entries.Exists(entry => entry.Fact.Text == "clean" && entry.Fact.Path.EndsWith("_air", StringComparison.Ordinal))),
        ("needs.rejoin-traffic", static (facts, _) => facts.Entries.Exists(entry => entry.Fact.Path.Contains("_traffic_costs", StringComparison.Ordinal))),
        ("needs.pits-closed", static (facts, _) => facts.Entries.Exists(entry => entry.Fact.Path == "stop.pit_lane")),
        ("needs.plan-b", static (facts, _) => HasPlan(facts, 'B')),
        ("needs.plan-c", static (facts, _) => HasPlan(facts, 'C')),
        ("needs.hot-tyres", static (facts, _) => facts.Entries.Exists(entry => entry.Fact.Kind == FactKind.Celsius && entry.Subject.HasFlag(Subject.Tyres))),
        ("needs.stops-again", static (facts, cars) => StopsOf(facts, cars).Any(stops => stops > 0)),
        ("needs.stops-no-more", static (facts, cars) => StopsOf(facts, cars).Any(stops => stops == 0)),
        ("needs.jump-start", static (facts, _) => facts.Entries.Exists(entry => entry.Fact.Text == "jump_start")),
        ("needs.stopped-car", static (facts, _) => facts.Entries.Exists(entry => entry.Fact.Text is "stopped_on_track" or "retired")),
        ("needs.fast-repair", static (facts, _) => facts.Is("damage.fast_repair", "yes")),
        ("needs.no-fast-repair", static (facts, _) => facts.Is("damage.fast_repair", "no")),
        // No game tells that, and nobody has noted what was in another race.
        ("needs.debris", static (_, _) => false),
        ("needs.give-back", static (_, _) => false),
        ("needs.met-before", static (_, _) => false),
    ];

    private const int Podium = 3;

    private static bool HasPlan(FactIndex facts, char letter) => facts.Is("plan.letter", letter.ToString())
        || facts.Entries.Exists(entry => entry.Fact.Path.StartsWith($"plan_{char.ToLowerInvariant(letter)}.", StringComparison.Ordinal));

    /// <summary>The stops that these cars still have to make. Without a name it can be any of them.</summary>
    private static IEnumerable<float> StopsOf(FactIndex facts, Subject cars) =>
        from entry in facts.Entries where (cars == 0 ? entry.Cars != 0 : (entry.Cars & cars) != 0) && entry.Fact.Path.EndsWith(".stops_left", StringComparison.Ordinal) select entry.Fact.Value;

    private void CheckNeeded(Sentence read, int at, View view, List<Use> used, List<Problem> problems)
    {
        if (_isOurs) return;
        var clause = read.Clauses[at].Items;
        CheckStart(read, clause, used, problems);
        foreach (var (words, isSo) in Needed)
        {
            if (Find(clause, words) is not var (from, to)) continue;
            // "If he is on the podium" claims nothing, "if you box now you come out in clean air" does. And "if you were off the track, give it back" he can judge himself.
            if (words switch { "needs.clean-rejoin" or "needs.rejoin-traffic" => false, "needs.give-back" => SentenceAround(read, at).Exists(part => IsCondition(part.Items)), _ => view.If }) continue;
            // "Your best lap was a thirty-five two" and "the window is open from lap nineteen" are said by a number, and that has been checked.
            var isCounted = words is "needs.best-lap" && used.Exists(use => use.Entry.Fact.Path == "me.best_lap_time") || words is "needs.window-open" && clause.Exists(item => IsKind(item, FactKind.LapNumber) || IsKind(item, FactKind.Laps));
            if (isCounted || IsNegated(clause, from) != isSo(_facts, view.Cars)) continue;
            problems.Add(new Problem(ProblemKind.Claim, read.Text[clause[from].Start..clause[to - 1].End], "Nothing in the facts shows this."));
        }
    }

    /// <summary>The place he has started from is not the one he has now, and both are places in class: "you started P nine", "you're P twelve". "P twelve to P nine" says it too.</summary>
    private void CheckStart(Sentence read, List<Item> clause, List<Use> used, List<Problem> problems)
    {
        var places = used.FindAll(use => use.Entry.Fact.Kind == FactKind.Place && use.Start >= clause[0].Start && use.End <= clause[^1].End);
        var start = places.Find(use => use.Entry.Fact.Path is "me.grid_place" or "race.start_place");
        if (start.Entry is not null && places.Count == 1 && Find(clause, "from-start") is null) problems.Add(new Problem(ProblemKind.Number, read.Text[start.Start..start.End], "This is the place he has started from, and the sentence does not say so."));
        if (start.Entry is null && places.Count > 0 && Find(clause, "needs.start") is var (from, to)) problems.Add(new Problem(ProblemKind.Number, read.Text[clause[from].Start..clause[to - 1].End], "This is not the place he has started from."));
    }
}
