using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// What he says by heart to a question in ordinary words, when no AI can be asked: "how am I doing?" is place, gaps and stop, one after the other. For nearly all of
/// it he has the sentences anyway.
/// </summary>
public static class NearAnswers
{
    /// <param name="topic">As <see cref="Hearing"/> has understood it.</param>
    /// <param name="him">The car that was spoken of last: "ahead", "behind", "leader" or empty.</param>
    /// <returns>Calls, each with the car it is about, -1 = none. Empty when there is no answer by heart.</returns>
    public static IReadOnlyList<(string Call, int Car)> For(string topic, RaceState race, string him)
    {
        var isRace = race.Session.IsRace;
        return topic switch
        {
            "update" => isRace ? Of("answer.position", "answer.gaps", "answer.pit") : Of("answer.position", "answer.best-lap", "answer.fuel"),
            "pace" => Of("answer.last-lap", "answer.losing-time"),
            // The strategist knows it. Without an order of his the two things that decide it.
            "goal" => race.Strategy.Goal.Kind switch { GoalKind.Push => Of("goal.push"), GoalKind.Save => Of("goal.save"), GoalKind.Hold => Of("goal.hold"), _ => isRace ? Of("answer.gaps", "answer.fuel") : Of("answer.losing-time") },
            "traffic" => race.Traffic.FasterBehind is [var first, ..] ? [("traffic.first", first.Car)] : Of("answer.no-traffic"),
            "gap-" + Hearing.Him => Of(him.Length > 0 ? "answer.gap-" + him : "answer.gaps"),
            "stops-" + Hearing.Him => Of("answer.stops-" + (him.Length > 0 ? him : "ahead")),
            _ => Phrases.Calls.Contains("answer." + topic) ? Of("answer." + topic) : [],
        };

        static (string, int)[] Of(params string[] calls) => [.. calls.Select(call => (call, -1))];
    }
}
