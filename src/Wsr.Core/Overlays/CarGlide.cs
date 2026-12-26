using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Overlays;

/// <summary>
/// The place of every car in this very picture. LMU and rFactor 2 measure it only five times a second, so a car is always on its way from where it was shown to where it
/// was measured last, and needs a little longer for it than until the next measurement: it glides without a stop, never back, and never farther than anybody knows.
/// </summary>
internal sealed class CarGlide
{
    /// <summary>Times as long as from one measurement to the next. With 1 a car would stop whenever a measurement comes a little late.</summary>
    private const float Longer = 1.25f;
    /// <summary>Metres. A measurement may lie so far back without the car having been moved: then it waits until it is ahead again. And so much farther than it can have driven.</summary>
    private const float Shaken = 20;
    /// <summary>Share of the lap that a car can have gone while the game held it at the line, which it does in the pit lane.</summary>
    private const float Held = 0.15f;
    /// <summary>Seconds. After that nobody knows which way a car has gone; without news of the others the driver moves on alone; so far back the clock is only shaking.</summary>
    private const double Lost = 2, Silent = 0.5, Hiccup = 0.1;
    private readonly Way[] _cars = new Way[Frame.MaxCars];
    private int _epoch = -1;
    private double _now, _others, _othersAt;

    /// <param name="From">Where it was shown when it set out, and how far it goes from there: shares of the lap.</param>
    /// <param name="To">Where it was measured last, and at which session time.</param>
    /// <param name="Began">Our clock when it set out, and the seconds it needs.</param>
    /// <param name="IsHeld">The game holds it at the line since then.</param>
    private readonly record struct Way(float From, float Ahead, float To, double Seen, double Began, double Lasts, bool IsHeld)
    {
        public static readonly Way Unknown = new(float.NaN, 0, float.NaN, double.NaN, 0, 1, false);

        public float At(double now) => LapPlace.Within(From + (Ahead * (float)Math.Clamp((now - Began) / Lasts, 0, 1)));
    }

    /// <summary>The place on the lap where this car is shown now. NaN when it is not in the world.</summary>
    public float this[int car] => _cars[car].At(_now);

    /// <param name="now">Our clock at this picture.</param>
    public void Follow(RaceState race, double now)
    {
        // Another session, a replay that was wound back, or nobody has looked for a while: where the cars were shown then says nothing.
        if (race.Epoch != _epoch || !(now > _now - Hiccup && now - _now < Lost))
        {
            Array.Fill(_cars, Way.Unknown);
            (_epoch, _now) = (race.Epoch, now);
        }
        // Our clock stands while a replay is being wound back. Nobody can glide then: everybody is where he was measured.
        var stands = now == _now;
        _now = Math.Max(_now, now);
        var (frame, length, newest) = (race.Frame, race.Track.AboutLength, double.NaN);
        for (var car = 0; car < frame.CarCount; car++)
            if (car != race.Me && frame.Cars[car].InWorld && !(frame.Cars[car].SeenAt <= newest)) newest = frame.Cars[car].SeenAt;
        // The own car is measured all the time. It is looked at together with the others, or it would be shown ahead of cars that are beside it.
        var isNews = !newest.Equals(_others);
        if (isNews) (_others, _othersAt) = (newest, _now);
        for (var car = 0; car < _cars.Length; car++)
        {
            ref var way = ref _cars[car];
            ref readonly var sample = ref frame.Cars[car];
            if (car >= frame.CarCount || !sample.InWorld) way = Way.Unknown;
            else if (double.IsNaN(way.Seen) || (stands && sample.SeenAt != way.Seen)) way = Put(sample);
            else if (sample.SeenAt != way.Seen && (car != race.Me || isNews || _now - _othersAt > Silent)) way = sample.HeldAtLine ? way with { Seen = sample.SeenAt, IsHeld = true } : Go(way, sample, length);
        }
    }

    /// <summary>It is there at once: it was not seen before, or somebody has moved it.</summary>
    private Way Put(in CarSample sample) => new(sample.LapFraction, 0, sample.LapFraction, sample.SeenAt, _now, 1, false);

    private Way Go(in Way before, in CarSample sample, float length)
    {
        var (passed, driven) = (sample.SeenAt - before.Seen, LapPlace.Way(before.To, sample.LapFraction) * length);
        var most = before.IsHeld ? Held * length : (TrafficTrail.FastestCar * passed) + Shaken;
        if (!(passed is > 0 and < Lost && driven > -Shaken && driven < most)) return Put(sample);
        var shown = before.At(_now);
        var ahead = Math.Max(0, LapPlace.Way(shown, sample.LapFraction));
        return new Way(shown, ahead, sample.LapFraction, sample.SeenAt, _now, Math.Max(passed * Longer, ahead * length / TrafficTrail.FastestCar), false);
    }
}
