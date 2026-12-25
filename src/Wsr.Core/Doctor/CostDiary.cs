using System.Text;

namespace Wsr.Core.Doctor;

/// <summary>What one overlay has cost in the last second.</summary>
/// <param name="Microseconds">To work it out and to paint it.</param>
/// <param name="Pictures">Those in which something had changed.</param>
public readonly record struct OverlayCost(string Id, double Microseconds, int Pictures, int Pixels);

/// <summary>What the whole app has cost in the last second.</summary>
/// <param name="Frames">Read from the game.</param>
/// <param name="StepMs">The longest step of the race thread.</param>
/// <param name="Slower">Above 1 the overlays are painted less often, because the limit of the driver is reached.</param>
public readonly record struct AppCost(float CpuPercent, float MemoryMb, double Frames, double StepMs, int Slower, IReadOnlyList<OverlayCost> Overlays);

/// <summary>For whoever looks for the reason of a stutter: one line for every ten seconds, the dearest overlay first. Ids and numbers, nothing else.</summary>
public sealed class CostDiary
{
    private const int Seconds = 10;
    private readonly Dictionary<string, (double Microseconds, int Pictures, long Pixels)> _overlays = [];
    private int _seconds;
    private double _frames, _longest;

    /// <summary>The newest line, empty before the first.</summary>
    public string Last { get; private set; } = "";

    /// <summary>Once per second. True when there is a new line.</summary>
    public bool Take(in AppCost now)
    {
        (_frames, _longest) = (_frames + now.Frames, Math.Max(_longest, now.StepMs));
        foreach (var overlay in now.Overlays)
        {
            var sum = _overlays.GetValueOrDefault(overlay.Id);
            _overlays[overlay.Id] = (sum.Microseconds + overlay.Microseconds, sum.Pictures + overlay.Pictures, sum.Pixels + overlay.Pixels);
        }
        if (++_seconds < Seconds) return false;
        var text = new StringBuilder($"costs per second: {now.CpuPercent:F2} % processor, {now.MemoryMb:F0} MB, {_frames / Seconds:F0} frames, longest step {_longest:F1} ms{(now.Slower > 1 ? $", overlays {now.Slower} times slower" : "")}");
        foreach (var (id, (time, pictures, pixels)) in _overlays.OrderByDescending(overlay => overlay.Value.Microseconds))
            text.Append($" | {id} {time / Seconds / 1000:F2} ms, {(double)pictures / Seconds:0.#} pictures, {pixels / Seconds} pixels");
        Last = text.ToString();
        _overlays.Clear();
        (_seconds, _frames, _longest) = (0, 0, 0);
        return true;
    }
}
