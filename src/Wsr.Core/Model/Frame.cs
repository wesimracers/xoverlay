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

    public Frame() => Clear();

    public Sim Sim;
    /// <summary>Which yes/no facts this game reports at all.</summary>
    public KnownFacts Known;
    /// <summary>Counts our own readings and never goes back; a gap means missed ones. Not the game's counter: iRacing's restarted in the middle of a recorded race.</summary>
    public long Tick;
    /// <summary>The game's session clock in seconds. It can stall or jump; never divide by its difference unchecked.</summary>
    public double SessionTime = double.NaN;
    /// <summary>Our own steady clock in seconds, for timeouts and ages.</summary>
    public double Clock;
    /// <summary>
    /// The only sign for "forget everything". Another session, event, game or player's car gives another number, also the
    /// clock going back by more than five seconds. A hiccup, a restart of the game or a return to the same session keeps it.
    /// Never 0 while a game runs.
    /// </summary>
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
    /// <summary>While the game shows a replay: session time and session number of the picture, and the car it follows. NaN and -1 otherwise.</summary>
    public double ReplayTime = double.NaN;
    public int ReplaySession = -1, WatchedCar = -1;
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
    /// <summary>The game plays a replay from a file. In a running session there are cars, also while the driver looks at what has been.</summary>
    public bool PlaysFile => Player.InReplay && CarCount == 0;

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
        Known = KnownFacts.None;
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
        ReplayTime = double.NaN;
        ReplaySession = WatchedCar = -1;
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
    /// <summary>Value = seconds to stand or to add.</summary>
    PenaltyGiven,
    PenaltyServed,
    /// <summary>The game reports new damage on this car (LMU's results text, for every car).</summary>
    Damage,
}

public enum PenaltyKind : byte { Unknown, DriveThrough, StopAndGo, TimeAdded, Disqualified }

/// <summary>Something the game itself reported, not a guess of ours.</summary>
public readonly record struct GameReport(GameReportKind Kind, int Car, int Other = -1, float Value = float.NaN, IncidentCause Cause = IncidentCause.Unknown,
    PenaltyKind Penalty = PenaltyKind.Unknown, PenaltyReason Reason = PenaltyReason.Unknown);

/// <summary>One car as the game shows it to everybody.</summary>
public struct CarSample
{
    public static readonly CarSample Unknown = new()
    {
        Spot = TrackSpot.NotInWorld, Lap = -1, LapsCompleted = -1, LapFraction = float.NaN, SimTimeAtPosition = float.NaN,
        TimeBehindLeader = float.NaN, LastLap = float.NaN, BestLap = float.NaN, TyreIndex = -1, Incidents = -1,
        FuelFraction = float.NaN, EnergyFraction = float.NaN, Speed = float.NaN, Rpm = float.NaN, Steering = float.NaN,
        SeenAt = double.NaN, Sector = -1, RunningSectors = Splits.Unknown, LastSectors = Splits.Unknown, BestLapSectors = Splits.Unknown, PitStops = -1,
        X = float.NaN, Z = float.NaN, FastRepairsUsed = -1, TrackLimitPoints = float.NaN, PenaltyCount = -1, Gear = sbyte.MinValue,
    };

    /// <summary>
    /// Session time at which the game measured this car. iRacing: that of the frame. LMU and rFactor 2 publish cars five
    /// times a second, and not at all when a connection is bad: older than a second = grey, no closing speed, no warnings.
    /// </summary>
    public double SeenAt;
    public TrackSpot Spot;
    public bool OnPitRoad;
    /// <summary>The running lap, 1 from the start line on, 0 before it.</summary>
    public int Lap;
    /// <summary>
    /// Laps done as the game counts them, never from crossings of our own: the formation lap crosses the line too. -1 for a
    /// car on track = not over the line at the green flag yet. iRacing reports exactly that; LMU and rFactor 2 say 0 there,
    /// their readers turn it into -1. -1 for a car not in the world = unknown.
    /// </summary>
    public int LapsCompleted;
    /// <summary>
    /// Position along the lap, 0 at the line. NaN when the car is not in the world. LMU's distance can exceed the lap in the pit
    /// lane: until the game has counted the lap it stops below 1. iRacing writes a hair less than 0 at the line: that is 0, only
    /// its -1 means absent.
    /// </summary>
    public float LapFraction;
    /// <summary>The game's own reference time for this car MODEL at this position. Never subtract it between different models.</summary>
    public float SimTimeAtPosition;
    /// <summary>Gap to the overall leader as the game reports it. iRacing updates it only at the line. Races only: elsewhere iRacing puts the fastest lap here. 0 for anybody but the leader, and below 0, is NaN.</summary>
    public float TimeBehindLeader;
    /// <summary>
    /// The newest lap time the game has published. It comes later than the line: in iRacing 1.6 s after <see cref="LapsCompleted"/>
    /// went up, up to 3.7 s in our recordings, in LMU sometimes one update. Until it changes it is still the lap BEFORE.
    /// For a lap that does not count iRacing shows none, or one below <see cref="BestLap"/>, which stays as it was.
    /// </summary>
    public float LastLap;
    public float BestLap;
    /// <summary>
    /// Overall position from 1; 0 when not classified yet. A known place never falls back to 0 within a session: when iRacing
    /// writes -1 for the whole field, or a car is out of range, the reader takes place, laps and lap times from the results text.
    /// </summary>
    public int Position;
    /// <summary>Position in class from 1; 0 when not classified yet.</summary>
    public int ClassPosition;
    /// <summary>The compound as the game tells it, see <see cref="Model.TyreMark"/>. iRacing's can be wrong for a while: <see cref="Race.TyreBook"/> judges it.</summary>
    public char Tyre;
    /// <summary>iRacing tells of a car that it runs, has left or is disqualified, never that it has finished.</summary>
    public CarOutcome Outcome;
    /// <summary>Stops so far as the game counts them (LMU, rFactor 2), else -1.</summary>
    public int PitStops;
    /// <summary>Timing sector the car is in, from 0; -1 = the game does not say (iRacing: from SectorStarts).</summary>
    public sbyte Sector;
    /// <summary>The game's own sector times (LMU, rFactor 2). NaN in iRacing: worked out from SectorStarts.</summary>
    public Splits RunningSectors, LastSectors, BestLapSectors;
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
    /// <summary>Virtual energy left, only in LMU. NaN until the car has shown a value above 0 once: a car without virtual energy reads 0 all the time.</summary>
    public float EnergyFraction;
    /// <summary>iRacing does not publish it for rivals: its reader works it out from position, time and track length over the last half second.</summary>
    public float Speed;
    public float Rpm;
    /// <summary>-1 reverse, 0 neutral, <see cref="sbyte.MinValue"/> unknown.</summary>
    public sbyte Gear;
    public float Steering;
    /// <summary>World position in metres (LMU, rFactor 2), for the track map.</summary>
    public float X, Z;

    public readonly bool InWorld => Spot != TrackSpot.NotInWorld && LapFraction is >= 0 and <= 1;
    /// <summary>
    /// The place is stopped just below 1 and says nothing: the car may be well behind the line already. LMU's reader does that
    /// in the pit lane and while the counter is late, iRacing's for a car a hair before the line.
    /// </summary>
    public readonly bool HeldAtLine => LapFraction is > 0.99999f and < 1;
    /// <summary>Laps by which the count of iRacing does not fit to the place where the car is. <see cref="Race.RaceState"/> works it out.</summary>
    internal sbyte Miscount;
    /// <summary>Distance raced in laps: the one number to order cars by. Goes on over the line without a jump, negative before the start, NaN when not in the world.</summary>
    public readonly double RaceDistance => InWorld ? LapsCompleted + Miscount + (double)LapFraction : double.NaN;
}

/// <summary>Times of sector 1 and 2, each for itself (LMU and rFactor 2 add them up: the reader takes them apart). Sector 3 = lap - One - Two.</summary>
public readonly record struct Splits(float One, float Two)
{
    public static readonly Splits Unknown = new(float.NaN, float.NaN);
}

/// <summary>
/// Everything only the player's own car publishes. While the car is not in the world all of it is unknown: iRacing writes 0
/// there, and 0 litres followed by 89 would look like a stop. Only what iRacing has measured on the tyres last stays known.
/// </summary>
public sealed class PlayerSample
{
    public const int Zones = 12, Wheels = 4, FastSlices = 6;

    /// <summary>The driver is in the car and driving (not garage, not spectating, not replay).</summary>
    public bool Driving;
    public bool InGarage, InReplay;
    /// <summary>
    /// The setup may be on the screen. The garage cover for viewers hangs on it, so when in doubt it is true: LMU and
    /// rFactor 2 do not tell their menu pages apart, there it is true whenever the driver is not in the car and no replay runs.
    /// </summary>
    public bool GarageScreenVisible;
    /// <summary>The driver pressed the game's own "mark" button.</summary>
    public bool DriverMark;

    public float Throttle, Brake, ClutchPedal, Handbrake;
    /// <summary>Steering wheel angle in radians, positive to the left, and the largest angle to one side (NaN when the game gives 0 or less).</summary>
    public float Steering, SteeringLock;
    public sbyte Gear;
    public float Rpm;
    /// <summary>Revs at which the lights of the game say "shift" in this gear, NaN when it does not tell: then <see cref="PlayerCarInfo.ShiftRpm"/>.</summary>
    public float ShiftRpm;
    public float Speed;
    /// <summary>Speed along the car and sideways (positive to the left). Together they give the slip angle without guessing.</summary>
    public float ForwardSpeed, SideSpeed;
    public float SteeringTorque;
    public float YawRate, Pitch, Roll;
    /// <summary>As a sensor in the car feels them, gravity included: VertAccel is about 9.8 when standing. A reader whose game leaves gravity out adds it.</summary>
    public float LatAccel, LongAccel, VertAccel;
    /// <summary>Direction the car points, radians clockwise from north.</summary>
    public float Heading;
    public bool AbsActive, TractionControlActive, PitLimiter;
    public float CurrentLapTime;
    /// <summary>The game's live delta to the driver's best lap, NaN when not valid.</summary>
    public float DeltaToBest;

    public float FuelLitres, FuelFraction, FuelUseKgPerHour;
    public float EnergyFraction, BatteryFraction;
    public readonly float[] Controls = new float[(int)InCarControl.Count];
    /// <summary>Highest value of each control where the game says it (LMU), else NaN.</summary>
    public readonly float[] ControlMax = new float[(int)InCarControl.Count];

    /// <summary>Order LF, RF, LR, RR; each left, middle, right seen from behind the car.</summary>
    public readonly float[] CarcassTemp = new float[Zones], SurfaceTemp = new float[Zones];
    /// <summary>Tread left, 0..1, same order.</summary>
    public readonly float[] TyreWear = new float[Zones];
    /// <summary>Hot pressure now, kPa. NaN in iRacing: it only publishes the cold value from the garage.</summary>
    public readonly float[] TyrePressure = new float[Wheels];
    public readonly float[] TyreDistance = new float[Wheels];
    /// <summary>What each wheel runs on, when the game says so. iRacing knows it for one place under the car: all four are the same there.</summary>
    public readonly GroundKind[] Ground = new GroundKind[Wheels];
    /// <summary>Spring or pushrod force in newtons (LMU, rFactor 2).</summary>
    public readonly float[] SuspensionForce = new float[Wheels];
    /// <summary>Best working temperature of the fitted tyre when the game publishes it.</summary>
    public float OptimalTyreTemp;
    public readonly float[] BrakeTemp = new float[Wheels];
    /// <summary>Share of the highest pressure seen on this car, 0..1: the games use different units.</summary>
    public readonly float[] BrakePressure = new float[Wheels];
    /// <summary>Metres, order LF, RF, LR, RR.</summary>
    public readonly float[] RideHeight = new float[Wheels], ShockDeflection = new float[Wheels], ShockVelocity = new float[Wheels];
    public float FrontHeaveDeflection, RearHeaveDeflection;
    /// <summary>Height of the splitter in metres (iRacing telemetry files only).</summary>
    public float SplitterHeight;
    /// <summary>Speed of the tread in m/s: rotation times learned radius in LMU and rFactor 2, telemetry files only in iRacing.</summary>
    public readonly float[] WheelSpeed = new float[Wheels];
    /// <summary>Six slices of the last tick (360 Hz). <see cref="HasFastData"/> tells whether they are filled.</summary>
    public readonly float[] FastVertAccel = new float[FastSlices], FastShockVelocity = new float[Wheels * FastSlices];
    public bool HasFastData;

    /// <summary>Incident points of the driver and of the whole team, -1 unknown.</summary>
    public int Incidents, TeamIncidents;
    /// <summary>iRacing says it itself. The LMU and rFactor 2 readers work it out from the positions of the cars.</summary>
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
    public CarTrouble Trouble;
    /// <summary>LMU and rFactor 2: when something last hit the car, on the clock of the session, and where, in metres from the middle of the car. NaN when nothing has, or the game does not say.</summary>
    public float ImpactAt, ImpactRight, ImpactForward;
    /// <summary>LMU and rFactor 2: how badly the body is dented at its eight places, four bits for each: 0 not, 1 a little, 2 a lot. Which one is which place the game does not say.</summary>
    public int Dents;
    public float WaterTemp, OilTemp;
    /// <summary>Full sets of dry tyres left, -1 = no limit or unknown.</summary>
    public int TyreSetsLeft;
    /// <summary>-1 = no limit or unknown.</summary>
    public int FastRepairsLeft;

    public PlayerSample() => Clear();

    public float Control(InCarControl control) => Controls[(int)control];

    public void Clear()
    {
        Driving = InGarage = GarageScreenVisible = InReplay = DriverMark = false;
        AbsActive = TractionControlActive = PitLimiter = HasFastData = InPitStall = PitServiceActive = false;
        RepairNeeded = OptionalRepairNeeded = LapInvalid = false;
        Gear = 0;
        Throttle = Brake = ClutchPedal = Handbrake = Steering = SteeringLock = Rpm = ShiftRpm = Speed = float.NaN;
        ForwardSpeed = SideSpeed = SteeringTorque = OptimalTyreTemp = float.NaN;
        YawRate = LatAccel = LongAccel = VertAccel = Pitch = Roll = Heading = CurrentLapTime = DeltaToBest = float.NaN;
        FuelLitres = FuelFraction = FuelUseKgPerHour = EnergyFraction = BatteryFraction = float.NaN;
        SplitterHeight = FrontHeaveDeflection = RearHeaveDeflection = PitFuelRequest = RepairSeconds = OptionalRepairSeconds = TowSeconds = float.NaN;
        Incidents = TeamIncidents = PitTyreRequest = FastRepairsLeft = TyreSetsLeft = -1;
        WaterTemp = OilTemp = float.NaN;
        Trouble = CarTrouble.None;
        (ImpactAt, ImpactRight, ImpactForward, Dents) = (float.NaN, float.NaN, float.NaN, 0);
        Beside = SideBySide.Unknown;
        StallStatus = PitStallStatus.None;
        PitRequest = PitService.None;
        foreach (var values in (ReadOnlySpan<float[]>)[Controls, ControlMax, CarcassTemp, SurfaceTemp, TyreWear, TyrePressure, TyreDistance,
                     BrakeTemp, BrakePressure, RideHeight, ShockDeflection, ShockVelocity, WheelSpeed, SuspensionForce, FastVertAccel, FastShockVelocity])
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
        Humidity = float.NaN, AirDensity = float.NaN, Fog = float.NaN, Rubber = float.NaN, SunHeight = float.NaN, SunFrom = float.NaN,
    };

    public float AirTemp, TrackTemp;
    /// <summary>0 unknown, 1 dry, 2 mostly dry, 3 very lightly wet, 4 lightly wet, 5 moderately wet, 6 very wet, 7 extremely wet.</summary>
    public byte Wetness;
    /// <summary>From this step on the road counts as wet: cars slide at other places then, brake elsewhere, and passing costs something else.</summary>
    public const byte WetFrom = 3;
    public readonly bool IsWet => Wetness >= WetFrom;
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
    /// <summary>Height of the sun above the horizon and the direction it stands in, clockwise from north, radians (iRacing).</summary>
    public float SunHeight, SunFrom;
}

/// <summary>What the game says about its own smoothness. Used to prove we do not disturb it.</summary>
public struct MachineSample
{
    public static readonly MachineSample Unknown = new() { FrameRate = float.NaN, CpuMain = float.NaN, CpuPhysics = float.NaN, Gpu = float.NaN, PageFaults = float.NaN, ClockSkew = float.NaN };

    public float FrameRate, CpuMain, CpuPhysics, Gpu, PageFaults, ClockSkew;
}
