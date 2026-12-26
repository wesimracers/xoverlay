namespace Wsr.Core.Race;

/// <summary>
/// How far his steering wheel is turned when the car turns so quickly at this speed. Lap files say how the car turned, and not where the wheel was: with this it can be drawn beside his own. It learns
/// from every bend that he drives, and begins with what is usual for a race car.
/// </summary>
public sealed class WheelRuler
{
    /// <summary>
    /// The angle is <c>bend * yaw / speed + slip * yaw * speed</c>: the first part for the bend itself (ratio of the steering times wheelbase), the second one for how much more the front tyres need the harder they
    /// push. On seven drives with two prototypes, half of all moments were hit within 5 degrees and nine of ten within 26, where the largest angle was 170.
    /// </summary>
    private const float UsualBend = 42, UsualSlip = 0.006f;
    /// <summary>m/s and rad/s: slower than that is manoeuvring, and on a straight there is nothing to learn.</summary>
    private const float Slowest = 8, Straight = 0.03f;
    /// <summary>What is old counts less and less, because another setup steers differently: after 23 seconds of bends it counts half.</summary>
    private const double Keeps = 0.9995;
    /// <summary>Degrees: whoever turns farther than that is spinning.</summary>
    private const float Farthest = 360;
    private Sums _seen, _usual;
    /// <summary>What comes out of them.</summary>
    private float _bend, _slip;

    /// <summary>For the two unknowns of a straight line through all readings.</summary>
    private struct Sums
    {
        public double BendBend, BendSlip, SlipSlip, BendWheel, SlipWheel;

        public void Add(double bend, double slip, double wheel, double weight)
        {
            BendBend += weight * bend * bend;
            BendSlip += weight * bend * slip;
            SlipSlip += weight * slip * slip;
            BendWheel += weight * bend * wheel;
            SlipWheel += weight * slip * wheel;
        }

        public void Fade() => (BendBend, BendSlip, SlipSlip, BendWheel, SlipWheel) = (BendBend * Keeps, BendSlip * Keeps, SlipSlip * Keeps, BendWheel * Keeps, SlipWheel * Keeps);
    }

    public WheelRuler() => Reset();

    public void Reset()
    {
        (_seen, _usual) = (default, default);
        // As if he had driven for some moments through a slow, a medium, a quick and a very quick bend: enough for the beginning, and soon outvoted.
        foreach (var (yaw, speed) in (ReadOnlySpan<(float, float)>)[(0.7f, 20), (0.5f, 35), (0.35f, 50), (0.25f, 70)]) _usual.Add(yaw / speed, yaw * speed, (UsualBend * yaw / speed) + (UsualSlip * yaw * speed), 8);
        Solve();
    }

    private void Solve()
    {
        var (a, b, c) = (_seen.BendBend + _usual.BendBend, _seen.BendSlip + _usual.BendSlip, _seen.SlipSlip + _usual.SlipSlip);
        var (d, e, all) = (_seen.BendWheel + _usual.BendWheel, _seen.SlipWheel + _usual.SlipWheel, (a * c) - (b * b));
        (_bend, _slip) = ((float)(((d * c) - (e * b)) / all), (float)(((e * a) - (d * b)) / all));
    }

    /// <summary>One moment. Whatever says nothing about bends is left out: slow, straight on, or turned against the slide.</summary>
    /// <param name="yaw">rad/s, positive to the left, as is the wheel.</param>
    /// <param name="wheel">Radians.</param>
    public void Take(float speed, float yaw, float wheel)
    {
        if (!(speed > Slowest && MathF.Abs(yaw) > Straight && yaw * wheel > 0 && float.RadiansToDegrees(MathF.Abs(wheel)) <= Farthest)) return;
        _seen.Fade();
        _seen.Add(yaw / speed, yaw * speed, wheel, 1);
        Solve();
    }

    /// <summary>A lap that he has driven here himself: from it everything is known before the first bend of today.</summary>
    public void Learn(TargetLap lap)
    {
        if (lap.Wheel.Length == 0 || lap.Yaw.Length == 0 || lap.Speed.Length == 0) return;
        for (var step = 0; step <= lap.Steps; step++) Take(lap.Speed[step], lap.Yaw[step], float.DegreesToRadians(lap.Wheel[step]));
    }

    /// <summary>Degrees, positive to the left. NaN when nobody knows how the car turned.</summary>
    public float DegreesFor(float yaw, float speed)
    {
        if (!(speed > 1)) return float.IsNaN(yaw + speed) ? float.NaN : 0;
        return float.RadiansToDegrees((_bend * yaw / speed) + (_slip * yaw * speed));
    }

    /// <summary>Where the wheel was on this lap, or would have been in his hands.</summary>
    public float On(TargetLap lap, float place) => lap.WheelAt(place) is var wheel && !float.IsNaN(wheel) ? wheel : DegreesFor(lap.YawAt(place), lap.SpeedAt(place));
}
