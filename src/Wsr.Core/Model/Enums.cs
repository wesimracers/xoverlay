namespace Wsr.Core.Model;

/// <summary>The game a frame came from.</summary>
public enum Sim : byte { None, IRacing, LeMansUltimate, RFactor2 }

public enum SessionKind : byte { Unknown, Testing, Practice, Qualifying, WarmUp, Race }

/// <summary>Where the session is. The order matters: Racing and later mean the clock counts.</summary>
public enum SessionPhase : byte { Unknown, Garage, WarmUp, Formation, Racing, Checkered, CoolDown }

/// <summary>Where a car is. The pit lane includes its entry road.</summary>
public enum TrackSpot : sbyte { NotInWorld = -1, OffTrack = 0, PitStall = 1, PitLane = 2, OnTrack = 3 }

/// <summary>Tyre family. Wear, crossover and strategy only need dry or wet; the game's own index is kept beside it.</summary>
public enum TyreKind : byte { Unknown, Dry, Wet }

/// <summary>Flags shown to the player.</summary>
[Flags]
public enum TrackFlags : uint
{
    None = 0,
    Green = 1 << 0,
    /// <summary>Danger somewhere close (local yellow).</summary>
    Yellow = 1 << 1,
    /// <summary>The whole track is neutralised: full-course yellow or safety car.</summary>
    Caution = 1 << 2,
    Blue = 1 << 3,
    White = 1 << 4,
    Checkered = 1 << 5,
    Red = 1 << 6,
    Debris = 1 << 7,
    OneToGreen = 1 << 8,
    StartReady = 1 << 9,
    StartSet = 1 << 10,
    StartGo = 1 << 11,
}

/// <summary>Flags that belong to one car.</summary>
[Flags]
public enum CarFlags : byte
{
    None = 0,
    /// <summary>A penalty must be served.</summary>
    Black = 1,
    Disqualified = 2,
    /// <summary>Damage must be repaired (meatball).</summary>
    Repair = 4,
    /// <summary>Warning, usually for cutting the track.</summary>
    Warning = 8,
}

/// <summary>Cars beside the player.</summary>
public enum SideBySide : byte { Unknown, Clear, Left, Right, Both, TwoLeft, TwoRight }

/// <summary>What caused an incident, when the game says so.</summary>
public enum IncidentCause : byte { Unknown, LossOfControl, OffTrack, WallContact, CarContact }

/// <summary>What a wheel runs on.</summary>
public enum GroundKind : byte { Unknown, Road, Kerb, Paint, Grass, Gravel, Other }

public enum Wheel : byte { LeftFront, RightFront, LeftRear, RightRear }

/// <summary>Services requested for the next pit stop.</summary>
[Flags]
public enum PitService : ushort
{
    None = 0, LeftFront = 1, RightFront = 2, LeftRear = 4, RightRear = 8, AllTyres = 15,
    Fuel = 16, Windscreen = 32, FastRepair = 64,
}

/// <summary>State of the current pit stop. The TooFar values tell the driver how to correct the position.</summary>
public enum PitStallStatus : byte { None, InProgress, Complete, TooFarLeft, TooFarRight, TooFarForward, TooFarBack, BadAngle, CannotRepair }

/// <summary>
/// Everything a driver may change from the cockpit. A reader maps the game's own names to these, using the car
/// knowledge table where a name means something else on some cars. A value is NaN when the car does not have it.
/// </summary>
public enum InCarControl : byte
{
    BrakeBias, BrakeBiasFine, BrakeBiasTarget, BrakeBiasMigration, RearBrakeValve,
    Abs, TractionControl, TractionControl2, TractionControl3, TractionControl4,
    ThrottleShape, EngineMap, EngineBraking, FuelMixture,
    AntiRollFront, AntiRollRear, DiffEntry, DiffMiddle, DiffExit, DiffPreload,
    WeightJacker, PowerSteering, BoostLevel,
    /// <summary>Hybrid deploy mode. The number's meaning depends on the car.</summary>
    HybridMode,
    HybridRegen,
    LaunchRpm,
    Count,
}
