using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Facts;

/// <summary>What may leave this PC, and how numbers are told.</summary>
/// <param name="Names">Off: car numbers only.</param>
/// <param name="BoughtSetups">On: also what comes from bought setups. There is no middle.</param>
public sealed record PictureRules(Units Units, bool Names, bool BoughtSetups);

/// <summary>What one call is about, when the race alone does not say it.</summary>
/// <param name="Event">What has just happened, when it began with that. For "what did I miss": Clock and SessionTime = since when, Before and Value = the class place then and now.</param>
/// <param name="Order">The driver's order that is due.</param>
/// <param name="Rule">The driver's own rule that is about to be broken.</param>
public readonly record struct CallSubject(int Car = -1, Place Place = default, RaceEvent Event = default, Order? Order = null, OwnRule? Rule = null);

/// <summary>Everything the engineer knows, as sheets of facts. Runs on the race thread, well under a millisecond, and only when somebody asks.</summary>
public static class RacePicture
{
    /// <summary>The whole situation in about a page: goes to the AI with every question.</summary>
    public static FactSheet Whole(RaceState race, PictureRules rules) => new(rules.Units, rules.Names);

    /// <summary>The facts for one fixed call, by the names its sentences use. What is not known is not in it: then the call stays unsaid.</summary>
    public static FactSheet For(string call, RaceState race, PictureRules rules, CallSubject subject = default) => new(rules.Units, rules.Names);
}

/// <summary>What the AI can ask the race. It only reads: no look-up changes anything.</summary>
public static class Lookups
{
    /// <summary>Always the same list in the same order, so the services can cache it.</summary>
    public static IReadOnlyList<ToolSpec> All { get; } = [];

    /// <summary>On the race thread. A question that makes no sense gets a sheet that says so.</summary>
    public static FactSheet Answer(ToolCall call, RaceState race, PictureRules rules) => new(rules.Units, rules.Names);
}
