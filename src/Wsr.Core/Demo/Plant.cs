namespace Wsr.Core.Demo;

/// <summary>What can be planted into an invented race, so that a test knows the truth it has to find.</summary>
public enum PlantKind : byte
{
    /// <summary>A slow stretch: Strength 0.1 = every pass takes 10% longer from Place on, over Length of the lap.</summary>
    SlowPlace,
    /// <summary>The car leaves the track at Place for 2.5 s. Strength = chance each time it comes by, 1 = always.</summary>
    OffTrack,
    /// <summary>Damage: Strength m/s less where the car is fastest, hardly anything in corners.</summary>
    LostTopSpeed,
    /// <summary>The driver lifts Strength metres before every braking point and rolls: slower and thriftier. With a Length only before the first one after Place.</summary>
    Lifts,
    /// <summary>For the first corner after Place he brakes Strength metres too early, as hard as always, and rolls for the rest of the way.</summary>
    BrakesEarly,
    /// <summary>In the first corner after Place that he brakes for he is slower in the middle: Strength 0.1 = 10%. He brakes earlier for it and is later away.</summary>
    SlowInside,
    /// <summary>After every stop the car stands Strength seconds longer than the work takes.</summary>
    LateLaunch,
    /// <summary>The driver loses Strength seconds on the last 60 metres to the box.</summary>
    SlowApproach,
    /// <summary>The player's in-car setting with the number Place (<see cref="Model.InCarControl"/>) stands at Strength.</summary>
    Control,
    /// <summary>
    /// Damage that must be repaired. The flag comes at From; the car stops for it at the first chance after Until, or repairs it
    /// at an earlier stop. Strength = seconds of repair, after the other work.
    /// </summary>
    RepairFlag,
    /// <summary>The car takes this kind of tyre at the end of the first full lap after From and stays on it until Until, whatever the weather. Strength 0 = dry, 1 = wet.</summary>
    ChangesTyres,
    /// <summary>The game shows the other kind of tyre than the car really has.</summary>
    ShowsWrongTyre,
    /// <summary>Given at From, served at the first chance after Until. Strength = seconds to stand, 0 = drive-through. Place = number of the <see cref="Model.PenaltyReason"/>.</summary>
    Penalty,
}

/// <param name="From">Session time in seconds.</param>
/// <param name="Until">Session time in seconds.</param>
/// <param name="Car">Car index, -1 = every car.</param>
/// <param name="Place">Lap fraction, unless the kind says something else.</param>
/// <param name="Length">Share of the lap.</param>
public readonly record struct Plant(PlantKind Kind, float From, float Until, int Car = -1, float Place = 0, float Length = 0, float Strength = 0)
{
    internal bool Hits(int car, double time) => (Car < 0 || Car == car) && time >= From && time < Until;
}

/// <summary>A plant came true.</summary>
/// <param name="At">Session time at which the car left the track, reached its box (SlowApproach), had its work or repair done (LateLaunch, RepairFlag), got the tyres, or had served.</param>
public readonly record struct Happening(PlantKind Kind, int Car, double At);

/// <summary>A car of a faster class went by a slower one, and the seconds it cost each of them.</summary>
public readonly record struct DemoPass(int Faster, int Slower, double At, float Place, float CostFaster, float CostSlower);
