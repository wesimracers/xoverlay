using Wsr.App.Windows;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>
/// The target lap as a part of the app: it hands the next braking point to the speaker, and tells Home which lap it is. It has no
/// thread, and while the sound is off it costs a few comparisons per frame. The sound works without the engineer too.
/// </summary>
/// <param name="saysUrgent">The engineer says something that cannot wait. Asked on the race thread.</param>
/// <param name="post">Runs something on the window thread soon.</param>
internal sealed class TargetService(IAppModel app, RaceLoop loop, OverlayContext screen, Speaker speaker, ITargetLaps laps, Func<bool> saysUrgent, Action<Action> post) : IAppService, ICueDesk
{
    private readonly CueCaller _caller = new();
    private volatile EngineerSettings _device = new();
    /// <summary>Until then somebody listens to the countdown of the page. On the race thread.</summary>
    private double _heardUntil = double.NegativeInfinity;
    /// <summary>How often somebody wanted to hear it.</summary>
    private int _turn;

    // public string Name => "Target lap";  // 261226-174142 CLA
    public string Name => "The lap in Inputs";  // 261226-174142 CLA
    public string Page => "Overlays";

    public ServiceState State
    {
        get
        {
            var settings = app.Settings.Race.Target;
            if (settings.Sound && speaker.Problem.Length > 0) return new ServiceState(Health.Attention, speaker.Problem);
            if (laps.Now is not { } now) return settings.Lap == TargetSettings.None ? ServiceState.Off : new ServiceState(Health.Waiting, "Waits for a car, or for a lap to drive against");
            Span<char> buffer = stackalloc char[16];
            var which = now.Source == TargetSource.OwnBest ? "Your own best lap" : now.Id == settings.Lap ? "The lap you have chosen" : "The fastest lap file for this car and track";
            return new ServiceState(Health.Good, $"{which}, {Format.LapTime(buffer, now.Time)}{(settings.Sound ? ", with ticks" : "")}");
        }
    }

    public bool NeedsEveryFrame => app.Settings.Race.Target.Sound;

    /// <summary>What takes over the lap that he chooses on the page. Else it does that after every frame, and without a game there is none.</summary>
    public Action<RaceState>? Choosing { get; init; }

    // ---- window thread ----

    public void Check()
    {
        if (Choosing is { } take && !loop.Status.Connected && MainWindow.Current is not null) loop.Post(() => take(screen.Race));
    }

    public void Apply(AppSettings settings) => _device = settings.Engineer;

    public bool Handle(AppCommand command)
    {
        if (command.Kind != CommandKind.ToggleBrakingSound) return false;
        post(() =>
        {
            var on = app.Settings.Race.Target.Sound = !app.Settings.Race.Target.Sound;
            app.Save(sameStep: true);
            loop.Post(() => screen.Notice = new Notice($"Braking sound {(on ? "on" : "off")}", ClockOfRace));
        });
        return true;
    }

    public string Problem => speaker.Problem;

    /// <summary>The page asks it often, so the answer may be a moment old.</summary>
    private AudioDevice? Device => AudioDevice.InUse(speaker.Devices, _device.Speaker);

    string ICueDesk.Speaker => Device?.Id ?? "";
    public int UsualDelay => Device is { Bluetooth: true } ? Speaker.UsualBluetoothDelay : Speaker.UsualDelay;

    public double LetMeHear()
    {
        // Time for the speaker to open and wake up before the first tick.
        const double wait = CueCaller.Lead + 1, further = 1.4;
        var (at, settings, turn) = (Clock + wait, app.Settings.Copy().Race.Target, Interlocked.Increment(ref _turn));
        loop.Post(() => _heardUntil = at + further + 0.5);
        _ = PlayAsync();
        return at;

        // Again and again, as during a race: what kind of speaker it is turns out only when it is open. Whoever presses again hears a new one.
        async Task PlayAsync()
        {
            var brake = new TargetCue(CueKind.Brake, at, -turn);
            var throttle = settings.ThrottleSound ? new TargetCue(CueKind.Throttle, at + further, -turn) : TargetCue.None;
            for (; Clock < at + further && turn == Volatile.Read(ref _turn); await Task.Delay(50).ConfigureAwait(false)) loop.Post(() => speaker.Cue(Clock < at + 0.1 ? brake : throttle, settings.Volume));
        }
    }

    // ---- race thread ----

    /// <summary>After every frame.</summary>
    public void Follow(RaceState race)
    {
        if (Clock < _heardUntil) return;
        var cue = _caller.Next(race, !saysUrgent());
        speaker.Cue(cue with { At = cue.At - ClockOfRace + Clock }, race.Settings.Target.Volume);
    }

    /// <summary>That of the PC, by which the speaker plays and the page counts.</summary>
    private static double Clock => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Ahead of it when the PC was started again in the middle of a race.</summary>
    private double ClockOfRace => ((IRaceAccess)loop).Clock;

    public void Dispose()
    {
    }
}
