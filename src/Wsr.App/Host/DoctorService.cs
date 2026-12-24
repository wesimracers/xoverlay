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
    private const double Soon = 15, Later = 300;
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
    private double _looked = double.NegativeInfinity;
    private bool _looking;

    public DoctorService(AppHost app, RaceLoop loop, IWorker worker, IKnowledge knowledge)
    {
        (_app, _loop, _worker, _grid) = (app, loop, worker, new GridCheck(knowledge));
        loop.Watch(_grid.Follow);
        var data = app.Folders;
        Add(() => [Checks.Game(loop.Status.Problem)]);
        Add(() => loop.Status.Sim is not (Sim.None or Sim.IRacing) ? [] : [Checks.Game(AppIni.WhyNoData(AppIni.UsualPlace)), Checks.Files(AppIni.WhyNoFiles(AppIni.UsualPlace), _settings.SetupLab.Telemetry != RecordWhen.Never)]);
        Add(() => [data.Problem.Length == 0 ? null : new Finding(true, "The shared data is closed", data.Problem, "General")]);
        Add(() => [data.Ahead is null ? null : new Finding(false, $"Somebody who shares your setup has version {data.Ahead}", "Update too. An older version loses settings that it does not know.", UpdatesPage.Name)]);
        Add(() => [Checks.Drive(Path.GetPathRoot(data.Data)!.TrimEnd('\\'), FreeBytes(data.Data))]);
        Add(() => [Checks.Power(PowerNow())]);
        Add(() => [Checks.Monitors(_settings, app.Overlays, _screens), Checks.Controllers([.. _missing.Select(NameOf)], loop.Status.Connected)]);
        Add(() => Checks.Parts(_parts));
        Add(() => Checks.OtherPrograms(Programs.Running(Checks.OtherProgramNames), EngineerTalks));
        Add(() => [Checks.Microphone(MicrophoneIsBlocked(), EngineerTalks && app.Service<IEngineerDesk>().Crew.Ears.Length > 0)]);
        Add(OnTheGrid);
    }

    private bool EngineerTalks => _settings.Engineer is { On: true, WarningAccepted: > 0 };

    public string Name => "Ready to race";

    string IAppService.Page => UpdatesPage.Name;

    public CheckUp Result => _result ?? CheckUp.Fine;

    public ServiceState State => _result is not { } result ? new(ServiceHealth.Waiting, "Not looked yet.") : new(result.Ready ? ServiceHealth.Good : ServiceHealth.Attention, result.Line);

    /// <summary>Another check, before the app starts. It runs on the background thread and must not wait for anything.</summary>
    public void Add(Func<IEnumerable<Finding?>> check) => _checks.Add(check);

    /// <summary>Something has changed that the user expects to see.</summary>
    public void LookSoon() => _looked = double.NegativeInfinity;

    /// <summary>Comes after every change of the settings, and also when a monitor comes or goes.</summary>
    public void Apply(AppSettings settings) => (_settings, _screens) = (settings, Screens.All());

    public bool Handle(AppCommand command) => false;

    public void Check()
    {
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var status = _loop.Status;
        // After a crash of the game the other facts are those of its last moment.
        if (status.Connected && (status.Moving || (status.Driving && status.Racing))) return;
        // In the first second no part has said yet how it is.
        if (_looking || _app.Status.Parts.Count == 0 || now - _looked < (status.Connected || MainWindow.Current is not null ? Soon : Later)) return;
        (_looking, _looked) = (true, now);
        (_missing, _parts) = (_app.Service<IButtonDesk>().Now.Missing, [.. _app.Status.Parts.Where(part => part.Name != Name)]);
        _worker.Run(() =>
        {
            _result = CheckUp.Of(_checks);
            _app.Post(() => _looking = false);
        });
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
