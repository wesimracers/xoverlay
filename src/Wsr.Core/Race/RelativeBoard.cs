namespace Wsr.Core.Race;

/// <summary>What a nearby car means to the player.</summary>
public enum RelativeRole : byte
{
    Unknown,
    /// <summary>Same class, same lap: fighting for the same place.</summary>
    Rival,
    /// <summary>Same class, but a lap or more apart.</summary>
    SameClassOtherLap,
    /// <summary>Faster class: will come past, or is on the way past.</summary>
    FasterClass,
    /// <summary>Slower class: to be overtaken.</summary>
    SlowerClass,
}

public struct RelativeRow
{
    public int Car;
    /// <summary>Seconds on the road. Positive = the car is ahead of the player, negative = behind.</summary>
    public float Interval;
    public Trust Trust;
    /// <summary>Distance on the road in metres, same sign.</summary>
    public float Metres;
    /// <summary>Whole laps this car leads the player by in the race (+) or trails (-).</summary>
    public int LapsApart;
    /// <summary>How the interval changes, seconds per second, negative = getting closer. NaN when unknown.</summary>
    public float Closing;
    public RelativeRole Role;
}

/// <summary>Cars around the player on the road, by time, whatever their class. Pace car and absent cars are left out.</summary>
public sealed class RelativeBoard(RaceState race) : RaceModule(race)
{
    private readonly RelativeRow[] _ahead = new RelativeRow[Model.Frame.MaxCars], _behind = new RelativeRow[Model.Frame.MaxCars];
    private int _aheadCount, _behindCount;

    /// <summary>Closest first.</summary>
    public ReadOnlySpan<RelativeRow> Ahead => _ahead.AsSpan(0, _aheadCount);
    /// <summary>Closest first.</summary>
    public ReadOnlySpan<RelativeRow> Behind => _behind.AsSpan(0, _behindCount);

    public override void Reset() => _aheadCount = _behindCount = 0;

    public override void Update()
    {
    }
}
