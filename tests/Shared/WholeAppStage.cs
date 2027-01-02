using Wsr.Core.Buttons;
using Wsr.Core.Chat;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Tests;

/// <summary>All pages of the app and invented data behind every one of them: what the tests walk through and the lab takes pictures of.</summary>
internal static class WholeApp
{
    public static IReadOnlyList<Page> Pages() =>
    [
        // new InstallPage(), new FirstRunPage(), new HomePage(), new BeforeRacePage(), new AfterRacePage(), new RacesPage(), new SetupPage(), new TargetPage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new ButtonsPage(), new ChatPage(), new StreamPage(), new QuietPage(),  // 261226-110601 CLA
        new InstallPage(), new FirstRunPage(), new HomePage(), new BeforeRacePage(), new AfterRacePage(), new RacesPage(), new RacePage(), new SetupPage(), new OverlaysPage(), new LookPage(), new EngineerPage(), new AiPage(), new ButtonsPage(), new ChatPage(), new StreamPage(), new QuietPage(), new ScriptsPage(),  // 261226-201731 CLA
        // new GeneralPage(), new WorkshopPage(), new UpdatesPage(),  // 261226-110601 CLA
        new GeneralPage(), new BackupPage(), new WorkshopPage(), new UpdatesPage(),  // 261226-110601 CLA
    ];

    /// <param name="folder">An empty one, for what past races, manuals and the driver's own facts keep on the disk.</param>
    public static void Furnish(StandInApp app, string folder)
    {
        app.Settings.Buttons = Buttons();
        var cars = new CarLibrary(Path.Combine(folder, "my-cars.json"));
        var notes = new DriverBook(Path.Combine(folder, DriverBook.FileName));
        foreach (var line in (string[])["I brake with the left foot", "In the first laps of a race only what I must know, and never a word about the car behind me before the second stint"]) notes.Write(line);
        app.Extras.InsertRange(0, [cars, Tested(cars), StandInTelemetry.Evening(), notes]);
        app.Extras.AddRange([new StandInWheel { Now = Plugged(app.Settings.Buttons) }, new StandInChat(ChatView.Empty), new StandInPhones(), new StandInPreparation(ReviewStage.Practice()), Races(folder), Manuals(Path.Combine(folder, "manuals")), Compared, TargetPages.Found(Compared, TargetPages.Coach, TargetPages.Other, TargetPages.Own), new StandInCues()]);
        ShopStage.InUse(app, Path.Combine(folder, "shops"));
    }

    /// <summary>One evening against a lap of a coach. Driving it takes a moment, so all pages share it.</summary>
    private static readonly TargetWatch Compared = TargetPages.Watch(laps: 5);

    // ---- buttons ----

    public static ButtonsNow Plugged(ButtonSettings settings) => new()
    {
        Profile = settings.ActiveProfile,
        Controllers = [.. settings.Devices.Take(1).Select(device => new ControllerNow(device, new FoundDevice("a", 1, 1, "", device.Model), true)), new ControllerNow(new InputDevice { Id = "gamepad", Name = "Gamepad" }, new FoundDevice("b", 1, 2, "", "Gamepad"), false)],
    };

    private static ButtonSettings Buttons()
    {
        Mapping Line(string input, ActionKind kind, string value, int layer = 0, Trigger when = Trigger.Press, string note = "", bool on = true) => new()
        {
            Input = input.StartsWith('B') ? $"Joy:wheel-hub:{input}" : input, Layer = layer, When = when, Note = note, On = on,
            Action = new ButtonAction { Kind = kind, Keys = value, Text = value, Path = value, Command = value, Profile = value, Layer = kind == ActionKind.ShiftHold ? int.Parse(value) : 1 },
        };
        var settings = new ButtonSettings
        {
            Devices = [new InputDevice { Id = "wheel-hub", Name = "Wheel hub", Model = "Wheel hub", Vendor = 1, Product = 1 }, new InputDevice { Id = "left-box", Name = "Left box", Model = "Arduino Leonardo", Vendor = 2, Product = 2 }],
            Profiles =
            [
                new ButtonProfile
                {
                    Mappings =
                    [
                        Line("Button 14", ActionKind.ShiftHold, "1"),
                        Line("Button 2", ActionKind.SendKeys, "F15", note: "save the replay"),
                        Line("Button 5", ActionKind.SendKeys, "Space"),
                        Line("Button 5", ActionKind.SendKeys, "F8", when: Trigger.DoublePress),
                        Line("Button 18", ActionKind.SendKeys, "Ctrl+Shift+F2", note: "black box left"),
                        Line("Button 19", ActionKind.SendKeys, "Ctrl+Shift+F3", note: "black box right"),
                        Line("Button 27", ActionKind.SendKeys, "NumAdd"),
                        Line("Button 28", ActionKind.SendKeys, "Alt+Home"),
                        Line("Button 18", ActionKind.TypeText, "Leaving the pits", 1),
                        Line("Button 27", ActionKind.SendKeys, "VolumeUp", 1),
                        Line("Button 28", ActionKind.SendKeys, "VolumeDown", 1),
                        Line("Button 2", ActionKind.Launch, @"C:\Racing\Track map\map.exe", 1),
                        Line("Joy:left-box:Button 1", ActionKind.SendKeys, "L", note: "lights on"),
                        Line("Joy:left-box:Button 1", ActionKind.SendKeys, "K", when: Trigger.Release, note: "lights off"),
                        Line("Joy:left-box:Button 2", ActionKind.SendKeys, ""),
                        Line("Mouse:X2", ActionKind.Launch, @"C:\Windows\System32\calc.exe", on: false),
                        Line("Mouse:Middle", ActionKind.SendKeys, "Win+D", note: "show the desktop"),
                    ],
                },
            ],
        };
        settings.Always.InsertRange(0, [Line("Button 7", ActionKind.App, "talk"), Line("Button 21", ActionKind.App, "toggle-all-overlays"), Line("Button 21", ActionKind.App, "quick-ask:fuel", when: Trigger.LongPress)]);
        return settings;
    }

    public static ButtonSettings ButtonsWithProfiles()
    {
        var settings = Buttons();
        settings.Profiles.Add(new ButtonProfile { Name = "Endurance", When = new UseWhen { Game = Sim.LeMansUltimate, Sessions = [SessionKind.Race], Cars = ["HYPERCAR"] }, Mappings = settings.Profiles[0].Mappings[1..4] });
        settings.Profiles.Add(new ButtonProfile { Name = "iRacing", When = new UseWhen { Game = Sim.IRacing } });
        return settings;
    }

    // ---- chat ----

    public static void SwitchChatOn(AppSettings settings)
    {
        settings.Chat = new() { Twitch = true, YouTube = true, Discord = true, ReadAloud = true, TwitchMarks = true, YouTubeChannel = "@driver", HiddenWords = ["pineapple", "wall*"] };
        settings.Stream.ObsAddress = "127.0.0.1:4455";
        foreach (var overlay in (Overlay[])[new HeartOverlay(), new ChatOverlay()]) settings.EditOverlay(overlay.Spec).On = true;
    }

    public static ChatView ChatHalfDone() => new()
    {
        TwitchNeedsLogin = true, SignIn = new SignInStep(ChatPlatform.Twitch, "https://www.twitch.tv/activate", "ABCDEFGH"),
        Services = new Dictionary<ChatPlatform, PartStatus>
        {
            [ChatPlatform.Twitch] = new("Twitch", Health.Attention, "Sign in to Twitch first."), [ChatPlatform.YouTube] = new("YouTube", Health.Attention, "YouTube needs a key of your own Google project first."),
            [ChatPlatform.Discord] = new("Discord", Health.Attention, "Discord needs the token of your own bot first."), [ChatPlatform.Heart] = new("Heart rate", Health.Attention, "Choose your strap first."),
        },
        Note = "This could not be saved. Is the disk full?",
        Search = new StrapSearch(true, [new(new Strap(1, false, "Helio Strap"), -52), new(new Strap(2, false, ""), -84)], ""),
    };

    public static ChatView ChatInUse()
    {
        var text = new ChatText([], "en");
        ChatMessage[] raw =
        [
            new(ChatPlatform.Twitch, "1", "c") { Author = "pitwall_pete", Text = "that was close in the first corner, well saved", At = -900 },
            new(ChatPlatform.YouTube, "2", "y") { Author = "Anna", Text = "Good luck for the last hour!", Paid = "€5.00", Kind = ChatKind.Paid, At = -500 },
            new(ChatPlatform.Discord, "3", "d") { Author = "Jo", Room = "#team", Text = "I'm in the car in ten minutes, the tyres are ready and the fuel is in, just bring it home", At = -300 },
            new(ChatPlatform.Twitch, "gap", "c") { Kind = ChatKind.System, Text = "12 seconds of Twitch chat are missing here", At = -200 },
            new(ChatPlatform.Twitch, "4", "c") { Author = "driver", Text = "box in two laps", Mine = true, At = -130 },
            new(ChatPlatform.Twitch, "5", "c") { Author = "mark_racing", Text = "how much fuel do you need to the end?", ToMe = true, At = -5 },
        ];
        var target = new ChatTarget(ChatPlatform.Twitch, "c", "Twitch", "5", "mark_racing");
        return new ChatView
        {
            Messages = [.. raw.Select(text.Clean)], Target = target, TargetHeld = true, Draft = "about thirty litres, it will be tight", DraftNumber = 1, Note = "Press send, or record again.",
            Everyone = [new(ChatPlatform.Twitch, "c", "Twitch"), new(ChatPlatform.Discord, "d", "#team")],
            Services = new Dictionary<ChatPlatform, PartStatus>
            {
                [ChatPlatform.Twitch] = new("Twitch", Health.Good, "Connected to the chat of driver."), [ChatPlatform.YouTube] = new("YouTube", Health.Good, "Reads the chat of \"Spa 24 hours\" every 32 seconds, so that YouTube's free limit lasts to the end."),
                [ChatPlatform.Discord] = new("Discord", Health.Waiting, "No connection to Discord. It is tried again by itself."), [ChatPlatform.Heart] = new("Heart rate", Health.Good, "Connected to your strap."),
            },
            Kept = new HashSet<string> { "twitch", "youtube-key", "discord", "pulse-strap", "obs" }, StrapName = "Helio Strap", YouTubeUsed = 3120, TwitchNeedsLogin = true, DiscordInvitation = "https://discord.com/",
            DiscordRooms = [new("d", "#team", "Night Shift Racing"), new("e", "#general", "Night Shift Racing", Read: false), new("f", "#results", "League")], Obs = "Connected to OBS 32.2.0. The replay buffer is running.",
        };
    }

    // ---- setups ----

    /// <summary>Two setups of one car, driven against each other on two evenings.</summary>
    public static SetupLab Tested(ICarLibrary cars, string path = "acuraarx06gtp", string name = "Acura ARX-06 GTP")
    {
        const string build = "2026.12.16.02", track = "iracing-106";
        var lab = new SetupLab(NoKnowledge.Instance, cars, RunAtOnce.Instance);
        var (first, second) = (Sheet("fixed 26S4", 1, "14 deg", "3"), Sheet("race_v3", 2, "13 deg", "4"));
        var race = new RaceState(NoKnowledge.Instance);
        race.Update(new Frame(), new RaceInfo { Sim = Sim.IRacing, GameBuild = build, Track = new TrackInfo { Key = track, Name = "Watkins Glen International" }, PlayerCar = new PlayerCarInfo { Path = path, Name = name }, Setup = first });
        lab.Follow(race);
        for (var run = 0; run < 10; run++)
        {
            var (evening, isFirst) = (new DateTimeOffset(2026, 12, 18 + (run / 5), 20, 0, 0, TimeSpan.Zero), run % 5 % 2 == 0);
            var laps = Enumerable.Range((run % 5 * 5) + 1, 5).Select((lap, i) => new LapRecord(lap, (isFirst ? 90.4f : 90.1f) + (0.1f * ((lap * 7) % 4)), i == 0 ? LapMarks.Out : LapMarks.None, lap * 90, 'D', 1, (short)(i + 1), (short)(i + 1), 2.5f, 50 - (2.5f * i), float.NaN, 28, 0));
            lab.Learn(Sim.IRacing, path, track, new TestRun("", evening.AddMinutes(run % 5 * 12), build, [], [.. laps], [], []) { Session = evening.ToUnixTimeSeconds() }, isFirst ? first : second);
        }
        FromTheGame(lab.FromTheGame);
        return lab;

        SetupSheet Sheet(string file, int count, string wing, string bar) => new(path, file, count, new Dictionary<string, string>
        {
            ["Chassis/LeftFront/CornerWeight"] = "2700 N", ["Chassis/Rear/FuelLevel"] = "58.0 L", ["Chassis/Rear/RearWingAngle"] = wing, ["Chassis/Rear/ArbBlades"] = bar, ["Chassis/Front/ArbBlades"] = "3", ["Chassis/GearsDifferential/DiffPreload"] = "75 Nm",
        });
    }

    /// <summary>Some of iRacing's own setups in some cars. The values are invented.</summary>
    private static void FromTheGame(GameSetups setups)
    {
        foreach (var (car, name, tc, abs, bias, wing, build) in ((string, string, string, string, string, string, string)[])[("bmwm4gt3", "BMW M4 GT3 EVO", "3", "3", "51.8%", "7 degrees", "2026.12.16.02"), ("acuransxevo22gt3", "Acura NSX GT3 EVO 22", "4", "4", "50.5%", "5 degrees", "2026.12.16.02"),
            ("ferrari296gt3", "Ferrari 296 GT3", "4", "4", "52.0%", "6 degrees", "2026.12.16.02"), ("lamborghinievogt3", "Lamborghini Huracan GT3 EVO", "3", "3", "51.0%", "8 degrees", "2026.11.02.01")])
            foreach (var file in (string[])["fixed.sto", "ringmeister.sto"])
                setups.Keep(new RaceInfo
                {
                    Sim = Sim.IRacing, GameBuild = build, PlayerCar = new PlayerCarInfo { Path = car, Name = name },
                    Setup = new SetupSheet(car, file, 1, new Dictionary<string, string>
                    {
                        ["Chassis/LeftFront/CornerWeight"] = "3500 N", ["Chassis/RightFront/CornerWeight"] = "3500 N", ["Chassis/LeftRear/CornerWeight"] = "3500 N", ["Chassis/RightRear/CornerWeight"] = "3500 N", ["Chassis/InCarAdjustments/TcSetting"] = $"{tc} (TC)",
                        ["Chassis/InCarAdjustments/AbsSetting"] = $"{abs} (ABS)", ["Chassis/InCarAdjustments/BrakePressureBias"] = bias, ["TiresAero/AeroBalanceCalc/RearWingAngle"] = wing,
                    }) { Origin = SetupOrigin.Game },
                }, build.StartsWith("2026.12", StringComparison.Ordinal) ? new DateTimeOffset(2026, 12, 26, 19, 0, 0, TimeSpan.Zero) : new DateTimeOffset(2026, 12, 5, 19, 0, 0, TimeSpan.Zero));
    }

    // ---- races and manuals ----

    /// <summary>As the engineer writes it beside the numbers of a session.</summary>
    public const string Summary = """
        Watkins Glen International, Acura ARX-06 GTP
        2026-12-23 20:30, Race, P4

        What was good
        From P6 to P4: 2 places gained. Your laps were close together: usually within 0.4 s of each other.

        Where the time is
        96 s behind the winner. Pace cost you the most, 78 s. Against your own best, a usual lap loses most in turn 10: 0.2 s. After that in turn 7: 0.1 s.

        What went wrong
        Incidents: 11 points in 112 laps. It has gone wrong 4 times in turn 7 by now. That is hardly a coincidence.

        For next time
        Give yourself more room in turn 7. The most to gain is in turn 10. Your brake point there moves by 9 metres from lap to lap: choose one and keep it.

        Learned about car and track
        The car takes 2.31 litres a lap. A visit to the pits takes 33 s, from entry to exit.
        """;

    private static RaceMemory Races(string folder)
    {
        const string numbers = "Watkins Glen/261223-203015.json";
        Directory.CreateDirectory(Path.Combine(folder, "summaries", "Watkins Glen"));
        File.WriteAllText(Path.Combine(folder, "summaries", numbers), "{}");
        File.WriteAllText(Path.Combine(folder, "summaries", Path.ChangeExtension(numbers, ".txt")), Summary);
        var memory = new RaceMemory(folder, RunAtOnce.Instance);
        List<Person> people = [new(1001, "Bernhard Keller", "", "10", "GT3", 1, [12, 40]), new(1002, "Eva Silva", "", "17", "GT3", 2, []), .. Enumerable.Range(3, 12).Select(place => new Person(1000 + place, $"Driver {place}", "", $"{place + 20}", "GT3", place, []))];
        foreach (var (days, track, car, place, kind, end) in ((int, string, string, int, SessionKind, SessionEnd)[])
            [(9, "Road Atlanta", "Porsche 911 GT3 R (992)", 7, SessionKind.Race, SessionEnd.Retired), (3, "Circuit de Spa-Francorchamps", "Acura ARX-06 GTP", 2, SessionKind.Race, SessionEnd.Finished),
             (2, "Watkins Glen International", "Acura ARX-06 GTP", 3, SessionKind.Qualifying, SessionEnd.Finished), (1, "Watkins Glen International", "Acura ARX-06 GTP", 4, SessionKind.Race, SessionEnd.Finished)])
            memory.History.Add(new SessionRecord
            {
                Id = $"2612{24 - days:00}-203015", At = DateTimeOffset.Now.Date.AddDays(-days).AddHours(20.5), Minutes = 164, Sim = Sim.IRacing, Kind = kind, Track = track, TrackKey = track, Car = car, CarPath = car, Class = "GT3", End = end,
                ClassPlace = place, CarsInClass = 14, StartedFrom = place + 2, Laps = 112, BestLap = 80.418f, Stops = 3, Incidents = 11, Driest = 1, Wettest = 1, HottestTrack = 31, People = people,
                Bills = place == 4 ? ReviewStage.Race().Bills : [], Calls = place == 4 ? ReviewStage.Race().Calls : [], Marks = place == 4 ? ReviewStage.Race().Marks : [], Smoothness = place == 4 ? ReviewStage.Race().Smoothness : null, Numbers = place == 4 ? [numbers] : [],
            });
        memory.Marks.Set(new DriverMark(Sim.IRacing, 1002, "Eva Silva", "brakes late", DateTimeOffset.Now));
        return memory;
    }

    private static ManualShelf Manuals(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in (string[])["Acura-ARX-06-V3.pdf", "Acura-ARX-06-V4.pdf", "Porsche.pdf"]) File.WriteAllText(Path.Combine(folder, file), "");
        File.WriteAllText(Path.Combine(folder, "manuals.json"), """
            { "Manuals": [
              { "Car": "Acura ARX-06", "File": "Acura-ARX-06-V3.pdf", "Address": "https://example.com/a.pdf", "Added": "2026-11-01T20:00:00Z" }, { "Car": "Porsche 963", "File": "Porsche.pdf", "Added": "2026-11-02T20:00:00Z" },
              { "Car": "Acura ARX-06", "File": "Acura-ARX-06-V4.pdf", "Address": "https://example.com/c.pdf", "Added": "2026-12-19T20:00:00Z", "Changes": ["Rear wing angle: range changed from 12-17 to 11-17", "Front heave spring: step changed from 10 to 5"] }
            ] }
            """);
        return new ManualShelf(folder, NoCars.Instance, new DotNetWeb(), () => false, (_, _) => Task.FromResult(PdfOutcome.Good));
    }
}

/// <summary>An invented wheel. <see cref="Answer"/> presses one of its buttons.</summary>
internal sealed class StandInWheel : IButtonDesk
{
    private Action<string>? _heard;

    public ButtonsNow Now { get; set; } = ButtonsNow.Empty;

    public void Watch() { }
    public void StopListening() => Now = Now with { Listening = ListenFor.Nothing };
    public void Assign(InputDevice entry) => Now = Now with { Listening = ListenFor.Controller };
    public void UseProfile(string name) => Now = Now with { Profile = name };
    public void Listen(ListenFor what, Action<string> heard) => (Now, _heard) = (Now with { Listening = what }, heard);

    public void Answer(string button)
    {
        StopListening();
        _heard?.Invoke(button);
    }
}

/// <summary>Shows a prepared chat, and writes down what the page wants from the desk.</summary>
internal sealed class StandInChat(ChatView view) : IChatDesk
{
    public ChatView View { get; set; } = view;
    public ChatTarget? Target { get; private set; }
    public List<(string Secret, string Value)> Kept { get; } = [];
    public void Address(ChatTarget? target) => Target = target;
    public void Write(string draft) { }
    public void SignIn(ChatPlatform platform, string clientFile = "") { }
    public void StopSignIn() { }
    public void Keep(string secret, string value) => Kept.Add((secret, value));
    public void TestObs() { }
    public int Beats { get; set; }
    /// <summary>What was asked for about straps, in order.</summary>
    public List<string> Straps { get; } = [];
    public void SearchStraps() => Straps.Add("search");
    public void StopSearch() => Straps.Add("stop");
    public void Choose(Strap strap) => Straps.Add(strap.Name);
}

/// <summary>Telemetry files without files. The heights are those of a prototype that is a little too high at the front.</summary>
internal sealed class StandInTelemetry : ITelemetryFiles
{
    public List<(RecordedSession Drive, IReadOnlyList<RecordedLap> Laps)> Drives { get; } = [];
    /// <summary>What was asked for, in order: "drives", "laps" and the first file of the drive.</summary>
    public List<string> Asked { get; } = [];
    /// <summary>As long as this is not completed the disk is slow.</summary>
    public Task Disk { get; set; } = Task.CompletedTask;

    public static StandInTelemetry Evening() => new()
    {
        Drives =
        {
            (new RecordedSession(new DateTimeOffset(2026, 12, 23, 20, 30, 0, TimeSpan.Zero), "Watkins Glen International, Boot", "acuraarx06gtp", "Practice", ["b1.ibt", "b2.ibt"]),
                [Lap(1, 1, 92.418f, isOut: true), Lap(1, 2, 80.951f), Lap(1, 3, 80.418f, dips: 4), Lap(1, 4, 81.202f), Lap(1, 5, 97.6f, isIn: true), Lap(2, 6, 93.1f, isOut: true), Lap(2, 7, 80.733f), Lap(2, 8, float.NaN, isWhole: false)]),
            (new RecordedSession(new DateTimeOffset(2026, 12, 20, 19, 0, 0, TimeSpan.Zero), "Road Atlanta", "somecar", "Race", ["a.ibt"]), [Lap(1, 1, 75.5f, heights: false), Lap(1, 2, 75.1f, heights: false)]),
        },
    };

    public static RecordedLap Lap(int stint, int number, float time, bool isOut = false, bool isIn = false, bool isWhole = true, int dips = 1, bool heights = true)
    {
        HeightRange Around(float mean) => heights ? new HeightRange((mean - 14) / 1000, (mean + 19) / 1000, mean / 1000) : new HeightRange(float.NaN, float.NaN, float.NaN);
        return new RecordedLap(stint, number, time, isOut, isIn, isWhole, [Around(27), Around(27.8f), Around(45.1f), Around(45.3f), Around(9)], heights ? dips : -1);
    }

    public Task<IReadOnlyList<TelemetryHead>> HeadsAsync(CancellationToken stop) => Task.FromResult<IReadOnlyList<TelemetryHead>>([]);
    public Task<IReadOnlyList<RecordedRun>> RunsAsync(RecordedSession session, CancellationToken stop) => Task.FromResult<IReadOnlyList<RecordedRun>>([]);

    public async Task<IReadOnlyList<RecordedSession>> NewestAsync(int files, CancellationToken stop)
    {
        Asked.Add("drives");
        await Disk.WaitAsync(stop);
        return [.. Drives.Select(one => one.Drive)];
    }

    public async Task<IReadOnlyList<RecordedLap>> LapsAsync(RecordedSession session, CancellationToken stop)
    {
        Asked.Add($"laps {session.Files[0]}");
        await Disk.WaitAsync(stop);
        return Drives.Find(one => one.Drive == session).Laps;
    }
}

/// <summary>The addresses for OBS and the phones.</summary>
internal sealed class StandInStream : Wsr.Core.Chat.IStreamDesk
{
    public string Obs { get; set; } = "";
    public Wsr.Core.Chat.ObsSetup Setup { get; set; } = Wsr.Core.Chat.ObsSetup.Unknown;
    public IReadOnlyList<string> First { get; set; } = [];
    public bool Works { get; set; }
    public string Says { get; set; } = "";
    public int PartsSet { get; private set; }
    public void Start() { }
    public void SetPart() => PartsSet++;
    public int OverlaysAdded { get; private set; }
    public void AddOverlays() => OverlaysAdded++;
}

internal sealed class StandInPhones : IStreamPages
{
    public string Problem => "";
    public bool? CoverNow => false;
    public string PhoneAddress => "http://192.168.178.20:8765/wall/k7qm2xh9pd";
    public string DoorAddress => "http://192.168.178.20:8765/door/w3rt9kcvhb";
    public IReadOnlyList<string> DoorSays => ["RACING", "Free at about 15:05 tomorrow", "Short break in 118 min"];
    public void NewPhoneCode() { }
    public void NewDoorCode() { }
    public void TestCover() { }
    public void ShowExample() { }
}
