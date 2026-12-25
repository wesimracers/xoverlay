using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// "Write everything down": what this app costs, one line every ten seconds while a game gives data, and every part that is
/// well no longer or again. Of a part only its name: its sentence may hold the name of a channel or a device.
/// </summary>
internal sealed class CostDiary(RaceLoop loop, OverlayHost overlays, Worker worker)
{
    private const int Every = 10;
    private readonly Dictionary<string, Health> _parts = [];
    private readonly Dictionary<string, double> _drawing = [];
    private int _seconds, _cleanUps;
    private double _frames, _slowest;
    private TimeSpan _background, _paused;

    /// <summary>Once per second.</summary>
    public void Note(Usage usage, IReadOnlyList<PartStatus> parts)
    {
        foreach (var part in parts)
        {
            if (_parts.TryGetValue(part.Name, out var before) && before == part.Health) continue;
            _parts[part.Name] = part.Health;
            Log.Info($"{part.Name}: {part.Health}");
        }
        if (loop.Status is not { Connected: true } status)
        {
            Begin();
            return;
        }
        (_frames, _slowest) = (_frames + status.FramesPerSecond, Math.Max(_slowest, status.WorstStepMs));
        foreach (var cost in overlays.Costs) _drawing[cost.Id] = _drawing.GetValueOrDefault(cost.Id) + (cost.MicrosecondsPerSecond / 1000);
        if (++_seconds < Every) return;
        var drawing = string.Join(", ", _drawing.OrderByDescending(cost => cost.Value).Select(cost => $"{cost.Key} {cost.Value / _seconds:F2}"));
        Log.Info($"cost: processor {usage.CpuPercent:F2} %, memory {usage.MemoryMb:F0} MB, {_frames / _seconds:F0} frames/s, slowest step {_slowest:F1} ms, background {(worker.Busy - _background).TotalMilliseconds / _seconds:F1} ms/s, "
            + $"{GC.CollectionCount(0) - _cleanUps} clean-ups in {(GC.GetTotalPauseDuration() - _paused).TotalMilliseconds:F1} ms, overlays{(overlays.Slower > 1 ? $" {overlays.Slower} times less often" : "")} in ms/s: {drawing}");
        Begin();
    }

    private void Begin()
    {
        (_seconds, _frames, _slowest, _background, _paused, _cleanUps) = (0, 0, 0, worker.Busy, GC.GetTotalPauseDuration(), GC.CollectionCount(0));
        _drawing.Clear();
    }
}
