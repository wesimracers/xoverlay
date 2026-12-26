using System.Text;

namespace Wsr.Core.Doctor;

/// <summary>What one overlay has cost in the last second.</summary>
/// <param name="Microseconds">To work it out and to paint it.</param>
/// <param name="Pictures">Those in which something had changed.</param>
public readonly record struct OverlayCost(string Id, double Microseconds, int Pictures, int Pixels);

/// <summary>What the whole app has cost in the last second.</summary>
/// <param name="Frames">Read from the game.</param>
/// <param name="StepMs">The longest step of the race thread.</param>
/// <param name="Background">All work in the background since the app was started.</param>
/// <param name="CleanUp">All breaks for cleaning up memory since then.</param>
/// <param name="Slower">Above 1 the overlays are painted less often, because the limit of the driver is reached.</param>
public readonly record struct AppCost(float CpuPercent, float MemoryMb, double Frames, double StepMs, TimeSpan Background, TimeSpan CleanUp, int Slower, IReadOnlyList<OverlayCost> Overlays)
{
    /// <summary>The part of the memory that the free ears of the engineer have.</summary>
    public float EarsMb { get; init; }
    /// <summary>The part that the film of the last seconds has.</summary>
    public float ClipMb { get; init; }
}

/// <summary>For whoever looks for the reason of a stutter: one line for every ten seconds, the dearest overlay first. Ids and numbers, nothing else.</summary>
public sealed class CostDiary
{
    private const int Seconds = 10;
    private readonly Dictionary<string, (double Microseconds, int Pictures, long Pixels)> _overlays = [];
    private AppCost? _before;
    private int _seconds;
    private double _frames, _longest;

    /// <summary>The newest line, empty before the first.</summary>
    public string Last { get; private set; } = "";

    /// <summary>Once per second. True when there is a new line.</summary>
    /// <param name="now">Null while no game runs: what the app does then costs nobody anything.</param>
    public bool Take(AppCost? now)
    {
        if (now is not { } cost || _before is not { } before)
        {
            Begin(now);
            return false;
        }
        (_frames, _longest) = (_frames + cost.Frames, Math.Max(_longest, cost.StepMs));
        foreach (var overlay in cost.Overlays)
        {
            var sum = _overlays.GetValueOrDefault(overlay.Id);
            _overlays[overlay.Id] = (sum.Microseconds + overlay.Microseconds, sum.Pictures + overlay.Pictures, sum.Pixels + overlay.Pixels);
        }
        if (++_seconds < Seconds) return false;
        // var text = new StringBuilder($"costs per second: {cost.CpuPercent:F2} % processor, {cost.MemoryMb:F0} MB{(cost.EarsMb > 0 ? $" with {cost.EarsMb:F0} for the free ears" : "")}, {_frames / Seconds:F0} frames, longest step {_longest:F1} ms, ");  // 261226-110601 CLA
        var text = new StringBuilder($"costs per second: {cost.CpuPercent:F2} % processor, {cost.MemoryMb:F0} MB{(cost.EarsMb > 0 ? $" with {cost.EarsMb:F0} for the free ears" : "")}{(cost.ClipMb > 0 ? $" with {cost.ClipMb:F0} for the clip" : "")}, {_frames / Seconds:F0} frames, longest step {_longest:F1} ms, ");  // 261226-110601 CLA
        text.Append($"background {(cost.Background - before.Background).TotalMilliseconds / Seconds:F1} ms, clean-ups {(cost.CleanUp - before.CleanUp).TotalMilliseconds / Seconds:F1} ms{(cost.Slower > 1 ? $", overlays {cost.Slower} times slower" : "")}");
        foreach (var (id, (time, pictures, pixels)) in _overlays.OrderByDescending(overlay => overlay.Value.Microseconds))
            text.Append($" | {id} {time / Seconds / 1000:F2} ms, {(double)pictures / Seconds:0.#} pictures, {pixels / Seconds} pixels");
        Last = text.ToString();
        Begin(now);
        return true;
    }

    private void Begin(AppCost? now)
    {
        _overlays.Clear();
        (_before, _seconds, _frames, _longest) = (now, 0, 0, 0);
    }
}
