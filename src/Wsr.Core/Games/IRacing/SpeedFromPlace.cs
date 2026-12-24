using Wsr.Core.Model;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// How fast every car goes round the lap: iRacing tells no speed of others. A quarter of a second gives the speed in its middle;
/// the quarter before shows how it changes, so that a braking car is not taken for a faster one. Compared with the player's true
/// speed in a recorded race: 0.15 m/s off in the middle, 1 m/s in one of ten moments.
/// </summary>
internal sealed class SpeedFromPlace
{
    private const int Kept = 64;
    private const double Quarter = 0.25, Fastest = 150;
    private readonly float[] _places = new float[Kept * Frame.MaxCars];
    private readonly double[] _times = new double[Kept];
    private int _now, _before, _start;

    public SpeedFromPlace() => Forget();

    public void Forget() => Array.Fill(_times, double.NaN);

    /// <summary>Begins a new reading. Every car must be <see cref="Put"/> into it before it is asked for.</summary>
    public void Next(double time)
    {
        _now = (_now + 1) % Kept;
        _times[_now] = time;
        _before = Earlier(_now);
        _start = _before < 0 ? -1 : Earlier(_before);
    }

    public void Put(int car, float place) => _places[(_now * Frame.MaxCars) + car] = place;

    /// <summary>Metres per second on a lap of this length. NaN until the car has been seen for a quarter of a second, and when it was moved.</summary>
    public float Of(int car, float lapLength)
    {
        var (late, early) = (Between(car, _before, _now), Between(car, _start, _before));
        if (double.IsNaN(late)) return float.NaN;
        var half = double.IsNaN(early) ? 0 : (late - early) * (_times[_now] - _times[_before]) / (_times[_now] - _times[_start]);
        var speed = Math.Max(0, Math.Abs(late) + (late < 0 ? 0 : half)) * lapLength;
        return speed < Fastest ? (float)speed : float.NaN;
    }

    private double Between(int car, int from, int to)
    {
        if (from < 0 || to < 0) return double.NaN;
        var way = (double)_places[(to * Frame.MaxCars) + car] - _places[(from * Frame.MaxCars) + car];
        return (way < -0.5 ? way + 1 : way > 0.5 ? way - 1 : way) / (_times[to] - _times[from]);
    }

    /// <summary>The reading a quarter of a second before this one, -1 when there is none near enough.</summary>
    private int Earlier(int reading)
    {
        for (var back = 1; back < Kept / 2; back++)
        {
            var candidate = (reading - back + Kept) % Kept;
            var passed = _times[reading] - _times[candidate];
            if (!(passed >= 0)) return -1;
            if (passed >= Quarter) return passed < Quarter * 2 ? candidate : -1;
        }
        return -1;
    }
}
