namespace Wsr.Core.Race;

/// <summary>When the alarm for a car that stands on the road ahead sounds: once for each of them, less than five seconds before he is there.</summary>
public sealed class StoppedCarAlarm
{
    /// <summary>Seconds on the road: beyond the one there is time, below the other he sees it and has to act. And after so long the same car is news again.</summary>
    private const float From = 5, TooLate = 0.7f;
    private const double Again = 30;
    private int _car = -1, _epoch;
    private double _toldAt = double.NegativeInfinity;

    /// <summary>After every frame.</summary>
    public bool IsDue(RaceState race)
    {
        if (race.Epoch != _epoch) (_epoch, _car, _toldAt) = (race.Epoch, -1, double.NegativeInfinity);
        if (!race.IsAtTheWheel) return false;
        foreach (ref readonly var item in race.Traffic.Hazards)
        {
            if (item.Hazard != HazardKind.StoppedCar || !(item.Seconds is >= TooLate and < From)) continue;
            if (item.Car == _car && race.Now - _toldAt < Again) return false;
            (_car, _toldAt) = (item.Car, race.Now);
            return true;
        }
        return false;
    }
}
