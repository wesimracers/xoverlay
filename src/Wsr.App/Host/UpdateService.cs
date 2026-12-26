using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Wsr.App.Windows;
using Wsr.Core.Doctor;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Update;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// The program itself: which version runs, whether there is a newer one, where the file lives, and the report when something
/// goes wrong. While a game runs it does nothing at all. Everything here belongs to the window thread, except where it says so.
/// </summary>
internal sealed class UpdateService : IAppService, IHelpDesk
{
    /// <summary>A new version is believed to work when it has run this long.</summary>
    private const double ProvenAfterSeconds = 60;
    private const int FirstLookAfterSeconds = 20, LookAgainAfterSeconds = 3600, MostErrors = 5;
    private const string NotAllowed = "Windows does not let the new version run on this PC. A virus scanner or Smart App Control may be the reason. You keep the version you have.";
    private readonly AppHost _app;
    private readonly RaceLoop _loop;
    private readonly DoctorService _doctor;
    private readonly UpdateMemory _memory;
    private readonly ProgramFile _program = new(Environment.ProcessPath!);
    private readonly Updater _updater;
    private readonly ConcurrentQueue<Fault> _errors = new();
    private readonly long _started = Stopwatch.GetTimestamp();
    /// <summary>What is going on with versions, and how to end it.</summary>
    private Task _work = Task.CompletedTask;
    private CancellationTokenSource _stop = new();
    private double _nextLook = FirstLookAfterSeconds, _gameAskedAt = double.NegativeInfinity;
    // private bool _wanted, _proven, _gameRuns;  // 261226-110601 CLA
    private bool _wanted, _proven, _gameRuns, _hasLookedAtStart;  // 261226-110601 CLA

    public UpdateService(AppHost app, RaceLoop loop, DoctorService doctor, IWeb web)
    {
        (_app, _loop, _doctor) = (app, loop, doctor);
        _program.CleanUp();
        Previous = Program.VersionOf(_program.Previous) is { } before && before != Program.Version ? before.ToString() : "";
        _memory = UpdateMemory.Load(app.Folders.Own);
        _updater = new Updater(web, new UpdateSeal(UpdateSeal.Known, Native.BCrypt.Fits), _program, _memory, Program.Version, Environment.OSVersion.Version, TimeProvider.System);
        _updater.Changed += () => app.Post(() => MainWindow.Current?.Refresh());
        Log.Failed += Remember;
        var place = Installation.Usual;
        Home = Program.IsPortable ? ProgramHome.Portable : place.Is(_program.Path) ? ProgramHome.Installed : ProgramHome.Loose;
        if (Home == ProgramHome.Installed && place.Version != Program.Version) Works(() => place.Register(Program.Version));
        // The program may lie somewhere else since the user has switched this on.
        // if (StartsWithWindows == true) StartWithWindows(true);  // 261226-110601 CLA
        if (StartsWithWindows == true) Works(() => Installation.Usual.StartWithWindows(true, _program.Path));  // 261226-110601 CLA
        if (Home != ProgramHome.Loose || Program.IsTest) return;
        // An installed one that is newer would have taken over by now.
        InstalledVersion = place.Version?.ToString() ?? "";
        var said = DataPlace.Load(app.Folders.Own).RunsLoose;
        AsksWhereToLive = InstalledVersion.Length > 0 ? said != Version : said.Length == 0;
    }

    public string Name => UpdatesPage.Name;

    public ServiceState State => Crashed ? new(Health.Waiting, "It closed by itself the last time. There is a report about it.")
        : !CanUpdate || !_wanted ? new(Health.Off, $"Version {Version}")
        : Update.News is { } news ? new(Health.Good, $"Version {news.Version} is out. You decide when.")
        : _memory.DidNotStart ? new(Health.Waiting, $"{_memory.Unwanted} did not start here, so {Version} is back.")
        : new(Health.Good, $"Version {Version}");

    private double Uptime => Stopwatch.GetElapsedTime(_started).TotalSeconds;

    public void Apply(AppSettings settings) => _wanted = settings.General.CheckForUpdates && settings.General.FirstRunDone;

    public bool Handle(AppCommand command)
    {
        if (command.Kind != CommandKind.StartAgain) return false;
        _app.Post(() =>
        {
            if (!GameRuns) Leave(_program.Path);
        });
        return true;
    }

    public void Check()
    {
        if (!_work.IsCompleted)
        {
            if (GameRuns) _stop.Cancel();
            return;
        }
        if (!_proven && Uptime > ProvenAfterSeconds)
        {
            _proven = true;
            Works(() => _memory.Proven(Program.Version));
        }
        if (!_hasLookedAtStart && Home == ProgramHome.Installed && _app.Settings.General.FirstRunDone)
        {
            _hasLookedAtStart = true;
            StartsByItself();
        }
        if (!_wanted || !CanUpdate || Uptime < _nextLook) return;
        _nextLook = Uptime + LookAgainAfterSeconds;
        if (_updater.Due) Look();
    }

    // ---- versions ----

    public string Version { get; } = Program.Version.ToString();
    public bool CanUpdate => UpdateSeal.Known.Count > 0;
    public UpdateState Update => _updater.State;
    public string Previous { get; }

    /// <summary>Also a game that is only in its menu: nobody wants the app to start again while he waits for his race.</summary>
    public bool GameRuns
    {
        get
        {
            if (Uptime - _gameAskedAt < 2) return _gameRuns;
            _gameAskedAt = Uptime;
            return _gameRuns = _loop.Status.Connected || Native.Programs.Runs(_app.Settings.Shield.Games);
        }
    }

    public void Look() => Work(_updater.LookAsync);

    /// <summary>Fetches, checks and tries the new version before anything is touched. Only then do the files change places.</summary>
    public void TakeUpdate() => Work(async stop =>
    {
        if (await _updater.FetchAsync(stop).ConfigureAwait(false) is not { } held) return;
        var why = stop.IsCancellationRequested ? Updater.AfterTheRace : Program.CanStart(_program.Next) ? "" : NotAllowed;
        _app.Post(() =>
        {
            using (held)
            {
                if (why.Length == 0) why = stop.IsCancellationRequested || GameRuns ? Updater.AfterTheRace : Exchange();
                if (why.Length > 0) _updater.Stay(why);
            }
        });
    });

    /// <summary>Returns why it did not work. Empty = this version ends now, and the new one is waiting for that.</summary>
    private string Exchange()
    {
        if (!Works(_updater.TakeOver)) return "The program file could not be exchanged. You keep the version you have.";
        if (Leave(_program.Path)) return "";
        Works(() => _program.TakePrevious(keep: false));
        return NotAllowed;
    }

    /// <summary>
    /// A program that was made on this PC, and has checked itself, takes the place of this one. It counts as a new version on trial: when it does not start
    /// twice, this one comes back by itself. Returns why it did not work, empty = this version ends now.
    /// </summary>
    public string TakeOwn(string file) => TakeOwn(_program, _memory, file, Leave);

    internal static string TakeOwn(ProgramFile program, UpdateMemory memory, string file, Func<string, bool> leave)
    {
        if (Program.VersionOf(file) is not { } next || !Works(() => File.Copy(file, program.Next, overwrite: true))) return "The new program could not be put beside this one. You keep the one you have.";
        if (!Works(() =>
        {
            memory.Tries(next);
            program.TakeNext();
        })) return "The program file could not be exchanged. You keep the one you have.";
        if (leave(program.Path)) return "";
        Works(() => program.TakePrevious(keep: false));
        return NotAllowed;
    }

    public void GoBack()
    {
        if (GameRuns) return;
        _stop.Cancel();
        if (Works(() => _program.TakePrevious(keep: true)))
        {
            if (Leave(_program.Path))
            {
                Works(() => _memory.GoesBack(Program.Version, didNotStart: false));
                return;
            }
            Works(() => _program.TakePrevious(keep: true));
        }
        Note = $"{Previous} could not be put back. You keep {Version}.";
    }

    /// <summary>Starts the program file and ends. False when Windows does not allow it. The next one opens its window only where this one has one, and never beside a game that he is looking at.</summary>
    private bool Leave(string next)
    {
        if (!Program.StartAfterThis(next, withWindow: MainWindow.IsInFront || (MainWindow.Current is not null && !GameRuns))) return false;
        _app.Do(new AppCommand(CommandKind.Quit));
        return true;
    }

    /// <summary>One thing at a time: a new wish ends what is going on, and so does a game that starts, see <see cref="Check"/>.</summary>
    private void Work(Func<CancellationToken, Task> work)
    {
        if (GameRuns) return;
        _stop.Cancel();
        var (before, stop) = (_work, _stop = new CancellationTokenSource());
        _work = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            try
            {
                await work(stop.Token).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Log.Error("updates", error);
            }
        });
    }

    // ---- the place of the program ----

    public ProgramHome Home { get; }
    public string ProgramFolder => Path.GetDirectoryName(_program.Path)!;
    public string DataFolder => _app.Folders.Data;
    public bool DataIsShared => _app.Folders.Data != _app.Folders.Own;
    public string Note { get; private set; } = "";
    public bool AsksWhereToLive { get; private set; }
    public string InstalledVersion { get; } = "";

    // public void Install()  // 261226-110601 CLA
    public void Install(bool starts)  // 261226-110601 CLA
    {
        if (GameRuns) Note = "A game is running. Do this after the race.";
        else if (!Works(() => Installation.Usual.Put(_program.Path, Program.Version))) Note = "wesimracers could not be copied into your program folder. It goes on running from here.";
        else
        {
            StartWithWindows(starts);
        // else if (!Leave(Installation.Usual.Program)) Note = "wesimracers is installed, but Windows does not let it start from there. It goes on running from here.";  // 261226-110601 CLA
            if (!Leave(Installation.Usual.Program)) Note = "wesimracers is installed, but Windows does not let it start from there. It goes on running from here.";  // 261226-110601 CLA
        }
    }

    public void StayHere()
    {
        AsksWhereToLive = false;
        // var place = DataPlace.Load(_app.Folders.Own);  // 261226-110601 CLA
        // removed  261226-110601 CLA
        // place.RunsLoose = Version;  // 261226-110601 CLA
        Keep(place => place.RunsLoose = Version);  // 261226-110601 CLA
        // Works(() => place.Save(_app.Folders.Own));  // 261226-110601 CLA
        // removed  261226-110601 CLA
    }

    /// <summary>Writes down what this Windows user has said about the program.</summary>
    private void Keep(Action<DataPlace> answer) => Works(() =>
    {
        var place = DataPlace.Load(_app.Folders.Own);
        answer(place);
        place.Save(_app.Folders.Own);
    });

    public void Remove() => Works(() => Process.Start(_program.Path, "--uninstall").Dispose());

    /// <summary>A program that was started for a test, or from a stick, leaves no traces in Windows.</summary>
    public bool? StartsWithWindows => Program.StaysInItsFolder ? null : Installation.Usual.StartsWithWindows;

    /// <summary>His own wish: after that nobody has to tell him.</summary>
    // public void StartWithWindows(bool on) => Works(() => Installation.Usual.StartWithWindows(on, _program.Path));  // 261226-110601 CLA
    public void StartWithWindows(bool on)  // 261226-110601 CLA
    {
        TellsOfStart = false;
        if (Works(() => Installation.Usual.StartWithWindows(on, _program.Path))) Keep(static place => place.KnowsOfStart = true);
    }

    public bool WillStart => StartsWithWindows == true || !DataPlace.Load(_app.Folders.Own).KnowsOfStart;
    public bool TellsOfStart { get; private set; }
    public void TakeStart(bool on) => StartWithWindows(on);

    /// <summary>A program that is installed starts with Windows, unless he has said no. Whoever had it before this was so hears of it on Home.</summary>
    private void StartsByItself()
    {
        var place = DataPlace.Load(_app.Folders.Own);
        if (place.KnowsOfStart) return;
        if (!place.StartsByItself)
        {
            // He has switched it on himself long ago.
            if (StartsWithWindows == true)
            {
                Keep(static known => known.KnowsOfStart = true);
                return;
            }
            if (!Works(() => Installation.Usual.StartWithWindows(true, _program.Path))) return;
            Keep(static known => known.StartsByItself = true);
        }
        TellsOfStart = true;
    }

    /// <summary>For everything with files and with Windows' own lists, which may always fail. The reason goes into the log.</summary>
    private static bool Works(Action work)
    {
        try
        {
            work();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException or Win32Exception)
        {
            Log.Error("the program file", error);
            return false;
        }
    }

    // ---- check and report ----

    public CheckUp? CheckUp => _doctor.Result;

    public bool Crashed => Program.Crash.Last is not null;

    public void ForgetCrash() => Works(Program.Crash.Forget);

    /// <summary>On any thread.</summary>
    private void Remember(Exception error)
    {
        _errors.Enqueue(Fault.Of(error, Version));
        while (_errors.Count > MostErrors) _errors.TryDequeue(out _);
    }

    public string Report => new ProblemReport
    {
        Version = Program.FullVersion, Place = Home switch { ProgramHome.Installed => "installed", ProgramHome.Portable => "portable", _ => "not installed" },
        Windows = Environment.OSVersion.Version, Cores = Environment.ProcessorCount, MemoryGb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (float)(1 << 30),
        // Screens = Screens.All(), Game = _app.Status.Game, GameBuild = _loop.Status.GameBuild, Running = Stopwatch.GetElapsedTime(_started), CpuPercent = _app.Status.CpuPercent, MemoryMb = _app.Status.MemoryMb, EarsMb = _app.Status.EarsMb,  // 261226-110601 CLA
        Screens = Screens.All(), Game = _app.Status.Game, GameBuild = _loop.Status.GameBuild, Running = Stopwatch.GetElapsedTime(_started), CpuPercent = _app.Status.CpuPercent, MemoryMb = _app.Status.MemoryMb, EarsMb = _app.Status.EarsMb, ClipMb = _app.Status.ClipMb,  // 261226-110601 CLA
        Overlays = [.. _app.Overlays.Select(overlay => overlay.Spec).Where(spec => _app.Settings.Overlay(spec, null, _app.Status.Sim).On).Select(spec => spec.Id)],
        Parts = _app.Status.Parts, Costs = _app.Costs, Errors = [.. _errors], Crash = Program.Crash.Last,
    }.Write();

    public void Dispose()
    {
        Log.Failed -= Remember;
        _stop.Cancel();
        _stop.Dispose();
        // Whoever closes the app after a look at the new version has seen it work.
        Works(() => _memory.Proven(Program.Version));
    }
}
