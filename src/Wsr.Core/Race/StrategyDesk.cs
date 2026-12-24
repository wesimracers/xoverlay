namespace Wsr.Core.Race;

/// <summary>Where a car would come back on track after a stop, and who would be around it.</summary>
public readonly record struct RejoinForecast
{
    public static readonly RejoinForecast Unknown = new() { CarAhead = -1, CarBehind = -1, GapAhead = float.NaN, GapBehind = float.NaN, TrafficCost = float.NaN, PitLoss = float.NaN };

    /// <summary>Class position after the stop, 0 when unknown.</summary>
    public int ClassPosition { get; init; }
    public int CarAhead { get; init; }
    public float GapAhead { get; init; }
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

/// <summary>What a rival will probably do next.</summary>
/// <param name="LapsUntilStop">Most likely laps until the next stop, NaN when none is expected.</param>
/// <param name="StopSoon">Chance of a stop within the next three laps.</param>
/// <param name="StopsOwed">Stops the car still needs, as a decimal number.</param>
public readonly record struct RivalPlan(int Car, float LapsUntilStop, float StopSoon, float StopsOwed, bool SavingFuel, Trust Trust);

/// <summary>
/// The strategist. Finds the best stops with exact search, compares options with the same random events for all of them,
/// and says how sure it is. Runs on a worker with a copy of the numbers; results appear here when they are ready.
/// </summary>
public sealed class StrategyDesk(RaceState race) : RaceModule(race)
{
    /// <summary>Total time a stop costs under green, learned for this track.</summary>
    public Reading PitLoss => Reading.Unknown;
    /// <summary>Best option first. Empty until the race has enough data.</summary>
    public IReadOnlyList<StopOption> Options { get; private set; } = [];
    /// <summary>The plan we stand by. Replaced only by one that is better by more than 2 s with a chance of at least 70%, so advice does not jump from lap to lap. Null until there is one.</summary>
    public StopOption? Plan { get; private set; }
    /// <summary>First and last lap of the stop window in which every lap costs less than two seconds more than the best. (0, 0) when no stop is needed, (-1, -1) while unknown.</summary>
    public (int First, int Last) Window { get; private set; } = (-1, -1);
    /// <summary>What happens if the player stops at the end of this lap.</summary>
    public RejoinForecast IfStopNow { get; private set; } = RejoinForecast.Unknown;
    /// <summary>Class position with everybody's remaining stops counted, 0 when unknown.</summary>
    public int NetPosition { get; private set; }
    /// <summary>Chance of finishing on each class place, index 0 = first. Empty in the first quarter of the race: nobody can know then.</summary>
    public IReadOnlyList<float> PlaceChances { get; private set; } = [];
    /// <summary>Seconds the player gains per litre saved: small when a stop is due anyway, large when it removes a stop. NaN when unknown.</summary>
    public float LitreWorth { get; private set; } = float.NaN;

    /// <summary>Forecast for two cars of any class, over the given number of laps.</summary>
    public CatchForecast Catch(int chaser, int target, int laps = 10) => default;

    /// <summary>
    /// Compares the driver's own plan with the best one, with the same random events. Call it on the race thread; the worker
    /// answers. Null when the race has too little data.
    /// </summary>
    public Task<StopOption?> TryAsync(PlanQuestion plan, CancellationToken stop) => Task.FromResult<StopOption?>(null);

    public RivalPlan PlanOf(int car) => new(car, float.NaN, float.NaN, float.NaN, false, Trust.Unknown);

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
