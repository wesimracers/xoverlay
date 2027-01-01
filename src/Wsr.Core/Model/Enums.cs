namespace Wsr.Core.Model;

/// <summary>The game a frame came from.</summary>
public enum Sim : byte { None, IRacing, LeMansUltimate, RFactor2 }

public static class Names
{
    /// <summary>What people call the game, empty for none.</summary>
    public static string Name(this Sim sim) => sim switch { Sim.IRacing => "iRacing", Sim.LeMansUltimate => "Le Mans Ultimate", Sim.RFactor2 => "rFactor 2", _ => "" };

    /// <summary>The pit menu of LMU asks what shall be in the car when it leaves. iRacing and rFactor 2 ask what to add.</summary>
    public static bool FillsUpTo(this Sim sim) => sim == Sim.LeMansUltimate;

    /// <summary>What a session is called, empty for none.</summary>
    public static string Name(this SessionKind kind) => kind switch { SessionKind.Unknown => "", SessionKind.WarmUp => "Warm-up", _ => kind.ToString() };
}

public enum SessionKind : byte { Unknown, Testing, Practice, Qualifying, WarmUp, Race }

/// <summary>Where the session is. The order matters: Racing and later mean the clock counts.</summary>
public enum SessionPhase : byte { Unknown, Garage, WarmUp, Formation, Racing, Checkered, CoolDown }

/// <summary>Where a car is. The pit lane includes its entry road.</summary>
public enum TrackSpot : sbyte { NotInWorld = -1, OffTrack = 0, PitStall = 1, PitLane = 2, OnTrack = 3 }

/// <summary>Tyre family: all that pace filters and the wet-dry crossover need.</summary>
public enum TyreKind : byte { Unknown, Dry, Wet }

/// <summary>
/// Compounds are one letter everywhere: 'S' soft, 'M' medium, 'H' hard, 'W' wet, 'D' dry of unknown hardness (iRacing cars
/// with one dry tyre), '\0' unknown. The game's own number means something else on every car and is never shown.
/// </summary>
public static class TyreMark
{
    public const char Unknown = '\0';

    public static TyreKind KindOf(char mark) => mark switch { Unknown => TyreKind.Unknown, 'W' => TyreKind.Wet, _ => TyreKind.Dry };
}

/// <summary>How the race ended for one car. Finished only when the game says so for this car: the end of the session (phase Checkered) is not the end of its race.</summary>
public enum CarOutcome : byte { Unknown, Running, Finished, Retired, Disqualified }

/// <summary>Yes/no facts this game really reports for this car. A missing bit means nobody knows: say "not reported", never "no".</summary>
[Flags]
public enum KnownFacts : ushort
{
    None = 0, Abs = 1, TractionControl = 2, LapValidity = 4, RepairNeeded = 8, BodyDamage = 16, Punctures = 32, PitRequest = 64, WetDeclared = 128,
}

/// <summary>What is wrong with the player's car right now, as the game reports it.</summary>
[Flags]
public enum CarTrouble : ushort
{
    None = 0, WaterHot = 1, OilHot = 2, OilPressure = 4, FuelPressure = 8, Stalled = 16,
    BodyDamage = 32, HeavyBodyDamage = 64, PartLost = 128,
    FlatLeftFront = 256, FlatRightFront = 512, FlatLeftRear = 1024, FlatRightRear = 2048, FlatTyre = FlatLeftFront | FlatRightFront | FlatLeftRear | FlatRightRear,
    /// <summary>The wheel is gone.</summary>
    GoneLeftFront = 4096, GoneRightFront = 8192, GoneLeftRear = 16384, GoneRightRear = 32768,
}

public enum PenaltyReason : byte { Unknown, PitSpeeding, TrackLimits, Contact, JumpStart, Energy, Other }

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
    /// <summary>Has asked for a stop (LMU, rFactor 2).</summary>
    PitRequested = 16,
    /// <summary>The running lap will not count (LMU).</summary>
    LapInvalid = 32,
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
    /// <summary>iRacing works out the amount of fuel itself and overwrites what we send.</summary>
    AutoFuel = 128,
}

/// <summary>State of the current pit stop. The TooFar values tell the driver how to correct the position.</summary>
public enum PitStallStatus : byte { None, InProgress, Complete, TooFarLeft, TooFarRight, TooFarForward, TooFarBack, BadAngle, CannotRepair }

/// <summary>What became of an order for the next stop.</summary>
public enum PitOrderResult : byte
{
    Done, NotAccepted, NotSupported, NotNow,
    /// <summary>The car changes its tyres in pairs or all at once, and not only those that were ordered. They are as they were before.</summary>
    NotThoseTyres,
}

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
