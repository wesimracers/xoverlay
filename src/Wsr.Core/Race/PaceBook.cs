using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>The speed of one car right now, in seconds per lap. Every number is NaN until there are enough clean laps.</summary>
public sealed class CarPace
{
    /// <summary>For the next few laps: weighted mean, newest laps count most. A mean, because medians forecast too fast.</summary>
    public float Now { get; internal set; } = float.NaN;
    /// <summary>For long forecasts: a slower weighted mean.</summary>
    public float Forecast { get; internal set; } = float.NaN;
    /// <summary>Median of the last nine clean laps: "a normal lap". Never multiply it by laps to go.</summary>
    public float Typical { get; internal set; } = float.NaN;
    /// <summary>What the driver can do on a free lap (30th percentile). For display only.</summary>
    public float Potential { get; internal set; } = float.NaN;
    /// <summary>Lap-to-lap spread in seconds, blended with what is normal for the class.</summary>
    public float Noise { get; internal set; } = float.NaN;
    /// <summary>Seconds per lap the car gets slower (+) or faster (-) within the running stint, fuel and tyres together: burning fuel hides most of the wear. For the tyres alone see <see cref="TyreBook.Fade"/>.</summary>
    public float Slope { get; internal set; } = float.NaN;
    /// <summary>Clean laps behind these numbers.</summary>
    public int CleanLaps { get; internal set; }
    /// <summary>Confirmed change of pace in seconds per lap against the level before; 0 when steady.</summary>
    public float Shift { get; internal set; }

    internal void Clear()
    {
        Now = Forecast = Typical = Potential = Noise = Slope = float.NaN;
        CleanLaps = 0;
        Shift = 0;
    }
}

/// <summary>Pace of every car, cleaned from stops, yellows and accidents.</summary>
public sealed class PaceBook : RaceModule
{
    private readonly CarPace[] _cars = new CarPace[Frame.MaxCars];

    public PaceBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarPace();
    }

    public CarPace this[int car] => _cars[car];

    /// <summary>Median of <see cref="CarPace.Now"/> over a class, NaN when unknown.</summary>
    public float ClassNow(int classId) => float.NaN;

    public override void Reset()
    {
        foreach (var car in _cars) car.Clear();
    }

    public override void Update()
    {
    }
}
