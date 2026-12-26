using System.Runtime.InteropServices;
using Wsr.Core.Race;

namespace Wsr.Core.Games.Lmu;

/// <summary>Reads the car out of a recording every ten metres of a lap.</summary>
/// <param name="tenth">Ticks between two values of the distance that are looked at.</param>
internal sealed class DriveTrace(DriveFile drive, Signal? distance, Signal? speed, double toSpeed, double length, double wheelRange, long tenth)
{
    private const double Gravity = 9.81, Percent = 0.01;
    /// <summary>LMU puts every track on a map around 60 degrees north, 0 east.</summary>
    private const double MapNorth = 60, MetresPerDegree = 111_320, MetresPerDegreeEast = MetresPerDegree / 2;
    /// <summary>More than this between two values: the car was moved.</summary>
    private const double LongestStep = 100;
    // Before the game cuts in at a gear change, and before its help for braking.
    private readonly Signal? _throttle = drive.Find("Throttle Pos Unfiltered") ?? drive.Find("Throttle Pos"), _brake = drive.Find("Brake Pos Unfiltered") ?? drive.Find("Brake Pos");
    private readonly Signal? _steering = drive.Find("Steering Pos"), _gear = drive.Find("Gear"), _north = drive.Find("GPS Latitude"), _east = drive.Find("GPS Longitude");
    /// <summary>Positive to the right. Older files count to 1, newer ones to 100.</summary>
    private readonly double _toSteering = -wheelRange / 2 * (drive.UnitOf("Steering Pos") == "%" ? Percent : 1);
    private readonly Signal? _push = Sideways(drive, speed, toSpeed, tenth);

    /// <summary>Empty when it has holes.</summary>
    public IReadOnlyList<TracePoint> Of(DriveLap lap)
    {
        if (distance is null || !(length > 0)) return [];
        var points = new List<TracePoint>((int)(length / RunLap.Step) + 1);
        var begin = double.NaN;
        var tick = FirstOf(lap);
        var here = Unrolled(lap, tick);
        for (; tick + tenth < drive.Ticks && tick < lap.End + (5 * tenth) && points.Count * RunLap.Step < length; tick += tenth)
        {
            var next = Unrolled(lap, tick + tenth);
            if (next - here > LongestStep) return [];
            // The car can stand or roll back: a place counts when it is reached for the first time.
            for (var place = points.Count * (double)RunLap.Step; here <= place && next > place && place < length; place += RunLap.Step)
            {
                var share = (place - here) / (next - here);
                var time = drive.Time(tick) + ((drive.Time(tick + tenth) - drive.Time(tick)) * share);
                if (points.Count == 0) begin = time;
                points.Add(PointAt(tick + (tenth * share), (float)(time - begin)));
            }
            here = next;
        }
        return points.Count * RunLap.Step >= length ? points : [];
    }

    /// <summary>The same lap with everything the file has of the pedals: to drive against. Null when a piece of it is missing.</summary>
    public TargetLap? Whole(DriveLap lap)
    {
        // The distance comes ten times a second, the pedals more often. Further than this in a tenth of a second no car goes.
        const int parts = 5;
        const double most = 25;
        if (distance is null || speed is null || _throttle is null || _brake is null || _gear is null || !(length > 0)) return null;
        var samples = new List<TraceSample>();
        for (var (tick, place) = (FirstOf(lap), 0.0); place < 1; tick += tenth)
        {
            if (tick + tenth >= drive.Ticks) return null;
            var (here, next, from, until) = (Unrolled(lap, tick), Unrolled(lap, tick + tenth), drive.Time(tick), drive.Time(tick + tenth));
            if (next < 0) continue;
            if (Math.Abs(next - here) > most) return null;
            for (var part = 0; part < parts && place < 1; part++)
            {
                var (share, at) = (part / (double)parts, tick + (tenth * (part / (double)parts)));
                place = (here + ((next - here) * share)) / length;
                // Only the last one before the line belongs to it.
                if (place < 0) samples.Clear();
                samples.Add(new TraceSample
                {
                    Time = from + ((until - from) * share), Place = (float)(place - Math.Floor(place)), Speed = Value(speed, at, toSpeed), Throttle = Value(_throttle, at, Percent), Brake = Value(_brake, at, Percent), Gear = (sbyte)_gear[(long)at],
                    Yaw = float.NaN, Steering = Value(_steering, at, _toSteering),
                });
            }
        }
        return TargetLap.From(CollectionsMarshal.AsSpan(samples), (float)length, lap.Time, null, out _);
    }

    private long FirstOf(DriveLap lap) => Math.Max(0, (lap.First / tenth * tenth) - (5 * tenth));

    /// <summary>Metres from the line that began the lap: below 0 just before it, above the length just after the next one.</summary>
    private double Unrolled(DriveLap lap, long tick)
    {
        var place = distance![tick];
        var share = (tick - lap.First) / (double)(lap.End - lap.First);
        return share < 0.2 && place > length / 2 ? place - length : share > 0.8 && place < length / 2 ? place + length : place;
    }

    private TracePoint PointAt(double tick, float time)
    {
        var north = _north is null ? float.NaN : (float)((_north.Between(tick) - MapNorth) * MetresPerDegree);
        return new(time, Value(speed, tick, toSpeed), Value(_throttle, tick, Percent), Value(_brake, tick, Percent), Value(_steering, tick, _toSteering), Value(_push, tick, Gravity),
            _gear is null ? sbyte.MinValue : (sbyte)_gear[(long)tick], Value(_east, tick, MetresPerDegreeEast), north);
    }

    private static float Value(Signal? signal, double tick, double factor) => signal is null ? float.NaN : (float)(signal.Between(tick) * factor);

    /// <summary>
    /// The push to the side, positive in a left turn. Up to version 1.4 LMU had the names of the two swapped, and no file says
    /// which version wrote it. But braking and accelerating shows in the speed: the signal that follows it is not the one we want.
    /// </summary>
    private static Signal? Sideways(DriveFile drive, Signal? speed, double toSpeed, long tenth)
    {
        if (speed is null || drive.Find("G Force Lat") is not { } first || drive.Find("G Force Long") is not { } second) return null;
        var (one, two) = (new Likeness(), new Likeness());
        for (var tick = 3 * tenth; tick + (3 * tenth) < drive.Ticks; tick += tenth)
        {
            var seconds = drive.Time(tick + (3 * tenth)) - drive.Time(tick - (3 * tenth));
            if (speed[tick] * toSpeed < 20 || seconds > 1) continue;
            var gain = (speed[tick + (3 * tenth)] - speed[tick - (3 * tenth)]) / seconds;
            one.Add(gain, first[tick]);
            two.Add(gain, second[tick]);
        }
        return one.Strength > 0.6 && two.Strength < 0.4 ? second : two.Strength > 0.6 && one.Strength < 0.4 ? first : null;
    }

    /// <summary>How well two rows of numbers follow each other: 0 not at all, 1 exactly.</summary>
    private sealed class Likeness
    {
        private double _count, _x, _y, _xx, _yy, _xy;

        public double Strength => Math.Abs((_count * _xy) - (_x * _y)) / Math.Sqrt(((_count * _xx) - (_x * _x)) * ((_count * _yy) - (_y * _y)));

        public void Add(double x, double y) => (_count, _x, _y, _xx, _yy, _xy) = (_count + 1, _x + x, _y + y, _xx + (x * x), _yy + (y * y), _xy + (x * y));
    }
}
