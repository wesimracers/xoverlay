namespace Wsr.Core.Util;

/// <summary>Keeps the app within the share of the processor that the driver allows it: above it the overlays are painted less often. Fed once per second.</summary>
public sealed class Slowdown
{
    /// <summary>Seconds: what counts as "now", and how long it must be calm before the overlays get quicker again.</summary>
    private const int Window = 10, Calm = 60;
    private const int Most = 8;
    private readonly float[] _recent = new float[Window];
    private int _count, _calm;
    private float _limit;

    /// <summary>Percent of the whole processor over the last ten seconds, the same way the Task Manager counts.</summary>
    public float Percent { get; private set; }

    /// <summary>So many times less often every overlay is painted. 1 = full speed.</summary>
    public int Times { get; private set; } = 1;

    /// <param name="percent">Of the last second.</param>
    /// <param name="limit">Another one than before begins at full speed.</param>
    /// <param name="mayGrow">False while the app is busy with something that slower overlays would not make cheaper.</param>
    public void Take(float percent, float limit, bool mayGrow)
    {
        _recent[_count++ % Window] = percent;
        Percent = _recent.Sum() / Math.Min(_count, Window);
        if (limit != _limit) (_limit, Times, _calm) = (limit, 1, 0);
        if (Percent > limit)
        {
            _calm = 0;
            // What was a lot and is over needs no slowdown any more.
            if (mayGrow && percent > limit && _count % Window == 0) Times = Math.Min(Most, Times * 2);
        }
        else if (Percent < limit * 0.6f && ++_calm > Calm) (Times, _calm) = (Math.Max(1, Times / 2), 0);
    }
}
