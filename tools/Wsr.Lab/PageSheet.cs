using Wsr.Core.Backup;
using Wsr.Core.Buttons;
using Wsr.Core.Clips;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Shops;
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
    private static readonly InputId Second = new(InputKind.Controller, 2, "wheel-hub");

    /// <param name="memory">Data folder with real races: only the pages about them are drawn then.</param>
    /// <param name="next">Recording of Overlay Manager: the page before the race is drawn for its grid, with what the memory knows.</param>
    public static int Run(string folder, string only, string sizes, string scales, string memory, string next)
    {
        var scenes = memory.Length == 0 ? Scenes : [.. new[] { ("races", "Races"), ("after", "After the race"), ("before", "Before the race") }.Take(next.Length > 0 ? 3 : 2)
            .SelectMany(page => new[] { 0, 700, 1400 }.Select(down => ($"{page.Item1}-{down}", Real(page.Item2, memory, next, down))))];
        Directory.CreateDirectory(folder);
        foreach (var size in sizes.Split(','))
        {
            var width = int.Parse(size[..size.IndexOf('x', StringComparison.Ordinal)]);
            var height = int.Parse(size[(size.IndexOf('x', StringComparison.Ordinal) + 1)..]);
            foreach (var scale in scales.Split(',').Select(float.Parse))
                foreach (var (name, prepare) in scenes)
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

    private static StandInWorkshop Changed()
    {
        var desk = new StandInWorkshop
        {
            All =
            {
                new(3, new DateTime(2026, 12, 25), "Show the gaps in Relative with two decimals", "INT has two decimals now, in both tables.", 2, "$1.10"),
                new(2, new DateTime(2026, 12, 25), "Make the plates pink", "The plates of all classes are pink.", 1, "$0.40") { IsBack = true }, new(1, new DateTime(2026, 11, 2), "Hide the clock", "The clock is gone from Info.", 1, "") { IsGone = true },
            },
        };
        desk.Fresh = desk.All[0];
        return desk;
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

    private static readonly CheckUp Trouble = new([Checks.Drive("D:", 412L << 20)!, new(true, "A monitor is not connected", "Standings, Fuel and Weather belong to it and show up on the game's monitor instead. Switch it on, or move them.", "Overlays"), .. Checks.OtherPrograms(["RacelabApps"], engineerTalks: false).OfType<Finding>()]);

    private static readonly string Report = new ProblemReport
    {
        Version = "1.3.4+3f2a1bc", Place = "portable", Windows = new Version(10, 0, 26100), Cores = 12, MemoryGb = 32, Game = "iRacing", GameBuild = "2026.12.16.02", Running = TimeSpan.FromMinutes(47), CpuPercent = 0.2f, MemoryMb = 38,
        Screens = [new(1, "main", new Box(0, 0, 2560, 1440), default, true, 1.25f, 0.233f)], Overlays = ["relative", "standings", "fuel"], Parts = Calm.Parts,
        Crash = new Fault("Windows stopped it 0xc0000005", ["ntdll.dll + 0x12345"], DateTimeOffset.Now.AddHours(-20), "1.3.4"),
        Errors = [new Fault("IOException 0x80070020", ["Wsr.Core.Util.SafeFile.Write", "Wsr.Core.Settings.SettingsStore.Flush"], DateTimeOffset.Now, "1.3.4")],
    }.Write();

    /// <param name="problem">Not empty: nothing can be saved, and there is nothing yet.</param>
    private static Stage Debugging((int, int, float) at, string page, string problem = "") => Open(at, page, app =>
    {
        app.Settings.Limits.Debug = true;
        app.Extras.Insert(0, new StandInFiles { State = problem.Length > 0 ? new DebugState(0, Problem: problem) : new DebugState(1234L << 20, 118.0 * (1 << 20)) });
        app.Status = app.Status with { Debug = problem.Length > 0 ? "Debug cannot save" : "Debug is on: 1.2 GB" };
    });

    private static Stage Backing((int, int, float) at, Func<BackupView, BackupView> change) => Open(at, "Backup", app => app.Extras.Insert(0, new StandInBackup { View = change(StandInBackup.Rig()) }));

    private static readonly (string Name, Func<(int Width, int Height, float Scale), Stage> Prepare)[] Scenes =
    [
        ("scripts", at => Open(at, "Scripts", app => app.Extras.Insert(0, StandInScripts.Rig()))),
        ("scripts-one", at => Open(at, "Scripts", app => app.Extras.Insert(0, StandInScripts.Rig())).Click("Old paints and replays").Turn(at, 4)),
        ("scripts-unknown", at => Open(at, "Scripts", app => app.Extras.Insert(0, StandInScripts.Rig())).Click("Router first").Turn(at, 4)),
        ("scripts-links", at => Open(at, "Scripts", app => app.Extras.Insert(0, StandInScripts.Rig())).Turn(at, 40)),
        ("scripts-empty", at => Open(at, "Scripts")),
        ("backup-start", at => Backing(at, static view => view with { To = BackupTo.Nowhere, Folder = "", LastGood = null, Clouds = [new CloudFolder("Google Drive", @"G:\My Drive")] })),
        ("backup", at => Backing(at, static view => view)),
        ("backup-two", at => Backing(at, static view => view with { To = BackupTo.Nowhere, Folder = "", LastGood = null, Rows = [], Code = "7KQF2-9M2XA-0C4TD-RW8HE-5BNJ3", After = [] })),
        ("backup-two-code", at => Backing(at, static view => view with { To = BackupTo.Nowhere, Folder = "", LastGood = null, Rows = [], AsksCodeFor = @"E:\wesimracers 2026-12-26" })),
        ("backup-two-waits", at => Backing(at, static view => view with { To = BackupTo.Nowhere, Folder = "", LastGood = null, Rows = [], KeysWait = true })),
        ("backup-what", at => Backing(at, static view => view with { Rows = [view.Rows[0], view.Rows[1] with { Shrunk = true, Files = 212, Size = 900_000 }, .. view.Rows.Skip(2)] }).Turn(at, 5)),
        ("backup-off", at => Backing(at, static view => view with { To = BackupTo.GoogleDrive, SignedIn = true, WithKeys = true, HasLocked = true, Code = "7KQF2-9M2XA-0C4TD-RW8HE-5BNJ3", Off = [new ProgramOff("noping", "NoPing"), new ProgramOff("x-mouse", "X-Mouse Button Control")] }).ClickIcon("Remove ButtKicker HaptiConnect")),
        ("backup-own", at => Backing(at, static view => StandInBackup.NewPc() with
        {
            Pcs = [new("RIG (Max) 7K2Q", DateTime.Now.Date.AddHours(-1.75)), new("RIG (Max) 4XDA", DateTime.Now.Date.AddDays(-90))], Brought = new BroughtBack(DateTime.Now.Date.AddDays(-20), ["iRacing", "OBS Studio"]),
            Back = [StandInBackup.NewPc().Back[0], new("Dashboards", StandInBackup.NewPc().Back[0].Versions, StandInBackup.NewPc().Back[0].Versions[0]) { IsOwn = true, Plan = StandInBackup.NewPc().Back[3].Plan, At = "E:/Dashboards", Was = @"E:\Dashboards", CanGoBack = true }],
        })),
        ("backup-keys", at => Backing(at, static view => view with { WithKeys = true, Code = "7KQF2-9M2XA-0C4TD-RW8HE-5BNJ3" }).Turn(at, 60)),
        ("backup-saving", at => Backing(at, static view => view with { Work = BackupWork.Saving, Doing = "Le Mans Ultimate", Share = 0.62f })),
        ("backup-trouble", at => Backing(at, static view => view with { Trouble = @"The folder F:\ is not there. Is the disk connected?", IsOpen = true })),
        ("backup-google", at => Backing(at, static view => view with { To = BackupTo.GoogleDrive, Folder = "", LastGood = null })),
        ("backup-back", at => Backing(at, static _ => StandInBackup.NewPc())),
        ("backup-back-end", at => Backing(at, static _ => StandInBackup.NewPc()).Turn(at, 5)),
        ("home", at => Open(at, "Home")),
        ("home-waiting", at => Open(at, "Home", app => app.Status = Calm)),
        ("home-restart", at => Open(at, "Home", app => app.Status = app.Status with { Note = "This session goes on: 41 laps are known again, 38 seconds are missing." })),
        ("home-problem", at => Open(at, "Home", app => app.Status = app.Status with { Problem = "Le Mans Ultimate sends no data. Switch on \"Enable Plugins\" in its settings under Gameplay, then restart the game." })),
        ("home-offer", at => Open(at, "Home", app => Shopping(app).Set(sort: null).Download("VRS_26S4AB_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Download("VRS_26S4AB_296GT3_Monza_Q1.sto", ShopStage.Sto(2)).Pass(20))),
        ("shops", at => Open(at, "Setup").Click("Shops (2)")),
        ("shops-choose", at => Open(at, "Setup").Click("Shops (2)").Click("Car?")),
        ("shops-more", at => Open(at, "Setup").Click("Shops (2)").Turn(at, 9)),
        ("shops-addons", at => Open(at, "Setup").Click("Shops (2)").Turn(at, 40)),
        ("shops-running", at => Running(at)),
        ("shops-many", at => Open(at, "Setup", app =>
        {
            var shops = Shopping(app).Download("VRS_26S4AB_M4GT4_Nurburgring_R1.sto", ShopStage.Sto(1)).Pass(300);
            for (var i = 2; i < 9; i++) shops.Download($"setup {i} of a friend.sto", ShopStage.Sto(i), ShopStage.Unknown).Pass(300);
        }).Click("Shops (8)").Turn(at, 9)),
        ("shops-new", at => Open(at, "Setup", app =>
        {
            app.Extras.InsertRange(0, [new SetupLab(NoKnowledge.Instance, new CarLibrary(), RunAtOnce.Instance), ShopStage.Nobody]);
            app.Settings.Shops = new ShopSettings();
        }).Click("Shops")),
        ("shops-search", at => Open(at, "Home").Click("Find a setting").Type("vrs")),
        ("overlays", at => Open(at, "Overlays")),
        ("overlays-column", at => Open(at, "Overlays").Wait().Click("INT")),
        ("overlays-fuel", at => Open(at, "Overlays").Click("Fuel")),
        ("overlays-dashboard", at => Open(at, "Overlays").ScrollTo("Dashboard", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Dashboard")),
        ("overlays-header", at => Open(at, "Overlays", app => (app.Settings.EditOverlay(new RelativeOverlay().Spec).Options["weather"], app.Settings.EditOverlay(new RelativeOverlay().Spec).Options["fuel"]) = ("above", "below"))),
        ("overlays-rpm", at => Open(at, "Overlays").Click("RPM")),
        ("overlays-strategy", at => Open(at, "Overlays").Click("Strategy")),
        ("overlays-map", at => Open(at, "Overlays").Click("Map")),
        ("overlays-strip", at => Open(at, "Overlays").Click("Map").Click("Strip")),
        ("overlays-engineer", at =>
        {
            // The page of the same name comes first.
            var stage = Open(at, "Overlays");
            var map = stage.Find("Map")!.Value;
            return stage.Click(map.X + 5, map.Y + map.Height + (int)(18 * at.Scale));
        }),
        ("overlays-alerts", at => Open(at, "Overlays").ScrollTo("Alerts", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Alerts")),
        ("overlays-inputs", at => Open(at, "Overlays").ScrollTo("Inputs", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Inputs")),
        ("overlays-inputs-large", at => Open(at, "Overlays", app =>
        {
            var inputs = app.Settings.EditOverlay(new InputsOverlay().Spec);
            (inputs.TextSize, inputs.Wide, inputs.High, inputs.Options["compare"]) = (0.8f, 2.4f, 2.1f, "both");
        }).ScrollTo("Inputs", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Inputs")),
        ("overlays-wind", at => Open(at, "Overlays").ScrollTo("Wind", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Wind")),
        ("overlays-games", at => Open(at, "Overlays", app =>
        {
            app.Settings.Meet(Sim.IRacing);
            app.Settings.Meet(Sim.LeMansUltimate);
        }).Click("Places in iRacing")),
        ("overlays-layout", at => Open(at, "Overlays", app => app.Settings.Layouts.Add(new LayoutSettings { Name = "Night race", When = new() { Game = Sim.LeMansUltimate, Sessions = [SessionKind.Race] } })).ScrollTo("Add a layout", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Add a layout")),
        ("overlays-moving", at => Open(at, "Overlays", app =>
        {
            (app.Status, app.Settings.FixedLayout) = (app.Status with { Arranging = true, ArrangedFor = "the layout Night race in iRacing" }, "Night race");
            app.Settings.Layouts.Add(new LayoutSettings { Name = "Night race" });
            app.Settings.Meet(Sim.IRacing);
            app.Settings.Meet(Sim.LeMansUltimate);
        }).Click("Normal layout").Click("Night race")),
        ("look", at => Open(at, "Look")),
        ("look-check", at => Open(at, "Look").Wait().ScrollTo("Not sure?", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("Not sure?")),
        ("race", at => Open(at, "Race")),
        ("before", at => Before(at, ReviewStage.Practice())),
        ("before-known", at => Before(at, ReviewStage.Known())),
        ("before-grid", at => Before(at, ReviewStage.Grid(), app => app.Settings.Race.OwnRules = ReviewStage.Rules())),
        ("before-trouble", at => Before(at, ReviewStage.Practice(), app => app.Extras.Insert(0, new StandInDesk { CheckUp = Trouble }))),
        ("before-nothing", at => Before(at, null, app => app.Status = Calm)),
        ("after", at => After(at, ReviewStage.Race())),
        ("after-more", at => After(at, ReviewStage.Race()).ScrollTo("How it is counted", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("How it is counted").ScrollTo("Every one of them", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("Every one of them")
            .ScrollTo("All of them", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("All of them").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(480 * at.Scale), Wheel: -2400))),
        ("after-won", at => After(at, ReviewStage.Won(), ReviewStage.Race() with { Id = "261223-203015", Track = "Circuit de Spa-Francorchamps", At = DateTimeOffset.Now.AddDays(-1) })),
        ("after-out", at => After(at, ReviewStage.Out())),
        ("after-short", at => After(at, ReviewStage.Race() with { Bills = [], Laps = 2, Smoothness = null, Calls = [] })),
        ("after-first", at => After(at)),
        ("after-asked", at => Asked(Open(at, "After the race")).ScrollTo("And my second stop, was it slow?", (int)(600 * at.Scale), (int)(480 * at.Scale)).Turn(at, 1)),
        ("races-asked", at => Asked(Open(at, "Races"))),
        ("engineer-new", at => Open(at, "Engineer", app => app.Secrets.Clear())),
        ("engineer", at => Open(at, "Engineer", app => app.Settings.Engineer.WarningAccepted = 1)),
        ("engineer-voices", at => Voices(at, new(VoicesStep.Missing, "Portuguese and Spanish", 160))),
        ("engineer-voices-failed", at => Voices(at, new(VoicesStep.Failed, "Portuguese and Spanish", 160, "Windows could not put them in (0x800F081F). Restart the PC and try again."))),
        ("ears-new", at => Ears(at, new(EarsStep.Missing))),
        ("ears-coming", at => Ears(at, new(EarsStep.Fetching, "", 0.37f, 498_226_007))),
        ("ears-waiting", at => Ears(at, new(EarsStep.Waiting, "The server is busy. It goes on by itself in 20 seconds.", 0.37f, 498_226_007))),
        ("ears-stopped", at => Ears(at, new(EarsStep.Stopped, "One of the files was damaged, so they were thrown away. Please get them again."))),
        ("ears-limit", at => Ears(at, new(EarsStep.Missing), app => app.Settings.Limits.MaxMemoryMb = 512)),
        ("ears-full", at => Ears(at, new(EarsStep.Missing), lacks: 512_000_000)),
        ("ears-there", at => Ears(at, new(EarsStep.Ready))),
        ("ears-better", at => Ears(at, new(EarsStep.Missing), hasFormer: true)),
        ("ears-both", at => Ears(at, new(EarsStep.Ready), hasFormer: true)),
        ("talk-button", at => Ears(at, new(EarsStep.Ready), button: "")),
        ("talk-coming", at => Ears(at, new(EarsStep.Fetching, "", 0.37f, 498_226_007), button: "")),
        ("talk-press", at => Ears(at, new(EarsStep.Ready), button: "").Click(TalkCard.Choose)),
        ("talk-taken", at => Answer(Ears(at, new(EarsStep.Ready), app => app.Settings.Buttons.Always.Add(new Mapping { Input = "Joy:wheel-hub:Button 2", Action = new() { Kind = ActionKind.App, Command = "toggle-all-overlays" } }), button: "").Click(TalkCard.Choose), "Joy:wheel-hub:Button 2")),
        ("talk-listens", at => Ears(at, new(EarsStep.Ready), app => (app.Talk, app.Loudness) = (new(TalkPhase.Listening), 0.62f))),
        ("talk-thinks", at => Ears(at, new(EarsStep.Ready), app => app.Talk = new(TalkPhase.Thinking))),
        ("talk-done", at => Ears(at, new(EarsStep.Ready), app => app.Talk = new(TalkPhase.Silent, "How is my fuel?", "I hear you. No game is running: ask me again on the track."))),
        ("talk-silent", at => Ears(at, new(EarsStep.Ready), app => app.Talk = new(TalkPhase.Silent, "", "I can't hear you. Check your microphone.", "The microphone is silent. Check its mute switch and its volume, and Windows Settings > Privacy & security > Microphone."))),
        ("talk-mute", at => Ears(at, new(EarsStep.Ready), app => (app.Talk, app.Mute) = (new(TalkPhase.Silent, "How is my fuel?", "I hear you. No game is running: ask me again on the track."), "Windows has no voice for this language. Add one in Windows Settings > Time & language > Speech > Add voices."))),
        ("talk-none", at => Ears(at, new(EarsStep.Ready), app => app.Microphone = "")),
        ("talk-claude", at => Ears(at, new(EarsStep.Missing), app => (app.Secrets["anthropic"], app.Crew) = ("x", new("Windows voice", "", "Claude", "Claude", "")))),
        ("talk-warning", at => Ears(at, new(EarsStep.Missing), app => app.Settings.Engineer.WarningAccepted = 0)),
        ("ears-other", at => Ears(at, new(EarsStep.Ready), app => (app.Secrets["openai"], app.Crew) = ("x", app.Crew with { Ears = "ChatGPT" }))),
        ("engineer-more", at => Open(at, "Engineer", app => (app.Settings.Engineer.WarningAccepted, app.Settings.Engineer.Voice.Provider, app.Settings.Engineer.QuickBrain.Provider, app.Crew) = (1, "openai", "google", app.Crew with { Missing = "Gemini needs a key before it can think while you drive." }))
            .ScrollTo("Who does what, headphones", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Who does what, headphones").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(400 * at.Scale), Wheel: -1200))),
        ("engineer-cost", at => Open(at, "Engineer", app => app.Settings.Engineer.WarningAccepted = 1).ScrollTo("What it costs", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("What it costs").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(400 * at.Scale), Wheel: -480))),
        ("race-more", at => Open(at, "Race").Click("More").ScrollTo("Exact values", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Exact values")),
        ("look-more", at => Open(at, "Look").Wait().ScrollTo("More", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("More").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(480 * at.Scale), Wheel: -1200))),
        ("races", at => Open(at, "Races")),
        ("races-more", at => Open(at, "Races").ScrollTo("Erase this session", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("Erase this session").Turn(at, 3)),
        ("races-first", at => Open(at, "Races", app => app.Extras.Insert(0, new RaceMemory(Path.Combine(Old.FullName, "none"), RunAtOnce.Instance)))),
        ("setup", at => Open(at, "Setup")),
        ("setup-test", at => Open(at, "Setup").ScrollTo("Start", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Start")),
        ("setup-setups", at => Open(at, "Setup").Click("Setups")),
        ("setup-results", at => Open(at, "Setup").Click("Results")),
        ("setup-words", at => Open(at, "Setup", app =>
        {
            var lab = app.Service<SetupLab>();
            lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Exit);
            lab.LearnWord("nervosa", Feeling.Snappy, FeelingPhase.Everywhere);
        }).Click("Results").Turn(at, 9).ScrollTo("Add a word", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("Add a word").Turn(at, 9)),
        ("setup-laps", at => Open(at, "Setup").Click("Laps")),
        ("setup-laps-none", at => Open(at, "Setup", app => app.Extras.Insert(0, new StandInTelemetry())).Click("Laps")),
        ("car", at => Open(at, "Setup").Click("Car")),
        ("setup-cars", at => Open(at, "Setup").Click("Cars")),
        // ("target", at => Open(at, "Target lap")),  // 261226-174142 CLA
        ("ai", at => Open(at, "AI")),  // 261226-201731 CLA
        ("ai-chapter", at => Open(at, "AI").ScrollTo("4. Slicks or wets", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("4. Slicks or wets")),
        ("target", at => Inputs(at)),
        // ("target-corners", at => Open(at, "Target lap", app => app.Settings.Race.Target.Sound = true).ScrollTo("Where the time is", (int)(600 * at.Scale), (int)(480 * at.Scale)).Turn(at, 3)),  // 261226-174142 CLA
        ("target-corners", at => Inputs(at, app => app.Settings.Race.Target.Sound = true).ScrollTo("Where the time is", (int)(600 * at.Scale), (int)(480 * at.Scale)).Turn(at, 3)),  // 261226-174142 CLA
        // ("target-help", at => Open(at, "Target lap", app => (app.Settings.Race.Target.Sound, app.Settings.EditOverlay(new InputsOverlay().Spec).On) = (true, true)).ScrollTo("The last tick comes too late?", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("The last tick comes too late?")),  // 261226-174142 CLA
        ("target-help", at => Inputs(at, app => (app.Settings.Race.Target.Sound, app.Settings.EditOverlay(new InputsOverlay().Spec).On) = (true, true)).ScrollTo("The last tick comes too late?", (int)(600 * at.Scale), (int)(480 * at.Scale)).Click("The last tick comes too late?")),  // 261226-174142 CLA
        ("target-alone", at => Against(at, laps: 0, TargetPages.Coach)),
        ("target-own", at => Against(at, laps: 5, TargetPages.Own)),
        ("target-names", at =>
        {
            var stage = Against(at, laps: 5, TargetPages.Coach);
            var watch = stage.App.Service<TargetWatch>();
            var worst = watch.Now.Rows.OrderByDescending(row => row.Compared?.Worth).ToList();
            watch.Call(worst[1], "Karussell");
            watch.Call(worst[0], "Where I always go wide");
            return stage.Send(default).ScrollTo("Where the time is", (int)(600 * at.Scale), (int)(480 * at.Scale)).Turn(at, 3);
        }),
        // ("target-none", at => Open(at, "Target lap", app =>  // 261226-174142 CLA
        ("target-none", at => Inputs(at, app =>  // 261226-174142 CLA
        {
            app.Extras.Insert(0, new StandInLaps { Problem = "Your folder MON (Monza) holds a lap file, but it is from Road America. It belongs in ROA." });
            app.Extras.Insert(0, TargetPages.Watch(laps: 0, target: false));
        })),
        // ("target-first", at => Open(at, "Target lap", app =>  // 261226-174142 CLA
        ("target-first", at => Inputs(at, app =>  // 261226-174142 CLA
        {
            app.Settings.Race.Target.Sound = true;
            app.Extras.InsertRange(0, [new StandInLaps(), new TargetWatch()]);
        })),
        ("car-settings", at => Open(at, "Setup").Click("Car").Turn(at, 5).Click("All ").Click("Rear wing").Turn(at, 2)),
        ("buttons-first", at => Open(at, "Buttons", app => app.Settings.Buttons = new())),
        ("buttons", at => Open(at, "Buttons", app => Wheel(app).Now = Wheel(app).Now with { Last = Second, Lit = new HashSet<InputId> { Second } })),
        ("buttons-more", at => Open(at, "Buttons").Turn(at, 30)),
        ("buttons-new", at => Open(at, "Buttons", app => app.Settings.Buttons = new()).Click("Press a key in the game")),
        ("buttons-keys", at => Answer(Open(at, "Buttons", app => app.Settings.Buttons = new()).Click("Press a key in the game"), "Joy:wheel-hub:Button 2").Click("Take a free one").Click("Ctrl")),
        ("buttons-jobs", at => Answer(Open(at, "Buttons", app => app.Settings.Buttons = new()).Click("Talk to the engineer"), "Joy:wheel-hub:Button 7")),
        ("buttons-when", at => Open(at, "Buttons").Click("Button 5").Turn(at, 30)),
        ("buttons-layer", at => Open(at, "Buttons").Click("Button 14").Turn(at, 30)),
        ("buttons-profile", at => Open(at, "Buttons", app =>
        {
            app.Settings.Buttons = WholeApp.ButtonsWithProfiles();
            Wheel(app).Now = Wheel(app).Now with { Profile = "Endurance", Situation = new Situation(Sim.LeMansUltimate, SessionKind.Race, "ferrari-499p", "HYPERCAR", "Ferrari 499P") };
        }).Click("Settings of this profile")),
        ("buttons-trouble", at => Open(at, "Buttons", app => Wheel(app).Now = Wheel(app).Now with { Controllers = [], Missing = ["wheel-hub"], Problems = [ButtonWords.KeysDoNotArrive("Le Mans Ultimate", protectedByWindows: false)] })),
        ("chat", at => Open(at, "Chat")),
        ("chat-half", at => Chat(at, WholeApp.ChatHalfDone())),
        ("chat-half-more", at => Chat(at, WholeApp.ChatHalfDone()).Turn(at, 9)),
        ("chat-used", at => Chat(at, WholeApp.ChatInUse())),
        ("chat-used-more", at => Chat(at, WholeApp.ChatInUse()).Turn(at, 8)),
        ("stream", at => Open(at, "Stream and phone")),
        ("stream-clip", at => Open(at, "Stream and phone", app =>
        {
            app.Extras.Insert(0, new StandInClips { Now = new(ClipPhase.Filming, "", @"C:\Users\Max\Videos\wesimracers\2026-12-26 20-14-03 Road America.mp4") });
            app.Settings.Clip.On = true;
            TalkButton.Set(app.Settings.Buttons, "Key:F13", job: CommandKind.SaveClip);
        })),
        ("stream-clip-new", at => Open(at, "Stream and phone", app =>
        {
            app.Extras.Insert(0, new StandInClips { Now = new(ClipPhase.Stopped, "This graphics card has no encoder for films, or its driver does not offer it to Windows.") });
            app.Settings.Clip.On = true;
        })),
        ("stream-on", at => Open(at, "Stream and phone", app => (app.Settings.Stream.GarageCover, app.Settings.Stream.Page.On, app.Settings.Stream.Phone.On, app.Settings.Stream.Door) = (true, true, true, true))),
        ("stream-more", at => Open(at, "Stream and phone", app => (app.Settings.Stream.Phone.On, app.Settings.Stream.Door) = (true, true)).Turn(at, 7)),
        ("quiet-more", at => Open(at, "Quiet").Click("Other games")),
        ("quiet", at => Open(at, "Quiet", app => app.Interruptions =
        [
            new(DateTimeOffset.Now, "Discord", @"C:\Programs\Discord.exe", InterruptionResult.MovedAway, 3), new(DateTimeOffset.Now, "Windows", "", InterruptionResult.SecurityQuestion, 1),
        ])),
        ("general", at => Open(at, "General", app =>
        {
            (app.OtherUsers, app.Found, app.ReadSoFar) = ([new("1", "Maria"), new("2", "Tom")], (231, "iRacing"), new LearningState(214, 9, 31, 48, 12, false).Text);
            app.Settings.Recording.OldTelemetry = true;
        })),
        ("general-debug", at => Debugging(at, "General")),
        ("general-debug-ask", at => Debugging(at, "General").Click("Keep everything for finding a fault")),
        ("general-debug-search", at => Debugging(at, "Home").Click("Find a setting").Type("microphone")),
        ("general-debug-full", at => Debugging(at, "General", "Less than 1 GB is free on this drive, so nothing more is saved.")),
        ("home-debug", at => Debugging(at, "Home")),
        ("home-debug-full", at => Debugging(at, "Home", "Less than 1 GB is free on this drive, so nothing more is saved.")),
        ("workshop", at => Open(at, WorkshopPage.Name, app => app.Extras.Insert(0, Changed()))),
        ("workshop-code", at => Open(at, WorkshopPage.Name, app =>
        {
            app.Settings.Engineer.WorkshopWorker = WorkshopWorker.ClaudeCode;
            app.Extras.Insert(0, new StandInWorkshop { Worker = "Claude Code", Found = new("2.1.358"), Said = "Your 2 changes are in 1.4.0 now." });
        })),
        ("workshop-rests", at => Open(at, WorkshopPage.Name, app => app.Extras.Insert(0, new StandInWorkshop { Wish = "Three rows", State = new(WorkshopStep.Rests, "What you can use of Claude Code is used up until 15:45. Choose Go on when there is more.", CanUseKey: true) }))),
        ("workshop-allow", at => Open(at, WorkshopPage.Name, app => app.Extras.Insert(0, new StandInWorkshop { Wish = "Start my music when I get into the car", State = new(WorkshopStep.Ready, "Your music starts when you get into the car. It is written and has not run yet.", Cost: "$0.84", Powers: "starts other programs") }))),
        ("workshop-other", at => Open(at, WorkshopPage.Name, app => app.Extras.Insert(0, new StandInWorkshop { Wish = "Three rows", State = new(WorkshopStep.Waits, "The source is open. When the work in it is done, choose Build it. You can close this app meanwhile.") }))),
        ("workshop-closed", at => Open(at, WorkshopPage.Name, app => app.Extras.Insert(0, new StandInWorkshop { Unfinished = "Three rows", Said = "The app was closed while your order was at work. Nothing of it is in the program: \"Show two decimals in the column INT of Relative\"" }))),
        ("home-check", at => Help(at, desk => desk.CheckUp = Trouble).Open("Home")),
        ("help", at => Open(at, UpdatesPage.Name)),
        ("help-update", at => Help(at, desk => (desk.Update, desk.CheckUp, desk.Previous) = (Found, Trouble, "1.3.3")).ScrollTo("If this version gives you trouble", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("If this version gives you trouble")),
        ("help-fetching", at => Help(at, desk => (desk.Update, desk.Home) = (Found with { Step = UpdateStep.Fetching, Text = "Fetching 1.4.0.", Share = 0.42f }, ProgramHome.Loose))),
        ("help-report", at => Help(at, desk => (desk.Crashed, desk.Home, desk.Report) = (true, ProgramHome.Portable, Report)).ScrollTo("Read the report", (int)(600 * at.Scale), (int)(400 * at.Scale)).Click("Read the report").Send(new UiEvent(UiEventKind.Wheel, (int)(600 * at.Scale), (int)(400 * at.Scale), Wheel: -1200))),
        ("welcome", at => Help(at, desk => desk.AsksWhereToLive = true)),
        ("welcome-newer", at => Help(at, desk => (desk.AsksWhereToLive, desk.InstalledVersion) = (true, "1.3.2"))),
        ("first-people", at => First(at)),
        ("first-people-shared", at => First(at).Click("Shared")),
        ("first-invited", at => First(at, by: [new("1", "Maria")])),
        ("first-import", at => First(at).Click("Next")),
        ("first-imported", at => First(at).Click("Next").Click("Bring them along")),
        ("first-telemetry", at => First(at).Click("Next").Click("No, start fresh")),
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
    /// <param name="by">Those who share already and let him in.</param>
    private static Stage First((int Width, int Height, float Scale) at, bool old = true, params WindowsUser[] by)
    {
        File.WriteAllText(Path.Combine(Old.FullName, "overlay.json"), """{"ui":{"font_size":12},"windows":{"relative":{"x":900,"y":700,"width":365,"height":166,"enabled":true},"rpm":{"x":700,"y":40,"width":570,"height":10},"fuel":{"x":9000,"y":40}},"fuel_settings":{"reserve_liters":1},"heart_settings":{"widget_url":"x"},"race_protection":{"enabled":true}}""");
        File.WriteAllText(Path.Combine(Old.FullName, "blacklist.json"), """{"ids":[11,12,13]}""");
        File.WriteAllText(Path.Combine(Old.FullName, "config.json"), "{}");
        return Open(at, "Home", app =>
        {
            app.Settings.General.FirstRunDone = false;
            app.Secrets.Clear();
            app.SharedBy = by;
            if (old) (app.OtherUsers, app.Folders, app.Found) = ([new("1", "Maria"), new("2", "Tom")], [Old.FullName], (214, "iRacing and Le Mans Ultimate"));
        });
    }

    private static Func<(int Width, int Height, float Scale), Stage> Real(string page, string memory, string next, int down) => at =>
    {
        var grid = next.Length > 0 && page == "Before the race" ? Grid(memory, next) : null;
        var stage = Open(at, page, app => app.Extras.InsertRange(0, [new RaceMemory(memory, RunAtOnce.Instance), new StandInPreparation(grid)])).Wait();
        for (var turns = 0; turns < down / 100; turns++) stage.Send(new UiEvent(UiEventKind.Wheel, at.Width / 2, at.Height / 2, Wheel: -120));
        return stage;
    };

    private static Preparation Grid(string memory, string recording)
    {
        var race = new RaceState(new KnowledgeStore(Path.Combine(memory, "knowledge"), RunAtOnce.Instance));
        foreach (var (frame, info) in new OldRecording(recording).Read())
        {
            race.Update(frame, info);
            if (race.Session.IsRace && race.Session.Phase >= SessionPhase.Racing) break;
        }
        return Preparation.Of(race, Remembered.Of(race));
    }

    private static Stage Voices((int Width, int Height, float Scale) at, VoicesState state) => Open(at, "Engineer", app =>
    {
        app.Settings.Engineer.WarningAccepted = 1;
        app.Extras.Insert(0, new StandInVoices { State = state });
    }).ScrollTo("How he talks", (int)(600 * at.Scale), (int)(480 * at.Scale));

    private static Stage Before((int Width, int Height, float Scale) at, Preparation? now, Action<StandInApp>? prepare = null) => Open(at, "Before the race", app =>
    {
        app.Extras.Insert(0, new StandInPreparation(now));
        prepare?.Invoke(app);
    });

    private static Stage After((int Width, int Height, float Scale) at, params SessionRecord[] races) => Open(at, "After the race", app =>
    {
        var memory = new RaceMemory(Directory.CreateDirectory(Path.Combine(Old.FullName, Guid.NewGuid().ToString("N"))).FullName, RunAtOnce.Instance);
        // As after a real race: with its recording. Two with the same one would be the same race.
        Directory.CreateDirectory(memory.Recordings);
        foreach (var race in races)
        {
            File.WriteAllBytes(Path.Combine(memory.Recordings, race.Id + ".wsr"), [1]);
            memory.History.Add(race with { Recordings = [race.Id + ".wsr"] });
        }
        app.Extras.Insert(0, memory);
    });

    /// <summary>The page of Inputs, with the lap that it draws.</summary>
    private static Stage Inputs((int Width, int Height, float Scale) at, Action<StandInApp>? prepare = null) =>
        Open(at, "Overlays", prepare).ScrollTo("Inputs", (int)(300 * at.Scale), (int)(400 * at.Scale)).Click("Inputs").Turn(at, 2).ScrollTo("The lap", (int)(600 * at.Scale), (int)(480 * at.Scale));

    /// <param name="laps">Of the invented driver, 0 = the target alone.</param>
    // private static Stage Against((int Width, int Height, float Scale) at, int laps, TargetChoice target) => Open(at, "Target lap", app =>  // 261226-174142 CLA
    private static Stage Against((int Width, int Height, float Scale) at, int laps, TargetChoice target) => Inputs(at, app =>  // 261226-174142 CLA
    {
        var watch = TargetPages.Watch(laps, target.Bought);
        app.Extras.InsertRange(0, [TargetPages.Found(watch, target), watch]);
    });

    /// <summary>The engineer has written about the race, has answered one question and thinks about the next.</summary>
    private static Stage Asked(Stage stage)
    {
        stage.App.Missing = "";
        stage.App.Answers.Add(new("Where did I lose the most against car 10?", "Pace cost you 78 seconds against him, most of it in turn 10. In the pit lane you won 12 back."));
        stage.App.Answers.Add(new("And my second stop, was it slow?", ""));
        return stage.Send(default);
    }

    /// <summary>The free ears of a driver who has no key.</summary>
    private static Stage Ears((int Width, int Height, float Scale) at, EarsState state, Action<StandInApp>? prepare = null, long lacks = 0, string button = "Joy:wheel-hub:Button 8", bool hasFormer = false) => Open(at, "Engineer", app =>
    {
        app.Settings.Engineer.WarningAccepted = 1;
        app.Secrets.Clear();
        app.Crew = new("Windows voice", state.Step == EarsStep.Ready || hasFormer ? "This PC" : "", "", "", "");
        app.Extras.Insert(0, new StandInEars { State = state, Lacks = lacks, HasFormer = hasFormer });
        app.Settings.Buttons = new();
        if (button.Length > 0) TalkButton.Set(app.Settings.Buttons, button);
        prepare?.Invoke(app);
    });

    private static Stage Open((int Width, int Height, float Scale) at, string page, Action<StandInApp>? prepare = null)
    {
        var app = new StandInApp
        {
            Overlays = [.. AllOverlays.Create(), .. PretendOverlays.Missing()],
            Screens = [at.Scale > 1.2f ? new(1, "main", new Box(0, 0, 3840, 2160), new Box(0, 0, 3840, 2100), true, at.Scale, 0.182f) : new(1, "main", new Box(0, 0, 2560, 1440), new Box(0, 0, 2560, 1400), true, 1, 0.233f)],
            Status = Racing, Spent = (0.12m, 1.4m), Crew = new("Windows voice", "ChatGPT", "", "Claude", "") { Brain = new("anthropic", "Sonnet 5.6", 2.1f, 0.8f) },
            Microphones = [("m1", "Headset microphone (USB Audio)")], Speakers = [("s1", "Headphones (USB Audio)"), ("s2", "Monitor speakers")],
            Secrets = { ["openai"] = "x", ["anthropic"] = "x" },
        };
        for (var i = 0; i < app.Overlays.Count; i++) Placement.PlaceNew(app.Overlays[i].Spec.Id, app.Settings.EditOverlay(app.Overlays[i].Spec), app.Screens[0].Area, i);
        app.Settings.General.FirstRunDone = true;
        app.Settings.Race.RedlineByCar["porsche992rgt3"] = 9100;
        app.Settings.Engineer.SilentKinds = ["GapBehind"];
        WholeApp.Furnish(app, Directory.CreateDirectory(Path.Combine(Old.FullName, Guid.NewGuid().ToString("N"))).FullName);
        prepare?.Invoke(app);
        app.Save();
        // What is read from the disk stands there with the next drawing.
        return new Stage(app, WholeApp.Pages(), at.Width, at.Height, at.Scale).Open(page).Send(default);
    }

    /// <summary>In place of the evening that every page knows: a driver who has just begun.</summary>
    private static ShopStage Shopping(StandInApp app)
    {
        var stage = new ShopStage(Directory.CreateDirectory(Path.Combine(Old.FullName, Guid.NewGuid().ToString("N"))).FullName);
        app.Extras.Insert(0, stage.Desk);
        app.Settings.Shops = new ShopSettings();
        return stage;
    }

    /// <summary>An add-on that waits for its login, and one in the middle of its work.</summary>
    private static Stage Running((int Width, int Height, float Scale) at)
    {
        ShopStage? shops = null;
        var stage = Open(at, "Setup", app =>
        {
            shops = Shopping(app);
            shops.Program = async (_, _, line, stop) =>
            {
                foreach (var step in (string[])["Signed in.", "Ferrari 296 GT3 at Road America: 3 files", "BMW M4 GT3 EVO at Road America: 2 files, waiting two seconds"]) line(step);
                await Task.Delay(Timeout.Infinite, stop);
                return new AddOnEnd(0);
            };
            shops.Install("night-shift", """{ "interface": 1, "name": "Night Shift Setups", "address": "https://night-shift.example.com", "start": "fetch.ps1" }""").Install("pit-lane").Install("broken", """{ "interface": 1, "address": "https://example.com", "start": "fetch.bat" }""");
            foreach (var one in shops.View.AddOns) shops.Desk.Allow(one.AddOn.Id, one.AddOn.Print);
            shops.Pass(5).Desk.Fetch("night-shift");
            shops.Pass(1);
        }).Click("Shops");
        shops!.Set();
        return stage.Turn(at, 40);
    }

    /// <summary>Turns the mouse wheel over the page.</summary>
    private static Stage Turn(this Stage stage, (int Width, int Height, float Scale) at, int notches) =>
        stage.Move((int)((at.Width - 240) * at.Scale), (int)((at.Height - 60) * at.Scale)).Send(new UiEvent(UiEventKind.Wheel, (int)((at.Width - 240) * at.Scale), (int)((at.Height - 60) * at.Scale), Wheel: -120 * notches));

    private static StandInWheel Wheel(StandInApp app) => app.Extras.OfType<StandInWheel>().First();

    private static Stage Answer(Stage stage, string button)
    {
        Wheel(stage.App).Answer(button);
        return stage.Send(default);
    }

    private static Stage Chat((int Width, int Height, float Scale) at, ChatView view) => Open(at, "Chat", app =>
    {
        WholeApp.SwitchChatOn(app.Settings);
        app.Extras.Insert(0, new StandInChat(view));
    });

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
        yield return new Table(new() { Id = "tyres", Title = "Tyres", Purpose = "Temperature and tread of every tyre.", Rate = 1, InGarageByDefault = true, Columns = [new("left", "FL", "Left side", 9), new("right", "FR", "Right side", 9)] }, ["82 88 91|87 85 80", "90 93 96|95 91 88"], -1);
        yield return new Table(new() { Id = "map", Title = "Track map", Purpose = "Where is everybody?", Rate = 5, FreeSize = (220, 160) }, ["map"], -1);
        yield return new Table(new() { Id = "strategy", Title = "Strategy", Purpose = "When to stop, and where you will come back.", Rate = 1, Columns = [new("plan", "PLAN", "Plan", 4), new("lap", "STOP", "Lap of the stop", 5), new("place", "BACK", "Place after the stop", 6)] }, ["A|L31|P9", "B|L27|P11"], 0);
        yield return new Table(new() { Id = "engineer", Title = "Engineer", Purpose = "What the engineer said last, and what it proposes.", Rate = 2, FreeSize = (320, 60) }, ["Fuel is fine to lap 31."], -1);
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
