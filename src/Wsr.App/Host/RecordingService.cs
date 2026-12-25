using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Connects the app's memory with the race loop, the buttons and the overlays. The work itself is done in <see cref="RaceMemory"/>.
/// In the list of services it stands before the engineer: a marked moment is noted here and then talked about there.
/// </summary>
internal sealed class RecordingService : IAppService
{
    private const int MostFailures = 20;
    private readonly RaceMemory _memory;
    private readonly RaceLoop _loop;
    private readonly OverlayHost _overlays;
    private RaceState? _race;
    private RaceInfo? _markedIn, _markedThen;
    private IReadOnlyList<DriverMark>? _marks;
    private volatile int _failures;
    private bool _on;

    public RecordingService(RaceMemory memory, RaceLoop loop, OverlayHost overlays)
    {
        (_memory, _loop, _overlays) = (memory, loop, overlays);
        loop.WatchFirst(Before);
        loop.Watch(After);
    }

    public string Name => "Recording";
    public string Page => "General";

    public ServiceState State
    {
        get
        {
            var status = _memory.Recorder.Status;
            return _failures >= MostFailures ? new ServiceState(Health.Broken, "Recording has stopped after repeated errors. Everything else goes on. The log says more.")
                : status.Problem.Length > 0 ? new ServiceState(Health.Attention, status.Problem)
                // After the game has closed the file stays open, because it may come back. But nothing goes into it.
                : status.File.Length > 0 && _loop.Status.Connected ? new ServiceState(Health.Good, $"Recording, {status.Bytes / 1048576f:F0} MB so far.")
                : _on ? new ServiceState(Health.Waiting, "Begins with the next session.") : ServiceState.Off;
        }
    }

    public bool NeedsEveryFrame => _on || _memory.Recorder.Status.File.Length > 0;

    public void Apply(AppSettings settings)
    {
        _on = settings.Recording.On;
        _memory.Apply(settings);
    }

    public bool Handle(AppCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.SaveEvidence:
                _loop.Post(() => Report(command.Argument));
                return true;
            case CommandKind.StartRecording or CommandKind.StopRecording:
                var on = command.Kind == CommandKind.StartRecording;
                _loop.Post(() =>
                {
                    if (_race is not { Live: true }) return;
                    _memory.Record(on);
                    Tell(on ? "Recording" : "Recording stopped");
                });
                return true;
            case CommandKind.Mark:
                _loop.Post(() =>
                {
                    if (_race is not { Live: true, Me: >= 0, Session.Settling: false } race) return;
                    race.Events.Add(RaceEventKind.DriverMark, race.Me);
                    Tell("Moment marked");
                });
                return false;
            default: return false;
        }
    }

    // ---- race thread ----

    private void Before(RaceState race, Frame frame, RaceInfo info)
    {
        if (_failures >= MostFailures) return;
        try
        {
            _memory.Before(race, frame, info);
            _failures = 0;
        }
        catch (Exception error)
        {
            Log.Error("recording", error);
            _failures++;
        }
    }

    private void After(RaceState race)
    {
        if (_failures >= MostFailures) return;
        _race = race;
        _memory.After(race);
        if (_overlays.Past is { } past && !ReferenceEquals(past.Race.Info, _markedThen)) past.MarkedCars = _memory.Marks.CarsIn(_markedThen = past.Race.Info);
        if (ReferenceEquals(race.Info, _markedIn) && ReferenceEquals(_memory.Marks.All, _marks)) return;
        (_markedIn, _marks) = (race.Info, _memory.Marks.All);
        _overlays.Context.MarkedCars = _memory.Marks.CarsIn(race.Info);
    }

    private void Report(string what)
    {
        if (_race is not { } race)
        {
            Tell("Nothing to report yet");
            return;
        }
        _memory.Report(race, what, _overlays.Shown(), folder => _loop.Post(() => Tell(folder is null ? "The report could not be saved" : "Report saved")));
    }

    private void Tell(string text) => _overlays.Context.Notice = new Notice(text, _overlays.Context.Race.Now);

    /// <summary>The loop ends after the services: the last session is closed by the race state, so there is nothing to do here.</summary>
    public void Dispose()
    {
    }
}
