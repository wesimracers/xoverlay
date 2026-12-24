using System.Globalization;
using Wsr.Core.Games.IRacing;

namespace Wsr.Lab;

/// <summary>What a lap file says, without the name of the driver.</summary>
internal static class TargetReport
{
    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        foreach (var path in args)
        {
            if (BlapFile.Read(File.ReadAllBytes(path)) is not var (head, lap))
            {
                Console.WriteLine($"{Path.GetFileName(path)}: no lap in it");
                continue;
            }
            Console.WriteLine($"{head.Car} at {head.Track}, version of {head.Build}: {lap.Time:F3} s, {lap.Length:F1} m, {lap.Steps} steps, full throttle {lap.Throttle.ToArray().Count(pedal => pedal > 242) * 100 / lap.Steps} %");
            for (var step = 1; step < lap.Steps; step++)
            {
                if (lap.Brake[step] < 13 || lap.Brake[step - 1] >= 13) continue;
                var (from, slowest, until) = (step, step, step);
                while (until < lap.Steps && (lap.Throttle[until] < 200 || lap.Brake[until] >= 13)) until++;
                for (var i = from; i < Math.Min(until + 20, lap.Steps); i++)
                    if (lap.SpeedAt(i / (float)lap.Steps) < lap.SpeedAt(slowest / (float)lap.Steps)) slowest = i;
                Console.WriteLine($"  brakes at {lap.Length * from / lap.Steps,5:F0} m with {lap.SpeedAt(from / (float)lap.Steps) * 3.6f,3:F0} km/h, up to {lap.Brake[from..until].ToArray().Max() / 2.55f,3:F0} %, slowest {lap.SpeedAt(slowest / (float)lap.Steps) * 3.6f,3:F0} km/h in gear {lap.Gear[slowest]} at {lap.Length * slowest / lap.Steps,5:F0} m, foot down at {lap.Length * until / lap.Steps,5:F0} m");
                step = Math.Max(step, until);
            }
        }
        return 0;
    }
}
