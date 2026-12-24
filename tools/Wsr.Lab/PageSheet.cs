using Wsr.Core.Buttons;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.History;
using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Update;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>Draws every settings page as a picture, in several window sizes and scales, with a stand-in app behind it.</summary>
internal static class PageSheet
{
    /// <summary>Invented settings of the old apps, so that the first start has something to find.</summary>
    private static readonly DirectoryInfo Old = Directory.CreateTempSubdirectory("wsr-lab");

    public static int Run(string folder, string only, string sizes, string scales)
    {
        Directory.CreateDirectory(folder);
        foreach (var size in sizes.Split(','))
        {
            var width = int.Parse(size[..size.IndexOf('x', StringComparison.Ordinal)]);
            var height = int.Parse(size[(size.IndexOf('x', StringComparison.Ordinal) + 1)..]);
            foreach (var scale in scales.Split(',').Select(float.Parse))
                foreach (var (name, prepare) in Scenes)
                {
                    if (only.Length > 0 && !only.Split(',').Any(wish => name.StartsWith(wish, StringComparison.Ordinal))) continue;
                    var stage = prepare((width, height, scale));
                    stage.Wait();
                    stage.Save(Path.Combine(folder, $"{name}-{size}{(scale == 1 ? "" : $"@{scale}")}.png"));
                    foreach (var cut in stage.CutOff()) Console.WriteLine($"{name} {size}@{scale}: cut off \"{cut}\"");
                }
        }
        Old.Delete(recursive: true);
        return 0;
    }

    private static readonly AppStatus Calm = new() { CpuPercent = 0.04f, MemoryMb = 18, Parts = [new("Buttons", Health.Waiting, "Wait for a game.", "Buttons"), new("Engineer", Health.Good, "Ready.", "Engineer"), new("Quiet while racing", Health.Waiting, "Waiting for a game", "Quiet")] };

    private static readonly AppStatus Racing = new()
    {
        Sim = Sim.IRacing, Game = "iRacing", Connected = true, Track = "Watkins Glen International", Session = "Race", Car = "Acura ARX-06 GTP", CarPath = "acuraarx06gtp", ShiftRpm = 8200, CpuPercent = 0.21f, MemoryMb = 38,
        Parts =
        [
            new("Engineer", Health.Good, "Ready. $0.12 this session.", "Engineer"), new("Buttons", Health.Good, "14 mappings, profile Racing.", "Buttons"), new("Quiet while racing", Health.Good, "On. Nothing has disturbed you so far.", "Quiet"),
            new("Race chat", Health.Attention, "The sign-in at Twitch ends tomorrow. Sign in again after the race.", "Chat"), new("Setups", Health.Attention, "The setup folder of iRacing was not found. Start iRacing once, or choose the folder on the page Setup.", "Setup"), new("Stream page", Health.Off, "Off", ""),
        ],
    };

    private static readonly UpdateState Found = new(UpdateStep.Found, "Version 1.4.0 is out.", new UpdateNews(new Version(1, 4, 0), default, default, new Version(10, 0), "", 1, "", ["New: the traffic clock names the corner where a faster car reaches you.", "Fixed: fuel after a stop under yellow.", "Fixed: the overlays came back on the wrong monitor when the PC had slept."]));

    private static readonly CheckUp Trouble = new([Checks.Drive("D:", 412L << 20)!, new(true, "A monitor is not connected", "Standings, Fuel and Weather belong to it and show up on the game's monitor instead. Switch it on, or move them.", "Overlays"), new(false, "Version 1.4.0 is out", "It can wait until after the race.", UpdatesPage.Name)]);

    private static readonly string Report = new ProblemReport
    {
        Version = "1.3.4+3f2a1bc", Place = "portable", Windows = new Version(10, 0, 26100), Cores = 12, MemoryGb = 32, Game = "iRacing", GameBuild = "2026.12.16.02", Running = TimeSpan.FromMinutes(47), CpuPercent = 0.2f, MemoryMb = 38,
        Screens = [new(1, "main", new Box(0, 0, 2560, 1440), default, true, 1.25f, 0.233f)], Overlays = ["relative", "standings", "fuel"], Parts = Calm.Parts,
        Crash = new Fault("Windows stopped it 0xc0000005", ["ntdll.dll + 0x12345"], DateTimeOffset.Now.AddHours(-20), "1.3.4"),
        Errors = [new Fault("IOException 0x80070020", ["Wsr.Core.Util.SafeFile.Write", "Wsr.Core.Settings.SettingsStore.Flush"], DateTimeOffset.Now, "1.3.4")],
    }.Write();

    private static readonly (string Name, Func<(int Width, int Height, float Scale), Stage> Prepare)[] Scenes =
    [
        ("home", at => Open(at, "Home")),
        ("home-waiting", at => Open(at, "Home", app => app.Status = Calm)),
        ("home-problem", at => Open(at, "Home", app => app.Status = app.Status with { Problem = "Le Mans Ultimate sends no data. Switch on \"Enable Plugins\" in its settings under Gameplay, then restart the game." })),
        ("overlays", at => Open(at, "Overlays")),
        ("overlays-column", at => Open(at, "Overlays").Wait().Click("INT")),
        ("overlays-fuel", at => Open(at, "Overlays").Click("Fuel")),
        ("overlays-rpm", at => Open(at, "Overlays").Click("RPM")),
        ("overlays-alerts", at => Open(at, "Overlays").ScrollTo("Alerts", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Alerts")),
        ("overlays-colour", at =>
        {
            var stage = Open(at, "Overlays").ScrollTo("Alerts", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Alerts").ScrollTo("#F2F4F7", (int)(700 * at.Scale), (int)(500 * at.Scale));
            var code = stage.Find("#F2F4F7")!.Value;
            return stage.Click(code.X - (int)(40 * at.Scale), code.Y + 10).Move(code.X, code.Bottom + (int)(60 * at.Scale));
        }),
        ("overlays-layout", at => Open(at, "Overlays", app => app.Settings.Layouts.Add(new LayoutSettings { Name = "Night race", When = new() { Game = Sim.LeMansUltimate, Sessions = [SessionKind.Race] } })).ScrollTo("Add a layout", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Add a layout")),
        ("overlays-moving", at => Open(at, "Overlays", app =>
        {
            (app.Status, app.Settings.FixedLayout) = (app.Status with { Arranging = true }, "Night race");
            app.Settings.Layouts.Add(new LayoutSettings { Name = "Night race" });
        }).Click("Normal layout").Click("Night race")),
        ("look", at => Open(at, "Look")),
        ("look-check", at => Open(at, "Look").Wait().ScrollTo("Not sure?", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("Not sure?")),
        ("race", at => Open(at, "Race")),
        ("engineer-new", at => Open(at, "Engineer", app => app.Secrets.Clear())),
        ("engineer", at => Open(at, "Engineer", app => app.Settings.Engineer.WarningAccepted = 1)),
        ("engineer-more", at => Open(at, "Engineer", app => (app.Settings.Engineer.WarningAccepted, app.Settings.Engineer.Voice.Provider, app.Settings.Engineer.QuickBrain.Provider, app.Crew) = (1, "openai", "google", app.Crew with { Missing = "Gemini needs a key before it can think while you drive." }))
            .ScrollTo("Who does what, devices", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Who does what, devices").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(400 * at.Scale), Wheel: -1200))),
        ("engineer-cost", at => Open(at, "Engineer", app => app.Settings.Engineer.WarningAccepted = 1).ScrollTo("What it costs", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("What it costs").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(400 * at.Scale), Wheel: -480))),
        ("race-more", at => Open(at, "Race").Click("More").ScrollTo("Exact values", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Exact values")),
        ("look-more", at => Open(at, "Look").Wait().ScrollTo("More", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("More").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(480 * at.Scale), Wheel: -1200))),
        ("races", at => Open(at, "Races")),
        ("races-more", at => Open(at, "Races").ScrollTo("Erase this session", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("Erase this session").Turn(at, 3)),
        ("races-first", at => Open(at, "Races", app => app.Extras.Insert(0, new RaceMemory(Path.Combine(Old.FullName, "none"), RunAtOnce.Instance)))),
        ("car", at => Open(at, "Car").Turn(at, 0)),
        ("car-settings", at => Open(at, "Car").Click("All ").Click("Rear wing").Turn(at, 4)),
        ("buttons-first", at => Open(at, "Buttons", app => app.Settings.Buttons = new())),
        ("buttons", at => Open(at, "Buttons", app => Wheel(app).Now = Wheel(app).Now with { Last = ButtonsSheet.Id("Joy:wheel-hub:Button 2"), Lit = new HashSet<InputId> { ButtonsSheet.Id("Joy:wheel-hub:Button 2") } })),
        ("buttons-more", at => Open(at, "Buttons").Turn(at, 30)),
        ("buttons-new", at => Open(at, "Buttons", app => app.Settings.Buttons = new()).Click("Press a key in the game")),
        ("buttons-keys", at => Answer(Open(at, "Buttons", app => app.Settings.Buttons = new()).Click("Press a key in the game"), "Joy:wheel-hub:Button 2").Click("Take a free one").Click("Ctrl")),
        ("buttons-jobs", at => Answer(Open(at, "Buttons", app => app.Settings.Buttons = new()).Click("Talk to the engineer"), "Joy:wheel-hub:Button 7")),
        ("buttons-when", at => Open(at, "Buttons").Click("Button 5").Turn(at, 30)),
        ("buttons-layer", at => Open(at, "Buttons").Click("Button 14").Turn(at, 30)),
        ("buttons-profile", at => Open(at, "Buttons", app =>
        {
            app.Settings.Buttons = ButtonsSheet.WithProfiles();
            Wheel(app).Now = Wheel(app).Now with { Profile = "Endurance", Situation = new Situation(Sim.LeMansUltimate, SessionKind.Race, "ferrari-499p", "HYPERCAR", "Ferrari 499P") };
        }).Click("Settings of this profile")),
        ("buttons-trouble", at => Open(at, "Buttons", app => Wheel(app).Now = Wheel(app).Now with { Controllers = [], Missing = ["wheel-hub"], Problems = [ButtonWords.KeysDoNotArrive("Le Mans Ultimate", protectedByWindows: false)] })),
        ("chat", at => Open(at, "Chat")),
        ("chat-half", at => Chat(at, ChatSheet.HalfDone())),
        ("chat-half-more", at => Chat(at, ChatSheet.HalfDone()).Turn(at, 9)),
        ("chat-used", at => Chat(at, ChatSheet.InUse())),
        ("chat-used-more", at => Chat(at, ChatSheet.InUse()).Turn(at, 8)),
        ("stream", at => Open(at, "Stream and phone")),
        ("stream-on", at => Open(at, "Stream and phone", app => (app.Settings.Stream.GarageCover, app.Settings.Stream.Page.On, app.Settings.Stream.Phone.On, app.Settings.Stream.Door) = (true, true, true, true))),
        ("stream-more", at => Open(at, "Stream and phone", app => (app.Settings.Stream.Phone.On, app.Settings.Stream.Door) = (true, true)).Turn(at, 7)),
        ("quiet-more", at => Open(at, "Quiet").Click("Other games")),
        ("quiet", at => Open(at, "Quiet", app => app.Interruptions =
        [
            new(DateTimeOffset.Now, "Discord", @"C:\Programs\Discord.exe", "", InterruptionResult.MovedAway, 3), new(DateTimeOffset.Now, "Windows", "", "", InterruptionResult.SecurityQuestion, 1),
        ])),
        ("general", at => Open(at, "General", app => app.OtherUsers = [new("1", "Maria"), new("2", "Tom")])),
        ("help", at => Open(at, UpdatesPage.Name)),
        ("help-update", at => Help(at, desk => (desk.Update, desk.CheckUp, desk.Previous) = (Found, Trouble, "1.3.3")).ScrollTo("If this version gives you trouble", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("If this version gives you trouble")),
        ("help-fetching", at => Help(at, desk => (desk.Update, desk.Home) = (Found with { Step = UpdateStep.Fetching, Text = "Fetching 1.4.0.", Share = 0.42f }, ProgramHome.Loose))),
        ("help-report", at => Help(at, desk => (desk.Crashed, desk.Home, desk.Report) = (true, ProgramHome.Portable, Report)).ScrollTo("Read the report", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Read the report").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(400 * at.Scale), Wheel: -1200))),
        ("welcome", at => Help(at, desk => desk.AsksWhereToLive = true)),
        ("welcome-newer", at => Help(at, desk => (desk.AsksWhereToLive, desk.InstalledVersion) = (true, "1.3.2"))),
        ("first-people", at => First(at)),
        ("first-import", at => First(at).Click("Next")),
        ("first-imported", at => First(at).Click("Next").Click("Bring them along")),
        ("first-overlays", at => First(at, old: false)),
        ("first-pointed", at => First(at, old: false).Wait().Click("Sectors")),
        ("first-engineer", at => First(at, old: false).Click("Next")),
        ("search", at => Open(at, "Home").Click("Find a setting").Type("size")),
    ];

    private static Stage Help((int Width, int Height, float Scale) at, Action<StandInDesk> prepare) => Open(at, UpdatesPage.Name, app =>
    {
        var desk = new StandInDesk();
        prepare(desk);
        app.Extras.Insert(0, desk);
    });

    /// <param name="old">Other people and old apps on this PC, so that every question is asked.</param>
    private static Stage First((int Width, int Height, float Scale) at, bool old = true)
    {
        File.WriteAllText(Path.Combine(Old.FullName, "overlay.json"), """{"ui":{"font_size":12},"windows":{"relative":{"x":900,"y":700,"width":365,"height":166,"enabled":true},"rpm":{"x":700,"y":40,"width":570,"height":10},"fuel":{"x":9000,"y":40}},"fuel_settings":{"reserve_liters":1},"heart_settings":{"widget_url":"x"},"race_protection":{"enabled":true}}""");
        File.WriteAllText(Path.Combine(Old.FullName, "blacklist.json"), """{"ids":[11,12,13]}""");
        File.WriteAllText(Path.Combine(Old.FullName, "config.json"), "{}");
        return Open(at, "Home", app =>
        {
            app.Settings.General.FirstRunDone = false;
            app.Secrets.Clear();
            if (old) (app.OtherUsers, app.Folders) = ([new("1", "Maria"), new("2", "Tom")], [Old.FullName]);
        });
    }

    private static Stage Open((int Width, int Height, float Scale) at, string page, Action<StandInApp>? prepare = null)
    {
        var app = new StandInApp
        {
            Overlays = [.. AllOverlays.Create(), .. PretendOverlays.Missing()],
            Screens = [at.Scale > 1.2f ? new(1, "main", new Box(0, 0, 3840, 2160), new Box(0, 0, 3840, 2100), true, at.Scale, 0.182f) : new(1, "main", new Box(0, 0, 2560, 1440), new Box(0, 0, 2560, 1400), true, 1, 0.233f)],
            Status = Racing, Spent = (0.12m, 1.4m), Crew = new("Windows voice", "ChatGPT", "ChatGPT", "Claude", ""),
            Microphones = [("m1", "Headset microphone (USB Audio)")], Speakers = [("s1", "Headphones (USB Audio)"), ("s2", "Monitor speakers")],
            Secrets = { ["openai"] = "x", ["anthropic"] = "x" },
        };
        for (var i = 0; i < app.Overlays.Count; i++) Placement.PlaceNew(app.Overlays[i].Spec.Id, app.Settings.EditOverlay(app.Overlays[i].Spec), app.Screens[0].Area, i);
        app.Settings.General.FirstRunDone = true;
        app.Settings.Race.RedlineByCar["porsche992rgt3"] = 9100;
        app.Settings.Engineer.SilentKinds = ["GapBehind"];
        app.Settings.Buttons = ButtonsSheet.Invented();
        app.Extras.AddRange([new ButtonsSheet.Desk { Now = ButtonsSheet.Plugged(app.Settings.Buttons) }, new ChatSheet.Desk(ChatView.Empty), new Phones(), Races(), Manuals()]);
        prepare?.Invoke(app);
        app.Save();
        IReadOnlyList<Page> pages = [new InstallPage(), new FirstRunPage(), new HomePage(), new RacesPage(), new CarPage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new ButtonsPage(), new ChatPage(), new StreamPage(), new QuietPage(), new GeneralPage(), new UpdatesPage()];
        // What is read from the disk stands there with the next drawing.
        return new Stage(app, pages, at.Width, at.Height, at.Scale).Open(page).Send(default);
    }

    /// <summary>Turns the mouse wheel over the page.</summary>
    private static Stage Turn(this Stage stage, (int Width, int Height, float Scale) at, int notches) =>
        stage.Move((int)((at.Width - 240) * at.Scale), (int)((at.Height - 60) * at.Scale)).Send(new UiEvent(UiEventKind.Wheel, (int)((at.Width - 240) * at.Scale), (int)((at.Height - 60) * at.Scale), Wheel: -120 * notches));

    private static ButtonsSheet.Desk Wheel(StandInApp app) => app.Extras.OfType<ButtonsSheet.Desk>().First();

    private static Stage Answer(Stage stage, string button)
    {
        Wheel(stage.App).Answer(button);
        return stage.Send(default);
    }

    private static Stage Chat((int Width, int Height, float Scale) at, ChatView view) => Open(at, "Chat", app =>
    {
        ChatSheet.SwitchOn(app.Settings);
        app.Extras.Insert(0, new ChatSheet.Desk(view));
    });

    private static RaceMemory Races()
    {
        var memory = new RaceMemory(Directory.CreateDirectory(Path.Combine(Old.FullName, Guid.NewGuid().ToString("N"))).FullName, RunAtOnce.Instance);
        List<Person> people = [new(1001, "Bernhard Keller", "", "10", "GT3", 1, [12, 40]), new(1002, "Eva Silva", "", "17", "GT3", 2, []), .. Enumerable.Range(3, 12).Select(place => new Person(1000 + place, $"Driver {place}", "", $"{place + 20}", "GT3", place, []))];
        foreach (var (days, track, car, place) in ((int, string, string, int)[])[(9, "Road Atlanta", "Porsche 911 GT3 R", 7), (3, "Circuit de Spa-Francorchamps", "Acura ARX-06 GTP", 4), (1, "Watkins Glen International", "Acura ARX-06 GTP", 2)])
            memory.History.Add(new SessionRecord
            {
                Id = $"2612{24 - days:00}-203015", At = DateTimeOffset.Now.Date.AddDays(-days).AddHours(20.5), Minutes = 164, Sim = Sim.IRacing, Kind = SessionKind.Race, Track = track, TrackKey = track, Car = car, CarPath = car, Class = "GT3", End = SessionEnd.Finished,
                ClassPlace = place, CarsInClass = 14, StartedFrom = place + 2, Laps = 112, BestLap = 80.418f, Stops = 3, Incidents = 11, Driest = 1, Wettest = 1, HottestTrack = 31, People = people,
            });
        memory.Marks.Set(new DriverMark(Sim.IRacing, 1002, "Eva Silva", "brakes late", DateTimeOffset.Now));
        return memory;
    }

    private static ManualShelf Manuals()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Old.FullName, "manuals")).FullName;
        foreach (var file in (string[])["Acura-ARX-06-V3.pdf", "Acura-ARX-06-V4.pdf", "Porsche.pdf"]) File.WriteAllText(Path.Combine(folder, file), "");
        File.WriteAllText(Path.Combine(folder, "manuals.json"), """
            { "Manuals": [
              { "Car": "Acura ARX-06", "File": "Acura-ARX-06-V3.pdf", "Address": "https://example.com/a.pdf", "Added": "2026-11-01T20:00:00Z" }, { "Car": "Porsche 963", "File": "Porsche.pdf", "Added": "2026-11-02T20:00:00Z" },
              { "Car": "Acura ARX-06", "File": "Acura-ARX-06-V4.pdf", "Address": "https://example.com/c.pdf", "Added": "2026-12-19T20:00:00Z", "Changes": ["Rear wing angle: range changed from 12-17 to 11-17", "Front heave spring: step changed from 10 to 5"] }
            ] }
            """);
        return new ManualShelf(folder, NoCars.Instance, new DotNetWeb(), () => false, (_, _) => Task.FromResult(PdfOutcome.Good));
    }

    private sealed class Phones : IStreamPages
    {
        public string Problem => "";
        public bool? CoverNow => false;
        public string PhoneAddress => "http://192.168.178.20:8765/wall/k7qm2xh9pd";
        public string DoorAddress => "http://192.168.178.20:8765/door/w3rt9kcvhb";
        public string DoorSays => "RACING. Free at about 21:48. Short break in 9 min.";
        public void NewPhoneCode() { }
        public void NewDoorCode() { }
        public void TestCover() { }
        public void ShowExample() { }
    }

    private sealed class CarPage : Page
    {
        private readonly CarPanel _panel = new();
        public override string Title => "Car";
        public override int Icon => Shapes.Car;
        public override void Draw(Ui ui, IAppModel app) => _panel.Draw(ui, app, app.Status.Sim, app.Status.CarPath, app.Status.Car);
    }
}

/// <summary>Invented overlays in place of those that do not exist yet, so that the pages are judged with a full list.</summary>
internal static class PretendOverlays
{
    public static IEnumerable<Overlay> Missing()
    {
        var known = AllOverlays.Create().Select(overlay => overlay.Spec.Id).ToHashSet();
        return All().Where(overlay => !known.Contains(overlay.Spec.Id));
    }

    private static IEnumerable<Overlay> All()
    {
        yield return new Table(new() { Id = "standings", Title = "Standings", Purpose = "Where are you in your class, and what decides your race?", Rate = 2, OnByDefault = true, Columns = [new("pos", "POS", "Position in class", 2.4f), new("number", "#", "Car number", 4.2f), new("car", "CAR", "Car maker", 3.6f), new("last", "LAST", "Last lap", 7), new("interval", "INT", "Seconds to the car ahead", 5.2f), new("gap", "GAP", "Seconds to the leader", 5.8f), new("energy", "NRG", "Virtual energy", 4, Only: Sim.LeMansUltimate)], Options = [new NumberOption("top", "Best of every class", "", 3, 1, 10, 1), new SwitchOption("best-laps", "Fastest last laps", "", true)] },
            ["1|31|CAD|1:36.4|--|--|61%", "2|10|ACU|1:36.9|3.1|3.1|58%", "3|6|POR|1:36.6|0.9|4.0|60%", "9|66|BMW|1:37.0|1.2|38.4|55%", "10|40|LAM|1:37.1|0.8|39.2|57%", "11|25|POR|1:37.4|2.4|41.6|59%"], 4);
        yield return new Table(new() { Id = "fuel", Title = "Fuel", Purpose = "Do you make it, and what do you put in?", Rate = 1, OnByDefault = true, Columns = [new("last", "LAST", "Last lap", 5), new("average", "AVG", "Average", 5), new("left", "LEFT", "Laps left in the tank", 5), new("finish", "NEED", "Laps to the finish", 5), new("add", "ADD", "Litres to add", 6)] }, ["2.91|2.87|11.4|14.0|24 L"], -1);
        yield return new Table(new() { Id = "sectors", Title = "Sectors", Purpose = "Where in the lap do you lose time?", Rate = 1, Columns = [new("number", "#", "Car", 4), new("one", "S1", "First sector", 7), new("two", "S2", "Second sector", 7), new("three", "S3", "Third sector", 7)] }, ["66|32.814|41.207|23.551", "31|32.600|41.238|23.149", "10|32.711|41.300|23.200"], 0);
        yield return new Table(new() { Id = "info", Title = "Info", Purpose = "Laps, time and incidents at a glance.", Rate = 1, OnByDefault = true, Columns = [new("laps", "LAPS", "Laps", 6), new("time", "LEFT", "Time left", 7), new("clock", "PC", "Time of day", 6), new("incidents", "INC", "Incidents", 5)] }, ["18/42|0:47:12|21:07|9/25"], -1);
        yield return new Table(new() { Id = "weather", Title = "Weather", Purpose = "Is the track changing?", Rate = 1, OnByDefault = true, InGarageByDefault = true, Columns = [new("air", "AIR", "Air", 4), new("track", "TRACK", "Track", 5), new("wet", "WET", "Wetness", 6), new("rain", "RAIN", "Rain", 5)] }, ["24|31|DRY|0%"], -1);
        yield return new Table(new() { Id = "delta", Title = "Delta", Purpose = "Faster or slower than your best lap?", Rate = 5, FreeSize = (240, 22), Options = [new ChoiceOption("against", "Compare with", "", "best", [("best", "My best"), ("last", "My last"), ("class", "Class best")])] }, ["-0.214"], -1);
        yield return new Table(new() { Id = "alerts", Title = "Alerts", Purpose = "One warning at a time, the most important first.", Rate = 10, OnByDefault = true, SeeThrough = true, HoldsWhenBusy = false, Options = [new OrderOption("order", "What is more important", "Drag the most important to the top.", [("closing", "Closing fast"), ("red", "Red flag"), ("yellow", "Yellow flag"), ("debris", "Debris"), ("blue", "Blue flag")]), new ColorOption("color", "Colour of the word", "", 0xF2F4F7)] }, [], -1);
        yield return new Table(new() { Id = "inputs", Title = "Inputs", Purpose = "Throttle and brake of the last seconds.", Rate = 30, FreeSize = (300, 60) }, ["inputs"], -1);
        yield return new Table(new() { Id = "tyres", Title = "Tyres", Purpose = "Temperature and tread of every tyre.", Rate = 1, InGarageByDefault = true, Columns = [new("left", "FL", "Left side", 9), new("right", "FR", "Right side", 9)] }, ["82 88 91|87 85 80", "90 93 96|95 91 88"], -1);
        yield return new Table(new() { Id = "map", Title = "Track map", Purpose = "Where is everybody?", Rate = 5, FreeSize = (220, 160) }, ["map"], -1);
        yield return new Table(new() { Id = "radar", Title = "Side warning", Purpose = "A car is beside you.", Rate = 10, FreeSize = (60, 120), SeeThrough = true }, ["side"], -1);
        yield return new Table(new() { Id = "now", Title = "Now", Purpose = "The one thing that matters in this minute.", Rate = 5, OnByDefault = true, FreeSize = (300, 66) }, ["GTP 31 in 4 s, T9", "HOLD 35 s / 53 s"], -1);
        yield return new Table(new() { Id = "strategy", Title = "Strategy", Purpose = "When to stop, and where you will come back.", Rate = 1, Columns = [new("plan", "PLAN", "Plan", 4), new("lap", "STOP", "Lap of the stop", 5), new("place", "BACK", "Place after the stop", 6)] }, ["A|L31|P9", "B|L27|P11"], 0);
        yield return new Table(new() { Id = "heart", Title = "Heart rate", Purpose = "Your pulse, for you and your viewers.", Rate = 1, SeeThrough = true, WorksWithoutGame = true, FreeSize = (120, 40) }, ["142"], -1);
        yield return new Table(new() { Id = "wind", Title = "Wind", Purpose = "Where does it push the car?", Rate = 2, SeeThrough = true, FreeSize = (96, 96) }, ["HEAD 18"], -1);
        yield return new Table(new() { Id = "engineer", Title = "Engineer", Purpose = "What the engineer said last, and what it proposes.", Rate = 2, FreeSize = (320, 60) }, ["Fuel is fine to lap 31."], -1);
        yield return new Table(new() { Id = "chat", Title = "Race chat", Purpose = "The last messages from Twitch, YouTube and Discord.", Rate = 2, FreeSize = (320, 150), WorksWithoutGame = true }, ["Mark: what a move", "Lena: P9 now"], -1);
    }

    private sealed class Table(OverlaySpec spec, string[] rows, int mine) : Overlay
    {
        public override OverlaySpec Spec => spec;

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => spec.FreeSize.Width > 0 || spec.Columns.Count == 0 ? (Math.Max(style.Size.Width, 200), Math.Max(style.Size.Height, 40)) : (style.TableWidth, style.HeaderHeight + (rows.Length * style.RowHeight));

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            if (spec.Columns.Count == 0)
            {
                for (var i = 0; i < rows.Length; i++) list.Text(new Box(style.Unit * 2, i * style.RowHeight, list.Width, Math.Min(list.Height, style.RowHeight)), rows[i], style.Key, style.Theme.Key);
                return;
            }
            TableParts.Headers(list, style, 0);
            for (var row = 0; row < rows.Length; row++)
            {
                var y = style.HeaderHeight + (row * style.RowHeight);
                if (row == mine) list.Fill(new Box(0, y, list.Width, style.RowHeight), style.Theme.Mine);
                var cells = rows[row].Split('|');
                foreach (var column in style.Columns)
                {
                    var index = spec.Columns.ToList().FindIndex(known => known.Id == column.Spec.Id);
                    list.Text(new Box(column.X, y, column.Width, style.RowHeight), index < cells.Length ? cells[index] : "--", column == style.Columns[^1] ? style.Key : style.Value, column == style.Columns[^1] ? style.Theme.Key : style.Theme.Text, column.Spec.Align);
                }
            }
        }
    }
}
