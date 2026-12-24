using Wsr.Core.Overlays;
using Wsr.Tests;
namespace Wsr.Lab;
internal static class Probe
{
    public static int Run()
    {
        var stage = new CockpitStage(seconds: 130);
        stage.Race.Settings.ClosingRate = 0.3f;
        stage.Game = stage.ComesBack(300, 28);
        var alerts = new AlertsOverlay();
        for (var i = 0; i < 100; i++)
        {
            stage.Run(0.1);
            var h = stage.Race.Traffic.Hazards;
            stage.Race.Relative.TryRow(2, out var row);
            if (i % 4 == 0) Console.WriteLine($"{i / 10.0:F1} v={stage.Race.Frame.Player.Speed:F0} row={row.Metres:F0} {row.Interval:F2} fast={stage.Race.Traffic.ClosingFast} {stage.Race.Traffic.ClosingGap:F2} hazards={h.Length} {(h.Length > 0 ? $"{h[0].Hazard} {h[0].Seconds:F1}" : "")} | {CockpitStage.TextsOf(stage.Draw(alerts))}");
        }
        return 0;
    }
}
