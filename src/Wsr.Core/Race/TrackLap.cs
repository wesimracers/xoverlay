namespace Wsr.Core.Race;

/// <summary>
/// One lap in equal steps, beginning at the line. In this form laps can be compared, and the middle one of several can be
/// taken at every place. Never changed after it was made.
/// </summary>
internal sealed class TrackLap(float metres, float[] seconds, byte[] work)
{
    /// <summary>In <see cref="Work"/>: the two lowest bits are the load, see <see cref="TrackModel.Load"/>.</summary>
    public const byte LoadBits = 3, Braking = 4, Lifting = 8;
    /// <summary>Pedals: from here on the driver brakes, and below here he is not at full throttle.</summary>
    public const float BrakeOn = 0.1f, FullThrottle = 0.9f;
    private const float LongestStep = 5;
    /// <summary>The two ends of a lap lie some metres apart, because nobody drives the same line twice. Farther apart than this share of the lap something was measured wrong.</summary>
    private const float WidestGap = 0.005f;

    private TrackLap(int steps, float metres) : this(metres, new float[steps], new byte[steps])
    {
    }

    /// <summary>Length of a step.</summary>
    public float Metres => metres;
    public int Steps => seconds.Length;
    /// <summary>For every step. The sum is the lap time.</summary>
    public float[] Seconds => seconds;
    /// <summary>What the driver had to do in every step, the most of it that happened.</summary>
    public byte[] Work => work;
    /// <summary>How sharply the car turned: 1 / radius in metres, positive to the left.</summary>
    public float[] Curve { get; } = new float[seconds.Length];
    /// <summary>The way of the car as a closed line, metres to the east and north of any point.</summary>
    public float[] X { get; } = new float[seconds.Length];
    public float[] Y { get; } = new float[seconds.Length];
    /// <summary>The way is known and fits together.</summary>
    public bool HasWay { get; private set; }

    public float SpeedAt(int step) => metres / seconds[step];

    /// <summary>A multiple of the points of the outline, so that one fits the other.</summary>
    public static int StepsFor(float length) => Math.Max(1, (int)MathF.Ceiling(length / (LongestStep * TrackOutline.Points))) * TrackOutline.Points;

    /// <summary>The newest whole lap in the samples; it may begin anywhere. Null when they hold less, or have a hole in it.</summary>
    public static TrackLap? From(ReadOnlySpan<TraceSample> samples, float length)
    {
        var steps = StepsFor(length);
        var lap = new TrackLap(steps, length / steps);
        var (filled, seam, gap) = (0, 0, (X: 0f, Y: 0f));
        double heading = 0, x = 0, y = 0, since = double.NaN, headingThen = 0;
        // In steps from the line, counted on over the laps. The place of a car wobbles a little: it waits instead of going back.
        double place = 0, reached = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            ref readonly var to = ref samples[i];
            if (i == 0 || to.Is(TraceMarks.Gap))
            {
                (filled, since) = (0, double.NaN);
                place = reached = to.Place * (double)steps;
                continue;
            }
            ref readonly var from = ref samples[i - 1];
            var passed = to.Time - from.Time;
            var moved = to.Place - from.Place;
            place += (moved - MathF.Round(moved)) * (double)steps;
            var next = Math.Max(reached, place);
            var turned = Turned(from, to, passed);
            var (east, north) = Way(from, to, passed);
            var doing = (byte)(to.Load | (to.Brake >= BrakeOn ? Braking : 0) | (to.Throttle < FullThrottle ? Lifting : 0));
            for (var border = Math.Floor(reached) + 1; border <= next; border++)
            {
                var part = (border - reached) / (next - reached);
                var step = (int)(border % steps);
                var (time, direction) = (from.Time + (passed * part), heading + (turned * part));
                if (!double.IsNaN(since))
                {
                    var before = (step + steps - 1) % steps;
                    lap.Seconds[before] = (float)(time - since);
                    lap.Curve[before] = (float)(direction - headingThen) / lap.Metres;
                    filled++;
                }
                (since, headingThen) = (time, direction);
                var (newX, newY) = ((float)(x + (east * part)), (float)(y + (north * part)));
                (seam, gap) = (step, (newX - lap.X[step], newY - lap.Y[step]));
                (lap.X[step], lap.Y[step], lap.Work[step]) = (newX, newY, 0);
            }
            for (var step = Math.Floor(reached); step <= next; step++) lap.Work[(int)(step % steps)] = Most(lap.Work[(int)(step % steps)], doing);
            (heading, x, y, reached) = (heading + turned, x + east, y + north, next);
        }
        if (filled < steps) return null;
        lap.HasWay = MathF.Sqrt((gap.X * gap.X) + (gap.Y * gap.Y)) < WidestGap * length;
        if (lap.HasWay) lap.Close(seam, gap.X, gap.Y);
        return lap;
    }

    private static byte Most(byte a, byte b) => (byte)(Math.Max(a & LoadBits, b & LoadBits) | ((a | b) & ~LoadBits));

    /// <summary>Radians to the left. The compass counts to the right.</summary>
    private static double Turned(in TraceSample from, in TraceSample to, double passed)
    {
        if (!float.IsNaN(from.Yaw + to.Yaw)) return (from.Yaw + to.Yaw) / 2 * passed;
        var turned = (from.Heading - to.Heading) / MathF.Tau;
        return (turned - MathF.Round(turned)) * MathF.Tau;
    }

    /// <summary>Metres to the east and north. A car also moves a little sideways when nobody would call it a slide: without that the map is wrong by several metres.</summary>
    private static (double East, double North) Way(in TraceSample from, in TraceSample to, double passed)
    {
        var (a, b) = (Velocity(from), Velocity(to));
        return ((a.East + b.East) / 2 * passed, (a.North + b.North) / 2 * passed);

        static (float East, float North) Velocity(in TraceSample sample)
        {
            var forward = (float.IsNaN(sample.Forward) ? sample.Speed : sample.Forward) * (float.IsNaN(sample.Pitch) ? 1 : MathF.Cos(sample.Pitch));
            var side = float.IsNaN(sample.Side) ? 0 : sample.Side;
            var (sin, cos) = MathF.SinCos(sample.Heading);
            return ((forward * sin) - (side * cos), (forward * cos) + (side * sin));
        }
    }

    /// <summary>Hides the gap in the last twentieth of the way, too gently to be seen.</summary>
    private void Close(int seam, float gapX, float gapY)
    {
        var fade = Steps / 20;
        for (var back = 0; back < fade; back++)
        {
            var (step, share) = ((seam - back + Steps) % Steps, 1 - (back / (float)fade));
            share *= share * (3 - (2 * share));
            (X[step], Y[step]) = (X[step] - (gapX * share), Y[step] - (gapY * share));
        }
    }

    /// <summary>
    /// The middle value of all laps at every place: one bad moment in one of them leaves no trace. Of two laps the quicker one
    /// counts at every place: with the mean a driver who once overshot a corner and stopped would be slow there for ever.
    /// </summary>
    public static TrackLap Middle(IReadOnlyList<TrackLap> laps)
    {
        if (laps.Count == 1) return laps[0];
        var middle = new TrackLap(laps[0].Steps, laps[0].Metres);
        Take(laps, lap => lap.Curve);
        var times = new float[laps.Count];
        Span<byte> loads = stackalloc byte[laps.Count];
        for (var step = 0; step < middle.Steps; step++)
        {
            var (braking, lifting) = (0, 0);
            for (var i = 0; i < loads.Length; i++)
            {
                times[i] = laps[i].Seconds[step];
                var one = laps[i].Work[step];
                loads[i] = (byte)(one & LoadBits);
                if ((one & Braking) != 0) braking++;
                if ((one & Lifting) != 0) lifting++;
            }
            times.AsSpan().Sort();
            middle.Seconds[step] = times[(times.Length - 1) / 2];
            loads.Sort();
            middle.Work[step] = (byte)(loads[loads.Length / 2] | (braking * 2 >= laps.Count ? Braking : 0) | (lifting * 2 >= laps.Count ? Lifting : 0));
        }
        var ways = laps.Where(lap => lap.HasWay).ToArray();
        if (ways.Length == 0) return middle;
        middle.HasWay = true;
        // Every way was measured from a point of its own.
        Take(ways, lap => lap.X, [.. ways.Select(lap => MiddleOf([.. ways[0].X.Zip(lap.X, (first, own) => first - own)]))]);
        Take(ways, lap => lap.Y, [.. ways.Select(lap => MiddleOf([.. ways[0].Y.Zip(lap.Y, (first, own) => first - own)]))]);
        return middle;

        void Take(IReadOnlyList<TrackLap> from, Func<TrackLap, float[]> part, float[]? shift = null)
        {
            var values = new float[from.Count];
            for (var step = 0; step < middle.Steps; step++)
            {
                for (var i = 0; i < values.Length; i++) values[i] = part(from[i])[step] + (shift?[i] ?? 0);
                part(middle)[step] = MiddleOf(values);
            }
        }
    }

    /// <summary>Sorts the values. NaN when there are none.</summary>
    public static float MiddleOf(Span<float> values)
    {
        if (values.IsEmpty) return float.NaN;
        values.Sort();
        return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
    }
}
