namespace Wsr.Engineer.Audio;

/// <summary>
/// Counts how much of the voice was heard. A speaker only knows how much sound it has played, pauses and clicks included;
/// this remembers which part of it was voice. It stands still in the pauses and never goes back.
/// </summary>
internal sealed class VoiceClock
{
    private readonly Queue<(long Place, long Voice, int Count)> _underway = new();
    private long _written, _played;
    private double _playedAt = double.NaN;

    /// <summary>Samples of voice given to a speaker since the app started.</summary>
    public long Given { get; private set; }

    /// <summary>Samples of voice heard since the app started.</summary>
    public long Heard { get; private set; }

    /// <summary>Voice was given and not heard yet.</summary>
    public bool Underway => _underway.Count > 0;

    /// <summary>When the next sample that is written will be heard, NaN until the speaker has reported something.</summary>
    public double NextAt => _playedAt + ((_written - _played) / (double)Mixer.Rate);

    /// <summary>The next samples for the speaker. The first <paramref name="voice"/> of them are voice, which the radio effect lets out a little later.</summary>
    public void Write(int samples, int voice)
    {
        if (voice > 0) _underway.Enqueue((_written + RadioEffect.Delay, Given, voice));
        Given += voice;
        _written += samples;
    }

    /// <summary>The speaker reports how many of the written samples were heard at a certain time.</summary>
    public void Report(long samples, double time)
    {
        (_played, _playedAt) = (samples, time);
        Advance(time);
    }

    /// <summary>Between two reports time itself tells how far the speaker is, but never further than what was written.</summary>
    public void Advance(double now)
    {
        if (double.IsNaN(_playedAt)) return;
        var played = Math.Min(_written, _played + (long)(Math.Max(0, now - _playedAt) * Mixer.Rate));
        while (_underway.TryPeek(out var piece) && played > piece.Place)
        {
            var done = Math.Min(piece.Count, played - piece.Place);
            Heard = Math.Max(Heard, piece.Voice + done);
            if (done < piece.Count) return;
            _underway.Dequeue();
        }
    }

    /// <summary>Counts everything given as heard, because it is on its way to the ear and cannot be called back.</summary>
    public void Settle()
    {
        _underway.Clear();
        Heard = Given;
    }

    /// <summary>Another speaker counts from zero again. What the old one had not finished is lost, a few hundredths of a second.</summary>
    public void Restart()
    {
        Settle();
        (_written, _played, _playedAt) = (0, 0, double.NaN);
    }
}
