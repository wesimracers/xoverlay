using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Knowledge;

/// <summary>What the app must have learned about a car on a track before it can plan a race.</summary>
public enum NeedKind : byte { PitLane, Fuel, Pace, FullTank, Map, Steering }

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
    public string Word => Kind switch { NeedKind.PitLane => "pit_lane", NeedKind.FullTank => "full_tank", _ => Kind.ToString().ToLowerInvariant() };
}

/// <summary>What the app still needs from the driver before the race: only what the coming race makes worth it, and never more than a quarter of an hour of it.</summary>
public static class Readiness
{
    private const int MostOpen = 5;
    private const float MostMinutes = 15, UsualLap = 100;

    /// <summary>The most valuable first, then what is known already. Empty without a car. On the race thread; it takes a fraction of a millisecond, so only when somebody asks.</summary>
    public static IReadOnlyList<Need> Of(RaceState race)
    {
        var me = race.Me;
        if (me < 0 || race.Info.Driver(me) is not { } driver || race.Info.Track.Key.Length == 0) return [];
        var (pace, stops) = (race.Pace[me], StopsOf(race, driver));
        var known = new Dictionary<NeedKind, Known>
        {
            [NeedKind.Fuel] = InLaps(race.Fuel.LapsKnown, Math.Min(5, race.Settings.FuelLaps), race.Fuel.PerLap),
            [NeedKind.Pace] = InLaps(pace.CleanLaps, 5, pace.Typical),
            [NeedKind.Map] = new(race.Track.Ready ? Trust.Measured : Trust.Unknown),
            [NeedKind.Steering] = new(race.Driving.Calibrated ? Trust.Measured : Trust.Unknown),
        };
        if (stops > 0) (known[NeedKind.PitLane], known[NeedKind.FullTank]) = (LaneOf(race, me, driver.ClassId), new(race.Tyres.Fade.IsKnown ? Trust.Measured : Trust.Unknown));
        return Sort(known, stops, LapOf(race, driver));

        static Known InLaps(int laps, int wanted, float value) => new(laps >= wanted ? Trust.Measured : laps > 0 || !float.IsNaN(value) ? Trust.Estimated : Trust.Unknown, laps);
    }

    /// <summary>Minutes for all that is open, a lap out of the pits and one back included. Laps that serve two things count once.</summary>
    public static float MinutesFor(IEnumerable<Need> needs, float lapSeconds)
    {
        var (normal, full, lane) = (0, 0, 0);
        foreach (var need in needs)
        {
            if (need.Kind is NeedKind.PitLane or NeedKind.Steering) lane = Math.Max(lane, need.ToDrive);
            else if (need.Kind == NeedKind.FullTank) full = need.ToDrive;
            else normal = Math.Max(normal, need.ToDrive);
        }
        // Coming back to the pits is the drive through the lane.
        var laps = normal + full + lane;
        return laps == 0 ? 0 : (laps + (lane > 0 ? 1 : 2)) * (lapSeconds > 0 ? lapSeconds : UsualLap) / 60;
    }

    /// <param name="known">Only what the coming race asks for.</param>
    internal static IReadOnlyList<Need> Sort(IReadOnlyDictionary<NeedKind, Known> known, int stops, float lapSeconds)
    {
        var all = known.Select(one => new Need(one.Key, one.Value, WantedFor(one.Key), WorthOf(one.Key, one.Value.Trust, stops))).OrderByDescending(need => need.Worth).ThenBy(need => need.Kind).ToList();
        var open = new List<Need>(MostOpen);
        foreach (var need in all.Where(need => need.IsOpen))
            if (open.Count < MostOpen && (open.Count == 0 || MinutesFor([.. open, need], lapSeconds) <= MostMinutes)) open.Add(need);
        return [.. open, .. all.Where(need => !need.IsOpen)];
    }

    private static int WantedFor(NeedKind kind) => kind switch { NeedKind.Fuel or NeedKind.Pace => 5, NeedKind.FullTank => 3, NeedKind.Map => 2, _ => 1 };

    /// <summary>
    /// Rough on purpose, it only makes the order. A pit lane that is guessed is off by about twelve seconds at every stop; with a
    /// wrong use of fuel one stop too many is planned; without the pace the number of laps is off by one.
    /// </summary>
    private static float WorthOf(NeedKind kind, Trust trust, int stops) => trust == Trust.Measured ? 0 : (kind switch
    {
        NeedKind.PitLane => 12 * stops, NeedKind.Fuel => 30, NeedKind.Pace => 10, NeedKind.FullTank => 3 * stops, NeedKind.Map => 1, _ => 0.5f,
    }) * (trust == Trust.Estimated ? 0.4f : 1);

    /// <summary>One look at the lane is enough: the way through it is the same for everybody.</summary>
    private static Known LaneOf(RaceState race, int me, int classId)
    {
        if (race.Strategy.PitLoss.Trust == Trust.Measured || race.Pits[me].Stops.Length > 0) return new Known(Trust.Measured);
        var seen = race.Pits.BestDriven(classId).Trust;
        return new Known(seen == Trust.Unknown ? race.Strategy.PitLoss.Trust : seen);
    }

    /// <summary>What a lap takes here: the driver's own, that of his class, or what the game says.</summary>
    public static float LapOf(RaceState race, DriverEntry driver) =>
        race.Pace[driver.CarIndex].Typical is > 0 and var own ? own : race.Pace.ClassNow(driver.ClassId) is > 0 and var usual ? usual : driver.ReferenceLap;

    /// <summary>Stops of the race that this event leads to. One when nobody knows how long it is.</summary>
    private static int StopsOf(RaceState race, DriverEntry driver)
    {
        const float usualStint = 3000;
        var lap = LapOf(race, driver);
        var length = float.NaN;
        foreach (var session in race.Info.Sessions)
            if (session.Kind == SessionKind.Race) length = session.TimeLimit > 0 ? (float)session.TimeLimit : session.LapLimit > 0 ? session.LapLimit * lap : float.NaN;
        var stint = race.Fuel.Capacity / race.Fuel.PerLap * lap;
        return float.IsNaN(length) ? 1 : (int)MathF.Ceiling(length / (stint > 0 ? stint : usualStint)) - 1;
    }
}
