using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;

namespace Wsr.Engineer.Facts;

/// <summary>What may leave this PC, and how numbers are told.</summary>
/// <param name="Names">Off: car numbers only.</param>
/// <param name="BoughtSetups">On: also what comes from bought setups. There is no middle.</param>
/// <param name="Shelf">Knows which setup is a bought one. Without it every setup that is not a fixed one counts as bought.</param>
public sealed record PictureRules(Units Units, bool Names, bool BoughtSetups, ISetupShelf? Shelf = null)
{
    /// <summary>On: also what a bought lap does better than the driver, see <see cref="Core.Settings.TargetSettings.BoughtAllowed"/>.</summary>
    public bool BoughtLaps { get; init; }

    /// <summary>Something that was allowed until now is not any more.</summary>
    public bool Forbids(PictureRules before) => (before.Names && !Names) || (before.BoughtSetups && !BoughtSetups) || (before.BoughtLaps && !BoughtLaps);
}

/// <summary>What one call is about, when the race alone does not say it.</summary>
/// <param name="Event">What has just happened, when it began with that.</param>
/// <param name="Order">The driver's order that is due.</param>
/// <param name="Rule">The driver's own rule that is about to be broken.</param>
/// <param name="Facts">What the race does not know: a setup test, a race that is over. Then the call rests on these alone.</param>
/// <param name="Lap">The lap that has just ended, and the corner they work on.</param>
/// <param name="Told">What he has heard last of it: seconds between him and this car, or his place.</param>
public readonly record struct CallSubject(int Car = -1, Place Place = default, RaceEvent Event = default, Order? Order = null, OwnRule? Rule = null, FactSheet? Facts = null, LapTalk? Lap = null, float? Told = null);

/// <summary>Everything the engineer knows, as sheets of facts. Runs on the race thread, well under a millisecond, and only when somebody asks.</summary>
public static class RacePicture
{
    /// <summary>How to read the sheets, for the rules of the AI.</summary>
    public const string Legend =
        // "lap" are his last laps with their sectors, "sector" the turns in each and his times beside the best ones, "last_lap_against_the_one_before" the corners that made the difference between these two. "corner" is where he loses against his own best passes, "leaders" where against the best three others of his class, in seconds on every lap.  // 261226-201731 CLA
        // removed  261226-201731 CLA
        """
        The data come as JSON in blocks, all of them of this moment. A list is a table: "columns" once, then "rows"; "n" counts the rows, and for laps, turns and cars it is their number. null means not known.
        "me" is the driver you talk to. "ahead" and "behind" are the next cars for position in his class, "leader" leads his class. "field" is his class in its order, with the gap of everybody to him.
        "road_ahead" and "road_behind" are the nearest cars on the road, of any class and maybe no rivals; "faster_behind" and "slower_ahead" are traffic he will meet.
        Every number has its unit in its name. Gaps are measured from the driver. "faster" says whose laps are quicker, "equal" that it is too close to tell, "gap_trend" what the gap does, and where it goes up and down "gap_lately" what has become of it since the gap some laps ago that stands beside it. "short" and "spare" count to the end of the race without another stop.
        "laps_vary_by" is how far his clean laps lie apart anyway: a smaller difference between two laps or two setups says nothing. "stop" is what the strategist wants, from "from_lap" to "to_lap" is his window, "loss" is what a stop on this very lap would cost in all, "planned_loss" what the planned one costs and "standing" how long he stands there, "now_" what happens after a stop on this lap, whether one is planned or not. "planned_stop" are all stops of that plan, "option" the plans he has worked out, and "costs" what each of them loses against the best one: "in_the_pits", "on_old_tyres", "by_weight_of_fuel" and "by_saving" are the seconds of the whole race that go there, so two plans side by side say why one is dearer, and "has_to_save" is what it asks for on every lap. "net" places and gaps count all stops that everybody still has to make.
        "fill_to" is what he sets in the pit menu of Le Mans Ultimate: what is in the car after the stop, not what goes in. For cars with energy "fuel_ratio" is set there instead of litres.
        "lap" are his last laps with their sectors, "sector" the turns in each, his times beside the best ones and how he stands there: "usual" is the mean of his best three of the last five clean laps, "he_is" weak, even or strong against the middle of his class on the same tyres, "place" his place in this sector alone. What lies between him and "car_ahead" or "car_behind" stands there too, so you see in which sector a fight is won. "field" has the usual sectors of everybody.
        While the track changes "wet_tyres_faster_by" and "dry_tyres_faster_by" in "sector" say what the other tyres would do in that sector now: the road is ready for a change when the sum over the lap says so, and one sector that still costs a lot is where a car on them goes off. "faster_by_its_tyres" and "slower_by_its_tyres" in "field" are what the tyres of a car bring it on every lap against those on the other kind, with what is normal for its driver taken off: that is how you see whether a change has paid. "last_lap_against_the_one_before" the corners that made the difference between these two. "corner" is where he loses against his own best passes, "leaders" where against the best three others of his class, in seconds on every lap.
        "against_target" is his usual lap against his target lap, his own best one or that of somebody else: call it the target. What he loses in a "target_corner" comes on top of "lost_everywhere", and every difference in it says what the target does.
        "in_the_car" is what he can turn while he drives, "setup" and "values" what is on the car, "earlier", "earlier_session" and "trouble" what is known of other days here. "last_race_here" is what you have written for today after the last race on this track: use it, and say what has become of it.
        "declared" is what race control has said about the track, "maybe_tyre" our guess which tyres are quicker as long as nobody has tried. "plan" is the letter of the plan agreed on before the race that he follows. "not_known_yet" is what needs more laps, or another moment: say so.
        "fast_repair" says whether he still has one. "T5" is turn 5. "estimated" and "old" name the numbers that are not measured now. A block or name that is missing is not measured: when he asks for it say so, and what you would expect from what you know.
        """;

    private const int NewsInPicture = 5;
    private const double NewsSeconds = 600;

    /// <summary>The whole situation: goes to the AI with every question.</summary>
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
        blocks.Hybrid();
        blocks.Tyres(everything: true);
        blocks.InTheCar();
        blocks.Damage();
        blocks.Health(alsoUnknown: false);
        blocks.Penalty();
        blocks.Limits();
        blocks.MyIncidents();
        blocks.Stop();
        blocks.Letter();
        blocks.Goal();
        blocks.Saving();
        blocks.Doors();
        blocks.AllPlans();
        blocks.Weather();
        blocks.WeatherToCome();
        blocks.Grip();
        blocks.PlacesToKnow();
        blocks.Corner();
        blocks.Target();
        blocks.Corners();
        blocks.MyLaps();
        blocks.WhoIsOnWhat();
        blocks.TheClass();
        blocks.Orders();
        var (me, ahead, behind, leader) = (race.Me, blocks.Next(-1), blocks.Next(1), blocks.Leader);
        blocks.News(NewsInPicture, NewsSeconds, car => car < 0 || car == me || car == ahead || car == behind || car == leader);
        if (race.Session is { IsRace: false } && !race.Frame.Player.Driving) blocks.StillToLearn();
        blocks.NotYet();
        blocks.NotReported();
        return blocks.Sheet.Among([.. race.Info.Drivers.OfType<DriverEntry>().SelectMany(driver => rules.Names ? new[] { driver.CarNumber, driver.Name } : [driver.CarNumber])],
            [.. race.Track.Corners.Where(corner => corner.Official > 0).SelectMany(corner => new[] { (corner.Name, corner.Official), (Name: corner.Own, corner.Official) }).Where(corner => corner.Name.Length > 0).DistinctBy(corner => corner.Name)]);
    }

    /// <summary>What hardly changes while he is here: the track, his car, earlier days. It goes before the conversation, and the services keep it.</summary>
    public static FactSheet Seldom(RaceState race, PictureRules rules)
    {
        var blocks = new Blocks(race, rules);
        blocks.Here();
        blocks.KnownFromBefore();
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
