namespace Wsr.Core.Race;

public enum RaceEventKind : byte
{
    None,
    // Session
    SessionStarted, GreenFlag, CautionStarted, CautionEnded, LastLap, Checkered, PlayerFinished,
    // Every car
    LapCompleted, PersonalBest, ClassBest, PositionGained, PositionLost, PitEntered, PitExited, TyreKindChanged, PaceSlower, PaceFaster,
    PenaltyGiven, PenaltyServed, Retired, CarStopped, BackUnderway, DriverChanged,
    // The player
    IncidentPoints, NearMiss, OffTrack, DriverMark, BlueFlag, ClosingFast, SetupChanged, ControlChanged, TankLow, ServiceStarted, ServiceFinished,
    // Conditions
    WetnessChanged, RainStarted, RainStopped, DeclaredWet, DeclaredDry,
    // Conclusions
    StrategyChanged, CrossoverNear, TyresAging,
    /// <summary>Corner passes and driving numbers of the player's last lap are ready.</summary>
    LapAnalysed,
    /// <summary>One of the driver's orders is due. Value = its place in the list when it fired.</summary>
    OrderDue,
}

/// <summary>Something that happened. Small on purpose: whoever reads it looks up the details in the race state.</summary>
/// <param name="Number">Counts up from 1 and never repeats within a run of the app.</param>
/// <param name="Clock">Our steady clock.</param>
/// <param name="Car">The car it happened to, or -1.</param>
/// <param name="Other">A second car, or -1.</param>
/// <param name="Value">Meaning depends on the kind: seconds, points, places, laps, wetness step.</param>
/// <param name="Before">The value before, when that makes sense.</param>
public readonly record struct RaceEvent(long Number, RaceEventKind Kind, double Clock, double SessionTime, int Car, int Other, float Value, float Before, int Lap, float Fraction);

/// <summary>
/// The story of the session as a list of events. The newest 1024 stay in memory. Readers keep the last number they saw
/// and ask for everything after it, so nobody needs to subscribe.
/// </summary>
public sealed class RaceEventLog(RaceState race) : RaceModule(race)
{
    private const int Size = 1024;
    private readonly RaceEvent[] _ring = new RaceEvent[Size];

    public long LastNumber { get; private set; }

    public void Add(RaceEventKind kind, int car = -1, int other = -1, float value = float.NaN, float before = float.NaN)
    {
        var known = (uint)car < (uint)Frame.CarCount;
        LastNumber++;
        _ring[LastNumber % Size] = new RaceEvent(LastNumber, kind, Race.Now, Frame.SessionTime, car, other, value, before,
            known ? Frame.Cars[car].Lap : -1, known ? Frame.Cars[car].LapFraction : float.NaN);
    }

    /// <summary>The next event after <paramref name="number"/>; false when there is none yet.</summary>
    public bool TryNext(ref long number, out RaceEvent next)
    {
        number = Math.Max(number, LastNumber - Size);
        if (number >= LastNumber)
        {
            next = default;
            return false;
        }
        next = _ring[++number % Size];
        return true;
    }

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
