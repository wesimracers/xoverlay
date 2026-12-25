using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Where every car was during the last six seconds, at the moments the game measured it. A car that was out of sight or
/// jumped begins again: a teleport or a bad connection must never look like a crash.
/// </summary>
internal sealed class TrafficTrail
{
    private const int Marks = 32;
    /// <summary>Seconds. A car older than Fresh has a bad connection.</summary>
    private const double Every = 0.19, LongestGap = 1.5, Fresh = 1, Settled = 2;
    /// <summary>Metres per second.</summary>
    public const float FastestCar = 130;
    /// <summary>Metres that a car may be corrected by without having jumped.</summary>
    private const float Shaken = 15;
    private readonly (double At, float Place)[] _marks = new (double, float)[Frame.MaxCars * Marks], _newest = new (double, float)[Frame.MaxCars];
    private readonly int[] _count = new int[Frame.MaxCars];
    private readonly double[] _since = new double[Frame.MaxCars];

    /// <summary>The car is on its way, not in the pits, and was measured without a break for a while. One that is held at the line does not stand there, it is somewhere behind it.</summary>
    public bool OnTrack(Frame frame, int car)
    {
        ref readonly var sample = ref frame.Cars[car];
        return sample.InWorld && !sample.HeldAtLine && !sample.OnPitRoad && sample.Spot is TrackSpot.OnTrack or TrackSpot.OffTrack && frame.SessionTime - sample.SeenAt < Fresh && sample.SeenAt - _since[car] >= Settled;
    }

    public void Clear()
    {
        for (var car = 0; car < _count.Length; car++) Break(car);
    }

    public void Break(int car) => (_count[car], _since[car]) = (0, double.NaN);

    /// <param name="length">Of the lap, in metres.</param>
    public void Note(int car, in CarSample sample, float length)
    {
        if (!sample.InWorld)
        {
            if (_count[car] > 0) Break(car);
            return;
        }
        if (sample.HeldAtLine) return;
        var (at, place) = _newest[car];
        var elapsed = sample.SeenAt - at;
        if (_count[car] > 0)
        {
            if (elapsed == 0) return;
            var way = Way(place, sample.LapFraction) * length;
            if (!(elapsed is > 0 and < LongestGap && way > -Shaken && way < (FastestCar * elapsed) + Shaken)) Break(car);
        }
        if (_count[car] == 0) _since[car] = sample.SeenAt;
        _newest[car] = (sample.SeenAt, sample.LapFraction);
        if (_count[car] > 0 && sample.SeenAt - _marks[Slot(car, _count[car] - 1)].At < Every) return;
        _marks[Slot(car, _count[car]++)] = _newest[car];
    }

    /// <summary>Where the car was at that session time, NaN when that is not known.</summary>
    public float PlaceAt(int car, double time)
    {
        if (_count[car] == 0) return float.NaN;
        var after = _newest[car];
        if (time >= after.At) return time - after.At < Every ? after.Place : float.NaN;
        for (var i = _count[car] - 1; i >= Math.Max(0, _count[car] - Marks); i--)
        {
            var before = _marks[Slot(car, i)];
            if (before.At <= time)
            {
                var place = before.Place + (Way(before.Place, after.Place) * (float)((time - before.At) / (after.At - before.At)));
                return place - MathF.Floor(place);
            }
            after = before;
        }
        return float.NaN;
    }

    /// <summary>From one place to another as a share of the lap, the short way round: negative = backwards.</summary>
    public static float Way(float from, float to)
    {
        var way = to - from;
        return way - MathF.Round(way);
    }

    private static int Slot(int car, int number) => (car * Marks) + (number % Marks);
}
