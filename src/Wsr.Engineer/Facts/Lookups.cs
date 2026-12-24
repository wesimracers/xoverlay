using Wsr.Core.Race;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Facts;

/// <summary>What the AI can ask the race. It only reads: no look-up changes anything.</summary>
public static class Lookups
{
    /// <summary>Always the same list in the same order, so the services can cache it.</summary>
    public static IReadOnlyList<ToolSpec> All { get; } = [];

    /// <summary>
    /// Call it on the race thread; everything is read before it returns. Only for a plan the strategist needs a moment more, and
    /// for that nobody has to wait there. A question that makes no sense gets a sheet that says so.
    /// </summary>
    public static Task<FactSheet> AnswerAsync(ToolCall call, RaceState race, PictureRules rules, CancellationToken stop) => Task.FromResult(new FactSheet(rules.Units, rules.Names));
}
