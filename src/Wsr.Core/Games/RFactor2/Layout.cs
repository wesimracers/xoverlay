namespace Wsr.Core.Games.RFactor2;

// Where the numbers lie inside the tables of rFactor 2's engine, on which Le Mans Ultimate is built. Byte offsets, measured
// and checked against a recording of the real game. "double", unless something else stands beside it. LMU has filled
// places that rFactor 2 leaves empty; those are marked.

/// <summary>The session: one table.</summary>
internal static class SessionAt
{
    public const int Bytes = 548;
    public const int TrackName = 0 /* text 64 */, Session = 64 /* int */, Clock = 68, End = 76, LapLimit = 84 /* int */, TrackLength = 88, Cars = 104 /* int */;
    public const int Phase = 108 /* byte */, Yellow = 109 /* sbyte */, SectorFlags = 110 /* 3 sbytes */, Driving = 115 /* bool */;
    public const int Rain = 220, AirTemp = 228, TrackTemp = 236, Wind = 244 /* x, y, z */;
    public const int Network = 284 /* byte, 0 = alone */, ServerPort = 286 /* ushort */, ServerAddress = 288 /* int */, ServerName = 296 /* text 32 */;
    public const int StartTime = 328 /* float */, Wetness = 332;
    /// <summary>Only LMU.</summary>
    public const int TimeLeft = 340 /* float */, TimeOfDay = 344 /* float */, FixedSetup = 348 /* bool */, Rubber = 349 /* byte */, StepsPerPenalty = 351 /* byte */, StepsPerPoint = 352 /* byte */;
}

/// <summary>What the timing screen knows about a car: one row per car, five times a second.</summary>
internal static class RowAt
{
    public const int Bytes = 584;
    public const int Slot = 0 /* int */, Driver = 4 /* text 32 */, Vehicle = 36 /* text 64 */, Laps = 100 /* short */, Sector = 102 /* sbyte */, Finish = 103 /* sbyte */;
    public const int Distance = 104, BestLap = 144, LastSector1 = 152, LastSector2 = 160, LastLap = 168, Sector1 = 176, Sector2 = 184;
    public const int Stops = 192 /* short */, Penalties = 194 /* short */, IsPlayer = 196 /* bool */, Control = 197 /* sbyte */, InPits = 198 /* bool */, Place = 199 /* byte */;
    public const int Class = 200 /* text 32 */, BehindLeader = 244, LapStart = 256, Position = 264 /* x, y, z */, Speed = 288 /* x, y, z */;
    public const int PitState = 457 /* byte */, Phase = 459 /* byte */, Grid = 460 /* int */, Flag = 504 /* byte */, InGarage = 507 /* bool */;
    public const int PitBox = 524 /* float */, BestLapSector1 = 528 /* float */, BestLapSector2 = 532 /* float */;
    /// <summary>Only LMU.</summary>
    public const int FuelShare = 578 /* byte */;
}

/// <summary>What a car's own instruments say: one row per car, 50 (rFactor 2) or 100 times a second.</summary>
internal static class CarAt
{
    public const int Bytes = 1888;
    public const int Slot = 0 /* int */, Clock = 12, LapStart = 24, Position = 160 /* x, y, z */, Speed = 184 /* x, y, z */, Push = 208 /* x, y, z */;
    public const int Axes = 232 /* 3 rows of x, y, z */, Turning = 304 /* x, y, z */;
    public const int Gear = 352 /* int */, Rpm = 356, WaterTemp = 364, OilTemp = 372, Throttle = 388, Brake = 396, Steering = 404, Clutch = 412, SteeringTorque = 452;
    public const int FrontThird = 460, RearThird = 468, Fuel = 524, Limiter = 532, Overheating = 541 /* bool */, PartLost = 542 /* bool */, Dents = 544 /* 8 bytes */;
    // public const int ImpactClock = 552, ImpactStrength = 560, Sector = 600 /* int */, PitLimiter = 604 /* byte, the switch */, Gears = 605 /* byte */, FrontCompound = 606 /* byte */;  // 270101-164026 CLA
    public const int ImpactClock = 552, ImpactStrength = 560, ImpactPlace = 568 /* x, y, z from the middle of the car */, Sector = 600 /* int */, PitLimiter = 604 /* byte, the switch */, Gears = 605 /* byte */, FrontCompound = 606 /* byte */;  // 270101-164026 CLA
    public const int Tank = 608, FrontCompoundName = 620 /* text 18 */, RearCompoundName = 638 /* text 18 */;
    public const int SeenWheelRange = 660 /* float */, RearBrakeShare = 664, Middle = 680 /* 3 floats */, WheelRange = 692 /* float */;
    /// <summary>rFactor 2's plugin describes the battery 8 bytes too early in its own examples; this is where the game writes it.</summary>
    public const int Battery = 704;
    public const int Wheels = 848;
    /// <summary>Only LMU.</summary>
    public const int DeltaBest = 696, LapInvalid = 745 /* bool */, Abs = 746 /* bool */, TractionControl = 747 /* bool */;
    /// <summary>Only LMU: pairs of bytes, the position and the highest one.</summary>
    public const int Tc = 750, TcSlip = 752, TcCut = 754, AbsMap = 756, MotorMap = 758, Migration = 760, FrontBar = 762, RearBar = 764;
    /// <summary>Only LMU.</summary>
    public const int LimitSteps = 767 /* byte */, Energy = 776 /* float */, Model = 796 /* text 30 */, ClassCode = 826 /* byte */;
}

/// <summary>One of the four wheels at the end of a car's row: left front, right front, left rear, right rear.</summary>
internal static class WheelAt
{
    public const int Bytes = 260;
    public const int Deflection = 0, Height = 8, Force = 16, BrakeTemp = 24, BrakePressure = 32, Rotation = 40, Pressure = 120;
    public const int SurfaceTemp = 128 /* left, middle, right */, Tread = 152, Terrain = 160 /* text 16 */, Surface = 176 /* byte */, Flat = 177 /* bool */, Gone = 178 /* bool */;
    public const int Radius = 179 /* byte, centimetres */, CarcassTemp = 204, InnerTemp = 212 /* left, middle, right */;
    /// <summary>Only LMU.</summary>
    public const int BestTemp = 236 /* float */, Compound = 241 /* byte */;
}
