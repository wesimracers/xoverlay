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
    private const byte Real = 31;
    private const float LeastSlower = 2;

    /// <summary>All of them in driving order from the line. The one list for graph, sound and page.</summary>
    public static TargetBraking[] In(TargetLap lap)
    {
        const byte footDown = 230;
        var brake = lap.Brake;
        var (found, steps) = (new List<TargetBraking>(), lap.Steps);
        for (var step = 1; step <= steps; step++)
        {
            if (brake[step] < On || brake[step - 1] >= On) continue;
            var (from, peak, slowest) = (step, brake[step], step);
            // Until the foot is on the throttle again or the next braking begins. Behind the line the lap goes on.
            for (var i = step + 1; i < step + steps; i++)
            {
                var (at, before) = (i % steps, (i - 1) % steps);
                if (lap.Throttle[at] >= footDown || (brake[at] >= On && brake[before] < On)) break;
                peak = Math.Max(peak, brake[at]);
                if (lap.SpeedAt(at / (float)steps) < lap.SpeedAt(slowest % steps / (float)steps)) slowest = i;
            }
            var place = (from - 1 + ((On - brake[from - 1]) / (float)(brake[from] - brake[from - 1]))) / steps;
            slowest %= steps;
            if (peak >= Real && lap.SpeedAt(place) - lap.SpeedAt(slowest / (float)steps) >= LeastSlower) found.Add(new TargetBraking(place, slowest / (float)steps, peak, lap.Gear[slowest]));
        }
        return [.. found];
    }
}
