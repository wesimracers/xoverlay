using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum TyreZone : byte { Left, Middle, Right }

/// <summary>
/// Tyres of the player in detail and of everybody else as far as the game tells. iRacing shows temperature and wear only
/// after a stop, so every value carries its age, and the wear in between is estimated from what was learned at stops.
/// </summary>
public sealed class TyreBook(RaceState race) : RaceModule(race)
{
    /// <summary>Carcass temperature in Celsius.</summary>
    public Reading Temperature(Wheel wheel, TyreZone zone) => Reading.Unknown;
    /// <summary>Tread left in the worst zone, 0..1.</summary>
    public Reading Tread(Wheel wheel) => Reading.Unknown;
    /// <summary>Tread lost per lap, 0..1, of the compound now fitted.</summary>
    public Reading WearPerLap(Wheel wheel) => Reading.Unknown;
    /// <summary>
    /// Seconds per lap that one more lap on these tyres costs, without the effect of fuel, track and traffic. Unknown until
    /// stops for fuel only or different fills have separated tyres from fuel.
    /// </summary>
    public Reading Fade => Reading.Unknown;
    /// <summary>Laps until the worst tyre is worn to the point where it costs real time.</summary>
    public Reading LapsLeft => Reading.Unknown;
    /// <summary>Laps on the player's current tyres, -1 when unknown.</summary>
    public int Laps { get; private set; } = -1;
    /// <summary>Laps since temperature and wear were last measured, 0 when live.</summary>
    public int LapsSinceReading { get; private set; }

    /// <summary>
    /// The compound of a car, see <see cref="TyreMark"/>. iRacing's number alone is not proof: it is accepted when it changed
    /// during a stop and the pace fits.
    /// </summary>
    public char Mark(int car) => TyreMark.Unknown;

    public TyreKind Kind(int car) => TyreMark.KindOf(Mark(car));
    /// <summary>Laps on the current tyres of any car, assuming new tyres at every real stop. -1 when unknown.</summary>
    public int LapsOf(int car) => -1;

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
