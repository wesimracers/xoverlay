namespace Wsr.Core.Clips;

/// <summary>Says which picture of a film is due. All stand on one even line of time, also when somebody wakes up too late: then one is missing, and none stands at a wrong moment.</summary>
/// <param name="begin">In units of 100 nanoseconds.</param>
/// <param name="perSecond">Pictures.</param>
public sealed class PieceClock(long begin, int perSecond)
{
    private const long Second = 10_000_000;
    private long _number = -1;

    /// <summary>When the next one is due.</summary>
    public long Due => TimeOf(_number + 1);
    /// <summary>So many have been left out since the first one.</summary>
    public long Missed { get; private set; }

    /// <param name="mayTake">There is a picture, and somebody who takes it.</param>
    /// <returns>Its place in time. Null = none now.</returns>
    public long? Next(long now, bool mayTake)
    {
        // A timer may be early by a hair.
        const long hair = Second / 2000;
        var number = (now + hair - begin) * perSecond / Second;
        if (number <= _number) return null;
        if (_isRunning) Missed += number - _number - (mayTake ? 1 : 0);
        _number = number;
        if (!mayTake) return null;
        _isRunning = true;
        return TimeOf(number);
    }

    private bool _isRunning;

    private long TimeOf(long number) => begin + (number * Second / perSecond);
}
