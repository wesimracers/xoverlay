namespace Wsr.Core.Race;

/// <summary>The one thing most worth knowing about a car. Higher value = more important.</summary>
public enum CarStatus : byte
{
    None,
    /// <summary>First lap after a stop.</summary>
    OutLap,
    /// <summary>Clearly slower than usual without a flag to explain it.</summary>
    Slow,
    OffTrack,
    InPitLane,
    InPitBox,
    Stopped,
    /// <summary>Warned for cutting the track.</summary>
    CutWarning,
    /// <summary>Must repair damage (meatball flag).</summary>
    MustRepair,
    Penalty,
    Finished,
    /// <summary>Left the session.</summary>
    Gone,
    Disqualified,
}

/// <summary>State of every car: penalties, pits, trouble. Also turns changes into events.</summary>
public sealed class CarStatusBoard(RaceState race) : RaceModule(race)
{
    private readonly CarStatus[] _status = new CarStatus[Model.Frame.MaxCars];

    public CarStatus this[int car] => _status[car];

    /// <summary>Seconds the car has been in this state.</summary>
    public float Since(int car) => float.NaN;

    /// <summary>
    /// Incident points of a car. Measured only where the game publishes them; for iRacing rivals an estimate from
    /// off-tracks and sudden stops, and marked as one.
    /// </summary>
    public Reading Incidents(int car) => Reading.Unknown;

    /// <summary>Penalties this session, given minus served, -1 when unknown.</summary>
    public int OpenPenalties(int car) => -1;

    public override void Reset() => Array.Clear(_status);

    public override void Update()
    {
    }
}
