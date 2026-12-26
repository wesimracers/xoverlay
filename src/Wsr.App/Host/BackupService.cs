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
internal sealed class BackupService(BackupDesk desk, Func<bool> gameRuns, Action<string, string> tell) : IAppService
{
    /// <summary>Milliseconds without a game before anything starts: between two races nobody wants his disk and his line to be busy.</summary>
    internal int Quiet { get; init; } = 120_000;

    /// <summary>Milliseconds. Windows gives half a minute to a program that says what it is doing, and the app needs some of it to end itself.</summary>
    internal const int AtTheEnd = 22_000;
    private long _quietSince = Environment.TickCount64;
    private DateOnly _told;
    private bool _isAnnounced;

    public string Name => "Backup";
    public string Page => BackupPage.Name;

    public ServiceState State
    {
        get
        {
            var view = desk.View;
            if (view.To == BackupTo.Nowhere) return new ServiceState(Health.Off, "Not set up yet");
            if (view.Work == BackupWork.Saving) return new ServiceState(Health.Good, view.Doing.Length > 0 ? $"Saving {view.Doing}" : "Looking what has changed");
            if (view.Trouble.Length > 0) return new ServiceState(desk.IsOverdue ? Health.Attention : Health.Waiting, view.Trouble);
            return view.LastGood is { } last ? new ServiceState(Health.Good, $"Last one {BackupPage.Moment(last)}") : new ServiceState(Health.Waiting, "The first one starts soon");
        }
    }

    public void Apply(AppSettings settings)
    {
    }

    public void Check()
    {
        if (gameRuns())
        {
            _quietSince = Environment.TickCount64;
            // It goes on later, with the program at which it was.
            if (desk.View.Work == BackupWork.Saving) desk.Stop();
            return;
        }
        if (Environment.TickCount64 - _quietSince < Quiet) return;
        if (desk.IsDue) desk.BackUp();
        if (!desk.IsOverdue || desk.View.Work != BackupWork.Nothing || _told == DateOnly.FromDateTime(DateTime.Now)) return;
        _told = DateOnly.FromDateTime(DateTime.Now);
        tell("No backup for three days", desk.View.Trouble);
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
        using var end = new CancellationTokenSource(AtTheEnd);
        // The window waits here on purpose: as soon as it answers, Windows ends the app.
        desk.BackUpAtTheEndAsync(end.Token).Wait(AtTheEnd + 2000);
        Log.Info($"the last backup took {(Environment.TickCount64 - began) / 1000.0:F1} s{(desk.View.Trouble.Length > 0 ? $": {desk.View.Trouble}" : "")}");
        Stays(window);
    }

    public void Dispose() => desk.Dispose();
}
