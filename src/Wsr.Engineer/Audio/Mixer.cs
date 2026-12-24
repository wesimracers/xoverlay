using System.Runtime.InteropServices;
using Wsr.Core.Race;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Joins voice, radio, clicks and the ticks before a corner into one sound, piece by piece as the speaker asks for it. Any
/// thread may call it: its lock is held for microseconds and never while Windows is at work. Times are seconds on the clock of
/// Stopwatch.
/// </summary>
public sealed class Mixer
{
    public const int Rate = RadioEffect.Rate;
    private const int Part = Rate / 200, Fade = Part;
    private const float FadeStep = 1f / Fade;
    /// <summary>Time from opening to the first word: for a speaker, because many headsets sleep and swallow the first sound, and for the radio channel.</summary>
    private const int WakeUp = Rate / 5, LeadIn = Rate / 10;
    /// <summary>The channel stays open this long after the last word, because the next sentence often follows at once.</summary>
    private const int LeadOut = Rate / 4;
    /// <summary>A stream starts when this much has arrived, or when nothing has followed for a while: then it was a whole clip.</summary>
    private const int FirstReserve = Rate / 5, MostReserve = Rate * 2 / 5, NothingFollows = Rate / 5;
    /// <summary>How far the ticks can be turned up and down from their own level, and how much of them is left while somebody speaks.</summary>
    private const float CueDecibels = 12, UnderVoice = 0.5f;
    private static readonly float[] ClickDown = MakeClick(1700), ClickUp = MakeClick(1150);
    private readonly Lock _gate = new(), _adding = new();
    private readonly VoiceClock _clock = new();
    private readonly CueSound _cues = new();
    private readonly Queue<short[]> _voice = new();
    private readonly float[] _rest = new float[Fade];
    private RadioEffect _effect = new();
    private short[] _piece = [];
    private float[] _click = [];
    private Resampler? _resampler;
    private bool _talking, _radio = true;
    /// <summary>All in samples: how much voice waits, how much of it must wait before a start, and how long ago things happened.</summary>
    private int _waiting, _reserve = FirstReserve, _sinceSpeaker, _sinceAdd, _sinceOpen, _sinceVoice, _sinceSound;
    private int _pieceAt, _clickAt, _restAt = Fade;
    private float _fade, _volume = 1, _volumeWanted = 1, _cueVolume;
    private double _cueDelay;

    /// <summary>Something is left to be played or to be heard.</summary>
    public bool Busy
    {
        get { lock (_gate) return HasSound; }
    }

    /// <summary>Seconds since the last voice, click or radio noise was written.</summary>
    public double StillFor
    {
        get { lock (_gate) return _sinceSound / (double)Rate; }
    }

    private bool HasSound => _waiting > 0 || _clock.Underway || _clickAt < _click.Length || _cues.IsPending;

    public void Set(float volume, bool radio)
    {
        // Math.Clamp would let "not a number" through, and he would be silent for good.
        var level = volume > 0 ? Math.Min(volume, 1) : 0;
        // Half the slider sounds half as loud.
        lock (_gate) (_volumeWanted, _radio) = (level * level, radio);
    }

    /// <summary>Adds voice to the end. Returns where it ends on the clock of <see cref="Heard"/>.</summary>
    public TimeSpan Add(ReadOnlySpan<byte> pcm, int sampleRate)
    {
        lock (_adding)
        {
            var samples = MemoryMarshal.Cast<byte, short>(pcm);
            if (sampleRate != Rate && _resampler?.From != sampleRate) _resampler = new Resampler(sampleRate, Rate);
            var sound = sampleRate == Rate ? samples.ToArray() : _resampler!.Convert(samples);
            lock (_gate)
            {
                if (sound.Length > 0) _voice.Enqueue(sound);
                _waiting += sound.Length;
                _sinceAdd = 0;
                return Time(_clock.Given + _waiting);
            }
        }
    }

    public void Click(bool down)
    {
        lock (_gate) (_click, _clickAt) = (down ? ClickDown : ClickUp, 0);
    }

    /// <param name="cue">The next one, again after every frame: its moment moves with the car. None takes back what has not begun.</param>
    /// <param name="volume">0..1. In the middle they are a little quieter than a voice.</param>
    /// <param name="delay">Seconds between the moment when the speaker says that a sample was heard and the ear.</param>
    /// <returns>Something of it is still to come.</returns>
    public bool Cue(in TargetCue cue, float volume, double delay)
    {
        lock (_gate)
        {
            (_cueVolume, _cueDelay) = (MathF.Pow(10, ((Math.Clamp(volume, 0, 1) * 2) - 1) * CueDecibels / 20), delay);
            _cues.Expect(cue);
            return _cues.IsPending;
        }
    }

    /// <summary>Forgets all voice that is not in the speaker yet. The next five milliseconds fade out, because a hard cut cracks.</summary>
    public TimeSpan Stop()
    {
        lock (_gate)
        {
            if (_talking)
            {
                _restAt = Fade - Math.Min(Fade, _waiting);
                for (var i = _restAt; i < Fade; i++) _rest[i] = NextSample() * (_fade = Math.Max(0, _fade - FadeStep));
            }
            Drop();
            return Time(_clock.Heard);
        }
    }

    /// <summary>There is nobody to play it to.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            Drop();
            _click = [];
            _cues.Forget();
        }
    }

    public TimeSpan Heard(double now)
    {
        lock (_gate)
        {
            _clock.Advance(now);
            return Time(_clock.Heard);
        }
    }

    public bool AllHeard(double now)
    {
        lock (_gate)
        {
            _clock.Advance(now);
            return _waiting == 0 && !_clock.Underway;
        }
    }

    /// <summary>Another speaker begins with silence: it wakes up first, also in the middle of a sentence.</summary>
    public void SpeakerChanged()
    {
        lock (_gate)
        {
            _clock.Restart();
            (_effect, _talking, _fade, _sinceSpeaker, _volume) = (new RadioEffect(_radio), false, 0, 0, _volumeWanted);
        }
    }

    /// <summary>The speaker reports how many samples were heard at a certain time.</summary>
    public void Report(long samples, double time)
    {
        lock (_gate) _clock.Report(samples, time);
    }

    /// <summary>The next samples for the speaker.</summary>
    public void Render(Span<short> sound)
    {
        Span<float> part = stackalloc float[Part];
        for (var at = 0; at < sound.Length; at += Part)
            lock (_gate) Render(sound[at..Math.Min(sound.Length, at + Part)], part);
    }

    private void Render(Span<short> sound, Span<float> part)
    {
        part = part[..sound.Length];
        part.Clear();
        _sinceSound = HasSound || _effect.Open ? 0 : _sinceSound + part.Length;
        FollowChannel(part.Length);
        Span<float> cues = stackalloc float[part.Length];
        cues.Clear();
        _cues.Render(cues, _clock.NextAt + _cueDelay, _talking ? _cueVolume * UnderVoice : _cueVolume);
        _clock.Write(part.Length, _talking ? GiveVoice(part) : 0);
        for (var i = 0; i < part.Length && _restAt < Fade; i++) part[i] = _rest[_restAt++];
        _effect.Process(part, _radio);
        for (var i = 0; i < part.Length; i++)
        {
            var both = part[i] + (_clickAt < _click.Length ? _click[_clickAt++] : 0);
            _volume += (_volumeWanted - _volume) * 0.004f;
            sound[i] = (short)(Math.Clamp((RadioEffect.Limit(both) * _volume) + cues[i], -1, 1) * short.MaxValue);
        }
    }

    /// <summary>Opens and closes the radio channel and decides when the voice starts.</summary>
    private void FollowChannel(int length)
    {
        _sinceSpeaker += length;
        _sinceAdd += length;
        _sinceVoice += length;
        _sinceOpen = _effect.Open ? _sinceOpen + length : 0;
        if (_waiting > 0) (_effect.Open, _sinceVoice) = (true, 0);
        else if (_sinceVoice > LeadOut) _effect.Open = false;
        if (_talking || _waiting == 0 || _restAt < Fade || _sinceSpeaker < WakeUp || (_radio && _sinceOpen < LeadIn)) return;
        _talking = _waiting >= _reserve || _sinceAdd > NothingFollows;
    }

    /// <summary>Fills in the next voice and fades it in and out at the ends. Returns how many samples it was.</summary>
    private int GiveVoice(Span<float> part)
    {
        var count = Math.Min(part.Length, _waiting);
        var loudest = 0f;
        for (var i = 0; i < count; i++)
        {
            var sample = NextSample();
            loudest = Math.Max(loudest, Math.Abs(sample));
            _fade = Math.Min(Math.Min(1, _fade + FadeStep), (_waiting - i) * FadeStep);
            part[i] = sample * _fade;
        }
        _waiting -= count;
        _talking = _waiting > 0;
        // Speech ends quietly. If it breaks off loudly, the internet was too slow: collect more before the next start, and less again when all goes well.
        if (!_talking) _reserve = loudest > 0.03f ? Math.Min(MostReserve, _reserve + (Rate / 10)) : Math.Max(FirstReserve, _reserve - (Rate / 50));
        return count;
    }

    private float NextSample()
    {
        if (_pieceAt == _piece.Length) (_piece, _pieceAt) = (_voice.Dequeue(), 0);
        return _piece[_pieceAt++] * (1 / 32768f);
    }

    private void Drop()
    {
        _voice.Clear();
        _clock.Settle();
        _effect.Mute();
        (_piece, _pieceAt, _waiting, _talking, _fade) = ([], 0, 0, false, 0);
    }

    private static TimeSpan Time(long samples) => new(samples * TimeSpan.TicksPerSecond / Rate);

    /// <summary>A short knock on wood, high for "go ahead", low for "over".</summary>
    private static float[] MakeClick(float hertz)
    {
        var sound = new float[Rate * 7 / 100];
        for (var i = 0; i < sound.Length; i++)
        {
            var time = i / (float)Rate;
            sound[i] = 0.3f * MathF.Exp(-time / 0.012f) * (MathF.Sin(MathF.Tau * hertz * time) + (0.4f * MathF.Exp(-time / 0.004f) * MathF.Sin(MathF.Tau * hertz * 1.59f * time)));
        }
        return sound;
    }
}
