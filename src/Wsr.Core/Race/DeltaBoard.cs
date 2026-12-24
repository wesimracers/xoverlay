namespace Wsr.Core.Race;

/// <summary>Which lap the player is compared with.</summary>
public enum DeltaAgainst : byte { SessionBest, AllTimeBest, LastLap, ClassBest }

/// <summary>
/// How the running lap compares with a reference lap at the same place. The reference is a lap of the driver, stored by
/// distance, so it is right in every game and never uses an invalid lap. Only ClassBest is somebody else's: <see cref="PaceCurves.BestLapCells"/>.
/// </summary>
public sealed class DeltaBoard(RaceState race) : RaceModule(race)
{
    /// <summary>Seconds, negative = faster than the reference. NaN until a clean reference lap exists.</summary>
    public float Against(DeltaAgainst reference) => float.NaN;
    /// <summary>How that delta moves now, seconds per second.</summary>
    public float Trend(DeltaAgainst reference) => float.NaN;
    /// <summary>Lap time this lap will become if the rest is driven like the session best.</summary>
    public float PredictedLap { get; private set; } = float.NaN;

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
