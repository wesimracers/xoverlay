namespace Wsr.Engineer.Audio;

/// <summary>Changes the sample rate of a stream of sound piece by piece, without a crack where the pieces meet.</summary>
public sealed class Resampler
{
    private const int Waves = 16;
    private readonly int _from, _to, _reach;
    /// <summary>One row of weights for every place an output sample can have between two input samples.</summary>
    private readonly float[] _weights;
    private short[] _kept;
    private int _skip, _place;

    public Resampler(int from, int to)
    {
        From = from;
        var common = Common(from, to);
        (_from, _to) = (from / common, to / common);
        // Going down, everything the lower rate cannot carry must be gone, or it comes back as a whistle.
        var band = Math.Min(1, to / (double)from) * 0.94;
        _reach = (int)Math.Ceiling(Waves / band);
        _weights = new float[_to * _reach * 2];
        for (var place = 0; place < _to; place++) Weigh(_weights.AsSpan(place * _reach * 2, _reach * 2), place / (double)_to, band);
        _kept = new short[_reach - 1];
    }

    public int From { get; }

    public static short[] Whole(ReadOnlySpan<short> sound, int from, int to) => from == to ? sound.ToArray() : new Resampler(from, to).Convert(sound, last: true);

    /// <param name="last">Nothing follows: also give out the last few samples, which otherwise wait for their neighbours.</param>
    public short[] Convert(ReadOnlySpan<short> sound, bool last = false)
    {
        var all = new short[_kept.Length + sound.Length + (last ? _reach : 0)];
        _kept.CopyTo(all, 0);
        sound.CopyTo(all.AsSpan(_kept.Length));
        var width = _reach * 2;
        var free = all.Length - width - _skip;
        var result = new short[free < 0 ? 0 : (int)((((free + 1L) * _to) - _place + _from - 1) / _from)];
        var at = _skip;
        for (var i = 0; i < result.Length; i++)
        {
            var weights = _weights.AsSpan(_place * width, width);
            var part = all.AsSpan(at, width);
            var sum = 0f;
            for (var k = 0; k < weights.Length; k++) sum += weights[k] * part[k];
            result[i] = (short)Math.Clamp(sum, short.MinValue, short.MaxValue);
            _place += _from;
            at += _place / _to;
            _place %= _to;
        }
        _kept = all[Math.Min(at, all.Length)..];
        _skip = Math.Max(0, at - all.Length);
        return result;
    }

    private void Weigh(Span<float> row, double shift, double band)
    {
        var total = 0.0;
        for (var k = 0; k < row.Length; k++)
        {
            var away = k - (_reach - 1) - shift;
            var angle = Math.PI * band * away;
            var window = 0.42 + (0.5 * Math.Cos(Math.PI * away / _reach)) + (0.08 * Math.Cos(2 * Math.PI * away / _reach));
            var weight = (away == 0 ? 1 : Math.Sin(angle) / angle) * window;
            row[k] = (float)weight;
            total += weight;
        }
        for (var k = 0; k < row.Length; k++) row[k] /= (float)total;
    }

    private static int Common(int a, int b) => b == 0 ? a : Common(b, a % b);
}
