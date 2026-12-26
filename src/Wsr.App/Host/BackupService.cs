using Wsr.App.Native;
using Wsr.Core.Backup;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>Finds the right moment for the backup: when the PC goes off, and else when it has been quiet for a while. Never beside a game.</summary>
/// <param name="gameRuns">Also a game that is only in its menu.</param>
/// <param name="tell">A notification of Windows: title and text.</param>
/// <param name="vanishes">A folder that is gone when Windows ends the other programs, see <see cref="Windows.BackupPlaces.Vanishes"/>.</param>
internal sealed class BackupService(BackupDesk desk, Func<bool> gameRuns, Action<string, string> tell, Func<string, bool>? vanishes = null) : IAppService
{
    /// <summary>Windows ends the programs with a high number first. Usually ours comes after the others, so that its backup has what they write down at their end.</summary>
    private const uint BeforeAll = 0x3FF, AfterTheOthers = 0x27F;
    /// <summary>Milliseconds without a game before anything starts: between two races nobody wants his disk and his line to be busy.</summary>
    internal int Quiet { get; init; } = 120_000;

    /// <summary>Milliseconds. Windows gives half a minute to a program that says what it is doing, and the app needs some of it to end itself. What does not listen to a stop is left alone for the last two seconds.</summary>
    internal const int AtTheEnd = 22_000, Stopping = 2000;
    /// <summary>Milliseconds until it is asked again whether a place vanishes that is not there yet: the program of Google makes its drive some time after the start of Windows.</summary>
    internal int Again { get; init; } = 30_000;
    private long _quietSince = Environment.TickCount64, _askedAt;
    private DateOnly _told;
    private bool _isAnnounced;
    private volatile bool _isPlaceThere;
    private string _place = "";
    private Task _turn = Task.CompletedTask;

    public string Name => "Backup";
    public string Page => BackupPage.Name;

    public ServiceState State
    {
        get
        {
            var view = desk.View;
            if (view.To == BackupTo.Nowhere) return new ServiceState(Health.Off, "Not set up yet");
            if (view.Work == BackupWork.Saving) return new ServiceState(Health.Good, view.Doing.Length > 0 ? $"Saving {view.Doing}" : "Looking what has changed");
            if (view.Work == BackupWork.Deleting) return new ServiceState(Health.Good, $"Deleting what was kept of {view.Doing}");
            if (view.Trouble.Length > 0) return new ServiceState(desk.Alarm is null ? Health.Waiting : Health.Attention, view.Trouble);
            if (view.Asks is [var asks, ..]) return new ServiceState(Health.Attention, BackupDesk.Waits(asks));
            if (view is { HasLocked: true, WithKeys: true, KeepsCode: false }) return new ServiceState(Health.Attention, "Keep the code for your sign-ins somewhere else than on this PC");
            return view.LastGood is { } last ? new ServiceState(Health.Good, $"Last one {BackupPage.Moment(last)}") : new ServiceState(Health.Waiting, "The first one starts soon");
        }
    }

    public void Apply(AppSettings settings)
    {
    }

    public void Check()
    {
        TakeTurn();
        if (gameRuns())
        {
            _quietSince = Environment.TickCount64;
            // It goes on later, with the program at which it was.
            if (desk.View.Work == BackupWork.Saving) desk.Stop();
            return;
        }
        if (Environment.TickCount64 - _quietSince < Quiet) return;
        if (desk.IsDue) desk.BackUp();
        if (desk.Alarm is not var (title, text) || desk.View.Work != BackupWork.Nothing || _told == DateOnly.FromDateTime(DateTime.Now)) return;
        _told = DateOnly.FromDateTime(DateTime.Now);
        tell(title, text);
    }

    /// <summary>When the backup goes onto a drive that ends together with its program, ours has to be the first and not the last.</summary>
    private void TakeTurn()
    {
        var view = desk.View;
        var place = view.To == BackupTo.Folder ? view.Folder : "";
        if (vanishes is null || !_turn.IsCompleted || (place == _place && (_isPlaceThere || place.Length == 0 || Environment.TickCount64 - _askedAt < Again))) return;
        (_place, _askedAt) = (place, Environment.TickCount64);
        _turn = Task.Run(() =>
        {
            Kernel32.SetProcessShutdownParameters(place.Length > 0 && vanishes(place) ? BeforeAll : AfterTheOthers, 0);
            _isPlaceThere = Directory.Exists(place);
        });
    }

    public bool Handle(AppCommand command) => false;

    // ---- the PC goes off ----

    /// <summary>Windows asks whether it may end. It may, always. But when there is something to keep it hears why that takes a moment: without that it gives five seconds.</summary>
    public void Announce(nint window)
    {
        if (!desk.IsDueAtTheEnd) return;
        _isAnnounced = User32.ShutdownBlockReasonCreate(window, "Your settings go into the backup. This takes a few seconds.") != 0;
        Log.Info("the PC goes off: time for the backup");
    }

    /// <summary>Somebody else has stopped it, or the driver has changed his mind.</summary>
    public void Stays(nint window)
    {
        if (_isAnnounced) User32.ShutdownBlockReasonDestroy(window);
        _isAnnounced = false;
    }

    /// <summary>Now it ends. What does not get done in time follows after the next start.</summary>
    public void Finish(nint window)
    {
        if (!_isAnnounced) return;
        var began = Environment.TickCount64;
        using var end = new CancellationTokenSource(AtTheEnd - Stopping);
        // The window waits here on purpose: as soon as it answers, Windows ends the app. What it has said to Windows stays until the window goes: the app still has to write down the session.
        desk.BackUpAtTheEndAsync(end.Token).Wait(AtTheEnd);
        Log.Info($"the last backup took {(Environment.TickCount64 - began) / 1000.0:F1} s{(desk.View.Trouble.Length > 0 ? $": {Log.Clean(desk.View.Trouble)}" : "")}");
    }

    public void Dispose() => desk.Dispose();
}
