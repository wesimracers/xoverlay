using Wsr.Core.Race;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Three equal ticks that lead to a braking point and another one that says "now"; two soft notes where the foot goes down again.
/// People hit a beat a little early and one lone beep a fifth of a second late: that is ten metres at 200 km/h. A tick gets its place
/// in the sound only just before it goes out to the speaker, because until then the moment moves with the speed of the car.
/// </summary>
internal sealed class CueSound
{
    /// <summary>Seconds. Nobody counts along to the notes for the throttle, he reacts to them: they come so much earlier.</summary>
    private const double Reacts = 0.2;
    /// <summary>Seconds. What would come later than this does not come at all, and a beat that is off by more than Unsteady is none.</summary>
    private const double Late = 0.03, Unsteady = 0.06;
    /// <summary>
    /// Between 1.6 and 4 kHz an engine, tyres and the radio leave room. Several partials are hard to miss and sound like wood, so nobody
    /// takes them for the beep of a shift light. As loud as they are on average: 6 and 3 dB below the engineer's voice, and 12 below.
    /// </summary>
    private static readonly float[] Tick = Make(0.060f, 0.015f, 0.050f, (1600, 1), (2400, 1), (3200, 1), (4000, 1)), Brake = Make(0.120f, 0.025f, 0.071f, (1200, 1), (2400, 1.5f), (3600, 1), (4800, 0.7f)),
        Throttle = [.. Make(0.060f, 0.02f, 0.025f, (1200, 1)), .. Make(0.090f, 0.03f, 0.025f, (1800, 1))];

    private TargetCue _cue = TargetCue.None;
    /// <summary>Sounds of this cue that are still to come.</summary>
    private int _left;
    /// <summary>When the last tick of this cue was heard, NaN before the first.</summary>
    private double _ticked = double.NaN;
    private float[] _sound = [];
    private int _at;
    private float _level;

    /// <summary>Something is still to come or to be played.</summary>
    public bool IsPending => _left > 0 || _at < _sound.Length;

    public void Expect(in TargetCue cue)
    {
        if (cue.IsAnother(_cue)) (_left, _ticked) = (cue.Kind switch { CueKind.Brake => CueCaller.Ticks + 1, CueKind.Throttle => 1, _ => 0 }, double.NaN);
        _cue = cue;
    }

    /// <summary>What has begun may end, nothing more follows until the next cue.</summary>
    public void Forget() => _left = 0;

    /// <summary>Adds what is heard in this part.</summary>
    /// <param name="heardAt">When the first sample of it will be heard, NaN when nobody knows yet.</param>
    /// <param name="level">For sounds that begin now, 1 = as they were made.</param>
    public void Render(Span<float> part, double heardAt, float level)
    {
        while (_left > 0)
        {
            var at = _cue.At - (_cue.Kind == CueKind.Throttle ? Reacts : (_left - 1) * CueCaller.Beat);
            if (!(at - heardAt < part.Length / (double)Mixer.Rate)) break;
            _left--;
            if (at < heardAt - Late) continue;
            if (Math.Abs(at - _ticked - CueCaller.Beat) > Unsteady) _left = 0;
            else (_sound, _at, _level, _ticked) = (_left > 0 ? Tick : _cue.Kind == CueKind.Brake ? Brake : Throttle, -Math.Max(0, (int)((at - heardAt) * Mixer.Rate)), level, at);
        }
        for (var i = 0; i < part.Length && _at < _sound.Length; i++, _at++)
            if (_at >= 0) part[i] += _sound[_at] * _level;
    }

    /// <param name="fades">Seconds at its end. At its beginning it is there after five thousandths: a clear start, and no bang.</param>
    /// <param name="loud">Its average level, 1 = as loud as sound can be.</param>
    /// <param name="partials">Hertz, and how strong against the others.</param>
    private static float[] Make(float seconds, float fades, float loud, params ReadOnlySpan<(float Hertz, float Strength)> partials)
    {
        const float rises = 0.005f;
        var (sound, power) = (new float[(int)(seconds * Mixer.Rate)], 0f);
        foreach (var (_, strength) in partials) power += strength * strength / 2;
        for (var i = 0; i < sound.Length; i++)
        {
            var time = i / (float)Mixer.Rate;
            foreach (var (hertz, strength) in partials) sound[i] += strength * MathF.Sin(MathF.Tau * hertz * time);
            sound[i] *= loud / MathF.Sqrt(power) * Math.Min(1, Math.Min(time / rises, (seconds - time) / fades));
        }
        return sound;
    }
}
