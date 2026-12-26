using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Notices when the driver came up fast to within a metre or so of the car ahead and had to back off. Going by on the side
/// is something else: then the game says that a car is beside.
/// </summary>
internal sealed class IncidentBumper
{
    /// <summary>Metres from the middle of one car to the middle of the other; cars are 4.6 to 5.1 metres long.</summary>
    private const float Touching = 6.3f, Looking = 20, BackedOff = 1.5f;
    /// <summary>Metres per second.</summary>
    private const float Fast = 4, SlowestSpeed = 12;
    /// <summary>Seconds.</summary>
    private const double Every = 0.19, Lost = 1;
    private int _car;
    private float _before, _closest, _closing;
    private double _at;

    public IncidentBumper() => Clear();

    public void Clear() => (_car, _before, _closest, _closing, _at) = (-1, float.NaN, float.MaxValue, 0, double.NaN);

    /// <summary>True once when it has happened.</summary>
    /// <param name="ahead">The next car ahead that is on the track.</param>
    public bool Backed(double now, PlayerSample player, in RelativeRow ahead)
    {
        // Whether a car that is closer than its own length is in front or beside iRacing cannot say: after a second it was beside.
        if (player.Beside == SideBySide.Unknown && player.Speed > SlowestSpeed) return false;
        var metres = ahead.Metres;
        if (player.Beside != SideBySide.Clear || !(player.Speed > SlowestSpeed) || !(metres < Looking))
        {
            Clear();
            return false;
        }
        if (ahead.Car != _car || !(now - _at <= Lost)) (_car, _before, _closest, _closing, _at) = (ahead.Car, metres, metres, 0, now);
        var elapsed = now - _at;
        if (elapsed >= Every)
        {
            // How fast he came is forgotten within two seconds: following closely is no near miss.
            _closing = Math.Max(_closing * 0.9f, (_before - metres) / (float)elapsed);
            (_before, _at) = (metres, now);
        }
        _closest = Math.Min(_closest, metres);
        if (metres < _closest + BackedOff) return false;
        var near = _closest < Touching && _closing > Fast;
        (_closest, _closing) = (metres, 0);
        return near;
    }
}
