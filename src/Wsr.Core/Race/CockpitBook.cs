using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Which values the driver himself normally uses in this car, dry and wet apart. Never a recommendation, only his own habit.</summary>
public sealed class CockpitBook(RaceState race) : RaceModule(race)
{
    /// <summary>Median over at least eight clean laps, unknown before.</summary>
    public Reading Usual(InCarControl control, TyreKind tyre) => Reading.Unknown;

    /// <summary>A control that has stood at another value than usual for a full lap after a change of tyres, a stop or a restart. Count = nothing forgotten.</summary>
    public InCarControl Forgotten { get; private set; } = InCarControl.Count;

    public override void Reset() => Forgotten = InCarControl.Count;

    public override void Update()
    {
    }
}
