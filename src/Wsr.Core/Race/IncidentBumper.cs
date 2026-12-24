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
    /// <summary>
    /// Seconds. LMU tells at any time where the player is, but only five times a second where the others are: distances mean
    /// something only when both were measured within a blink.
    /// </summary>
    private const double Blink = 0.02, Every = 0.19, Lost = 1;
    private int _car;
    private float _before, _closest, _closing;
    private double _at;

    public IncidentBumper() => Clear();

    public void Clear() => (_car, _before, _closest, _closing, _at) = (-1, float.NaN, float.MaxValue, 0, double.NaN);

    /// <summary>True once when it has happened.</summary>
    public bool Backed(RaceState race, PlayerSample player)
    {
        if (!(player.Speed > SlowestSpeed) || player.Beside is not (SideBySide.Clear or SideBySide.Unknown))
        {
            Clear();
            return false;
        }
        // Whether a car that is closer than its own length is in front or beside iRacing cannot say: after a second it was beside.
        if (player.Beside == SideBySide.Unknown || !Look(race, player.Speed, out var car, out var metres)) return false;
        if (car < 0)
        {
            Clear();
            return false;
        }
        var at = race.Frame.Cars[car].SeenAt;
        if (car != _car || at - _at > Lost) (_car, _before, _closest, _closing, _at) = (car, metres, metres, 0, at);
        var elapsed = at - _at;
        if (elapsed >= Every)
        {
            // How fast he came is forgotten within two seconds: following closely is no near miss.
            _closing = Math.Max(_closing * 0.9f, (_before - metres) / (float)elapsed);
            (_before, _at) = (metres, at);
        }
        _closest = Math.Min(_closest, metres);
        if (metres < _closest + BackedOff) return false;
        var near = _closest < Touching && _closing > Fast;
        (_closest, _closing) = (metres, 0);
        return near;
    }

    /// <summary>The closest car ahead, -1 when nobody is near. False when no other car was measured just now.</summary>
    private static bool Look(RaceState race, float speed, out int closest, out float metres)
    {
        var frame = race.Frame;
        ref readonly var me = ref frame.PlayerCar;
        (closest, metres) = (-1, Looking);
        var isNew = false;
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref readonly var his = ref frame.Cars[car];
            var older = me.SeenAt - his.SeenAt;
            if (car == race.Me || !his.InWorld || his.OnPitRoad || !(Math.Abs(older) <= Blink)) continue;
            isNew = true;
            // By now he has moved on, about as fast as the player.
            var way = (TrafficTrail.Way(me.LapFraction, his.LapFraction) * race.Track.Length) + (speed * (float)older);
            if (way > 0 && way < metres) (closest, metres) = (car, way);
        }
        return isNew;
    }
}
