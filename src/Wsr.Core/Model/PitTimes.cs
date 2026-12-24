namespace Wsr.Core.Model;

/// <summary>What is to be done at a stop.</summary>
/// <param name="Litres">Fuel to add.</param>
/// <param name="Energy">Virtual energy to add, 0..1.</param>
/// <param name="Tyres">0 to 4: one costs as much as two, three as much as four.</param>
/// <param name="Repair">Seconds of repair, 0 = none.</param>
public readonly record struct StopWork(float Litres = 0, float Energy = 0, int Tyres = 0, bool DriverChange = false, bool Brakes = false, float Repair = 0);

/// <summary>
/// How long the crew needs for everything, in seconds, as the game itself says it (LMU). Every number belongs to this car
/// in this session.
/// </summary>
public sealed record PitTimes
{
    public float TwoTyres { get; init; }
    public float FourTyres { get; init; }
    public float LitresPerSecond { get; init; }
    /// <summary>Connecting and taking off the fuel hose, together.</summary>
    public float FuelHose { get; init; }
    /// <summary>Share of the virtual energy per second: 0.025 = 40 seconds from empty to full.</summary>
    public float EnergyPerSecond { get; init; }
    /// <summary>Connecting before and after energy flows, together.</summary>
    public float EnergyHose { get; init; }
    public float DriverChange { get; init; }
    public float Brakes { get; init; }
    /// <summary>Repair of the bodywork alone and of everything, as it was in the garage. Both grow with the damage: after a crash they are too small.</summary>
    public float RepairBody { get; init; }
    public float RepairAll { get; init; }
    /// <summary>The tyres are changed while fuel flows. LMU: no, they come on top.</summary>
    public bool TyresBesideFuel { get; init; }
    /// <summary>The crew loses up to this much on top by chance: with the fuel, with the tyres, with the repair.</summary>
    public float FuelDelay { get; init; }
    public float TyreDelay { get; init; }
    public float RepairDelay { get; init; }

    /// <summary>
    /// Seconds the car stands, the same number the game shows. Filling and the driver change run side by side, everything
    /// else comes on top. A real stop takes the delays and about a second for stopping and leaving longer.
    /// </summary>
    public float Stand(in StopWork work)
    {
        var fuel = work.Litres > 0 ? FuelHose + (work.Litres / LitresPerSecond) : 0;
        var energy = work.Energy > 0 ? EnergyHose + (work.Energy / EnergyPerSecond) : 0;
        var beside = Math.Max(Math.Max(fuel, energy), work.DriverChange ? DriverChange : 0);
        var tyres = work.Tyres switch { <= 0 => 0, <= 2 => TwoTyres, _ => FourTyres };
        return (TyresBesideFuel ? Math.Max(beside, tyres) : beside + tyres) + work.Repair + (work.Brakes ? Brakes : 0);
    }
}
