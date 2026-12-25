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

/// <summary>Draws the table overlays in every situation in which they could look wrong, one picture for each: start, pits, garage, nothing known, long names, one to six classes.</summary>
internal static class TableSheet
{
    private static readonly string[] Tables = ["standings", "relative", "fuel", "info", "weather", "sectors", "tyres"];
    private static readonly DemoClass
        Lmp3 = new("LMP3", "Demo LMP3", "demolmp3", 4, 0xAE6BFF, 82, 15.0f, 0.0011f, 450, 19, 2.6f, 80),
        Gt4 = new("GT4", "Demo GT4", "demogt4", 5, 0x53FF77, 70, 12.4f, 0.0003f, 300, 15.5f, 2.4f, 90),
        Tcr = new("TCR", "Demo TCR", "demotcr", 6, 0xFF9B45, 66, 12.0f, 0.0002f, 260, 15f, 2.0f, 80);
    private static readonly (DemoClass, int)[] Fields = [(DemoScript.Gt3, 14), (DemoScript.Gtp, 9), (DemoScript.Lmp2, 8), (Lmp3, 7), (Gt4, 6), (Tcr, 5)];
    private static readonly string[] Strange =
    [
        "Bartholomew Featherstonehaugh-Cholmondeley III", "Ønskebørn Ærlig-Ødegård", "José García-Žukov", "山田 太郎", "Иванов Пример Тестович", "O", "سائق تجريبي", "홍길동 🏁", "Z̶̢̛a̷̧͝l̵̡̕g̸̢͘o̶", "<b>bold</b> &amp;", "Đặng Ứng-Ỷ Phượng",
    ];

    private static readonly string[] Cars = ["BMW M4 GT3 EVO", "McLaren 720S", "Mercedes-AMG GT3", "", "Porsche 911 GT3 R", "Lamborghini", "Ford Mustang", "Ø 7"];

    private sealed record Scene(string Name, Func<OverlayContext> Make, LookSettings? Look = null, bool Bright = false, bool Dark = false, Action<OverlaySettings>? Change = null, string Only = "");

    public static int Run(string folder, float scale, string only)
    {
        Directory.CreateDirectory(folder);
        var gt3 = DemoScript.Busy with { Player = 45 };
        Scene[] scenes =
        [
            new("busy", () => Play(gt3, 1622)),
            new("gtp", () => Play(DemoScript.Busy, 900)),
            new("lmu", () => Play(gt3 with { Sim = Sim.LeMansUltimate }, 1622)),
            new("told", () => Tell(Play(gt3, 1622))),
            new("lmu-told", () => Tell(Play(gt3 with { Sim = Sim.LeMansUltimate }, 1622))),
            new("rf2", () => Play(gt3 with { Sim = Sim.RFactor2 }, 1622)),
            new("drying", () => Play(DemoScript.Drying with { Player = 24 }, 2250)),
            new("rain", () => Play(DemoScript.RainBegins with { Player = 24 }, 2050)),
            new("start", () => Play(gt3, 68)),
            new("grid", () => Play(gt3, 20)),
            new("late", () => Play(gt3, 3400)),
            new("flag", () => Play(gt3, 3790)),
            new("pits", () => Play(gt3 with { FuelAtStart = 0.3f }, 2400, stopWhen: frame => frame.Player.InPitStall && frame.SessionTime > 700)),
            new("garage", () => Leave(Play(gt3, 1622))),
            new("lmu-garage", () => Leave(Play(gt3 with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gtp, 8), (DemoScript.Lmp2, 6), (DemoScript.Gt3, 9)], Player = 16 }, 1622))),
            new("unknown", () => new OverlayContext(new RaceState(NoKnowledge.Instance))),
            new("names", () => Play(gt3, 1622, change: Rename), Change: settings => settings.Columns = [new() { Id = "name" }, new() { Id = "rating" }, new() { Id = "gained" }, new() { Id = "best" }, new() { Id = "average" }, new() { Id = "since-stop" }, new() { Id = "pit-time" }]),
            new("everything", () => Play(gt3, 1622), Change: All),
            new("blind", () => Play(gt3, 1622), new LookSettings { Colors = ColorSet.ColorBlind }),
            new("bright", () => Play(gt3, 1622), Bright: true),
            new("dark", () => Play(gt3, 1622), Dark: true),
            new("game-colours", () => Play(gt3, 1622), new LookSettings { Plates = PlateStyle.SameAsGame, MetricUnits = false, Celsius = false }),
            .. Enumerable.Range(1, 6).Select(classes => new Scene($"classes-{classes}", () => Play(new DemoScript { Field = Fields[..classes], Player = 6 }, 700), Only: "standings,relative")),
        ];
        Parallel.ForEach(scenes.Where(scene => only.Length == 0 || only.Split(',').Contains(scene.Name)), scene => Draw(scene, Path.Combine(folder, scene.Name + ".png"), scale));
        return 0;
    }

    /// <summary>The same pictures from a recorded race, at some session times. For our own machines only: such a race is full of other people's names.</summary>
    /// <param name="race">Files of one race, joined with "+".</param>
    public static int Replay(string folder, string race, string moments, float scale)
    {
        Directory.CreateDirectory(folder);
        var state = new RaceState(NoKnowledge.Instance);
        var context = new OverlayContext(state);
        var waiting = new Queue<double>(moments.Split(',').Select(double.Parse));
        foreach (var (frame, info) in race.Split('+').SelectMany(path => new OldRecording(path).Read()))
        {
            state.Update(frame, info);
            if (!(frame.SessionTime >= waiting.Peek()) || !state.Session.IsRace) continue;
            Draw(new Scene($"race-{waiting.Dequeue():F0}", () => context), Path.Combine(folder, $"race-{frame.SessionTime:F0}.png"), scale);
            if (waiting.Count == 0) break;
        }
        return 0;
    }

    private static OverlayContext Play(DemoScript script, double seconds, Func<RaceInfo, RaceInfo>? change = null, Func<Frame, bool>? stopWhen = null)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        var frame = new Frame();
        RaceInfo? from = null, info = null;
        while (simulator.Time < seconds)
        {
            simulator.Step(simulator.Time < seconds - 240 && stopWhen is null ? 0.5 : 1 / 20.0, frame);
            if (!ReferenceEquals(from, simulator.Info)) (from, info) = (simulator.Info, change?.Invoke(simulator.Info) ?? simulator.Info);
            race.Update(frame, info!);
            if (stopWhen?.Invoke(frame) == true) break;
        }
        return new OverlayContext(race) { MarkedCars = new HashSet<int> { 44, 7 }, Pointed = new PointedCar(43, race.Now + 1) };
    }

    /// <summary>What only modules say that the invented race gives no reason for.</summary>
    private static OverlayContext Tell(OverlayContext context)
    {
        var race = context.Race;
        Put(race.Strategy, "Saving", new SavingBill(0.9f, 41, 35, 12, 9, 40, [1, 7], Trust.Measured));
        Put(race.Strategy, "FreeTyres", 4);
        Put(race.Strategy, "NetPosition", 4);
        Put(race.Incidents, "Points", 18);
        Put(race.Incidents, "NextPenaltyAt", 25);
        Put(race.Incidents, "TrackLimitPoints", 3.25f);
        Put(race.Incidents, "TrackLimitAt", 5f);
        Put(race.Incidents, "PenaltyChance", 0.7f);
        Put(race.Incidents, "GoneAtLap", Reading.Estimated(27));
        race.Weather.Take([new RainPoint(race.Frame.SessionTime + 720, race.Frame.SessionTime + 2000, 0.8f, 0.3f, FromDriver: true)]);
        Put(race.Weather, "Track", TrackTrend.Drying);
        Put(race.Weather, "Crossover", new Crossover { Active = true, Better = TyreKind.Dry, Gain = 1.2f, Cars = 5, Laps = 9, Trust = Trust.Measured });
        Put(race.Weather, "TrackTempChange", 2.4f);
        Put(race.Weather, "Rubber", "moderately high");
        race.Events.Add(RaceEventKind.PositionGained, race.Me);
        race.Events.Add(RaceEventKind.PositionLost, race.Standings.Mine!.Rows[7].Car);
        return context;

        static void Put(object module, string name, object value) => module.GetType().GetProperty(name)!.SetValue(module, value);
    }

    private static OverlayContext Leave(OverlayContext context)
    {
        context.Race.Frame.Player.Driving = false;
        context.Garage = true;
        return context;
    }

    private static RaceInfo Rename(RaceInfo info) =>
        info with { Drivers = [.. info.Drivers.Select((driver, i) => driver is null ? null : driver with { Name = Strange[i % Strange.Length], CarNumber = i % 5 == 0 ? "888" : driver.CarNumber, CarName = Cars[i % Cars.Length], Rating = i % 9 == 0 ? 12345 : driver.Rating })] };

    private static void All(OverlaySettings settings)
    {
        foreach (var overlay in AllOverlays.Create())
            foreach (var column in overlay.Spec.Columns)
                if (!settings.Columns.Exists(known => known.Id == column.Id)) settings.Columns.Add(new ColumnSettings { Id = column.Id });
        settings.Options["best-laps"] = "on";
    }

    private static void Draw(Scene scene, string path, float scale)
    {
        var context = scene.Make();
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in AllOverlays.Create().Where(overlay => scene.Only.Length > 0 ? scene.Only.Contains(overlay.Spec.Id, StringComparison.Ordinal) : Tables.Contains(overlay.Spec.Id)))
        {
            var settings = new OverlaySettings();
            scene.Change?.Invoke(settings);
            var style = CockpitStage.Dress(overlay, context.Race.Info, 15 * scale, settings, scene.Look);
            var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
            pictures.Add(($"{overlay.Spec.Title}  {list.Width} x {list.Height}", list));
        }
        var tallest = pictures.OrderByDescending(picture => picture.List.Height).ToList();
        var size = OverlaySheet.Save(path, tallest, Math.Max(1000, tallest[0].List.Height), scene.Bright ? (0xF4F8FC, 0xC9CDD2) : scene.Dark ? (0x05070A, 0x0C0D0F) : OverlaySheet.Noon);
        Console.WriteLine($"{scene.Name}: {size.Width} x {size.Height}, {context.Race.Now:F0} s");
    }
}
