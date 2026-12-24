using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Knowledge;

/// <summary>What the app must have learned about a car on a track before it can plan a race.</summary>
public enum NeedKind : byte { PitLane, Fuel, Pace, Map, Steering }

/// <summary>How well one of these things is known.</summary>
/// <param name="Trust">Measured = well enough. Estimated = from another car, an older game or too few laps. Unknown = missing.</param>
/// <param name="Laps">Laps it rests on.</param>
/// <param name="Learned">When, null = in this session.</param>
public readonly record struct Known(Trust Trust, int Laps = 0, DateTimeOffset? Learned = null);

/// <summary>One thing the app needs, and what it takes to give it.</summary>
/// <param name="Wanted">Laps until it is known well.</param>
/// <param name="Worth">Seconds by which the plan for the race can be wrong without it.</param>
public sealed record Need(NeedKind Kind, Known Known, int Wanted, float Worth)
{
    public bool IsOpen => Known.Trust != Trust.Measured;

    /// <summary>Laps still to drive for it.</summary>
    public int ToDrive => !IsOpen ? 0 : Math.Max(1, Known.Learned is null ? Wanted - Known.Laps : Wanted);

    /// <summary>Its word in the fixed call "need.first".</summary>
    public string Word => Kind switch { NeedKind.PitLane => "pit_lane", NeedKind.Fuel => "fuel", NeedKind.Pace => "pace", NeedKind.Map => "map", _ => "stall" };
}

/// <summary>What the app still needs from the driver before the race: only what the coming race makes worth it, and never more than a quarter of an hour of it.</summary>
public static class Readiness
{
    private const float MostMinutes = 15, UsualLap = 100, UsualStint = 3000;

    /// <summary>The most valuable first, then what is known already. Empty without a car. On the race thread; it takes a fraction of a millisecond, so only when somebody asks.</summary>
    public static IReadOnlyList<Need> Of(RaceState race)
    {
        var me = race.Me;
        if (me < 0 || race.Info.Driver(me) is not { } driver || race.Info.Track.Key.Length == 0) return [];
        var (lap, stops, pace) = (LapOf(race, driver), StopsOf(race, driver), race.Pace[me]);
        var some = SomeLaps(lap);
        // Nobody can get more laps out of the fuel book than the driver has asked it to use.
        var fuel = Math.Min(some, Math.Max(1, race.Settings.FuelLaps));
        var needs = new List<Need>(5)
        {
            New(NeedKind.Fuel, InLaps(race.Fuel.LapsKnown, fuel, race.Fuel.PerLap), fuel, stops), New(NeedKind.Pace, InLaps(pace.CleanLaps, some, pace.Typical), some, stops),
            New(NeedKind.Map, new(race.Track.Ready ? Trust.Measured : Trust.Unknown), 2, stops), New(NeedKind.Steering, new(race.Driving.Calibrated ? Trust.Measured : Trust.Unknown), 1, stops),
        };
        if (stops > 0) needs.Add(New(NeedKind.PitLane, LaneOf(race, driver), 1, stops));
        return Sort(needs, lap);

        static Known InLaps(int laps, int wanted, float value) => new(laps >= wanted ? Trust.Measured : laps > 0 || !float.IsNaN(value) ? Trust.Estimated : Trust.Unknown, laps);
    }

    /// <summary>
    /// The worth is rough on purpose, it only makes the order. A pit lane that is guessed is off by about twelve seconds at every
    /// stop, with a wrong use of fuel one stop too many is planned, without the pace the number of laps is off by one.
    /// </summary>
    internal static Need New(NeedKind kind, Known known, int wanted, int stops)
    {
        var worth = kind switch { NeedKind.PitLane => 12 * stops, NeedKind.Fuel => stops > 0 ? 30 : 15, NeedKind.Pace => 10, NeedKind.Map => 1, _ => 0.5f };
        return new Need(kind, known, wanted, worth * (known.Trust switch { Trust.Measured => 0, Trust.Unknown => 1, _ => 0.4f }));
    }

    /// <summary>Five laps of a usual track. A long lap says more, two of them are enough.</summary>
    internal static int SomeLaps(float lapSeconds) => Math.Clamp((int)MathF.Round(5 * UsualLap / (lapSeconds > 0 ? lapSeconds : UsualLap)), 2, 5);

    /// <summary>Minutes for all that is open, with the lap out of the pits and the one back. Laps that serve several things count once.</summary>
    public static float MinutesFor(IEnumerable<Need> needs, float lapSeconds)
    {
        var (normal, lane) = (0, 0);
        foreach (var need in needs)
        {
            if (need.Kind is NeedKind.PitLane or NeedKind.Steering) lane = Math.Max(lane, need.ToDrive);
            else normal = Math.Max(normal, need.ToDrive);
        }
        // Whoever comes back to the pits drives through the lane anyway.
        var laps = normal + lane;
        return laps == 0 ? 0 : (laps + (lane > 0 ? 1 : 2)) * (lapSeconds > 0 ? lapSeconds : UsualLap) / 60;
    }

    /// <summary>What comes along with laps that are asked for anyway is always on the list.</summary>
    internal static IReadOnlyList<Need> Sort(IEnumerable<Need> needs, float lapSeconds)
    {
        var all = needs.OrderByDescending(need => need.Worth).ThenBy(need => need.Kind).ToList();
        var open = new List<Need>(all.Count);
        foreach (var need in all.Where(need => need.IsOpen))
            if (open.Count == 0 || MinutesFor([.. open, need], lapSeconds) <= Math.Max(MostMinutes, MinutesFor(open, lapSeconds))) open.Add(need);
        return [.. open, .. all.Where(need => !need.IsOpen)];
    }

    /// <summary>One look at the lane is enough: the way through it is the same for everybody of a class.</summary>
    private static Known LaneOf(RaceState race, DriverEntry driver)
    {
        var own = race.Pits[driver.CarIndex].Stops.Length > 0;
        var (planned, seen) = (race.Strategy.PitLoss.Trust, race.Pits.BestDriven(driver.ClassId).Trust);
        return new Known(own || planned == Trust.Measured || seen == Trust.Measured ? Trust.Measured : planned != Trust.Unknown || seen != Trust.Unknown ? Trust.Estimated : Trust.Unknown);
    }

    /// <summary>What a lap takes here: the driver's own, that of his class, or what the game says.</summary>
    public static float LapOf(RaceState race, DriverEntry driver) =>
        race.Pace[driver.CarIndex].Typical is > 0 and var own ? own : race.Pace.ClassNow(driver.ClassId) is > 0 and var usual ? usual : driver.ReferenceLap;

    /// <summary>Stops of the race that this event leads to. One when nobody knows how long it is.</summary>
    private static int StopsOf(RaceState race, DriverEntry driver)
    {
        var lap = LapOf(race, driver);
        var length = float.NaN;
        foreach (var session in race.Info.Sessions)
            if (session.Kind == SessionKind.Race) length = session.TimeLimit > 0 ? (float)session.TimeLimit : session.LapLimit > 0 ? session.LapLimit * lap : float.NaN;
        var stint = race.Fuel.Capacity / race.Fuel.PerLap * lap;
        return float.IsNaN(length) ? 1 : (int)MathF.Ceiling(length / (stint > 0 ? stint : UsualStint)) - 1;
    }
}
