using Wsr.App.Native;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>Knows when Windows has started, when a game starts and ends, and when a new day begins, and tells the scripts.</summary>
/// <param name="gameRuns">Also a game that is only in its menu.</param>
internal sealed class ScriptService(ScriptDesk desk, Func<bool> gameRuns) : IAppService
{
    /// <summary>Milliseconds. Between two sessions some games are gone for a moment, and that is no end.</summary>
    internal int Steady { get; init; } = 5000;
    /// <summary>Milliseconds without a game before what belongs to a day begins.</summary>
    internal int Quiet { get; set; } = 120_000;
    /// <summary>Milliseconds until a link that leads to nowhere is looked at again, the first two times and later. A disk that is switched on together with the PC may need a moment.</summary>
    internal int Again { get; init; } = 60_000;
    private const int Later = 10;
    private bool _hasStarted, _plays, _playsNow;
    private long _changedAt = Environment.TickCount64, _lookedAt;
    private int _isBroken;

    public string Name => "Scripts";
    public string Page => ScriptsPage.Name;

    public ServiceState State
    {
        get
        {
            var rows = desk.Rows;
            // A link that is known and leads to nowhere harms whoever has never opened the page.
            if (_isBroken > 1 && desk.Links.FirstOrDefault(static row => row.Health == LinkHealth.Broken) is { } broken) return new ServiceState(Health.Attention, $"The folder {broken.Goes} is gone, and {broken.Place} leads there") { Who = "Links" };
            if (rows.Count == 0) return new ServiceState(Health.Off, "");
            if (rows.Count(static row => !row.IsAllowed) is > 0 and var waiting) return new ServiceState(Health.Attention, waiting == 1 ? "One waits until you have looked at it" : $"{waiting} wait until you have looked at them");
            if (rows.FirstOrDefault(static row => row.IsRunning) is { } running) return new ServiceState(Health.Good, $"{running.Entry.Name} is running");
            return rows.FirstOrDefault(static row => row.State.Code is not (null or 0)) is { } failed ? new ServiceState(Health.Attention, $"{failed.Entry.Name} did not work") : new ServiceState(Health.Good, Format.Count(rows.Count, "script"));
        }
    }

    public void Apply(AppSettings settings)
    {
    }

    public void Check()
    {
        var (plays, now) = (gameRuns(), Environment.TickCount64);
        if (!_hasStarted)
        {
            // An app that starts again in the middle of a race has missed nothing.
            (_hasStarted, _plays, _playsNow, _lookedAt) = (true, plays, plays, now);
            desk.LookAtLinks();
            desk.LookAround();
            desk.Started(Visit.Began());
        }
        if (!desk.Links.Any(static row => row.Health == LinkHealth.Broken)) _isBroken = 0;
        else if (now - _lookedAt >= Again * (_isBroken < 2 ? 1 : Later))
        {
            (_lookedAt, _isBroken) = (now, _isBroken + 1);
            desk.LookAtLinks();
        }
        if (plays != _playsNow) (_playsNow, _changedAt) = (plays, now);
        if (_playsNow != _plays && now - _changedAt >= Steady)
        {
            _plays = _playsNow;
            desk.Happened(_plays ? ScriptWhen.GameStarts : ScriptWhen.GameEnds);
        }
        if (!_playsNow && !_plays && now - _changedAt >= Quiet) desk.Quiet();
    }

    public bool Handle(AppCommand command) => command.Kind == CommandKind.RunScript && desk.Press(command.Argument);

    public void Dispose() => desk.Dispose();
}
