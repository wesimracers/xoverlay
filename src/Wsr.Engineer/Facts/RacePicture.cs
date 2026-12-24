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
/// <param name="Facts">What the race does not know: a setup test, a race that is over. Then the call rests on these alone.</param>
public readonly record struct CallSubject(int Car = -1, Place Place = default, RaceEvent Event = default, Order? Order = null, OwnRule? Rule = null, FactSheet? Facts = null);

/// <summary>Everything the engineer knows, as sheets of facts. Runs on the race thread, well under a millisecond, and only when somebody asks.</summary>
public static class RacePicture
{
    /// <summary>How to read the sheets, for the rules of the AI.</summary>
    public const string Legend =
        """
        Race data come as JSON in blocks. "me" is the driver you talk to. "ahead" and "behind" are the next cars for position in his class, "leader" leads his class.
        "road_ahead" and "road_behind" are the nearest cars on the road, of any class and maybe no rivals; "faster_behind" and "slower_ahead" are traffic he will meet.
        Every number has its unit in its name. Gaps are measured from the driver. "faster" says whose laps are quicker, "gap_trend" what the gap does. "short" and "spare" count to the end of the race without another stop.
        "stop" is what the strategist wants, "now_" in it what happens after a stop on this lap. "net_place" and the gaps in "goal" count all stops that everybody still has to make.
        "estimated" lists what was worked out or is a forecast, "old" what was measured some time ago: he hears that by itself. "not_reported" is what the game never tells, "not_known_yet" what needs more laps: say so and never guess.
        A block or name that is missing is not known.
        """;

    private const int NewsInPicture = 5;
    private const double NewsSeconds = 600;

    /// <summary>The whole situation in about a page: goes to the AI with every question.</summary>
    public static FactSheet Whole(RaceState race, PictureRules rules)
    {
        var blocks = new Blocks(race, rules);
        blocks.Session();
        blocks.Me();
        blocks.TheLeader();
        blocks.Ahead();
        blocks.Behind();
        blocks.Road();
        blocks.Fuel();
        blocks.Energy();
        blocks.Tyres();
        blocks.Damage();
        blocks.Health(alsoUnknown: false);
        blocks.Penalty();
        blocks.Limits();
        blocks.Stop();
        blocks.Goal();
        blocks.Saving();
        blocks.Doors();
        blocks.Weather();
        blocks.Grip();
        blocks.PlacesToKnow();
        blocks.Corner();
        blocks.Orders();
        var (me, ahead, behind) = (race.Me, race.Me < 0 ? -1 : blocks.NextInClass(race.Me, -1), race.Me < 0 ? -1 : blocks.NextInClass(race.Me, 1));
        blocks.News(NewsInPicture, NewsSeconds, car => car < 0 || car == me || car == ahead || car == behind || (race.Standings.Mine is { Count: > 0 } table && car == table.Rows[0].Car));
        if (race.Session is { IsRace: false } && !race.Frame.Player.Driving) blocks.StillToLearn();
        blocks.NotYet();
        blocks.NotReported();
        return blocks.Sheet;
    }

    /// <summary>The facts for one fixed call, by the names its sentences use. What is not known is not in it: then the call stays unsaid.</summary>
    public static FactSheet For(string call, RaceState race, PictureRules rules, CallSubject? subject = null)
    {
        var blocks = new Blocks(race, rules);
        blocks.For(call, subject ?? new CallSubject(Car: -1));
        return blocks.Sheet;
    }
}
