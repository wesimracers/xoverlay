using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.App.Host;

/// <summary>
/// The target lap as a part of the app: it hands the next braking point to the speaker, and tells Home which lap it is. It has no
/// thread, and while the sound is off it costs one comparison per frame. The sound works without the engineer too.
/// </summary>
/// <param name="saysUrgent">The engineer says something that cannot wait. Asked on the race thread.</param>
/// <param name="post">Runs something on the window thread soon.</param>
internal sealed class TargetService(IAppModel app, RaceLoop loop, OverlayContext screen, Speaker speaker, ITargetLaps laps, Func<bool> saysUrgent, Action<Action> post) : IAppService, ICueDesk
{
    private readonly CueCaller _caller = new();
    private volatile EngineerSettings _device = new();
    /// <summary>Until then somebody listens to the countdown of the page. On the race thread.</summary>
    private double _heardUntil = double.NegativeInfinity;

    public string Name => "Target lap";

    public ServiceState State
    {
        get
        {
            var settings = app.Settings.Race.Target;
            if (settings.Sound && speaker.Problem.Length > 0) return new ServiceState(ServiceHealth.Attention, speaker.Problem);
            if (laps.Now is not { } now) return settings.Lap == TargetSettings.None ? ServiceState.Off : new ServiceState(ServiceHealth.Waiting, "Waits for a car, or for a lap to drive against");
            Span<char> buffer = stackalloc char[16];
            var which = now.Source == TargetSource.OwnBest ? "Your own best lap" : now.Id == settings.Lap ? "The lap you have chosen" : "The fastest lap file for this car and track";
            return new ServiceState(ServiceHealth.Good, $"{which}, {Format.LapTime(buffer, now.Time)}{(settings.Sound ? ", with ticks" : "")}");
        }
    }

    // ---- window thread ----

    public void Apply(AppSettings settings) => _device = settings.Engineer;

    public bool Handle(AppCommand command)
    {
        if (command.Kind != CommandKind.ToggleBrakingSound) return false;
        post(() =>
        {
            var on = app.Settings.Race.Target.Sound = !app.Settings.Race.Target.Sound;
            app.Save(sameStep: true);
            loop.Post(() => screen.Notice = new Notice($"Braking sound {(on ? "on" : "off")}", Clock));
        });
        return true;
    }

    public string Problem => speaker.Problem;

    /// <summary>Of the speaker that would be used now. The page asks it often, so the answer may be a moment old.</summary>
    public int UsualDelay => (int)Math.Round(1000 * (speaker.Devices.FirstOrDefault(device => _device.Speaker.Length > 0 ? device.Id == _device.Speaker : device.Default) is { Bluetooth: true } ? Speaker.UsualBluetoothDelay : Speaker.UsualDelay));

    public double LetMeHear()
    {
        // Time for the speaker to open and wake up before the first tick.
        const double wait = CueCaller.Lead + 1.2, throttle = 1.4;
        var (at, settings) = (Clock + wait, app.Settings.Copy().Race.Target);
        loop.Post(() => _heardUntil = at + throttle + 0.5);
        Play(new TargetCue(CueKind.Brake, at, 0), 0);
        if (settings.ThrottleSound) Play(new TargetCue(CueKind.Throttle, at + throttle, 0), wait + 0.1);
        return at;

        async void Play(TargetCue cue, double later)
        {
            await Task.Delay(TimeSpan.FromSeconds(later)).ConfigureAwait(false);
            loop.Post(() => Cue(cue, settings));
        }
    }

    // ---- race thread ----

    /// <summary>After every frame.</summary>
    public void Follow(RaceState race)
    {
        if (race.Now < _heardUntil) return;
        Cue(_caller.Next(race, !saysUrgent()), race.Settings.Target);
    }

    private void Cue(in TargetCue cue, TargetSettings settings) => speaker.Cue(cue, settings.Volume, settings.SoundDelay is { } delay ? delay / 1000.0 : double.NaN);

    private static double Clock => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    public void Dispose()
    {
    }
}
