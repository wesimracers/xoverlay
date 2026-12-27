namespace Wsr.Core.Race;

/// <summary>Where a lap to drive against comes from.</summary>
public enum TargetSource : byte { OwnBest, LapFile, Telemetry }

/// <summary>
/// One lap that somebody has driven, in equal steps of the road from the line to the line. The driver is compared with it at
/// the same place, never at the same time. Never changed after it was made.
/// </summary>
/// <param name="length">Metres of the whole lap, as the game counts them.</param>
/// <param name="seconds">Since the line, at every step; the first is 0, the last one is the lap time. Never falls.</param>
/// <param name="throttle">0 to 255, at every step.</param>
/// <param name="gear">At every step; while he shifts the gear he comes from.</param>
public sealed class TargetLap(float length, float[] seconds, byte[] throttle, byte[] brake, sbyte[] gear)
{
    /// <summary>Metres between two steps, about.</summary>
    public const float Step = 2;
    /// <summary>Share of a lap by which two lengths of the same track may differ: some come rounded, some are measured.</summary>
    internal const float SameLength = 0.01f;

    public TargetSource Source { get; init; }
    /// <summary>Who drove it. For the page only: it is a real name, so it never goes into a log, a report, a recording, a shared picture or to an AI.</summary>
    public string Driver { get; init; } = "";
    /// <summary>The day of the game's version it was driven with, null when unknown. Cars change with updates.</summary>
    public DateOnly? Build { get; init; }
    /// <summary>It may not be his to pass on, see <see cref="TargetChoice.Bought"/>: viewers do not get to see it either.</summary>
    public bool Bought { get; init; }
    /// <summary>m/s on the speedometer, at every step. Empty = only way and time are known, and way per second is something else: a car on the inside of a hairpin gets on faster than it drives.</summary>
    public float[] Speed { get; init; } = [];
    /// <summary>How quickly the car turns, at every step, rad/s and positive to the left. Empty = not known.</summary>
    // public sbyte[] Turns { get; init; } = [];  // 261226-134130 CLA
    public float[] Yaw { get; init; } = [];  // 261226-134130 CLA
    /// <summary>Degrees of the steering wheel, at every step, positive to the left. Empty = not known: no lap file holds it. See <see cref="WheelRuler.On"/>.</summary>
    public float[] Wheel { get; init; } = [];

    public float Length => length;
    public float Time => seconds[^1];
    public int Steps => seconds.Length - 1;
    public ReadOnlySpan<float> Seconds => seconds;
    public ReadOnlySpan<byte> Throttle => throttle;
    public ReadOnlySpan<byte> Brake => brake;
    public ReadOnlySpan<sbyte> Gear => gear;

    public static int StepsFor(float length) => (int)MathF.Round(length / Step);

    // public static sbyte TurnOf(float radiansPerSecond)  // 261226-134130 CLA
    // removed  261226-134130 CLA
    // {  // 261226-134130 CLA
    // removed  261226-134130 CLA
        // const float hairpin = 0.8f;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // return float.IsNaN(radiansPerSecond) ? (sbyte)0 : (sbyte)MathF.Round(Math.Clamp(radiansPerSecond / hairpin, -1, 1) * 127);  // 261226-134130 CLA
        // removed  261226-134130 CLA
    // }  // 261226-134130 CLA
    // removed  261226-134130 CLA
    /// <summary>Seconds since the line when he was at this lap fraction.</summary>
    public float SecondsAt(float place) => Between(seconds, place);

    /// <summary>Seconds from one place to a later one, also when the line lies in between.</summary>
    public float SecondsBetween(float from, float until) => SecondsAt(until) - SecondsAt(from) + (until < from ? Time : 0);

    private float Between(float[] values, float place)
    {
        var at = Math.Clamp(place, 0, 1) * Steps;
        var step = Math.Min((int)at, Steps - 1);
        return values[step] + ((at - step) * (values[step + 1] - values[step]));
    }

    /// <summary>Lap fraction where he was so many seconds after the line. Goes on into the next lap and back into the one before.</summary>
    public float PlaceAt(float time)
    {
        time -= MathF.Floor(time / Time) * Time;
        var next = Array.BinarySearch(seconds, time);
        if (next < 0) next = ~next;
        if (next <= 0) return 0;
        if (next > Steps) return 1;
        var passed = seconds[next] - seconds[next - 1];
        return (next - 1 + (passed > 0 ? (time - seconds[next - 1]) / passed : 1)) / Steps;
    }

    /// <summary>m/s. Without <see cref="Speed"/> the way over ten metres by the clock.</summary>
    public float SpeedAt(float place)
    {
        if (Speed.Length > 0) return Between(Speed, place);
        var half = 5 / length;
        var (from, to) = (Math.Max(0, place - half), Math.Min(1, place + half));
        return (to - from) * length / (SecondsAt(to) - SecondsAt(from));
    }

    /// <summary>What his feet and his hand did there. Two metres are a tenth of a second in a hairpin, so the pedals are worked out between two steps.</summary>
    public (byte Throttle, byte Brake, sbyte Gear) PedalsAt(float place)
    {
        var at = Math.Clamp(place, 0, 1) * Steps;
        var step = Math.Min((int)at, Steps - 1);
        return (Between(throttle), Between(brake), gear[(int)MathF.Round(at)]);

        byte Between(byte[] pedal) => (byte)MathF.Round(pedal[step] + ((at - step) * (pedal[step + 1] - pedal[step])));
    }

    /// <summary>rad/s, NaN when nobody knows.</summary>
    public float YawAt(float place) => Yaw.Length > 0 ? Between(Yaw, place) : float.NaN;

    /// <summary>Degrees, NaN when nobody knows.</summary>
    // public sbyte TurnAt(float place)  // 261226-134130 CLA
    // removed  261226-134130 CLA
    // {  // 261226-134130 CLA
    // removed  261226-134130 CLA
        // if (Turns.Length == 0) return 0;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var at = Math.Clamp(place, 0, 1) * Steps;  // 261226-140050 CLA
        // removed  261226-134130 CLA
        // var step = Math.Min((int)at, Steps - 1);  // 261226-140050 CLA
        // removed  261226-134130 CLA
        // return (sbyte)MathF.Round(Turns[step] + ((at - step) * (Turns[step + 1] - Turns[step])));  // 261226-134130 CLA
        // removed  261226-134130 CLA
    // }  // 261226-134130 CLA
    // removed  261226-134130 CLA
    public float WheelAt(float place) => Wheel.Length > 0 ? Between(Wheel, place) : float.NaN;

    /// <summary>
    /// The same lap in another number of steps. iRacing tells the length of a track in whole tens of metres, a lap file is exact:
    /// step by step only laps with the same number of steps can be compared.
    /// </summary>
    public TargetLap InSteps(int steps)
    {
        if (steps == Steps) return this;
        // var (time, speed, turns) = (new float[steps + 1], Speed.Length > 0 ? new float[steps + 1] : [], Turns.Length > 0 ? new sbyte[steps + 1] : []);  // 261226-134130 CLA
        var (time, speed, yaw, wheel) = (new float[steps + 1], Speed.Length > 0 ? new float[steps + 1] : [], Yaw.Length > 0 ? new float[steps + 1] : [], Wheel.Length > 0 ? new float[steps + 1] : []);  // 261226-134130 CLA
        var (gas, brakes, gears) = (new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);
        for (var i = 0; i <= steps; i++)
        {
            var place = i / (float)steps;
            (time[i], (gas[i], brakes[i], gears[i])) = (SecondsAt(place), PedalsAt(place));
            if (speed.Length > 0) speed[i] = Between(Speed, place);
            // if (turns.Length > 0) turns[i] = TurnAt(place);  // 261226-134130 CLA
            if (yaw.Length > 0) yaw[i] = YawAt(place);  // 261226-134130 CLA
            if (wheel.Length > 0) wheel[i] = WheelAt(place);
        }
        // return new TargetLap(length, time, gas, brakes, gears) { Source = Source, Driver = Driver, Build = Build, Bought = Bought, Speed = speed, Turns = turns };  // 261226-134130 CLA
        return new TargetLap(length, time, gas, brakes, gears) { Source = Source, Driver = Driver, Build = Build, Bought = Bought, Speed = speed, Yaw = yaw, Wheel = wheel };  // 261226-134130 CLA
    }

    /// <summary>One lap out of a piece of each of these, which have the same number of steps.</summary>
    /// <param name="starts">Lap fractions at which the pieces begin, the first at the line.</param>
    internal static TargetLap Joined(TargetLap[] laps, float[] starts)
    {
        if (Array.TrueForAll(laps, lap => ReferenceEquals(lap, laps[0]))) return laps[0];
        var steps = laps[0].Steps;
        var (time, gas, brakes, gears) = (new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);
        var (speed, yaw, wheel) = (Room(static lap => lap.Speed), Room(static lap => lap.Yaw), Room(static lap => lap.Wheel));
        var before = 0f;
        for (var piece = 0; piece < laps.Length; piece++)
        {
            var lap = laps[piece];
            var (from, until) = ((int)MathF.Round(starts[piece] * steps), piece + 1 < laps.Length ? (int)MathF.Round(starts[piece + 1] * steps) : steps);
            for (var i = piece == 0 ? 0 : from + 1; i <= until; i++)
            {
                (time[i], gas[i], brakes[i], gears[i]) = (before + lap.Seconds[i] - lap.Seconds[from], lap.Throttle[i], lap.Brake[i], lap.Gear[i]);
                if (speed.Length > 0) speed[i] = lap.Speed[i];
                if (yaw.Length > 0) yaw[i] = lap.Yaw[i];
                if (wheel.Length > 0) wheel[i] = lap.Wheel[i];
            }
            before = time[until];
        }
        return new TargetLap(laps[0].Length, time, gas, brakes, gears) { Source = laps[0].Source, Build = laps[0].Build, Speed = speed, Yaw = yaw, Wheel = wheel };

        float[] Room(Func<TargetLap, float[]> of) => Array.TrueForAll(laps, lap => of(lap).Length == steps + 1) ? new float[steps + 1] : [];
    }

    /// <summary>A lap of the driver himself. Null when a piece of it is missing.</summary>
    /// <param name="samples">From the last one before the line to the first one behind the next line, see <see cref="TrackModel.TryLap"/>.</param>
    /// <param name="time">As the game counts it.</param>
    /// <param name="marks">What else was true, at every step.</param>
    internal static TargetLap? From(ReadOnlySpan<TraceSample> samples, float length, float time, DateOnly? build, out TraceMarks[] marks)
    {
        // A picture can lie exactly on the line. Added up from thousands of pictures the place is a little off then.
        const double hair = 1e-3;
        var steps = StepsFor(length);
        // var (seconds, speed, throttle, brake, gear, turns) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new sbyte[steps + 1]);  // 261226-134130 CLA
        var (seconds, speed, throttle, brake, gear, yaw, wheel) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new float[steps + 1], new float[steps + 1]);  // 261226-134130 CLA
        marks = new TraceMarks[steps + 1];
        var (next, began) = (0, double.NaN);
        sbyte engaged = 1;
        // In steps from the line. The place of a car wobbles a little: it waits instead of going back.
        var place = (samples[0].Place - 1.0) * steps;
        for (var (i, reached) = (1, place); i < samples.Length && next <= steps; i++)
        {
            ref readonly var from = ref samples[i - 1];
            ref readonly var to = ref samples[i];
            if (to.Is(TraceMarks.Gap)) return null;
            place += LapPlace.Way(from.Place, to.Place) * (double)steps;
            if (to.Gear > 0) engaged = to.Gear;
            for (; next <= steps && next <= place + hair; next++)
            {
                var share = (float)((next - reached) / (place - reached));
                var at = from.Time + ((to.Time - from.Time) * share);
                if (next == 0) began = at;
                (seconds[next], speed[next], gear[next], marks[next]) = ((float)(at - began), from.Speed + ((to.Speed - from.Speed) * share), engaged, to.Marks);
                // turns[next] = TurnOf(from.Yaw + ((to.Yaw - from.Yaw) * share));  // 261226-134130 CLA
                // removed  261226-134130 CLA
                (yaw[next], wheel[next]) = (from.Yaw + ((to.Yaw - from.Yaw) * share), float.RadiansToDegrees(from.Steering + ((to.Steering - from.Steering) * share)));
                // (throttle[next], brake[next]) = (PedalTrace.Share(from.Throttle + ((to.Throttle - from.Throttle) * share)), PedalTrace.Share(from.Brake + ((to.Brake - from.Brake) * share)));  // 261226-134130 CLA
                (throttle[next], brake[next]) = (Share(from.Throttle + ((to.Throttle - from.Throttle) * share)), Share(from.Brake + ((to.Brake - from.Brake) * share)));  // 261226-134130 CLA
            }
            reached = Math.Max(reached, place);
        }
        if (next <= steps || !(MathF.Abs(seconds[^1] - time) < 0.5f)) return null;
        // The game's clock at the line is finer than ours.
        var stretch = time / seconds[^1];
        for (var i = 0; i < seconds.Length; i++) seconds[i] *= stretch;
        seconds[^1] = time;
        // return new TargetLap(length, seconds, throttle, brake, gear) { Speed = speed, Turns = float.IsNaN(samples[^1].Yaw) ? [] : turns, Build = build };  // 261226-134130 CLA
        return new TargetLap(length, seconds, throttle, brake, gear) { Speed = speed, Yaw = Known(yaw), Wheel = Known(wheel), Build = build };  // 261226-134130 CLA

        static float[] Known(float[] values) => Array.Exists(values, float.IsNaN) ? [] : values;
        static byte Share(float value) => float.IsNaN(value) ? (byte)0 : (byte)MathF.Round(Math.Clamp(value, 0, 1) * byte.MaxValue);
    }
}
