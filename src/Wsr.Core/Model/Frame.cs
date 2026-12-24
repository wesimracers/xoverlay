namespace Wsr.Core.Model;

/// <summary>
/// One reading of the game, in the same units for every sim. The reader owns two frames and reuses them, so nothing
/// here may be kept across steps. Unknown numbers are <see cref="float.NaN"/>, unknown integers are -1 unless noted.
/// Units: metres, seconds, m/s, m/s2, radians, litres, kilograms, kPa, degrees Celsius, fractions 0..1.
/// Signs: steering, yaw rate and lateral acceleration are positive when the car turns LEFT; longitudinal
/// acceleration is positive when the car speeds up.
/// </summary>
public sealed class Frame
{
    public const int MaxCars = 128, MaxReports = 32;

    public Sim Sim;
    /// <summary>Counts every new reading. A gap means missed readings; a smaller value means a new session.</summary>
    public long Tick;
    /// <summary>The game's session clock in seconds. It can stall or jump; never divide by its difference unchecked.</summary>
    public double SessionTime = double.NaN;
    /// <summary>Our own steady clock in seconds, for timeouts and ages.</summary>
    public double Clock;
    /// <summary>Changes whenever a different session, event or car is loaded.</summary>
    public long SessionId;
    /// <summary>Index into <see cref="RaceInfo.Sessions"/>.</summary>
    public int SessionIndex = -1;
    public SessionPhase Phase;
    /// <summary>Seconds until the session clock ends. NaN when unlimited, not started or no longer meaningful.</summary>
    public double TimeRemaining = double.NaN;
    /// <summary>Lap limit of the session, or -1 when it has none.</summary>
    public int LapLimit = -1;
    /// <summary>Time of day in the game, seconds after midnight.</summary>
    public float TimeOfDay = float.NaN;
    public TrackFlags Flags;
    public bool PitsOpen = true;
    public int PlayerIndex = -1;
    /// <summary>One more than the highest used index in <see cref="Cars"/>.</summary>
    public int CarCount;
    public readonly CarSample[] Cars = new CarSample[MaxCars];
    public readonly PlayerSample Player = new();
    /// <summary>Things the game reported since the last reading: incidents, penalties, cuts. Only the first <see cref="ReportCount"/> are valid.</summary>
    public readonly GameReport[] Reports = new GameReport[MaxReports];
    public int ReportCount;
    public WeatherSample Weather = WeatherSample.Unknown;
    public MachineSample Machine = MachineSample.Unknown;

    public bool HasPlayer => (uint)PlayerIndex < (uint)CarCount;

    public ref CarSample PlayerCar => ref Cars[PlayerIndex];

    /// <summary>Adds a report; when the list is full the newest one is dropped.</summary>
    public void Report(in GameReport report)
    {
        if (ReportCount < MaxReports) Reports[ReportCount++] = report;
    }

    /// <summary>Back to "nothing known", keeping the buffers.</summary>
    public void Clear()
    {
        ReportCount = 0;
        Sim = Sim.None;
        Tick = 0;
        SessionTime = double.NaN;
        Clock = 0;
        SessionId = 0;
        SessionIndex = -1;
        Phase = SessionPhase.Unknown;
        TimeRemaining = double.NaN;
        LapLimit = -1;
        TimeOfDay = float.NaN;
        Flags = TrackFlags.None;
        PitsOpen = true;
        PlayerIndex = -1;
        CarCount = 0;
        Array.Fill(Cars, CarSample.Unknown);
        Player.Clear();
        Weather = WeatherSample.Unknown;
        Machine = MachineSample.Unknown;
    }
}

public enum GameReportKind : byte
{
    /// <summary>Incident points for a car. Value = points added.</summary>
    Incident,
    /// <summary>Two cars touched, or a car touched the scenery (<see cref="GameReport.Other"/> = -1). Value = strength when known.</summary>
    Contact,
    /// <summary>Track limits exceeded. Value = points added, NaN when unknown.</summary>
    TrackLimits,
    PenaltyGiven,
    PenaltyServed,
}

public enum PenaltyKind : byte { Unknown, DriveThrough, StopAndGo, TimeAdded, Disqualified }

/// <summary>Something the game itself reported, not a guess of ours.</summary>
public readonly record struct GameReport(GameReportKind Kind, int Car, int Other = -1, float Value = float.NaN, IncidentCause Cause = IncidentCause.Unknown, PenaltyKind Penalty = PenaltyKind.Unknown);

/// <summary>One car as the game shows it to everybody.</summary>
public struct CarSample
{
    public static readonly CarSample Unknown = new()
    {
        Spot = TrackSpot.NotInWorld, Lap = -1, LapsCompleted = -1, LapFraction = float.NaN, SimTimeAtPosition = float.NaN,
        TimeBehindLeader = float.NaN, LastLap = float.NaN, BestLap = float.NaN, TyreIndex = -1, Incidents = -1,
        FuelFraction = float.NaN, EnergyFraction = float.NaN, Speed = float.NaN, Rpm = float.NaN, Steering = float.NaN,
        X = float.NaN, Z = float.NaN, FastRepairsUsed = -1, TrackLimitPoints = float.NaN, PenaltyCount = -1, Gear = sbyte.MinValue,
    };

    public TrackSpot Spot;
    public bool OnPitRoad;
    public int Lap;
    public int LapsCompleted;
    /// <summary>Position along the lap, 0 at the line. NaN when the car is not in the world.</summary>
    public float LapFraction;
    /// <summary>The game's own reference time for this car MODEL at this position. Never subtract it between different models.</summary>
    public float SimTimeAtPosition;
    /// <summary>Gap to the overall leader as the game reports it. iRacing updates it only at the line.</summary>
    public float TimeBehindLeader;
    public float LastLap;
    public float BestLap;
    /// <summary>Overall position from 1; 0 when not classified yet.</summary>
    public int Position;
    /// <summary>Position in class from 1; 0 when not classified yet.</summary>
    public int ClassPosition;
    public TyreKind Tyre;
    /// <summary>What a tyre column shows: 'S', 'M', 'H', 'W', 'D' when only "dry" is known, '\0' when unknown.</summary>
    public char TyreMark;
    /// <summary>The game's own compound number.</summary>
    public int TyreIndex;
    public CarFlags Flags;
    /// <summary>Incident points when the game publishes them for this car, else -1.</summary>
    public int Incidents;
    public int FastRepairsUsed;
    /// <summary>Track-limit points (LMU), NaN when the game has none.</summary>
    public float TrackLimitPoints;
    public int PenaltyCount;
    /// <summary>Fuel left as a fraction of the tank, only where the game publishes it for rivals (LMU).</summary>
    public float FuelFraction;
    /// <summary>Virtual energy left, only in LMU.</summary>
    public float EnergyFraction;
    public float Speed;
    public float Rpm;
    /// <summary>-1 reverse, 0 neutral, <see cref="sbyte.MinValue"/> unknown.</summary>
    public sbyte Gear;
    public float Steering;
    /// <summary>World position in metres (LMU, rFactor 2), for the track map.</summary>
    public float X, Z;

    public readonly bool InWorld => Spot != TrackSpot.NotInWorld && !float.IsNaN(LapFraction);
}

/// <summary>Everything only the player's own car publishes.</summary>
public sealed class PlayerSample
{
    public const int Zones = 12, Wheels = 4, FastSlices = 6;

    /// <summary>The driver is in the car and driving (not garage, not spectating, not replay).</summary>
    public bool Driving;
    public bool InGarage, GarageScreenVisible, InReplay;
    /// <summary>The driver pressed the game's own "mark" button.</summary>
    public bool DriverMark;

    public float Throttle, Brake, ClutchPedal, Handbrake;
    /// <summary>Steering wheel angle in radians, positive to the left, and the wheel's lock.</summary>
    public float Steering, SteeringLock;
    public sbyte Gear;
    public float Rpm;
    public float Speed;
    /// <summary>Speed along the car and sideways (positive to the left). Together they give the slip angle without guessing.</summary>
    public float ForwardSpeed, SideSpeed;
    public float SteeringTorque;
    public float YawRate, LatAccel, LongAccel, VertAccel, Pitch, Roll;
    /// <summary>Direction the car points, radians clockwise from north.</summary>
    public float Heading;
    public bool AbsActive, TractionControlActive, PitLimiter;
    public float CurrentLapTime;
    /// <summary>The game's live delta to the driver's best lap, NaN when not valid.</summary>
    public float DeltaToBest;

    public float FuelLitres, FuelFraction, FuelUseKgPerHour;
    public float EnergyFraction, BatteryFraction;
    public readonly float[] Controls = new float[(int)InCarControl.Count];

    /// <summary>Order LF, RF, LR, RR; each left, middle, right seen from behind the car.</summary>
    public readonly float[] CarcassTemp = new float[Zones], SurfaceTemp = new float[Zones];
    /// <summary>Tread left, 0..1, same order.</summary>
    public readonly float[] TyreWear = new float[Zones];
    public readonly float[] TyrePressure = new float[Wheels], TyreDistance = new float[Wheels];
    /// <summary>What each wheel runs on, when the game says so.</summary>
    public readonly GroundKind[] Ground = new GroundKind[Wheels];
    /// <summary>Spring or pushrod force in newtons (LMU, rFactor 2).</summary>
    public readonly float[] SuspensionForce = new float[Wheels];
    /// <summary>Best working temperature of the fitted tyre when the game publishes it.</summary>
    public float OptimalTyreTemp;
    public readonly float[] BrakeTemp = new float[Wheels], BrakePressure = new float[Wheels];
    /// <summary>Metres, order LF, RF, LR, RR.</summary>
    public readonly float[] RideHeight = new float[Wheels], ShockDeflection = new float[Wheels], ShockVelocity = new float[Wheels];
    public float FrontHeaveDeflection, RearHeaveDeflection;
    /// <summary>Six slices of the last tick (360 Hz). <see cref="HasFastData"/> tells whether they are filled.</summary>
    public readonly float[] FastVertAccel = new float[FastSlices], FastShockVelocity = new float[Wheels * FastSlices];
    public bool HasFastData;

    /// <summary>Incident points of the driver and of the whole team, -1 unknown.</summary>
    public int Incidents, TeamIncidents;
    public SideBySide Beside;

    public bool InPitStall, PitServiceActive;
    public PitStallStatus StallStatus;
    public PitService PitRequest;
    public float PitFuelRequest;
    public int PitTyreRequest;
    public float RepairSeconds, OptionalRepairSeconds, TowSeconds;
    /// <summary>The current lap will not count.</summary>
    public bool LapInvalid;
    public bool RepairNeeded, OptionalRepairNeeded;
    public int FastRepairsLeft;

    public PlayerSample() => Clear();

    public float Control(InCarControl control) => Controls[(int)control];

    public void Clear()
    {
        Driving = InGarage = GarageScreenVisible = InReplay = DriverMark = false;
        AbsActive = TractionControlActive = PitLimiter = HasFastData = InPitStall = PitServiceActive = false;
        RepairNeeded = OptionalRepairNeeded = LapInvalid = false;
        Gear = 0;
        Throttle = Brake = ClutchPedal = Handbrake = Steering = SteeringLock = Rpm = Speed = float.NaN;
        ForwardSpeed = SideSpeed = SteeringTorque = OptimalTyreTemp = float.NaN;
        YawRate = LatAccel = LongAccel = VertAccel = Pitch = Roll = Heading = CurrentLapTime = DeltaToBest = float.NaN;
        FuelLitres = FuelFraction = FuelUseKgPerHour = EnergyFraction = BatteryFraction = float.NaN;
        FrontHeaveDeflection = RearHeaveDeflection = PitFuelRequest = RepairSeconds = OptionalRepairSeconds = TowSeconds = float.NaN;
        Incidents = TeamIncidents = PitTyreRequest = FastRepairsLeft = -1;
        Beside = SideBySide.Unknown;
        StallStatus = PitStallStatus.None;
        PitRequest = PitService.None;
        foreach (var values in (ReadOnlySpan<float[]>)[Controls, CarcassTemp, SurfaceTemp, TyreWear, TyrePressure, TyreDistance,
                     BrakeTemp, BrakePressure, RideHeight, ShockDeflection, ShockVelocity, SuspensionForce, FastVertAccel, FastShockVelocity])
            Array.Fill(values, float.NaN);
        Array.Fill(Ground, GroundKind.Unknown);
    }
}

/// <summary>Weather at the track. Wetness uses iRacing's seven steps because they are the finest available.</summary>
public struct WeatherSample
{
    public static readonly WeatherSample Unknown = new()
    {
        AirTemp = float.NaN, TrackTemp = float.NaN, Rain = float.NaN, WindSpeed = float.NaN, WindFrom = float.NaN,
        Humidity = float.NaN, AirDensity = float.NaN, Fog = float.NaN, Rubber = float.NaN,
    };

    public float AirTemp, TrackTemp;
    /// <summary>0 unknown, 1 dry, 2 mostly dry, 3 very lightly wet, 4 lightly wet, 5 moderately wet, 6 very wet, 7 extremely wet.</summary>
    public byte Wetness;
    /// <summary>Race control allows wet tyres.</summary>
    public bool DeclaredWet;
    /// <summary>Rain intensity 0..1.</summary>
    public float Rain;
    public float WindSpeed;
    /// <summary>Direction the wind comes FROM, radians clockwise from north.</summary>
    public float WindFrom;
    public float Humidity, AirDensity, Fog;
    /// <summary>Rubber on the racing line 0..1 where the game publishes a number.</summary>
    public float Rubber;
}

/// <summary>What the game says about its own smoothness. Used to prove we do not disturb it.</summary>
public struct MachineSample
{
    public static readonly MachineSample Unknown = new() { FrameRate = float.NaN, CpuMain = float.NaN, CpuPhysics = float.NaN, Gpu = float.NaN, PageFaults = float.NaN, ClockSkew = float.NaN };

    public float FrameRate, CpuMain, CpuPhysics, Gpu, PageFaults, ClockSkew;
}
