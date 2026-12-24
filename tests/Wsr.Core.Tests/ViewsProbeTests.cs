using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class ViewsProbeTests
{
    [Fact]
    public void Probe()
    {
        var lines = new List<string>();
        var stage = new ViewsStage(400, DemoScript.Busy);
        var overlays = AllOverlays.Create();
        foreach (var (name, w, h, inches) in new[] { ("1080p 24\"", 1920, 1080, 24f), ("1440p 27\"", 2560, 1440, 27f), ("1440p 32\"", 2560, 1440, 32f), ("4K 32\"", 3840, 2160, 32f), ("4K 43\"", 3840, 2160, 43f), ("ultrawide 34\"", 3440, 1440, 34f), ("super 49\"", 5120, 1440, 49f), ("triple 3x1080p 27\"", 5760, 1080, 27f) })
        {
            var look = new LookSettings { ScreenInches = inches };
            var screen = new Screen(0, "x", new Box(0, 0, w, h), new Box(0, 0, w, h), true, 1, float.NaN);
            foreach (var garage in new[] { false, true })
            {
                stage.Context.Garage = garage;
                var places = overlays.Select((overlay, i) =>
                {
                    var settings = new OverlaySettings();
                    Placement.PlaceNew(overlay.Spec.Id, settings, screen.Area, i);
                    var style = new OverlayStyle(overlay.Spec, settings, look, stage.Race.Info, stage.Fonts, screen.ValuePixels(look));
                    var (width, height) = overlay.Measure(stage.Context, style);
                    return (overlay.Spec.Id, Box: Placement.Resolve(settings, screen.Area, width, height), overlay.Spec.InGarageByDefault);
                }).ToArray();
                if (!garage) lines.Add($"-- {name}, {screen.ValuePixels(look):F1} px: " + string.Join("  ", places.Select(place => $"{place.Id} {place.Box.X},{place.Box.Y} {place.Box.Width}x{place.Box.Height}")));
                for (var i = 0; i < places.Length; i++)
                    for (var j = i + 1; j < places.Length; j++)
                        if (places[i].Box.Overlaps(places[j].Box) && (!garage || places[i].InGarageByDefault || places[j].InGarageByDefault))
                            lines.Add($"   {(garage ? "garage" : "driving")}: {places[i].Id} {places[j].Id} by {places[i].Box.Intersect(places[j].Box).Width}x{places[i].Box.Intersect(places[j].Box).Height}");
            }
        }
        Assert.Fail(string.Join("\n", lines));
    }
}
