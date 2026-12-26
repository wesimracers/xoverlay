namespace Wsr.Core.Util;

/// <summary>A curve through given values that never goes beyond them: no bump before a step, and nothing below zero.</summary>
public static class SmoothCurve
{
    /// <summary>The curve at a place between the values, counted in values from the first one. Before the first and behind the last it goes on straight.</summary>
    public static float At(ReadOnlySpan<float> values, float place)
    {
        var last = values.Length - 1;
        var from = Math.Clamp((int)place, 0, Math.Max(0, last - 1));
        return Between(values[Math.Max(0, from - 1)], values[from], values[Math.Min(last, from + 1)], values[Math.Min(last, from + 2)], Math.Clamp(place - from, 0, 1));
    }

    /// <summary>What lies this share of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    /// <param name="before">The value before <paramref name="from"/>; without one the same again. <paramref name="after"/> is the one behind <paramref name="to"/>.</param>
    public static float Between(float before, float from, float to, float after, float share)
    {
        var (rise, first, last) = (to - from, from - before, after - to);
        // At a peak and in a valley it is level, elsewhere as steep as both sides together allow.
        var (begins, ends) = (Slope(first, rise), Slope(rise, last));
        var (square, cube) = (share * share, share * share * share);
        return from + (rise * ((3 * square) - (2 * cube))) + (begins * (cube - (2 * square) + share)) + (ends * (cube - square));

        static float Slope(float one, float other) => one * other > 0 ? 2 * one * other / (one + other) : 0;
    }
}
