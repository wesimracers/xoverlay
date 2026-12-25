namespace Wsr.Core.Race;

/// <summary>One braking of a lap to drive against. Places are lap fractions.</summary>
/// <param name="From">Where the pedal passes <see cref="On"/>, between two steps too: a whole step is off by half the time a good driver needs to press it.</param>
/// <param name="Slowest">Where the car is slowest after it.</param>
/// <param name="Peak">0 to 255.</param>
/// <param name="Gear">At the slowest place.</param>
public readonly record struct TargetBraking(float From, float Slowest, byte Peak, sbyte Gear)
{
    /// <summary>5 %: from here on it is a foot and no trembling sensor.</summary>
    public const byte On = 13;
    /// <summary>A braking for a corner reaches 12 % and takes off 2 m/s. Less is a tap to calm the car.</summary>
    public const byte Real = 31;
    /// <summary>90 % throttle: the foot is down, a blip does not get there.</summary>
    internal const byte FootDown = 230;
    private const float LeastSlower = 2;
    /// <summary>Seconds. Whoever is off the brake for less has not braked twice.</summary>
    internal const float Blink = 0.2f;

    /// <summary>All of them in driving order from the line. The one list for graph, sound and page.</summary>
    public static TargetBraking[] In(TargetLap lap)
    {
        var (found, steps, pressed) = (new List<TargetBraking>(), lap.Steps, Pressed(lap));
        for (var step = 1; step <= steps; step++)
        {
            if (!Begins(step)) continue;
            var (peak, slowest) = (lap.Brake[step], step);
            // Until the foot is on the throttle again, more than a blip, or the next braking begins. Behind the line the lap goes on.
            for (var i = step + 1; i < step + steps && (pressed[i % steps] || lap.Throttle[i % steps] < FootDown) && !Begins(i); i++)
            {
                peak = Math.Max(peak, lap.Brake[i % steps]);
                if (SpeedAt(i) < SpeedAt(slowest)) slowest = i;
            }
            var place = (step - Since(lap.Brake[step - 1], lap.Brake[step], lap.Brake[(step + 1) % steps], On)) / steps;
            slowest %= steps;
            if (lap.SpeedAt(place) - SpeedAt(slowest) >= LeastSlower) found.Add(new TargetBraking(place, slowest / (float)steps, peak, lap.Gear[slowest]));
        }
        return [.. found];

        float SpeedAt(int step) => lap.SpeedAt(step % steps / (float)steps);

        // The foot comes down, and not only a little: when it goes up slowly it trembles around the place from which on it counts.
        bool Begins(int step)
        {
            if (!pressed[step % steps] || pressed[(step - 1) % steps]) return false;
            for (var i = step; pressed[i % steps]; i++)
                if (lap.Brake[i % steps] >= Real) return true;
            return false;
        }
    }

    /// <summary>
    /// How far before a sample a pedal has passed a limit, as a share of the way from the sample before it. When nothing was on it there,
    /// the foot has begun somewhere in between, and in a ramp: then the place lies on the line through the first two samples above the
    /// limit. The line from the last one without a foot would be early.
    /// </summary>
    internal static float Since(float before, float now, float next, float limit)
    {
        var line = (now - limit) / (now - before);
        return before < limit / 10 && next > now ? Math.Min(line, (now - limit) / (next - now)) : line;
    }

    /// <summary>Where the foot is on the brake, by step. Off for a blink is not off.</summary>
    private static bool[] Pressed(TargetLap lap)
    {
        var (steps, last) = (lap.Steps, int.MinValue);
        var pressed = new bool[steps];
        // Twice round: the line is a place like any other.
        for (var i = 0; i < 2 * steps; i++)
        {
            if (lap.Brake[i % steps] < On) continue;
            for (var k = i - 1; k > last && last >= 0 && TimeAt(i) - TimeAt(last) < Blink; k--) pressed[k % steps] = true;
            (pressed[i % steps], last) = (true, i);
        }
        return pressed;

        float TimeAt(int step) => lap.Seconds[step % steps] + (step / steps * lap.Time);
    }
}
