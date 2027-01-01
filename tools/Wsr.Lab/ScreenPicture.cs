using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>The picture for the README: a whole screen in a race of three classes. Every number in it comes from the simulated race.</summary>
internal static class ScreenPicture
{
    /// <summary>On their first places. More of them would cover each other with letters that can be read on a web page.</summary>
    // private static readonly string[] Shown = ["relative", "standings", "fuel", "info", "weather", "strategy", "map", "now", "rpm", "delta"];  // 261226-153942 CLA
    private static readonly string[] Shown = ["relative", "standings", "fuel", "info", "weather", "strategy", "map", "now", "rpm", "delta", "inputs"];  // 261226-153942 CLA
    private static readonly string[]
        Prototypes = ["Porsche 963 GTP", "Cadillac V-Series.R GTP", "BMW M Hybrid V8", "Acura ARX-06 GTP", "Ferrari 499P"],
        Gt3 = ["Porsche 911 GT3 R", "BMW M4 GT3 EVO", "Ferrari 296 GT3", "Mercedes-AMG GT3", "Lamborghini Temerario GT3", "Ford Mustang GT3", "McLaren 720S GT3 EVO", "Chevrolet Corvette Z06 GT3.R", "Audi R8 LMS EVO II GT3"];

    /// <param name="from">Session time from which the first moment counts at which the panel for right now has news.</param>
    public static int Run(string output, int width, int height, float pixels, double from)
    {
        var script = DemoScript.Busy with { Player = 45, FuelAtStart = 0.9f };
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance) { Settings = new RaceSettings { LiveGaps = true } }, new RaceSimulator(script), new Frame());
        RaceInfo? known = null, info = null;
        var feet = new SampleRace.Feet();
        while (simulator.Time < from + 900 && !(simulator.Time > from && IsMoment(race)))
        {
            simulator.Step(simulator.Time < from - 300 ? 0.25 : 1 / 20.0, frame);
            if (!ReferenceEquals(known, simulator.Info)) (known, info) = (simulator.Info, WithCars(simulator.Info));
            if (simulator.Time > from - 300) feet.Press(frame.Player);
            race.Update(frame, info!);
            // A new session begins without a lap to drive against.
            if (race.Target.Lap is null && simulator.Time > from - 60) race.Target.Choose(SampleRace.Later(simulator.Track.LapOf(simulator.ClassOf(simulator.Player)), 10));
        }
        var (first, last) = race.Strategy.Window;
        var context = new OverlayContext(race) { Card = EngineerCard.Empty with { Text = $"Stop any time from lap {first} to lap {last}.", Clock = race.Now - 5 } };
        Console.WriteLine($"at {simulator.Time:F0} s, lap {race.Frame.PlayerCar.Lap}: {race.Moment.Topic}, window {first} to {last}");

        var (screen, whole) = (new DisplayList(), new Box(0, 0, width, height));
        screen.Begin(width, height, Rgba.Black);
        Preview.Scenery(screen, whole);
        var order = 0;
        foreach (var overlay in AllOverlays.Create())
        {
            var settings = new OverlaySettings { TextSize = overlay.Spec.HundredPercent };
            Placement.PlaceNew(overlay.Spec.Id, settings, whole, order++);
            if (!Shown.Contains(overlay.Spec.Id)) continue;
            // With letters of this size it would cover the fuel at its first place.
            if (overlay.Spec.Id == InputsOverlay.Id) settings.X = width / 100;
            var list = CockpitStage.Draw(context, overlay, CockpitStage.Dress(overlay, race.Info, pixels, settings), new DisplayList());
            var place = Placement.Resolve(settings, whole, list.Width, list.Height);
            screen.Include(list, place.X, place.Y);
        }
        CockpitStage.Paint(screen, output);
        return 0;
    }

    private static bool IsMoment(RaceState race) =>
        // race.Moment.Topic is { Kind: NowKind.FasterBehind, Count: > 1, Seconds: > 5 and < 9 } && race.Strategy is { Plan.Stops.Count: > 0, Window: { First: > 0 } window } && window.Last > window.First;  // 261226-153942 CLA
        race.Moment.Topic is { Kind: NowKind.FasterBehind, Count: > 0, Seconds: > 3 and < 12 } && race.Strategy is { Plan.Stops.Count: > 0, Window: { First: > 0 } window } && window.Last > window.First  // 261226-153942 CLA
        // He has just been on the brakes, so there is something to see in Inputs.
        && race.Pedals.At(PedalTrace.PerSecond / 2).Brake < 0.1f && Enumerable.Range(1, 3 * PedalTrace.PerSecond).Any(back => race.Pedals.At(back).Brake > 0.8f);

    /// <summary>Real cars for the table. The simulated field has only one of each class.</summary>
    private static RaceInfo WithCars(RaceInfo info) => info with
    {
        Drivers = [.. info.Drivers.Select((driver, i) => driver is null ? null : driver with
        {
            CarName = driver.ClassName switch { "GTP" => Prototypes[i % Prototypes.Length], "GT3" => Gt3[i * 5 % Gt3.Length], _ => "Dallara P217" },
        })],
    };
}
