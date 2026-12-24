using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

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
        "Bartholomew Featherstonehaugh-Cholmondeley III", "Ønskebørn Ærlig-Ødegård", "José García-Žukov", "山田 太郎", "Жуков Александр Сергеевич", "O", "محمد العربي", "김민준 🏁", "Z̶̢̛a̷̧͝l̵̡̕g̸̢͘o̶", "<b>bold</b> &amp;", "Nguyễn Thị Minh Khai",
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

    /// <summary>All overlays that are on from the start, and all tables, at their places over a road.</summary>
    public static int Screen(string output, int width, int height, float pixels, string garage)
    {
        var context = Tell(Play(DemoScript.Busy with { Player = 45 }, 1622));
        context.Garage = garage == "on";
        var (fonts, screen) = (new FontSet([new BuiltInFonts()], BuiltInFonts.Family), new DisplayList());
        screen.Begin(width, height, Rgba.Black);
        Wsr.Core.Ui.Preview.Scenery(screen, new Box(0, 0, width, height));
        var order = 0;
        foreach (var overlay in AllOverlays.Create())
        {
            var settings = new OverlaySettings();
            Placement.PlaceNew(overlay.Spec.Id, settings, new Box(0, 0, width, height), order++);
            if ((!overlay.Spec.OnByDefault && !Tables.Contains(overlay.Spec.Id)) || (context.Garage && !overlay.Spec.InGarageByDefault)) continue;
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

    /// <summary>What the tables cost while a full field races: time for one picture, and how much of the window changes per look.</summary>
    public static int Costs()
    {
        const int looks = 240;
        foreach (var sim in (Sim[])[Sim.IRacing, Sim.LeMansUltimate])
        {
            var race = new RaceState(NoKnowledge.Instance);
            var simulator = new RaceSimulator(DemoScript.Busy with { Player = 45, Sim = sim });
            var (frame, context, fonts) = (new Frame(), new OverlayContext(race), new FontSet([new BuiltInFonts()], BuiltInFonts.Family));
            simulator.RunUntil(600, 0.5, frame, now => race.Update(now, simulator.Info));
            var tables = AllOverlays.Create().Where(overlay => Tables.Contains(overlay.Spec.Id)).Select(overlay => (Overlay: overlay, Style: new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), race.Info, fonts, 19), Now: new DisplayList(), Before: new DisplayList())).ToArray();
            var (time, boxes, pixels, paints) = (new double[tables.Length], new int[tables.Length], new double[tables.Length], new int[tables.Length]);
            var changed = new DirtyRegion();
            for (var look = 0; look < looks; look++)
            {
                simulator.RunUntil(simulator.Time + 0.5, 0.1, frame, now => race.Update(now, simulator.Info));
                for (var i = 0; i < tables.Length; i++)
                {
                    var (overlay, style, now, before) = tables[i];
                    var (width, height) = overlay.Measure(context, style);
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    now.Begin(width, height, style.Background);
                    overlay.Compose(context, style, now);
                    if (look >= looks / 2) time[i] += System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                    changed.Compare(before, now);
                    (tables[i].Now, tables[i].Before) = (before, now);
                    if (look < looks / 2 || changed.IsEmpty) continue;
                    boxes[i] += changed.Count;
                    pixels[i] += (double)changed.Area / width / height;
                    paints[i]++;
                }
            }
            Console.WriteLine($"{sim}: every half second for a minute");
            for (var i = 0; i < tables.Length; i++)
                Console.WriteLine($"  {tables[i].Overlay.Spec.Id,-10} {time[i] / looks * 2,6:F1} us a picture, painted in {paints[i] * 200 / looks,3}% of the looks, {boxes[i] * 2.0 / looks,5:F1} boxes and {pixels[i] * 200 / looks,5:F1}% of the window per look");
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
        foreach (var option in new[] { "best-laps" }) settings.Options[option] = "on";
    }

    private static void Draw(Scene scene, string path, float scale)
    {
        var context = scene.Make();
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var pictures = new List<(string Title, DisplayList List)>();
        foreach (var overlay in AllOverlays.Create().Where(overlay => scene.Only.Length > 0 ? scene.Only.Contains(overlay.Spec.Id, StringComparison.Ordinal) : Tables.Contains(overlay.Spec.Id)))
        {
            var settings = new OverlaySettings();
            scene.Change?.Invoke(settings);
            var style = new OverlayStyle(overlay.Spec, settings, scene.Look ?? new LookSettings(), context.Race.Info, fonts, 15 * scale);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(Math.Max(8, width), Math.Max(4, height), style.Background);
            overlay.Compose(context, style, list);
            pictures.Add(($"{overlay.Spec.Title}  {width} x {height}", list));
        }
        const int gap = 18, titleHeight = 18, limit = 1000;
        var places = new List<(string Title, DisplayList List, int X, int Y)>();
        int x = gap, y = gap, right = 0, bottom = 0;
        foreach (var (title, list) in pictures.OrderByDescending(picture => picture.List.Height))
        {
            if (y > gap && y + titleHeight + list.Height > Math.Max(limit, pictures.Max(picture => picture.List.Height))) (x, y) = (right + gap, gap);
            places.Add((title, list, x, y));
            right = Math.Max(right, x + Math.Max(list.Width, 200));
            y += titleHeight + list.Height + gap;
            bottom = Math.Max(bottom, y);
        }
        var sheet = new DisplayList();
        var (top, ground) = scene.Bright ? (Rgba.Rgb(0xF4F8FC), Rgba.Rgb(0xC9CDD2)) : scene.Dark ? (Rgba.Rgb(0x05070A), Rgba.Rgb(0x0C0D0F)) : (Rgba.Rgb(0x6F8FAF), Rgba.Rgb(0x3E4144));
        sheet.Begin(right + gap, bottom, ground);
        for (var i = 0; i < 40; i++) sheet.Fill(new Box(0, sheet.Height * i / 40, sheet.Width, (sheet.Height / 40) + 1), top.Mix(ground, i / 39f));
        var label = fonts.Get("", 500, 13);
        foreach (var (title, list, left, above) in places)
        {
            sheet.Text(new Box(left, above, 700, titleHeight), title, label, scene.Bright ? Rgba.Black : Rgba.White);
            sheet.Include(list, left, above + titleHeight);
        }
        using var surface = new Surface(sheet.Width, sheet.Height);
        Painter.PaintAll(surface, sheet, fonts);
        Png.Save(path, surface);
        Console.WriteLine($"{scene.Name}: {sheet.Width} x {sheet.Height}, {context.Race.Now:F0} s");
    }
}
