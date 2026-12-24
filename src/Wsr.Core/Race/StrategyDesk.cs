namespace Wsr.Core.Race;

/// <summary>Where a car would come back on track after a stop, and who would be around it.</summary>
public readonly record struct RejoinForecast
{
    public static readonly RejoinForecast Unknown = new() { CarAhead = -1, CarBehind = -1, GapAhead = float.NaN, GapBehind = float.NaN, TrafficCost = float.NaN, PitLoss = float.NaN };

    /// <summary>Class position after the stop, 0 when unknown.</summary>
    public int ClassPosition { get; init; }
    public int CarAhead { get; init; }
    public float GapAhead { get; init; }
    /// <summary>Cars of the same class as <see cref="CarAhead"/> that follow each other within 1.5 seconds and begin with it: "behind 4 GT3". 0 = not counted.</summary>
    public int TrainAhead { get; init; }
    public int CarBehind { get; init; }
    public float GapBehind { get; init; }
    /// <summary>Seconds lost to traffic in the first three laps out, an estimate.</summary>
    public float TrafficCost { get; init; }
    /// <summary>Total time the stop costs.</summary>
    public float PitLoss { get; init; }
    public Trust Trust { get; init; }
}

public enum HingeKind : byte { None, CautionWithinLaps, RainWithinMinutes, DryWithinMinutes, SaveLitresPerLap, SlowerThanSecondsPerLap }

/// <summary>What would have to happen to make another option better, for example a caution within the next 6 laps.</summary>
public readonly record struct Hinge(HingeKind Kind, float Value);

/// <param name="Lap">Stop at the end of this lap.</param>
/// <param name="Fuel">Litres to add, 0 = none.</param>
/// <param name="Energy">Percent of virtual energy to add (LMU), NaN when the car has none.</param>
/// <param name="Tyres">Compound to fit, see <see cref="Model.TyreMark"/>; Unknown = keep the old ones.</param>
public readonly record struct PlannedStop(int Lap, float Fuel, float Energy, char Tyres);

/// <summary>One way to drive the rest of the race.</summary>
public sealed record StopOption
{
    public IReadOnlyList<PlannedStop> Stops { get; init; } = [];
    /// <summary>Seconds slower than the best option.</summary>
    public float Cost { get; init; }
    /// <summary>Expected class position at the finish.</summary>
    public float Position { get; init; } = float.NaN;
    /// <summary>Chance that this is better than <see cref="StrategyDesk.Plan"/>, 0..1.</summary>
    public float Chance { get; init; } = float.NaN;
    public Hinge Hinge { get; init; }
}

/// <summary>A plan the driver asks about. Null = the strategist chooses.</summary>
/// <param name="StopInLaps">0 = at the end of this lap, -1 = no more stop.</param>
/// <param name="Fuel">Litres.</param>
/// <param name="Energy">Percent of virtual energy (LMU).</param>
public readonly record struct PlanQuestion(int StopInLaps, float? Fuel, float? Energy, Model.TyreKind? Tyres);

/// <summary>Will one car catch another? Honest about how fast such forecasts lose their value.</summary>
/// <param name="Gap">Seconds the chaser is behind the target in the race now, whole laps included. Negative = already in front.</param>
/// <param name="PerLap">Seconds per lap the chaser gains (+) or loses (-).</param>
/// <param name="Laps">Most likely number of laps until contact, NaN when it is not expected before the next stop.</param>
/// <param name="Earliest">Contact comes between Earliest and Latest in 8 of 10 cases. Never say Laps without them.</param>
/// <param name="Expected">Gap after <paramref name="Horizon"/> laps, between Low and High in 8 of 10 cases.</param>
/// <param name="Chance">Chance that the chaser is in front at the end of the forecast, 0..1.</param>
/// <param name="CleanLaps">Clean laps behind it, of the car that has fewer.</param>
public readonly record struct CatchForecast(float Gap, float PerLap, float Laps, float Earliest, float Latest, int Horizon, float Expected, float Low, float High, float Chance, int CleanLaps, Trust Trust);

public enum GoalKind : byte { None, Push, Hold, Save }

public enum GoalReason : byte { None, CarBehindIsAThreat, CarAheadIsInReach, NobodyNear, SavingSkipsAStop, SavingReachesTheFlag, PointsNearlyGone }

/// <summary>How hard to drive now, with its reason. None while nobody can know: early, in short races, in changing weather, under yellow.</summary>
/// <param name="Car">The car that decides it, -1 when none.</param>
/// <param name="Ahead">Net gaps in seconds to the next car of the class in front and behind, all stops counted.</param>
/// <param name="Amount">Save: litres (or percent of energy) per lap.</param>
public readonly record struct PaceGoal(GoalKind Kind, GoalReason Reason, int Car, float Ahead, float Behind, float Amount, int SinceLap)
{
    public static readonly PaceGoal None = new(GoalKind.None, GoalReason.None, -1, float.NaN, float.NaN, float.NaN, -1);
}

/// <summary>What saving fuel or energy has cost so far, beside the price of one more stop. Said as "while saving", never "because of saving".</summary>
/// <param name="PerLap">Seconds a saving lap costs against the driver's own normal laps.</param>
/// <param name="ExtraStop">Seconds one more stop would cost.</param>
/// <param name="LiftMetres">Metres to lift earlier on each of the straights in <paramref name="LiftAt"/> (number of the corner that follows).</param>
public sealed record SavingBill(float PerLap, float SoFar, float ExtraStop, int SavingLaps, int NormalLaps, float LiftMetres, IReadOnlyList<int> LiftAt, Trust Trust);

public enum DoorKind : byte { SkipAStop, OtherTyres, Undercut, CoverRival, LongerStint }

/// <summary>A choice that will soon be gone.</summary>
/// <param name="LastLap">The last lap on which it can still be taken.</param>
/// <param name="Worth">Seconds.</param>
/// <param name="Need">What it asks for: saving per lap as a share (0.03 = 3%), else NaN.</param>
public readonly record struct Door(DoorKind Kind, int LastLap, float Worth, float Need, int Car);

public enum NextKind : byte { StopWindow, PlannedStop, RivalStop, LeaderLapsMe, LastLap, LowSun }

/// <summary>Something to come within the next laps, for the strip. Only what is at least 70% sure.</summary>
public readonly record struct NextMark(NextKind Kind, int FirstLap, int LastLap, int Car);

/// <summary>What a rival will probably do next.</summary>
/// <param name="LapsUntilStop">Most likely laps until the next stop, NaN when none is expected.</param>
/// <param name="StopSoon">Chance of a stop within the next three laps.</param>
/// <param name="StopsOwed">Stops the car still needs, as a decimal number.</param>
/// <param name="NetGap">Seconds between him and the player with everybody's remaining stops counted, positive = he is ahead.</param>
/// <param name="Threat">Chance that the order between the two still changes before the flag, 0..1. Below 0.05 he is not the player's race.</param>
/// <param name="EnergyLaps">Laps his virtual energy lasts (LMU), NaN elsewhere.</param>
/// <param name="Damaged">Repair flag, a fast repair used, or a confirmed loss of pace.</param>
public readonly record struct RivalPlan(int Car, float LapsUntilStop, float StopSoon, float StopsOwed, bool SavingFuel, float NetGap, float Threat, float EnergyLaps, bool Damaged, Trust Trust)
{
    public static RivalPlan Unknown(int car) => new(car, float.NaN, float.NaN, float.NaN, false, float.NaN, float.NaN, float.NaN, false, Trust.Unknown);
}

/// <summary>
/// The strategist. Finds the best stops with exact search, compares options with the same random events for all of them,
/// and says how sure it is. Runs on a worker with a copy of the numbers; results appear here when they are ready.
/// </summary>
public sealed class StrategyDesk(RaceState race) : RaceModule(race)
{
    /// <summary>Total time a stop costs under green, learned for this track.</summary>
    public Reading PitLoss { get; private set; } = Reading.Unknown;
    /// <summary>Best option first, for every idea (how many stops, wet or dry) only its best one. Empty until the race has enough data.</summary>
    public IReadOnlyList<StopOption> Options { get; private set; } = [];
    /// <summary>
    /// The plan we stand by. Replaced only by one that is better by more than 2 s with a chance of at least 70%, so advice does not
    /// jump from lap to lap. A stop leaves it in the frame in which it is counted (<see cref="CarPits.Count"/>), without waiting
    /// for the next look: else everybody who reads it would call the driver in once more. Null until there is one.
    /// </summary>
    public StopOption? Plan { get; private set; }
    /// <summary>First and last lap of the stop window in which every lap costs less than two seconds more than the best. (0, 0) when no stop is needed, (-1, -1) while unknown.</summary>
    public (int First, int Last) Window { get; private set; } = (-1, -1);
    /// <summary>What happens if the player stops at the end of this lap.</summary>
    public RejoinForecast IfStopNow { get; private set; } = RejoinForecast.Unknown;
    /// <summary>The same for each of the next laps, index 0 = this lap, at most 8. Empty when unknown.</summary>
    public IReadOnlyList<RejoinForecast> Rejoin { get; private set; } = [];
    /// <summary>Tyres that cost no time at the next stop, because filling takes longer: 0, 2 or 4.</summary>
    public int FreeTyres { get; private set; }
    /// <summary>New tyres go on at this stop: the plan wants them, or they cost no time. For the order on the card and for the words about it.</summary>
    public bool TakesTyres(in PlannedStop stop) => stop.Tyres != Model.TyreMark.Unknown || FreeTyres == 4;
    /// <summary>Push, hold or save.</summary>
    public PaceGoal Goal { get; private set; } = PaceGoal.None;
    /// <summary>Null while the driver does not save, or when nothing can be said.</summary>
    public SavingBill? Saving { get; private set; }
    /// <summary>Choices about to disappear, the most urgent first, at most three.</summary>
    public IReadOnlyList<Door> Doors { get; private set; } = [];
    public IReadOnlyList<NextMark> Next { get; private set; } = [];
    /// <summary>Plan A, B and C as agreed before the race, with all their stops. The letter stays with the idea while its laps move, see <see cref="LetterOf"/>.</summary>
    public IReadOnlyList<(char Letter, StopOption Plan)> Letters { get; private set; } = [];
    /// <summary>Class position with everybody's remaining stops counted, 0 when unknown.</summary>
    public int NetPosition { get; private set; }
    /// <summary>Chance of finishing on each class place, index 0 = first. Empty in the first quarter of the race: nobody can know then.</summary>
    public IReadOnlyList<float> PlaceChances { get; private set; } = [];
    /// <summary>Seconds the player gains per litre saved: small when a stop is due anyway, large when it removes a stop. NaN when unknown.</summary>
    public float LitreWorth { get; private set; } = float.NaN;

    /// <summary>
    /// The letter of the idea that a plan follows: as many stops in the whole race, and from now on on the same kinds of tyres.
    /// '\0' when it is none of those agreed on. The one answer for screen and voice.
    /// </summary>
    /// <param name="made">Real stops so far, see <see cref="CarPits.Count"/>: a plan holds only those that are still to come.</param>
    public static char LetterOf(StopOption plan, IReadOnlyList<(char Letter, StopOption Plan)> letters, int made)
    {
        // A stop that keeps the tyres fits to any kind, but only when no other idea says exactly the same.
        for (var exact = 1; exact >= 0; exact--)
        {
            for (var i = 0; i < letters.Count; i++)
            {
                var agreed = letters[i].Plan.Stops;
                var same = made >= 0 && agreed.Count == made + plan.Stops.Count;
                for (var stop = 0; same && stop < plan.Stops.Count; stop++)
                {
                    var (one, other) = (Model.TyreMark.KindOf(agreed[made + stop].Tyres), Model.TyreMark.KindOf(plan.Stops[stop].Tyres));
                    same = one == other || (exact == 0 && (one == Model.TyreKind.Unknown || other == Model.TyreKind.Unknown));
                }
                if (same) return letters[i].Letter;
            }
        }
        return '\0';
    }

    /// <summary>Forecast for two cars of any class, over the given number of laps.</summary>
    public CatchForecast Catch(int chaser, int target, int laps = 10) => default;

    /// <summary>
    /// Compares the driver's own plan with the best one, with the same random events. Call it on the race thread; the worker
    /// answers. Null when the race has too little data.
    /// </summary>
    public Task<StopOption?> TryAsync(PlanQuestion plan, CancellationToken stop) => Task.FromResult<StopOption?>(null);

    public RivalPlan PlanOf(int car) => RivalPlan.Unknown(car);

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
