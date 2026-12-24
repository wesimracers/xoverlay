namespace Wsr.Core.Race;

/// <summary>
/// What it costs to pass and to be passed by another class, place by place, learned from every pass of the whole field and
/// kept per track. The place decides between nothing and half a second.
/// </summary>
public sealed class TrafficPrices(RaceState race) : RaceModule(race)
{
    public const int Places = 20;

    /// <summary>Passes seen in this session and before, all classes together.</summary>
    public int Known { get; private set; }

    /// <summary>Seconds a car of <paramref name="myClass"/> loses when it meets one of <paramref name="otherClass"/> here. Whether it passes or is passed follows from the class speeds.</summary>
    public Reading Price(int myClass, int otherClass, float fraction) => Reading.Unknown;

    /// <summary>Lap fraction of the middle of the cheapest place, NaN until enough passes are known.</summary>
    public float Cheapest(int myClass, int otherClass) => float.NaN;

    /// <summary>Seconds this car has lost to other classes on its running lap, an estimate. 0 when it met nobody.</summary>
    public float OnThisLap(int car) => 0;

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
