using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;

namespace Wsr.Engineer.Facts;

/// <summary>What may leave this PC, and how numbers are told.</summary>
/// <param name="Names">Off: car numbers only.</param>
/// <param name="BoughtSetups">On: also what comes from bought setups. There is no middle.</param>
/// <param name="Shelf">Knows which setup is a bought one. Without it every setup that is not a fixed one counts as bought.</param>
public sealed record PictureRules(Units Units, bool Names, bool BoughtSetups, ISetupShelf? Shelf = null);

/// <summary>What one call is about, when the race alone does not say it.</summary>
/// <param name="Event">What has just happened, when it began with that.</param>
/// <param name="Order">The driver's order that is due.</param>
/// <param name="Rule">The driver's own rule that is about to be broken.</param>
public readonly record struct CallSubject(int Car = -1, Place Place = default, RaceEvent Event = default, Order? Order = null, OwnRule? Rule = null);

/// <summary>Everything the engineer knows, as sheets of facts. Runs on the race thread, well under a millisecond, and only when somebody asks.</summary>
public static class RacePicture
{
    /// <summary>How to read the sheets, for the rules of the AI.</summary>
    public const string Legend = "";

    /// <summary>The whole situation in about a page: goes to the AI with every question.</summary>
    public static FactSheet Whole(RaceState race, PictureRules rules) => new(rules.Units, rules.Names);

    /// <summary>The facts for one fixed call, by the names its sentences use. What is not known is not in it: then the call stays unsaid.</summary>
    public static FactSheet For(string call, RaceState race, PictureRules rules, CallSubject subject = default) => new(rules.Units, rules.Names);
}
