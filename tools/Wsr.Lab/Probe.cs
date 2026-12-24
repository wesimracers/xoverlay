using Wsr.Core.Overlays;
using Wsr.Tests;
namespace Wsr.Lab;
internal static class Probe
{
    public static int Run()
    {
        var stage = new CockpitStage(seconds: 130);
        stage.Race.Settings.ClosingRate = 0.3f;
        stage.Game = stage.Stopped(600);
        var alerts = new AlertsOverlay();
        for (var i = 0; i < 120; i++)
        {
            stage.Run(0.1);
            var h = stage.Race.Traffic.Hazards;
            stage.Race.Relative.TryRow(2, out var row);
            Console.WriteLine($"{i / 10.0:F1} v={stage.Race.Frame.Player.Speed:F0} row={row.Metres:F0} hazards={h.Length} {(h.Length > 0 ? $"{h[0].Hazard} {h[0].Seconds:F1}" : "")} | {CockpitStage.TextsOf(stage.Draw(alerts))}");
        }
        return 0;
    }
}
