using Wsr.Core.Race;

namespace Wsr.Core.Demo;

/// <param name="Start">Lap fraction where the bend begins.</param>
/// <param name="Length">Metres.</param>
/// <param name="Radius">Metres; positive turns left, negative right.</param>
public readonly record struct Bend(float Start, float Length, float Radius);

/// <summary>What a class of cars can do. Simple physics: grip that grows with speed, engine power, brakes.</summary>
/// <param name="Grip">Sideways acceleration without downforce, m/s2.</param>
/// <param name="Downforce">Extra sideways acceleration per (m/s) squared.</param>
/// <param name="Power">Watts per kilogram.</param>
public sealed record DemoClass(string Name, string CarName, string CarPath, int Id, int Color, float TopSpeed, float Grip, float Downforce, float Power, float Brakes, float FuelPerLap, float Tank);

/// <summary>
/// An invented track with believable corners. For every class it works out the fastest speed at every place, so cars
/// brake, turn and accelerate where real ones would.
/// </summary>
public sealed class DemoTrack
{
    /// <summary>Points along the lap.</summary>
    public const int Points = 2000;
    private readonly Dictionary<DemoClass, float[]> _speed = [];
    private readonly Dictionary<DemoClass, float> _lapTime = [];

    public DemoTrack(string name, float length, params Bend[] bends)
    {
        Name = name;
        Length = length;
        Curve = new float[Points];
        foreach (var bend in bends)
        {
            var first = (int)(bend.Start * Points);
            var count = Math.Max(2, (int)(bend.Length / length * Points));
            var ease = Math.Max(1, count / 4);
            for (var i = 0; i < count; i++)
            {
                var strength = Math.Min(1f, Math.Min(i + 1, count - i) / (float)ease);
                Curve[(first + i) % Points] += strength / bend.Radius;
            }
        }
        Bends = bends;
    }

    /// <summary>About 5.4 km with eleven corners of every kind: hairpin, chicane, fast sweepers, a long straight. Clockwise, and the bends alone almost lead back to the start.</summary>
    public static DemoTrack Default { get; } = new("Demo Park", 5423,
        new Bend(0.070f, 95, -48), new Bend(0.155f, 160, 210), new Bend(0.200f, 150, -190), new Bend(0.335f, 105, -88), new Bend(0.430f, 120, 62), new Bend(0.475f, 90, -30),
        new Bend(0.560f, 130, -105), new Bend(0.640f, 60, 45), new Bend(0.665f, 60, -45), new Bend(0.760f, 170, -260), new Bend(0.885f, 110, -70));

    public string Name { get; }
    public float Length { get; }
    /// <summary>Curvature in 1/m at every point, positive to the left.</summary>
    public float[] Curve { get; }
    public IReadOnlyList<Bend> Bends { get; }

    /// <summary>Speed in m/s at every point for a class on a dry track.</summary>
    public float[] SpeedOf(DemoClass car)
    {
        lock (_speed)
        {
            if (_speed.TryGetValue(car, out var known)) return known;
            var step = Length / Points;
            var speed = new float[Points];
            for (var i = 0; i < Points; i++)
            {
                var curve = MathF.Abs(Curve[i]);
                // v * v * curve = grip + downforce * v * v, solved for v. In fast bends the downforce alone can be enough.
                var needed = curve - car.Downforce;
                speed[i] = needed <= 0 ? car.TopSpeed : Math.Min(car.TopSpeed, MathF.Sqrt(car.Grip / needed));
            }
            for (var round = 0; round < 2; round++)
            {
                for (var i = Points - 1; i >= 0; i--)
                {
                    var next = speed[(i + 1) % Points];
                    speed[i] = Math.Min(speed[i], MathF.Sqrt((next * next) + (2 * car.Brakes * step)));
                }
                for (var i = 0; i < Points; i++)
                {
                    var before = speed[(i + Points - 1) % Points];
                    speed[i] = Math.Min(speed[i], MathF.Sqrt((before * before) + (2 * PullOf(car, before) * step)));
                }
            }
            return _speed[car] = speed;
        }
    }

    /// <summary>With the foot down, m/s2.</summary>
    internal static float PullOf(DemoClass car, float speed) => Math.Max(0.4f, Math.Min(car.Grip * 0.55f, car.Power / Math.Max(10, speed)) * (1 - (speed * speed / (car.TopSpeed * car.TopSpeed))));

    public float LapTimeOf(DemoClass car)
    {
        lock (_speed)
        {
            if (_lapTime.TryGetValue(car, out var known)) return known;
            var sum = 0f;
            foreach (var speed in SpeedOf(car)) sum += Length / Points / speed;
            return _lapTime[car] = sum;
        }
    }

    /// <summary>The fastest lap of such a car as something to drive against. The simulator shows the same pedals and gears for it.</summary>
    public TargetLap LapOf(DemoClass car)
    {
        var (speed, steps) = (SpeedOf(car), TargetLap.StepsFor(Length));
        var metres = Length / steps;
        // var (seconds, speeds, throttle, brake, gear, turns) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new sbyte[steps + 1]);  // 261226-134130 CLA
        var (seconds, speeds, throttle, brake, gear, yaw) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new float[steps + 1]);  // 261226-134130 CLA
        for (var step = 0; step <= steps; step++)
        {
            var (now, next, curve) = (At(speed, step / (float)steps), At(speed, (step + 1) / (float)steps), At(Curve, step / (float)steps));
            var pedals = PedalsAt(((next * next) - (now * now)) / 2 / metres, now, curve, car);
            // (speeds[step], throttle[step], brake[step], gear[step], turns[step]) = (now, (byte)MathF.Round(pedals.Throttle * 255), (byte)MathF.Round(pedals.Brake * 255), GearAt(now), TargetLap.TurnOf(now * curve));  // 261226-134130 CLA
            (speeds[step], throttle[step], brake[step], gear[step], yaw[step]) = (now, (byte)MathF.Round(pedals.Throttle * 255), (byte)MathF.Round(pedals.Brake * 255), GearAt(now), now * curve);  // 261226-134130 CLA
            if (step < steps) seconds[step + 1] = seconds[step] + (metres * 2 / (now + next));
        }
        // return new TargetLap(Length, seconds, throttle, brake, gear) { Speed = speeds, Turns = turns, Source = TargetSource.LapFile };  // 261226-134130 CLA
        return new TargetLap(Length, seconds, throttle, brake, gear) { Speed = speeds, Yaw = yaw, Source = TargetSource.LapFile };  // 261226-134130 CLA
    }

    /// <summary>What the feet do for this change of speed, m/s2.</summary>
    internal static (float Throttle, float Brake) PedalsAt(float pull, float speed, float curve, DemoClass car) =>
        (pull > -0.6f && pull < 0.05f && MathF.Abs(curve) < 0.001f ? 1 : pull > -0.6f && speed > 1 ? Math.Clamp(0.55f + (pull * 0.35f), 0.25f, 1) : 0, pull < -1.5f ? Math.Clamp(-pull / car.Brakes, 0, 1) : 0);

    internal static sbyte GearAt(float speed) => (sbyte)Math.Clamp((int)(speed / 14) + 1, 1, 7);

    public float At(float[] values, float fraction)
    {
        if (fraction is < 0 or >= 1) fraction -= MathF.Floor(fraction);
        var place = fraction * Points;
        var index = (int)place;
        var between = place - index;
        if (index == Points) index = 0;
        var next = index + 1 == Points ? 0 : index + 1;
        return values[index] + ((values[next] - values[index]) * between);
    }
}
