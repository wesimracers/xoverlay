using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.App.Host;

/// <summary>The sound of the overlay Alerts. It has a speaker of its own: it must not wait behind a sentence of the engineer, and his volume is another one.</summary>
internal sealed class AlarmService(IAppModel app, ISpeaker speaker) : IAppService
{
    private const string Overlay = "alerts";
    private static readonly byte[] Tone = AlarmTone.Make();
    private readonly StoppedCarAlarm _alarm = new();
    private volatile bool _on;
    private float _volume = float.NaN;
    private bool _letsHear;

    public string Name => "Alarm sound";
    public string Page => "Overlays";
    public ServiceState State => ServiceState.Off with { Text = "" };
    public bool NeedsEveryFrame => false;

    public void Apply(AppSettings settings)
    {
        if (app.Overlays.FirstOrDefault(static overlay => overlay.Spec.Id == Overlay)?.Spec is not { } spec) return;
        var alerts = settings.Overlay(spec, null, app.Status.Sim);
        var volume = AlertsOverlay.VolumeOf(alerts);
        _on = alerts.On && AlertsOverlay.HasSound(alerts) && volume > 0;
        speaker.Configure(settings.Engineer.Speaker, volume, radio: false);
        // Whoever moves the slider hears how loud it is, once he has let go.
        if (_on && !float.IsNaN(_volume) && volume != _volume) _letsHear = true;
        _volume = volume;
    }

    public void Check()
    {
        if (!_letsHear) return;
        _letsHear = false;
        speaker.Play(Tone, AlarmTone.Rate);
    }

    public bool Handle(AppCommand command) => false;

    /// <summary>On the race thread, after every frame.</summary>
    public void Follow(RaceState race)
    {
        if (_on && _alarm.IsDue(race)) speaker.Play(Tone, AlarmTone.Rate);
    }

    public void Dispose()
    {
    }
}
