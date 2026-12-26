using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class ViewsPlaceTests
{
    /// <summary>When parts are joined, both sides of that list stay, and a line can come twice.</summary>
    [Fact]
    public void Every_overlay_is_there_once()
    {
        var ids = AllOverlays.Create().Select(overlay => overlay.Spec.Id).ToArray();
        Assert.Equal(ids.Distinct(), ids);
        Assert.All(new[] { "strategy", "map", "engineer" }, id => Assert.Contains(id, ids));
    }

    /// <summary>On a notebook there is no room for everything at once, but for what is on at the first start. Drawn for the distance of a monitor, Relative lay over Fuel.</summary>
    [Theory]
    [InlineData(1920, 1080, 15.6f)]
    [InlineData(1920, 1080, 17.3f)]
    [InlineData(1920, 1200, 16f)]
    [InlineData(2560, 1600, 16f)]
    [InlineData(2560, 1440, 17.3f)]
    public void What_is_on_at_the_first_start_has_room_on_a_notebook(int width, int height, float inches)
    {
        var (stage, area) = (new ViewsStage(1200, DemoScript.Busy), new Box(0, 0, width, height));
        var screen = new Screen(0, "", area, area, true, 1.5f, inches * 25.4f / MathF.Sqrt((width * width) + (height * height)));
        Assert.Equal(inches, screen.Inches, 0.01f);
        var look = new LookSettings { EyeDistance = screen.UsualDistance };
        var places = AllOverlays.Create().Where(overlay => overlay.Spec.OnByDefault).Select((overlay, i) =>
        {
            var settings = new OverlaySettings { TextSize = overlay.Spec.HundredPercent };
            Placement.PlaceNew(overlay.Spec.Id, settings, area, i);
            var (wide, tall) = overlay.Measure(stage.Context, stage.Style(overlay, screen.ValuePixels(look), look, settings));
            return (overlay.Spec.Id, Box: Placement.Resolve(settings, area, wide, tall));
        }).ToArray();
        for (var i = 0; i < places.Length; i++) Assert.All(places[(i + 1)..], other => Assert.False(other.Box.Overlaps(places[i].Box), $"{places[i]} and {other}"));
    }

    [Theory]
    [InlineData(1920, 1080, 24f, 65)]
    [InlineData(3440, 1440, 34f, 65)]
    [InlineData(1920, 1080, 15.6f, 50)]
    [InlineData(1920, 1080, float.NaN, 65)]
    public void Only_a_notebook_is_taken_to_be_near(int width, int height, float inches, int distance) =>
        Assert.Equal(distance, new Screen(0, "", new Box(0, 0, width, height), default, true, 1, inches * 25.4f / MathF.Sqrt((width * width) + (height * height))).UsualDistance);

    /// <summary>Whoever switches everything on at once sees everything, on every usual screen and at a usual distance.</summary>
    [Fact]
    public void No_overlay_covers_another_one_where_they_start()
    {
        var stage = new ViewsStage(120, DemoScript.Busy);
        var faults = new List<string>();
        foreach (var (width, height, inches) in new[] { (1920, 1080, 24f), (2560, 1440, 27f), (2560, 1440, 32f), (3840, 2160, 32f), (3840, 2160, 43f), (3440, 1440, 34f), (5120, 1440, 49f), (5760, 1080, 27f) })
        {
            var (look, area) = (new LookSettings { ScreenInches = inches }, new Box(0, 0, width, height));
            var pixels = new Screen(0, "", area, area, true, 1, float.NaN).ValuePixels(look);
            foreach (var garage in new[] { false, true })
            {
                stage.Context.Garage = garage;
                // In the garage overlays are larger, and only these are shown unless the driver wants more.
                var places = AllOverlays.Create().Where(overlay => !garage || overlay.Spec.InGarageByDefault).Select((overlay, i) =>
                {
                    var settings = new OverlaySettings { TextSize = overlay.Spec.HundredPercent };
                    Placement.PlaceNew(overlay.Spec.Id, settings, area, i);
                    var (wide, tall) = overlay.Measure(stage.Context, stage.Style(overlay, pixels, look, settings));
                    return (overlay.Spec.Id, Box: Placement.Resolve(settings, area, wide, tall));
                }).ToArray();
                for (var i = 0; i < places.Length; i++)
                    faults.AddRange(places[(i + 1)..].Where(other => other.Box.Overlaps(places[i].Box)).Select(other => $"{width} x {height}, {inches} inches{(garage ? ", garage" : "")}: {places[i]} and {other}"));
            }
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }
}
