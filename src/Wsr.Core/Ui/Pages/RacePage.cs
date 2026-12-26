using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Setup.Cars;

namespace Wsr.Core.Ui.Pages;

/// <summary>The driver's own choices for fuel, shift point, the closing alert and what is read from the game.</summary>
public sealed class RacePage : Page
{
    public override string Title => "Race";
    public override string Family => "Race";
    public override string TabName => "Settings";
    public override int Icon => Shapes.Fuel;

    public override void Draw(Ui ui, IAppModel app)
    {
        var race = app.Settings.Race;
        // ui.PageTitle("Race");  // 261226-174142 CLA
        ui.PageTitle("Settings for the race");  // 261226-174142 CLA
        var changed = DrawFuel(ui, race, new Units(app.Settings.Look.MetricUnits, app.Settings.Look.Celsius));
        changed |= DrawShiftPoint(ui, app, race);
        changed |= DrawClosing(ui, race);
        using (ui.Card("Standings"))
            changed |= ui.Segments("Places and gaps change", ref race.LiveGaps, [(false, "At the line"), (true, "All the time")], "At the line: when you cross it, every car is measured in the same moment. Then the table stands still until you come there again.");
        using (ui.Card("Le Mans Ultimate"))
            changed |= ui.Toggle("Read its rain forecast and pit times", ref race.LmuLocalPage, "From the page the game itself offers on this PC. At most twice per session and only in the garage, never while you drive.");
        if (changed) app.Save(ui.SameStep);
    }

    private static bool DrawFuel(Ui ui, RaceSettings race, Units units)
    {
        using var card = ui.Card("Fuel");
        var changed = Volume(ui, units, "Left over at the finish", ref race.FuelReserve, 10, 0.1f, "Every refuel is this much more than the race needs.");
        changed |= ui.Slider("Extra for every lap", ref race.FuelMargin, 0, 15, 0.5f, "%", "For races in which you will use more than so far: traffic, a drying track, a fight.");
        // Imported settings may hold any number: the nearest answer is shown.
        var careful = race.FuelPercentile < 63 ? 50 : race.FuelPercentile < 90 ? 75 : 100;
        if (ui.Segments("Count on", ref careful, [(50, "Usual lap"), (75, "Thirsty lap"), (100, "Thirstiest")], "Which of your last laps decides how much fuel a lap needs."))
        {
            race.FuelPercentile = careful;
            changed = true;
        }
        if (!ui.More()) return changed;
        changed |= ui.Slider("Laps to look at", ref race.FuelLaps, 1, 30, "", "Only clean laps count. Fewer laps follow a change sooner, more laps are steadier.");
        return changed | Volume(ui, units, "Most a lap can use", ref race.MostFuelPerLap, 100, 1, "A lap above this was not measured correctly and is left out.");
    }

    /// <summary>A slider for litres that shows gallons to drivers who think in gallons.</summary>
    private static bool Volume(Ui ui, Units units, string title, ref float litres, float most, float step, string help)
    {
        var shown = units.Volume(litres);
        if (!ui.Slider(title, ref shown, 0, MathF.Round(units.Volume(most)), step, units.VolumeUnit, help)) return false;
        litres = shown / units.Volume(1);
        return true;
    }

    private static bool DrawShiftPoint(Ui ui, IAppModel app, RaceSettings race)
    {
        using var card = ui.Card("Shift light", "Comes from the game for every car. Give your own number when it is wrong for one.");
        var (changed, status) = (false, app.Status);
        var mine = status.CarPath;
        if (mine.Length == 0 && race.RedlineByCar.Count == 0) ui.Paragraph("Get into the car you want to change.", UiTheme.Soft);
        if (mine.Length > 0)
        {
            var own = race.RedlineByCar.TryGetValue(mine, out var rpm);
            var game = float.IsNaN(status.ShiftRpm) ? 0 : (int)status.ShiftRpm;
            if (ui.Toggle($"Own shift point for the {status.Car}", ref own, game > 0 ? $"The game says {game} rpm." : "The game does not give one for this car."))
            {
                if (own) race.RedlineByCar[mine] = game > 0 ? game : 8000;
                else race.RedlineByCar.Remove(mine);
                changed = true;
            }
            if (own && rpm > 0)
            {
                float shift = rpm;
                // Close around the game's own number, so that the mouse can hit the right one.
                if (ui.Slider("Shift at", ref shift, Math.Min(rpm, game > 0 ? game * 7 / 10 : 3000), Math.Max(rpm, game > 0 ? game * 12 / 10 : 20000), 50, "rpm"))
                {
                    race.RedlineByCar[mine] = (int)shift;
                    changed = true;
                }
            }
        }
        foreach (var (car, rpm) in race.RedlineByCar.Where(entry => entry.Key != mine).ToArray())
        {
            if (!ui.RowRemove(app.Service<CarLibrary>().Find(car)?.Name ?? car, $"Shifts at {rpm} rpm.")) continue;
            race.RedlineByCar.Remove(car);
            changed = true;
        }
        return changed;
    }

    private static readonly (float Gap, float Rate, float Time)[] Alerts = [(8, 0.5f, 2), (5, 0.8f, 2), (3, 1.2f, 2)];

    private static bool DrawClosing(Ui ui, RaceSettings race)
    {
        using var card = ui.Card("Closing fast", "Warns when the car ahead comes towards you much faster than normal: a slow car, an accident, a missed braking point.");
        var changed = false;
        var now = Array.IndexOf(Alerts, (race.ClosingGap, race.ClosingRate, race.ClosingTime));
        if (ui.Segments("Warn me", ref now, [(0, "Early"), (1, "Normal"), (2, "Late")]))
        {
            (race.ClosingGap, race.ClosingRate, race.ClosingTime) = Alerts[now];
            changed = true;
        }
        if (!ui.More("Exact values")) return changed;
        changed |= ui.Slider("Watch cars up to", ref race.ClosingGap, 1, 20, 0.5f, "s", "Seconds between you and the car ahead.");
        changed |= ui.Slider("Warn when the gap shrinks by", ref race.ClosingRate, 0.1f, 3, 0.1f, "s", "In every second.");
        return changed | ui.Slider("For at least", ref race.ClosingTime, 0.5f, 5, 0.5f, "s", "Longer means fewer false alarms and a later warning.");
    }
}
