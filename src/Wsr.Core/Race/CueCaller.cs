using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Whether this is a moment for the ticks before a corner. The target board says where he should brake; nobody wants to hear it in
/// the pits, on cold tyres, off the road, under yellow, beside or close behind another car, or when he brakes already. On the race
/// thread after every frame.
/// </summary>
public sealed class CueCaller
{
    /// <summary>So many ticks come before the one that says "now", so many seconds apart. Equal in time, not in metres: the car still gets faster.</summary>
    public const int Ticks = 3;
    public const double Beat = 0.4;
    /// <summary>Seconds from the first tick to the braking point.</summary>
    public const double Lead = Ticks * Beat;

    /// <summary>Seconds before the moment. Traffic and pace decide only once for every cue: half a countdown says less than none.</summary>
    private const double Decides = 2;
    /// <summary>Of the target's speed at the same place. Slower is no lap: he comes back from the grass, warms his tyres or saves the car.</summary>
    private const float AtPace = 0.8f;
    /// <summary>From here on a foot is on the brake or the throttle.</summary>
    private const float BrakeOn = 0.05f, ThrottleOn = 0.1f;
    private TargetCue _cue = TargetCue.None;
    /// <summary>Null = not decided yet.</summary>
    private bool? _plays;
    private bool _footWasOff;

    /// <summary>The next cue that he shall hear, None when there is none for now.</summary>
    /// <param name="ears">False while he hears something that matters more.</param>
    public TargetCue Next(RaceState race, bool ears = true)
    {
        var (settings, cue) = (race.Settings.Target, race.Target.Next);
        if (!settings.Sound || cue.Kind == CueKind.None) return TargetCue.None;
        // One braking can be for two corners: less than a beat behind the last one nobody can count along to another.
        if (cue.IsAnother(_cue)) (_plays, _footWasOff) = (cue.Kind == _cue.Kind && Math.Abs(cue.At - _cue.At) < Beat ? false : null, false);
        _cue = cue;
        if (!IsFree(race) || !ears || (cue.Kind == CueKind.Throttle && !settings.ThrottleSound) || (race.Session.IsRace && !settings.SoundInRaces)) return TargetCue.None;
        if (cue.At - race.Now < Decides) Decide(race, cue.Kind);
        return _plays == false ? TargetCue.None : cue;
    }

    private void Decide(RaceState race, CueKind kind)
    {
        _plays ??= !race.Driving.InTraffic && race.Target.Lap is { } lap && race.Frame.Player.Speed > lap.SpeedAt(race.Track.Here) * AtPace;
        // He has done it already: whatever he hears now comes too late. At the end of the corner before, the foot may still be there.
        var isOn = kind == CueKind.Brake ? race.Frame.Player.Brake >= BrakeOn : race.Frame.Player.Throttle >= ThrottleOn;
        if (isOn && _footWasOff) _plays = false;
        _footWasOff |= !isOn;
    }

    /// <summary>He drives round the track as fast as he can, and nothing forbids it.</summary>
    private static bool IsFree(RaceState race)
    {
        const TrackFlags slow = TrackFlags.Yellow | TrackFlags.Caution | TrackFlags.Red;
        if (!race.Live || race.Me < 0 || !race.Frame.Player.Driving || race.Frame.Player.InReplay) return false;
        ref readonly var me = ref race.Frame.PlayerCar;
        var laps = race.Laps[race.Me];
        var rolls = race.Session.IsRace && (race.Session.Phase is < SessionPhase.Racing or SessionPhase.CoolDown || laps.Finished);
        return !rolls && me is { OnPitRoad: false, Spot: TrackSpot.OnTrack } && (laps.RunningMarks & LapMarks.Out) == 0 && (race.Frame.Flags & slow) == 0
            && race.Frame.Player.Beside is SideBySide.Unknown or SideBySide.Clear;
    }
}
