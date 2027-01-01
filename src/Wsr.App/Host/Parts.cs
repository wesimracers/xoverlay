using Wsr.App.Clips;
using Wsr.App.Games;
using Wsr.App.Guard;
using Wsr.App.Net;
using Wsr.App.Sound;
using Wsr.App.Windows;
using Wsr.App.Workshop;
using Wsr.Core.Backup;
using Wsr.Core.Buttons;
using Wsr.Core.Chat;
using Wsr.Core.Clips;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games;
using Wsr.Core.Guard;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Manuals;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Review;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Setup;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Workshop;

namespace Wsr.App.Host;

/// <summary>
/// The one place that lists everything the app consists of. A new game, overlay, page or service is added here. Making the
/// parts starts nothing: no thread besides the worker, no connection, no device.
/// </summary>
internal sealed class Parts : IDisposable
{
    private readonly WinHttpWeb _web = new();

    /// <param name="folder">Settings, recordings and everything learned: of this Windows user or shared.</param>
    /// <param name="ownFolder">Logins and what the app remembers about this Windows user: always his alone.</param>
    /// <param name="demo">Play an invented race instead of looking for a game.</param>
    /// <param name="replay">Play this recording instead, in real time.</param>
    /// <param name="sound">Speakers and microphones.</param>
    public Parts(AppHost app, string folder, string ownFolder, bool demo, string? replay, ISoundSystem sound)
    {
        // What others need: logins, internet, sound, the background thread.
        var ownSecrets = new SecretStore(ownFolder);
        var secrets = DataHome.Logins(ownSecrets);
        var voice = new LocalVoice(() => new WinRtVoices(), () => new SapiVoices());
        app.Offer<ISecretStore>(secrets);
        app.Offer<IWeb>(_web);
        Worker = new Worker();

        // Memory and games. What is played teaches nothing about the driver: it gets a memory of its own.
        var played = replay is null ? null : new ReplayReader(replay) { RealTime = true };
        var isReal = !demo && played is null;
        var memoryFolder = isReal ? folder : Path.Combine(folder, "demo");
        var memory = new RaceMemory(memoryFolder, Worker) { Knowledge = { IsShared = Program.StaysInItsFolder || app.Folders.Data != app.Folders.Own } };
        EngineerService? engineer = null;
        Debug = new DebugBook(Path.Combine(ownFolder, "debug"), Worker)
        {
            Recording = () => memory.Recorder.Status.File is { Length: > 0 } file ? Path.Combine(memory.Recordings, file) : "", Link = DebugService.Link,
            Version = $"{Program.Version}+{Program.Commit}", Engineer = () => engineer?.InWords ?? "",
        };
        var cars = new CarLibrary(Path.Combine(folder, "my-cars.json"));
        // What hears on this PC. What it asks others it asks only when all of them are there.
        UpdateService? updates = null;
        Ears = new EarsService(new EarsSurroundings
        {
            GameRuns = () => updates!.GameRuns, HasSession = () => Loop!.Status.Connected, InUse = () => engineer!.ListensHere, Book = Debug,
        }, _web, ownFolder);
        var iRacing = new IRacingReader(new SharedMemory(IRacingReader.MemoryName, IRacingReader.EventName), cars, Worker, AppIni.UsualPlace);
        var lmu = new LmuGame(memory.Knowledge, Worker, _web, cars);
        IReadOnlyList<IGameReader> readers = played is not null ? [played] : demo ? [new DemoReader(DemoScript.Busy)] : [iRacing, .. lmu.Readers];
        Overlays = new OverlayHost(AllOverlays.Create());
        Loop = new RaceLoop(readers, memory.Recorder.Listen(played?.Knowledge ?? memory.Knowledge), Worker, Overlays, isReal ? memory.Comeback : null, new ReplayRace(memory.Recorder, Worker, known: memory.Knowledge));

        // The minutes before and after a race.
        var preparation = new PreparationWatch();
        Loop.Watch(preparation.Follow);
        app.Offer<IPreparation>(preparation);
        _ = new Smoothness(memory, Loop, Overlays, Worker, () => Ears.Local.Cost.Processor, readers.SelectMany(reader => reader.ProcessNames));

        // Everything that can be switched on and off on its own. Recording comes first: it notes a marked moment and passes the command on.
        var recording = new RecordingService(memory, Loop, Overlays);
        var buttons = new ButtonService(app, app.Post, readers.SelectMany(reader => reader.ProcessNames.Select(name => (name, reader.Sim))));
        Loop.Watch(buttons.Follow);
        var places = new UserFolders(Program.IsTest ? ownFolder : "");
        SetupLab? lab = null;
        var shops = SetupService.Shops(places, ownFolder, () => lmu.UserData, Worker, secrets, () => lab?.Tracks ?? []);
        shops.Told += (title, text) => app.Post(() => app.Tell(title, text, "Setup"));
        if (isReal) Loop.Watch(shops.Follow);
        lab = new SetupLab(memory.Knowledge, cars, Worker) { ShopOf = shops.ShopOf };
        Loop.Watch(lab.Follow);
        memory.NameOfSetup = sheet => lab.Shelf.ForAi(sheet).Label;
        CarsWithSetups = () => shops.CarsWithSetups;
        Manuals = new ManualShelf(Path.Combine(folder, "manuals"), cars, _web, () => !Loop.Status.Driving, PdfProcess.ReadAsync);
        var pit = new IRacingPitCommands(Loop);
        var logins = new EngineerLogins(secrets, new ChatGptSignIn(_web, secrets, link => app.Post(() => WindowsDesktop.OpenLink(link))));
        var oldApps = new OldApps(file => InputForgeImport.Read(file) is var found ? (found.Settings, found.Notes) : default, marks => memory.Marks.Add(marks));
        ChatService? chat = null;
        WorkshopDesk? workshop = null;
        var notes = new DriverBook(Path.Combine(ownFolder, DriverBook.FileName));
        app.Offer(notes);
        var handbook = new AiBook(Path.Combine(ownFolder, AiBook.Folder));
        handbook.Prepare();
        app.Offer(handbook);
        var hands = new AppHands(app, app.Post, () => workshop!, notes);
        engineer = new EngineerService(new EngineerSurroundings
        {
            // Hands = hands, Notes = notes,  // 261226-201731 CLA
            Hands = hands, Notes = notes, Handbook = handbook,  // 261226-201731 CLA
            Dictates = () => chat?.Dictates == true, Book = Debug, Shown = () => app.Post(() => MainWindow.Current?.Refresh()), Tell = text => app.Post(() => app.Tell("Your engineer", text, "Engineer")),
            Race = Loop, Screen = Overlays.Context, Pits = pit, Lab = lab, Cars = cars, Manual = car => Manuals.TextFor(car.Path, car.Name), Races = memory, Drives = () => Loop.Status.Driving, Worker = Worker, Folder = ownFolder, Send = app.Do, Change = change => app.Post(() =>
            {
                change(app.Settings);
                app.Save();
            }),
        }, sound, voice, Ears.Local, _web, logins, folder);
        memory.Calls = () => engineer.Calls;
        // The shelf comes first: whoever follows the frame after it sees the lap that it has chosen.
        var laps = new TargetShelf(memory.Knowledge, cars, Worker, IRacingFolder.Place)
        {
            Choose = id => app.Post(() =>
            {
                app.Settings.Race.Target.Lap = id;
                app.Save();
            }),
        };
        Loop.Watch(laps.Follow);
        var view = new TargetWatch(work => Loop.Post(() => work(Overlays.Context.Race)));
        var target = new TargetService(app, Loop, Overlays.Context, engineer.Speaker, laps, () => engineer.SaysUrgent, app.Post)
        {
            Choosing = race =>
            {
                race.TakeResults();
                laps.Follow(race);
                view.Follow(race);
            },
        };
        Loop.Watch(target.Follow);
        var alarm = new AlarmService(app, new Speaker(sound));
        Loop.Watch(alarm.Follow);
        Loop.Watch(view.Follow);
        chat = new ChatService(app, Loop, Overlays, _web, secrets, folder, new ChatSound(engineer.Microphone, engineer.EarsFor, voice, new Speaker(sound), () => engineer.IsBusy) { Book = Debug }, () => oldApps.Widget);
        var pages = new WebService(Loop, Overlays, secrets);
        var telemetry = new IRacingTelemetry(iRacing, Worker, app.Post, ownFolder);
        var quiet = new QuietRace(app.Post, ownFolder);
        var doctor = new DoctorService(app, Loop, Worker, memory.Knowledge) { Found = found => Overlays.Context.CheckUp = found };
        doctor.Add(() => [Checks.Logins(ownSecrets.Problem), Checks.Logins(secrets.Problem)]);
        updates = new UpdateService(app, Loop, doctor, _web);
        var workplace = Path.Combine(ownFolder, BuildTools.Place);
        var tools = new BuildTools(_web, workplace, Program.Commit, Program.Version.ToString(3), () => updates.GameRuns, () => Loop.Status.Driving, Path.Combine(app.Folders.Data, "settings.json"));
        var code = new ClaudeCode(() => updates.GameRuns, tools.Distrust, () => app.Post(static () => MainWindow.Current?.Refresh()));
        workshop = new WorkshopDesk(new WorkshopSurroundings
        {
            WantsCode = () => app.Settings.Engineer.WorkshopWorker == WorkshopWorker.ClaudeCode, Code = () => code.Usable, Found = () => code.Found, Version = Program.Version.ToString(3),
            Hands = hands,
            Brain = () => engineer.Thinker, Spent = () => engineer.SpentUsd, MaySpend = () => engineer.MaySpend, Limit = () => app.Settings.Engineer.WorkshopLimit, Drives = () => Loop.Status.Driving,
            Take = updates.TakeOwn, Post = app.Post, Changed = static () => MainWindow.Current?.Refresh(), Report = wish => WorkshopReport(app, updates, wish),
        }, tools, workplace, Program.Commit, Math.Max(0, Program.Version.Revision), TimeProvider.System);
        var (test, home) = (Program.IsTest ? ownFolder : "", app.Folders);
        var backupPlaces = new BackupPlaces(places, home, test);
        var scripts = new ScriptDesk(ownFolder, new ScriptProgram(), new FolderLinks(backupPlaces, Native.Junction.Make), TimeProvider.System, () => app.Post(static () => MainWindow.Current?.Refresh()));
        var backup = new BackupDesk(new BackupSurroundings
        {
            Own = ownFolder, Places = backupPlaces, Scripts = () => scripts.Neighbours, Replaced = files =>
            {
                scripts.Distrust(files);
                app.Post(() =>
                {
                    if (ButtonCheck.AskAgain(app.Settings.Buttons, files)) app.Save();
                });
            }, Secrets = secrets, Credentials = ownSecrets, Settings = app.WholeSettings, GameRuns = () => updates.GameRuns, Running = static names => [.. Native.Programs.Running(names)], Web = _web,
            OpenLink = link => app.Post(() => WindowsDesktop.OpenLink(link)), GoogleClient = Program.GoogleClient, Clouds = backupPlaces.Clouds, Pc = $"{Environment.MachineName} ({Environment.UserName})", Version = Program.Version.ToString(3), Changed = () => app.Post(static () => MainWindow.Current?.Refresh()),
        });
        Backup = new BackupService(backup, () => updates.GameRuns, (title, words) => app.Tell(title, words, BackupPage.Name), BackupPlaces.Vanishes);
        var desktop = new Desktop();
        Clip = new ClipService(new ClipSurroundings
        {
            HasSession = () => Loop.Status.Connected, Where = () => Loop.Status.Track, Videos = places.Videos, Post = app.Post, Tell = text => Loop.Post(() => Overlays.Context.Notice = new Notice(text, Overlays.Context.Race.Now)),
            Screen = id => (desktop.Screens.FirstOrDefault(screen => screen.Id == id) ?? desktop.Screens[0]) is var chosen ? (Screens.SocketOf(chosen), (int)chosen.Area.Width, (int)chosen.Area.Height) : default,
            Open = static place =>
            {
                if (Directory.Exists(place)) WindowsDesktop.OpenLink(place);
                else WindowsDesktop.OpenFile(place);
            },
            Changed = static () => MainWindow.Current?.Refresh(),
        });
        var stream = new StreamDesk(new StreamSurroundings
        {
            Settings = () => app.Settings.Stream, Own = ownFolder, FindObs = StreamService.FindObs, ObsRuns = static () => Native.Programs.Runs(["obs64"]), StartObs = StreamService.StartObs, ReadSetup = StreamService.ReadSetup, Web = _web, Secrets = secrets,
            Pictures = pages.MeasureAsync,
            First = () => scripts.NamesFor(ScriptWhen.StreamStarts), StartFirst = () => scripts.Happened(ScriptWhen.StreamStarts), Cover = () => app.Post(() =>
            {
                if (app.Settings.Stream.GarageCover) return;
                app.Settings.Stream.GarageCover = true;
                app.Save();
            }), Tell = text => Loop.Post(() => Overlays.Context.Notice = new Notice(text, Overlays.Context.Race.Now)), Changed = () => app.Post(static () => MainWindow.Current?.Refresh()),
        });
        var incidents = new IncidentWatch(() => app.Settings.Clip is { On: true, Incidents: true }, () => app.Do(new AppCommand(CommandKind.SaveClip, "incident")));
        Loop.Watch(incidents.Follow);
        var slow = new SlowWorker();
        var oldLaps = new IbtFiles(IbtFiles.UsualPlace, cars, slow);
        // var oldFiles = new AllTelemetryFiles((".ibt", new IbtFiles(IbtFiles.UsualPlace, cars, slow)), (".duckdb", lmu.RecordingsBy(slow)));  // 261226-201731 CLA
        var oldFiles = new AllTelemetryFiles((".ibt", oldLaps), (".duckdb", lmu.RecordingsBy(slow)));  // 261226-201731 CLA
        // Whoever shares his data with others in the house still has old files of his own.
        var oldDrives = new Learning(isReal ? app.Folders.Own : memoryFolder, memory.Knowledge, oldFiles, cars, slow) { Driven = (sim, run, test) => lab.Learn(sim, run.Car.Path, run.Track.Key, test, run.Setup) };
        var learning = new LearningService(oldDrives, slow, [.. readers.SelectMany(reader => reader.ProcessNames)],
            // () => isReal ? [("iRacing", IbtFiles.UsualPlace, "*.ibt"), ("Le Mans Ultimate", lmu.UserData is { Length: > 0 } root ? Path.Combine(root, "Telemetry") : "", "*.duckdb")] : []);  // 261226-201731 CLA
            () => isReal ? [("iRacing", IbtFiles.UsualPlace, "*.ibt"), ("Le Mans Ultimate", lmu.UserData is { Length: > 0 } root ? Path.Combine(root, "Telemetry") : "", "*.duckdb")] : [],  // 261226-201731 CLA
            new OtherReading(() => isReal && !lab.FromTheGame.FilesAreRead, async stop =>
            {
                // The setups that iRacing itself offers, as they were in the cars he has driven.
                foreach (var (info, at) in await oldLaps.GameSetupsAsync(stop).ConfigureAwait(false)) lab.FromTheGame.Keep(info, at);
                lab.FromTheGame.HaveReadFiles();
            }));
        var files = new FolderService(Program.UsualFolder, app.Folders, () => ((IClipDesk)Clip).Folder, () => updates.GameRuns, () => app.Post(static () => MainWindow.Current?.Refresh()));
        // Services = [new DebugService(Debug, Loop, Overlays), recording, buttons, engineer, Ears, target, chat, pages, telemetry, lmu, new SetupService(lab, shops, places.Downloads, () => Loop.Status, () => updates.GameRuns), .. isReal ? [learning] : Array.Empty<IAppService>(), quiet, doctor, new WorkshopService(workshop, tools, code, () => Loop.Status.Driving, (title, words, page) =>  // 261231-193552 CLA
        Services = [new DebugService(Debug, Loop, Overlays), recording, buttons, engineer, Ears, target, alarm, chat, pages, telemetry, lmu, new SetupService(lab, shops, places.Downloads, () => Loop.Status, () => updates.GameRuns), .. isReal ? [learning] : Array.Empty<IAppService>(), quiet, doctor, new WorkshopService(workshop, tools, code, () => Loop.Status.Driving, (title, words, page) =>  // 261231-193552 CLA
        {
            if (MainWindow.IsInFront) return;
            app.Tell(title, words, page);
            engineer.Read(words);
        // }), updates];  // 261226-110601 CLA
        // removed  261226-110601 CLA
        }), Backup, new ScriptService(scripts, () => updates.GameRuns), Clip, new StreamService(stream), files, updates];

        // What the settings pages ask for.
        app.Offer(cars);
        app.Offer<ICarLibrary>(cars);
        app.Offer(Manuals);
        app.Offer(lab);
        app.Offer<ITargetLaps>(laps);
        app.Offer<ICueDesk>(target);
        app.Offer(view);
        app.Offer(shops);
        app.Offer<IPitCommands>(pit);
        app.Offer<ITelemetryFiles>(new AllTelemetryFiles((".ibt", new IbtFiles(IbtFiles.UsualPlace, cars, Worker)), (".duckdb", lmu.Recordings)));
        app.Offer<IPastRaces>(memory);
        app.Offer<IDebugDesk>(Debug);
        // app.Offer<IDesktop>(new Desktop());  // 261226-110601 CLA
        app.Offer<IDesktop>(desktop);  // 261226-110601 CLA
        app.Offer<IButtonDesk>(buttons);
        app.Offer<IStreamPages>(pages);
        app.Offer<IQuietList>(quiet);
        app.Offer<IEngineerDesk>(engineer);
        app.Offer<IRaceQuestions>(engineer);
        app.Offer<IEarsDesk>(Ears);
        app.Offer<IVoiceDesk>(new VoiceDesk(() => voice.Voices, voice.LookAgain, new WindowsVoicePackages(), () => updates.GameRuns, app.Post, static () => MainWindow.Current?.Refresh(), TimeProvider.System));
        app.Offer<IPlanSignIn>(logins);
        app.Offer<IDataHome>(new DataHome(app, secrets));
        app.Offer<IHelpDesk>(updates);
        app.Offer<IWorkshopDesk>(workshop);
        app.Offer<IBackupDesk>(backup);
        app.Offer<IScriptDesk>(scripts);
        app.Offer<IFolderDesk>(files);
        app.Offer<IClipDesk>(Clip);
        app.Offer<IStreamDesk>(stream);
        app.Offer<IOldTelemetry>(learning);
        app.Offer<IOldApps>(oldApps);
        Pages =
        [
            // new InstallPage(), new FirstRunPage(), new HomePage(), new BeforeRacePage(), new AfterRacePage(), new RacesPage(), new SetupPage(), new TargetPage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new ButtonsPage(), new ChatPage(), new StreamPage(), new QuietPage(),  // 261226-110601 CLA
            new InstallPage(), new FirstRunPage(), new HomePage(), new BeforeRacePage(), new AfterRacePage(), new RacesPage(), new RacePage(), new SetupPage(), new OverlaysPage(), new LookPage(), new EngineerPage(), new AiPage(), new ButtonsPage(), new ChatPage(), new StreamPage(), new QuietPage(), new ScriptsPage(),  // 261226-201731 CLA
            // new GeneralPage(), new WorkshopPage(), new UpdatesPage(),  // 261226-110601 CLA
            new GeneralPage(), new BackupPage(), new WorkshopPage(), new UpdatesPage(),  // 261226-110601 CLA
        ];
    }

    /// <summary>What he sees and what the app knows: the screen comes from the race thread, the state of the app from that of the window.</summary>
    private async Task<string> WorkshopReport(AppHost app, UpdateService updates, string wish)
    {
        var (state, screen) = (new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously));
        app.Post(() => state.SetResult(updates.Report));
        Loop.Post(() => screen.SetResult(RaceMemory.Describe(Overlays.Context.Race, wish, Overlays.Shown())));
        // Without a game the race thread looks up only every two seconds.
        await Task.WhenAny(Task.WhenAll(state.Task, screen.Task), Task.Delay(5000)).ConfigureAwait(false);
        return $"{(screen.Task.IsCompletedSuccessfully ? await screen.Task.ConfigureAwait(false) : "")}\n{(state.Task.IsCompletedSuccessfully ? await state.Task.ConfigureAwait(false) : "")}";
    }

    public Worker Worker { get; }
    public RaceLoop Loop { get; }
    public OverlayHost Overlays { get; }
    public ManualShelf Manuals { get; }
    /// <summary>Cars of iRacing that he has setups of. Reads the disk.</summary>
    public Func<IReadOnlyList<string>> CarsWithSetups { get; }
    public EarsService Ears { get; }
    public DebugBook Debug { get; }
    public BackupService Backup { get; }
    public ClipService Clip { get; }
    /// <summary>In the order of the menu.</summary>
    public IReadOnlyList<Page> Pages { get; }
    public IReadOnlyList<IAppService> Services { get; }

    /// <summary>After the services and the race thread: the worker still keeps what was learned.</summary>
    public void Dispose()
    {
        Worker.Dispose();
        _web.Dispose();
    }
}
