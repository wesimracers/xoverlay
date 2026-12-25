using System.Diagnostics;
using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Buttons;
using Wsr.Core.Doctor;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Looks around before a race: often while the settings are open or a game is waiting, also on the grid, rarely otherwise,
/// never while the car moves or the race is on. It only reads, on the background thread. Other parts add checks of their
/// own with <see cref="Add"/>.
/// </summary>
internal sealed class DoctorService : IAppService
{
    /// <summary>Seconds. After a change of the settings the other parts need one or two to say how they are now.</summary>
    private const double Soon = 15, Later = 300, AfterChange = 2.5;
    private readonly AppHost _app;
    private readonly RaceLoop _loop;
    private readonly IWorker _worker;
    private readonly List<Func<IEnumerable<Finding?>>> _checks = [];
    private readonly GridCheck _grid;
    private volatile AppSettings _settings = new();
    private volatile List<Screen> _screens = [];
    private volatile CheckUp? _result;
    private IReadOnlyList<string> _missing = [];
    private IReadOnlyList<PartStatus> _parts = [];
    private double _looked = double.NegativeInfinity, _changed = double.NegativeInfinity;
    private string _problem = "";
    private bool _looking;
    private volatile bool _isOther;
    private int _epoch;

    public DoctorService(AppHost app, RaceLoop loop, IWorker worker, IKnowledge knowledge)
    {
        (_app, _loop, _worker, _grid) = (app, loop, worker, new GridCheck(knowledge));
        loop.Watch(_grid.Follow);
        loop.Watch(NoticeSession);
        var data = app.Folders;
        Add(() => [Checks.Game(loop.Status.Problem)]);
        Add(() => loop.Status.Sim is not (Sim.None or Sim.IRacing) ? [] : [Checks.Game(AppIni.WhyNoData(AppIni.UsualPlace)), Checks.Files(AppIni.WhyNoFiles(AppIni.UsualPlace), _settings.SetupLab.Telemetry != RecordWhen.Never), Checks.Setup(AppIni.WhyNoSetup(AppIni.UsualPlace))]);
        Add(() => Checks.SharedData(data.Problem, data.Ahead));
        Add(() => [Checks.Drive(Path.GetPathRoot(data.Data)!.TrimEnd('\\'), FreeBytes(data.Data))]);
        Add(() => [Checks.Power(PowerNow())]);
        Add(() => [Checks.Monitors(_settings, app.Overlays, _screens, loop.Status.Sim), Checks.Controllers([.. _missing.Select(NameOf)], loop.Status.Connected)]);
        Add(() => Checks.Parts(_parts));
        Add(() => Checks.OtherPrograms(Programs.Running(Checks.OtherProgramNames), EngineerTalks));
        Add(() => [Checks.Microphone(MicrophoneIsBlocked(), EngineerTalks && app.Service<IEngineerDesk>().Crew.Ears.Length > 0)]);
        Add(() => [Checks.GarageCover(_settings.Stream.GarageCover, Programs.Runs(["obs64"]), app.Service<IStreamPages>().CoverNow)]);
        Add(OnTheGrid);
    }

    private bool EngineerTalks => _settings.Engineer is { On: true, WarningAccepted: > 0 };

    public string Name => "Ready to race";

    string IAppService.Page => UpdatesPage.Name;

    private bool RaceIsOn => _loop.Status is { Connected: true, Driving: true, Racing: true };

    /// <summary>Null before the first look and as long as the race is on.</summary>
    public CheckUp? Result => _result;

    /// <summary>Gets what was found, for the grid; null as soon as it says nothing any more. Called on any thread.</summary>
    public Action<CheckUp?>? Found { get; init; }

    public ServiceState State => _result is { } result ? new(result.Ready ? Health.Good : Health.Attention, result.Short)
        : RaceIsOn ? new(Health.Good, "The race is on.")
        : new(Health.Waiting, "Not looked yet.");

    /// <summary>Another check, before the app starts. It runs on the background thread and must not wait for anything.</summary>
    public void Add(Func<IEnumerable<Finding?>> check) => _checks.Add(check);

    /// <summary>Comes after every change of the settings, and also when a monitor comes or goes. What was found before may be over with it.</summary>
    public void Apply(AppSettings settings) => (_settings, _screens, _changed) = (settings, Screens.All(), Now);

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public bool Handle(AppCommand command) => false;

    public void Check()
    {
        var now = Now;
        var status = _loop.Status;
        // What was found on the grid says nothing about the race, and nothing about the time after it.
        if (RaceIsOn) Keep(null);
        // Another session, or the game has begun or ceased to answer: what was said about it is over.
        if (_isOther || status.Problem != _problem) (_isOther, _problem, _looked) = (false, status.Problem, double.NegativeInfinity);
        // After a crash of the game the other facts are those of its last moment.
        if (RaceIsOn || status is { Connected: true, Moving: true }) return;
        // In the first second no part has said yet how it is, and during the first questions it is too early to complain.
        if (_looking || _app.FirstStart || _app.Status.Parts.Count == 0) return;
        if (_looked < _changed ? now - _changed < AfterChange : now - _looked < (status.Connected || MainWindow.Current is not null ? Soon : Later)) return;
        (_looking, _looked) = (true, now);
        (_missing, _parts) = (_app.Service<IButtonDesk>().Now.Missing, [.. _app.Status.Parts.Where(part => part.Name != Name)]);
        _worker.Run(() =>
        {
            Keep(CheckUp.Of(_checks));
            _app.Post(() => _looking = false);
        });
    }

    /// <summary>On the race thread: on the grid more is asked than in practice, so what was found there says nothing here.</summary>
    private void NoticeSession(RaceState race)
    {
        if (race.Epoch == _epoch) return;
        (_epoch, _isOther) = (race.Epoch, true);
        Found?.Invoke(null);
    }

    private void Keep(CheckUp? found)
    {
        _result = found;
        Found?.Invoke(found);
    }

    private string NameOf(string controller) => _settings.Buttons.Devices.Find(device => device.Id == controller)?.Name ?? "A controller";

    /// <summary>The race thread answers within a frame. When it does not, there is no race that could be waiting for fuel.</summary>
    private IEnumerable<Finding?> OnTheGrid()
    {
        using var patience = new CancellationTokenSource(1000);
        try
        {
            return _loop.AskAsync(race => _grid.Look(race, _settings.Look.MetricUnits), patience.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }

    private static long FreeBytes(string folder) => new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;

    /// <summary>The power plan, and on newer PCs the power mode, which only counts together with the usual plan.</summary>
    internal static PowerState PowerNow()
    {
        const string schemes = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
        const string powerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a", balanced = "381b4222-f694-41f0-9685-ff5bb260df2e", bestEfficiency = "961cc777-2547-4f9d-8174-7d86181b8a7a";
        var saves = Is("ActivePowerScheme", powerSaver) || (Is("ActivePowerScheme", balanced) && Is("ActiveOverlayAcPowerScheme", bestEfficiency));
        return Kernel32.GetSystemPowerStatus(out var power) ? new PowerState(power.OnMains == 0, saves || power.Saving == 1) : new PowerState(false, saves);

        static bool Is(string which, string plan) => plan.Equals(Registry.GetValue(schemes, which, null) as string, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One of the three switches under Privacy, Microphone is off.</summary>
    internal static bool MicrophoneIsBlocked()
    {
        const string place = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        return new[] { $@"HKEY_LOCAL_MACHINE\{place}", $@"HKEY_CURRENT_USER\{place}", $@"HKEY_CURRENT_USER\{place}\NonPackaged" }.Any(key => Registry.GetValue(key, "Value", null) is "Deny");
    }

    public void Dispose()
    {
    }
}
