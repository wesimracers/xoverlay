namespace Wsr.Core.Race;

/// <summary>The last clean laps of one car in twentieths: what it usually needs for each of them, and how far off that may be by chance.</summary>
internal sealed class LapSections
{
    public const int Count = 20;
    private const int Keep = 10, Fewest = 5;
    /// <summary>Of a normal spread: from the median distance to the standard deviation, and from there to the error of a median.</summary>
    private const float ErrorOfMedian = 1.4826f * 1.25f;
    private readonly float[] _seconds = new float[Keep * Count], _laps = new float[Keep];
    private int _taken;

    public void Clear() => _taken = 0;

    /// <param name="crossings">Times at the borders of the lap, from line to line.</param>
    public void Add(double[] crossings)
    {
        var (lap, cells) = (_taken++ % Keep, (crossings.Length - 1) / Count);
        for (var i = 0; i < Count; i++) _seconds[(lap * Count) + i] = (float)(crossings[(i + 1) * cells] - crossings[i * cells]);
        _laps[lap] = (float)(crossings[^1] - crossings[0]);
    }

    /// <summary>False with too few laps that are worth something.</summary>
    /// <param name="error">One standard error.</param>
    public bool Usual(Span<float> seconds, Span<float> error)
    {
        var laps = _laps.AsSpan(0, Math.Min(_taken, Keep));
        if (laps.Length < Fewest) return false;
        var slowest = float.MaxValue;
        foreach (var lap in laps) slowest = Math.Min(slowest, lap * PaceCurves.SlowLap);
        Span<float> all = stackalloc float[Keep];
        for (var section = 0; section < Count; section++)
        {
            var used = 0;
            for (var lap = 0; lap < laps.Length; lap++)
                if (laps[lap] <= slowest) all[used++] = _seconds[(lap * Count) + section];
            if (used < Fewest) return false;
            var values = all[..used];
            var usual = seconds[section] = PaceBook.MedianOf(values);
            foreach (ref var value in values) value = MathF.Abs(value - usual);
            error[section] = ErrorOfMedian * PaceBook.MedianOf(values) / MathF.Sqrt(used);
        }
        return true;
    }
}
