using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;

namespace Wsr.Lab;

/// <summary>Scratch only: every overlay at its starting place.</summary>
internal static class AllOnScreen
{
    public static int Run(string output, int width, int height, float pixels, bool garage)
    {
        var context = SampleRace.Make(DemoScript.Busy with { Player = 45 }, 1622);
        context.Garage = garage;
        var (fonts, screen) = (new FontSet([new BuiltInFonts()], BuiltInFonts.Family), new DisplayList());
        screen.Begin(width, height, Rgba.Black);
        Preview.Scenery(screen, new Box(0, 0, width, height));
        var order = 0;
        foreach (var overlay in AllOverlays.Create())
        {
            var settings = new OverlaySettings();
            Placement.PlaceNew(overlay.Spec.Id, settings, new Box(0, 0, width, height), order++);
            if (garage && !overlay.Spec.InGarageByDefault) continue;
            context.Example = overlay.Spec.Id != "engineer" || garage;
            context.Card = garage ? EngineerCard.Empty : EngineerCard.Empty with { Text = "Stop any time from lap 24 to 29. You come back in ninth, with clean air.", Clock = context.Race.Now - 4 };
            var style = new OverlayStyle(overlay.Spec, settings, new LookSettings(), context.Race.Info, fonts, pixels);
            var (wide, high) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(wide, high, style.Background);
            overlay.Compose(context, style, list);
            var place = Placement.Resolve(settings, new Box(0, 0, width, height), wide, high);
            screen.Include(list, place.X, place.Y);
        }
        using var surface = new Surface(width, height);
        Painter.PaintAll(surface, screen, fonts);
        Png.Save(output, surface);
        return 0;
    }
}
