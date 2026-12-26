namespace Wsr.Core.Clips;

/// <summary>
/// Puts the sound of several devices on one line of time. Windows says nothing while nobody plays anything, every device has a clock of its own, and a film needs a line without a gap where every sound stands beside its picture.
/// </summary>
/// <param name="rate">Hz, two channels.</param>
/// <param name="begin">When the line begins, in units of 100 nanoseconds.</param>
public sealed class SoundMix(int rate, long begin)
{
    private const int Channels = 2, Devices = 2;
    private const long Second = 10_000_000;
    /// <summary>Two seconds: whatever comes later than that is not heard any more.</summary>
    private readonly int[] _line = new int[rate * 2 * Channels];
    private readonly long[] _next = new long[Devices];
    private long _done;

    private int Room => _line.Length / Channels;

    /// <summary>When the next piece that <see cref="Take"/> gives begins.</summary>
    public long Time => begin + (long)((double)_done * Second / rate);

    /// <param name="device">0 or 1.</param>
    /// <param name="time">When its first moment sounded.</param>
    public void Add(int device, long time, ReadOnlySpan<short> sound)
    {
        var place = (long)Math.Round((double)(time - begin) * rate / Second);
        // The moments that Windows tells tremble a little. Moved by that, the sound would crackle.
        if (Math.Abs(place - _next[device]) < rate / 40) place = _next[device];
        _next[device] = place + (sound.Length / Channels);
        for (var i = 0; i + 1 < sound.Length; i += Channels, place++)
        {
            if (place < _done || place >= _done + Room) continue;
            var at = (int)(place % Room) * Channels;
            _line[at] += sound[i];
            _line[at + 1] += sound[i + 1];
        }
    }

    /// <summary>The next piece, silent where nobody has said anything.</summary>
    /// <param name="until">Everything before this moment has been added.</param>
    /// <param name="piece">Is filled as a whole.</param>
    /// <returns>False when it is not over yet.</returns>
    public bool Take(long until, Span<short> piece)
    {
        var length = piece.Length / Channels;
        if ((double)(until - begin) * rate / Second < _done + length) return false;
        for (var i = 0; i < length; i++, _done++)
        {
            var at = (int)(_done % Room) * Channels;
            piece[i * Channels] = (short)Math.Clamp(_line[at], short.MinValue, short.MaxValue);
            piece[(i * Channels) + 1] = (short)Math.Clamp(_line[at + 1], short.MinValue, short.MaxValue);
            _line[at] = _line[at + 1] = 0;
        }
        return true;
    }
}
