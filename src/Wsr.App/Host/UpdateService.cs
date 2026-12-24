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
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<Fault> _errors = new();
    private readonly long _started = Stopwatch.GetTimestamp();
    private double _nextLook = FirstLookAfterSeconds, _gameAskedAt = double.NegativeInfinity;
    private bool _wanted, _proven, _gameRuns;
    private volatile bool _busy;

    public UpdateService(AppHost app, RaceLoop loop, DoctorService doctor, IWeb web)
    {
        (_app, _loop, _doctor) = (app, loop, doctor);
        _memory = UpdateMemory.Load(app.Folders.Own);
        _program.CleanUp(keepPrevious: _memory.Previous.Length > 0);
        _updater = new Updater(web, new UpdateSeal(UpdateSeal.Known, Native.BCrypt.Fits), _program, _memory, Program.Version, Environment.OSVersion.Version, TimeProvider.System);
        _updater.Changed += () => app.Post(() => MainWindow.Current?.Refresh());
        Log.Failed += Remember;
        var place = Installation.Usual;
        Home = Program.IsPortable ? ProgramHome.Portable : place.Is(_program.Path) ? ProgramHome.Installed : ProgramHome.Loose;
        if (Home == ProgramHome.Installed && place.Version != Program.Version) Works(() => place.Register(Program.Version));
        // The program may lie somewhere else since the user has switched this on.
        if (StartsWithWindows == true) StartWithWindows(true);
        doctor.Add(() => [Checks.Update(Update), Crashed ? new Finding(true, "wesimracers closed by itself the last time", "The page Help and updates has a report about it. It helps to find the fault.", UpdatesPage.Name) : null]);
        if (Home != ProgramHome.Loose || Program.IsTest) return;
        // An installed one that is newer would have taken over by now.
        InstalledVersion = place.Version?.ToString() ?? "";
        var said = DataPlace.Load(app.Folders.Own).RunsLoose;
        AsksWhereToLive = InstalledVersion.Length > 0 ? said != Version : said.Length == 0;
    }

    public string Name => "Updates";

    string IAppService.Page => UpdatesPage.Name;

    public ServiceState State => !CanUpdate || !_wanted ? new(ServiceHealth.Off, $"Version {Version}")
        : Update is { Step: UpdateStep.Found, News: { } news } ? new(ServiceHealth.Good, $"Version {news.Version} is out. You decide when.")
        : _memory.DidNotStart ? new(ServiceHealth.Waiting, $"{_memory.Unwanted} did not start here, so {Version} is back.")
        : new(ServiceHealth.Good, $"Version {Version}");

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
        if (!_proven && Uptime > ProvenAfterSeconds)
        {
            _proven = true;
            Works(() => _memory.Proven(Version));
        }
        if (!_wanted || !CanUpdate || _busy || Uptime < _nextLook) return;
        _nextLook = Uptime + LookAgainAfterSeconds;
        if (_updater.Due && !GameRuns) Look();
    }

    // ---- versions ----

    public string Version { get; } = Program.Version.ToString();
    public bool CanUpdate => UpdateSeal.Known.Count > 0;
    public UpdateState Update => _updater.State;
    public string Previous => _memory.Previous.Length > 0 && File.Exists(_program.Previous) ? _memory.Previous : "";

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

    public void Look() => Work(() => _updater.LookAsync(_stop.Token));

    /// <summary>Fetches, checks and tries the new version before anything is touched. Only then do the files change places.</summary>
    public void TakeUpdate() => Work(async () =>
    {
        var held = await _updater.FetchAsync(_stop.Token).ConfigureAwait(false);
        if (held is null) return;
        var starts = Program.CanStart(_program.Next);
        _app.Post(() =>
        {
            using (held)
                if ((!starts ? NotAllowed : GameRuns ? "A game has started in the meantime. Try again after the race." : Exchange()) is { Length: > 0 } why) _updater.Stay(why);
        });
    });

    /// <summary>Returns why it did not work. Empty = this version ends now, and the new one is waiting for that.</summary>
    private string Exchange()
    {
        if (!Works(_updater.TakeOver)) return "The program file could not be exchanged. You keep the version you have.";
        if (Leave(_program.Path)) return "";
        Works(_program.TakePrevious);
        Works(() => _memory.GoesBack("", didNotStart: false));
        return NotAllowed;
    }

    public void GoBack()
    {
        var before = Previous;
        if (GameRuns || _busy || before.Length == 0) return;
        if (Works(_program.TakePrevious))
        {
            Works(() => _memory.GoesBack(Version, didNotStart: false));
            if (Leave(_program.Path)) return;
            Works(_program.TakePrevious);
            Works(() => _memory.GoesBack(before, didNotStart: false));
        }
        Note = $"{before} could not be put back. You keep {Version}.";
    }

    /// <summary>Starts the program file and ends. False when Windows does not allow it.</summary>
    private bool Leave(string next)
    {
        if (!Program.StartAfterThis(next)) return false;
        _app.Do(new AppCommand(CommandKind.Quit));
        return true;
    }

    private void Work(Func<Task> work)
    {
        if (_busy || GameRuns) return;
        _busy = true;
        _ = Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Log.Error("updates", error);
            }
            _busy = false;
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

    public void Install()
    {
        if (GameRuns)
        {
            Note = "A game is running. Do this after the race.";
            return;
        }
        var place = Installation.Usual;
        var older = place.Version?.ToString() ?? "";
        if (!Works(() => place.Put(_program.Path, Program.Version)))
        {
            Note = "wesimracers could not be copied into your program folder. It goes on running from here.";
            return;
        }
        // It runs right now, so it needs no trial.
        Works(() => _memory.Goes(older, Version));
        Works(() => _memory.Proven(Version));
        if (!Leave(place.Program)) Note = "wesimracers is installed, but Windows does not let it start from there. It goes on running from here.";
    }

    public void StayHere()
    {
        AsksWhereToLive = false;
        var place = DataPlace.Load(_app.Folders.Own);
        place.RunsLoose = Version;
        Works(() => place.Save(_app.Folders.Own));
    }

    public void Remove() => Works(() => Process.Start(_program.Path, "--uninstall").Dispose());

    /// <summary>A program that was started for a test, or from a stick, leaves no traces in Windows.</summary>
    public bool? StartsWithWindows => Home == ProgramHome.Portable || Program.IsTest ? null : Installation.Usual.StartsWithWindows;

    public void StartWithWindows(bool on) => Works(() => Installation.Usual.StartWithWindows(on, _program.Path));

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

    public CheckUp CheckUp => _doctor.Result;

    public bool Crashed => Program.Crash.Last is not null;

    public void ForgetCrash()
    {
        Works(Program.Crash.Forget);
        _doctor.LookSoon();
    }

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
        Screens = Screens.All(), Game = _app.Status.Game, GameBuild = _loop.Status.GameBuild, Running = Stopwatch.GetElapsedTime(_started), CpuPercent = _app.Status.CpuPercent, MemoryMb = _app.Status.MemoryMb,
        Overlays = [.. _app.Overlays.Select(overlay => overlay.Spec).Where(spec => _app.Settings.Overlay(spec).On).Select(spec => spec.Id)],
        Parts = _app.Status.Parts, Errors = [.. _errors], Crash = Program.Crash.Last,
    }.Write();

    public void Dispose()
    {
        Log.Failed -= Remember;
        _stop.Cancel();
        // Whoever closes the app after a look at the new version has seen it work.
        Works(() => _memory.Proven(Version));
        _stop.Dispose();
    }
}
