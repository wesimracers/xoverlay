using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// Turns one row of iRacing's memory into a frame. What the game leaves out, or fills with 0 or -1 instead, stays unknown.
/// It remembers only what a single row cannot tell: places the game forgets for a while, the speed of the others, what an incident was.
/// </summary>
internal sealed class RowReader
{
    private const double NoTimeLimit = 604_000;
    private const int NoLapLimit = 32_767, NoLimit = 255, Racing = 4;
    /// <summary>Out of the car iRacing shows everything through its replay, up to 20 seconds late. Only pictures older than this are a replay.</summary>
    private const int LiveView = 25 * 60;
    /// <summary>The spotter's "nobody beside you" is worth nothing in the first seconds after the start and with a car closer than this, in metres.</summary>
    private const double SpotterSleeps = 11, CarLength = 5;
    /// <summary>In the first lap everybody seems to be this close behind the leader.</summary>
    private const double FirstGap = 0.1;
    /// <summary>Seconds after the line in which the game's own lap clock cannot be trusted.</summary>
    private const float OldLapClock = 5;
    private const float LineAhead = 0.9999999f;
    /// <summary>In place of the number of a session while a replay file is open.</summary>
    private const long ReplayFile = 1;
    /// <summary>iRacing's replays have so many. Its clock takes uneven steps in them, the pictures do not.</summary>
    private const double PicturesPerSecond = 60;
    /// <summary>A share of the lap: from here to the line no car needs longer than from one row to the next, also when the replay runs sixteen times as fast.</summary>
    private const float NearLine = 0.98f;
    /// <summary>Metres per second.</summary>
    private const double Fastest = 100;
    private static readonly string[] Wheels = ["LF", "RF", "LR", "RR"];
    private static readonly string[] Carcass = Each("tempCL", "tempCM", "tempCR"), Tread = Each("wearL", "wearM", "wearR"), Distance = Each("odometer"), BrakePressure = Each("brakeLinePress"),
        Shock = Each("shockDefl"), ShockSpeed = Each("shockVel"), FastShockSpeed = Each("shockVel_ST"), Rumble = [.. Wheels.Select(wheel => $"Tire{wheel}_RumblePitch")];

    /// <summary>The game tells the names of the compounds only for the player's car. Sports cars have one dry tyre and then the wet one.</summary>
    public static readonly char[] UsualTyres = ['D', 'W'];

    /// <summary>What the names say. On some cars they mislead, then <see cref="CarFacts.ControlNames"/> knows better. "dcBrakeMisc" says nothing, so it is not here.</summary>
    private static readonly (string Name, InCarControl Control)[] UsualControls =
    [
        ("dcBrakeBias", InCarControl.BrakeBias), ("dcBrakeBiasFine", InCarControl.BrakeBiasFine), ("dcPeakBrakeBias", InCarControl.RearBrakeValve), ("dcABS", InCarControl.Abs),
        ("dcTractionControl", InCarControl.TractionControl), ("dcTractionControl2", InCarControl.TractionControl2), ("dcTractionControl3", InCarControl.TractionControl3),
        ("dcTractionControl4", InCarControl.TractionControl4), ("dcThrottleShape", InCarControl.ThrottleShape), ("dcEnginePower", InCarControl.EngineMap),
        ("dcEngineBraking", InCarControl.EngineBraking), ("dcFuelMixture", InCarControl.FuelMixture), ("dcAntiRollFront", InCarControl.AntiRollFront),
        ("dcAntiRollRear", InCarControl.AntiRollRear), ("dcDiffEntry", InCarControl.DiffEntry), ("dcDiffMiddle", InCarControl.DiffMiddle), ("dcDiffExit", InCarControl.DiffExit),
        ("dcDiffPreload", InCarControl.DiffPreload), ("dcWeightJackerRight", InCarControl.WeightJacker), ("dcPowerSteering", InCarControl.PowerSteering),
        ("dcBoostLevel", InCarControl.BoostLevel), ("dcMGUKDeployMode", InCarControl.HybridMode), ("dcMGUKRegenGain", InCarControl.HybridRegen), ("dcLaunchRPM", InCarControl.LaunchRpm),
    ];

    private readonly SpeedFromPlace _speeds = new();
    private readonly IncidentWatch _incidents = new();
    private readonly (int Place, int ClassPlace)[] _places = new (int, int)[Frame.MaxCars];
    private readonly long[] _entries = new long[Frame.MaxCars];
    private readonly IReadOnlyList<char>[] _tyres = new IReadOnlyList<char>[Frame.MaxCars];
    private RaceInfo _info = RaceInfo.Empty;
    private (string Name, InCarControl Control)[] _controls = UsualControls;
    private CarFacts? _car;
    private double _greenAt, _lineAt;
    private float _hardestBrake;
    private int _ownLaps;
    private uint _pitFlags, _calmPitFlags;
    private bool _inCar, _absSeen;
    /// <summary>For a replay from a file: laps and place of every car in the picture before, that picture itself, and when the green flag came in each session, where it was seen.</summary>
    private readonly (int Laps, float Place)[] _pictured = new (int, float)[Frame.MaxCars];
    private double _picturedAt;
    private (SessionPhase Phase, double Time, int Session) _before;
    private readonly Dictionary<int, double> _flagAt = [];
    /// <summary>Whom the game named as the driver of the car when the player last drove it himself.</summary>
    private long _driver;

    private static string[] Each(params string[] parts) => [.. Wheels.SelectMany(wheel => parts.Select(part => wheel + part))];

    /// <summary>Another session: nothing of the old one may live on.</summary>
    public void Forget()
    {
        _speeds.Forget();
        _incidents.Forget();
        Array.Clear(_places);
        Array.Clear(_entries);
        ForgetPictures();
        (_greenAt, _lineAt, _hardestBrake, _ownLaps, _inCar, _absSeen, _driver) = (double.NaN, double.NaN, 0, int.MinValue, false, false, -1);
        _info = RaceInfo.Empty;
    }

    /// <summary>Another replay, or none any more.</summary>
    public void ForgetPictures()
    {
        Array.Clear(_pictured);
        (_picturedAt, _before, _info) = (double.NaN, default, RaceInfo.Empty);
        _flagAt.Clear();
        _speeds.Forget();
    }

    public void Fill(Frame frame, in Row row, RaceInfo info, SessionFacts facts)
    {
        if (!ReferenceEquals(info, _info)) Learn(info, facts.Car);
        frame.Clear();
        frame.Sim = Sim.IRacing;
        var time = row.Double("SessionTime");
        frame.SessionId = info.SessionId;
        frame.SessionTime = time;
        frame.SessionIndex = row.Whole("SessionNum");
        frame.TimeOfDay = row.Single("SessionTimeOfDay");
        frame.PitsOpen = !row.Has("PitsOpen") || row.Yes("PitsOpen");
        var session = info.Session(frame.SessionIndex);
        // var isRace = info.Session(frame.SessionIndex)?.Kind == SessionKind.Race;  // 261226-111726 CLA
        var isRace = session?.Kind == SessionKind.Race;  // 261226-111726 CLA
        FillPhase(frame, row, time, isRace);
        var me = row.Whole("PlayerCarIdx");
        if (info.Driver(me) is { IsSpectator: false }) frame.PlayerIndex = me;
        // The first row in the car still carries values from before: a lap position of 0, every pit service switched on.
        var inCar = row.Yes("IsOnTrack");
        var player = frame.Player;
        FillPlace(frame, row);
        // What was measured last stays there for a driver who gets out. After the flag that is the only moment to see it.
        Copy(row, Carcass, player.CarcassTemp);
        Copy(row, Tread, player.TyreWear);
        var drives = inCar && _inCar;
        _inCar = inCar;
        if (drives) FillCar(frame, row, time);
        // Who gets out in his box still sees the crew work, as long as no teammate sits in the car.
        var driver = info.Driver(me)?.DriverId ?? 0;
        if (drives) _driver = driver;
        if (drives || (!inCar && driver == _driver && row.Yes("PlayerCarInPitStall"))) FillPitStop(frame, row);
        player.Incidents = row.Whole("PlayerCarMyIncidentCount");
        player.TeamIncidents = row.Whole("PlayerCarTeamIncidentCount");
        player.TowSeconds = row.Single("PlayerCarTowTime");
        _incidents.Follow(frame, me, time, player.Incidents, row.Whole("PlayerIncidents", 0));
        // FillSpotter(frame, row, FillCars(frame, row, info, facts, isRace));  // 261226-111726 CLA
        FillSpotter(frame, row, FillCars(frame, row, info, facts, isRace, session is { Alone: true }));  // 261226-111726 CLA
        FillSurroundings(frame, row);
    }

    private void Learn(RaceInfo info, CarFacts? car)
    {
        var mine = info.PlayerCar;
        for (var i = 0; i < _entries.Length; i++)
        {
            var driver = info.Driver(i);
            _tyres[i] = mine.TyreMarks.Count > 0 && driver?.CarPath == mine.Path ? mine.TyreMarks : UsualTyres;
            if (driver is null || driver.EntryId == _entries[i]) continue;
            (_entries[i], _places[i]) = (driver.EntryId, default);
        }
        if (!ReferenceEquals(car, _car))
        {
            _car = car;
            _controls = car is null ? UsualControls : [.. UsualControls.Where(usual => !car.ControlNames.ContainsKey(usual.Name)), .. car.ControlNames.Select(named => (named.Key, named.Value))];
        }
        _info = info;
    }

    private void FillPhase(Frame frame, in Row row, double time, bool isRace)
    {
        var state = row.Whole("SessionState");
        frame.Phase = state switch
        {
            1 => SessionPhase.Garage, 2 => SessionPhase.WarmUp, 3 => SessionPhase.Formation, Racing => SessionPhase.Racing, 5 => SessionPhase.Checkered, 6 => SessionPhase.CoolDown,
            _ => SessionPhase.Unknown,
        };
        if (state != Racing) _greenAt = double.NaN;
        else if (double.IsNaN(_greenAt)) _greenAt = time;
        // Before the start and after the end the same clock counts something else.
        if (state == Racing && row.Double("SessionTimeRemain") is >= 0 and < NoTimeLimit and var left) frame.TimeRemaining = left;
        if (row.Whole("SessionLapsTotal") is > 0 and < NoLapLimit and var laps) frame.LapLimit = laps;
        var flags = row.Bits("SessionFlags");
        frame.Flags = One(0x1, TrackFlags.Checkered) | One(0x2, TrackFlags.White) | One(0x4, TrackFlags.Green) | One(0x108, TrackFlags.Yellow) | One(0x10, TrackFlags.Red) | One(0x20, TrackFlags.Blue)
            | One(0x40, TrackFlags.Debris) | One(0xC000, TrackFlags.Caution) | One(0x20000000, TrackFlags.StartReady) | One(0x40000000, TrackFlags.StartSet) | One(0x80000000, TrackFlags.StartGo);
        // iRacing leaves "one lap to green" standing through whole practice and qualifying sessions.
        if (isRace && (state == 3 || (flags & 0xC000) != 0)) frame.Flags |= One(0x200, TrackFlags.OneToGreen);

        TrackFlags One(uint bits, TrackFlags flag) => (flags & bits) != 0 ? flag : TrackFlags.None;
    }

    private static void FillPlace(Frame frame, in Row row)
    {
        var player = frame.Player;
        player.InGarage = row.Yes("IsInGarage");
        player.GarageScreenVisible = row.Yes("IsGarageVisible");
        player.DriverMark = row.Yes("DriverMarker");
        var shown = row.Whole("ReplaySessionNum");
        player.InReplay = row.Yes("IsReplayPlaying") && (row.Whole("ReplayFrameNumEnd", 0) > LiveView || shown != frame.SessionIndex);
        if (player.InReplay) FillMoment(frame, row);
    }

    private static void FillMoment(Frame frame, in Row row)
    {
        frame.ReplayTime = row.Double("ReplaySessionTime");
        frame.ReplaySession = row.Whole("ReplaySessionNum");
        frame.WatchedCar = row.Whole("CamCarIdx");
    }

    /// <summary>
    /// A replay opened from a file: no session runs, and nobody takes its cars for real ones. The number is another one than
    /// that of every session, so the last one is over; when the driver comes back to it, its recording brings it back.
    /// </summary>
    public void FillReplay(Frame frame, in Row row)
    {
        frame.Clear();
        (frame.Sim, frame.SessionId, frame.Player.InReplay) = (Sim.IRacing, ReplayFile, true);
        FillMoment(frame, row);
    }

    /// <summary>
    /// All cars at the moment in the picture of a replay from a file, as if somebody had come into that session just now. Clock, state of the session
    /// and the lists with one value per car go with the picture. Pedals, gear and engine do too, for the car of the driver who saved the file. Flags,
    /// estimated times, tank and tyres are dead: they are 0 or never change.
    /// </summary>
    /// <param name="facts">Without the results: those are of the end of the race, whatever the picture shows.</param>
    public void FillPicture(Frame frame, in Row row, RaceInfo info, SessionFacts facts)
    {
        if (!ReferenceEquals(info, _info)) Learn(info, facts.Car);
        frame.Clear();
        (frame.Sim, frame.SessionId, frame.SessionTime, frame.SessionIndex) = (Sim.IRacing, info.SessionId, row.Double("SessionTime"), row.Whole("SessionNum"));
        (frame.TimeOfDay, frame.Player.InReplay) = (row.Single("SessionTimeOfDay"), true);
        FillMoment(frame, row);
        var session = info.Session(frame.SessionIndex);
        var isRace = session?.Kind == SessionKind.Race;
        FillPhase(frame, row, frame.SessionTime, isRace);
        frame.Flags = TrackFlags.None;
        if (isRace) FillTimeLeft(frame, session!.TimeLimit);
        // Somebody who only watched saves a replay too: then it is about the car in the picture.
        var his = row.Whole("PlayerCarIdx");
        var isHis = info.Driver(his) is { IsSpectator: false, IsPaceCar: false };
        var me = isHis ? his : frame.WatchedCar;
        if (info.Driver(me) is { IsPaceCar: false }) frame.PlayerIndex = me;
        // Where a car was a moment ago says nothing when the picture has been wound back since.
        Array.Clear(_places);
        // FillCars(frame, row, info, facts, isRace, row.Whole("ReplayFrameNum") / PicturesPerSecond);  // 261226-111726 CLA
        FillCars(frame, row, info, facts, isRace, clock: row.Whole("ReplayFrameNum") / PicturesPerSecond);  // 261226-111726 CLA
        var goesOn = frame.SessionTime - _picturedAt is >= 0 and < 0.5;
        _picturedAt = frame.SessionTime;
        // Nobody has come farther than this since the green flag, in metres.
        var farthest = isRace && _flagAt.TryGetValue(frame.SessionIndex, out var flag) ? Fastest * (frame.SessionTime - flag) : double.NaN;
        for (var i = 0; i < Frame.MaxCars; i++)
        {
            ref var car = ref frame.Cars[i];
            car.SimTimeAtPosition = float.NaN;
            if (i != his) car.Rpm = float.NaN;
            // The laps go up one picture before the place on the road goes back to 0: for that moment the car would be a lap ahead. The first lap
            // counts from the green flag on for everybody, also for whoever still stands behind the line.
            var (laps, place, before) = (car.LapsCompleted, car.LapFraction, _pictured[i]);
            var isEarly = goesOn && place > NearLine && laps == before.Laps + 1 && place >= before.Place;
            var isBehindTheLine = isRace && laps == 0 && place > 0.5f && ((goesOn && before.Laps < 0) || place * info.Track.LengthMetres > farthest);
            if (car.InWorld && (isEarly || isBehindTheLine)) (car.LapsCompleted, car.Lap) = (laps - 1, car.Lap - 1);
            _pictured[i] = (car.LapsCompleted, place);
        }
        if (isHis && frame.PlayerCar.InWorld)
        {
            FillDriving(frame.Player, row);
            frame.Player.InPitStall = frame.PlayerCar.Spot == TrackSpot.PitStall;
        }
        frame.Player.Incidents = row.Whole("PlayerCarMyIncidentCount");
        FillSurroundings(frame, row);
    }

    /// <summary>
    /// The clock of a file counts from the beginning of the session, that of the race from the green flag: it would be minutes off. Whoever has not seen
    /// the flag in this replay cannot know how long the race still lasts.
    /// </summary>
    private void FillTimeLeft(Frame frame, double limit)
    {
        var (state, time) = (frame.Phase, frame.SessionTime);
        if (state == SessionPhase.Racing && _before.Phase is > SessionPhase.Unknown and < SessionPhase.Racing && _before.Session == frame.SessionIndex && time - _before.Time is >= 0 and < 1) _flagAt[frame.SessionIndex] = time;
        _before = (state, time, frame.SessionIndex);
        frame.TimeRemaining = state == SessionPhase.Racing && _flagAt.TryGetValue(frame.SessionIndex, out var flag) && time >= flag ? Math.Max(0, limit - (time - flag)) : double.NaN;
    }

    /// <summary>What the game tells of the car in the picture of a replay too.</summary>
    private static void FillDriving(PlayerSample player, in Row row)
    {
        player.Driving = true;
        (player.Throttle, player.Brake, player.Steering) = (row.Single("Throttle"), row.Single("Brake"), row.Single("SteeringWheelAngle"));
        // The whole way from lock to lock.
        if (row.Single("SteeringWheelAngleMax") is > 0 and var wholeWay) player.SteeringLock = wholeWay / 2;
        (player.Gear, player.Rpm, player.Speed) = ((sbyte)row.Whole("Gear", 0), row.Single("RPM"), row.Single("Speed"));
        (player.ForwardSpeed, player.SideSpeed, player.Heading) = (row.Single("VelocityX"), row.Single("VelocityY"), Around(row.Single("YawNorth")));
    }

    /// <summary>Everything the game only knows while the driver sits in the car.</summary>
    private void FillCar(Frame frame, in Row row, double time)
    {
        var player = frame.Player;
        FillDriving(player, row);
        player.ClutchPedal = 1 - row.Single("Clutch");      // the game counts how far it grips
        player.Handbrake = row.Single("HandbrakeRaw");
        player.SteeringTorque = row.Single("SteeringWheelTorque");
        if (row.Single("PlayerCarSLShiftRPM") is > 0 and var shift) player.ShiftRpm = shift;
        player.YawRate = row.Single("YawRate");
        player.Pitch = row.Single("Pitch");
        player.Roll = row.Single("Roll");
        player.LatAccel = row.Single("LatAccel");
        player.LongAccel = row.Single("LongAccel");
        player.VertAccel = row.Single("VertAccel");
        player.CurrentLapTime = LapTime(row, time);
        if (row.Yes("LapDeltaToBestLap_OK")) player.DeltaToBest = row.Single("LapDeltaToBestLap");
        player.FuelUseKgPerHour = row.Single("FuelUsePerHour");
        player.BatteryFraction = row.Single("EnergyERSBatteryPct");
        player.WaterTemp = row.Single("WaterTemp");
        player.OilTemp = row.Single("OilTemp");
        // The game names the ground for one point of the car: in a recorded race that found a third of the kerbs. Where a tyre rumbles it is on one.
        var ground = GroundOf(row.Whole("PlayerTrackSurfaceMaterial"));
        for (var wheel = 0; wheel < PlayerSample.Wheels; wheel++) player.Ground[wheel] = row.Single(Rumble[wheel]) > 0 ? GroundKind.Kerb : ground;
        foreach (var (name, control) in _controls)
            if (row.Single(name) is > -100_000 and < 100_000 and var value) player.Controls[(int)control] = value;
        FillWarnings(frame, row);
        FillTyres(player, row);
    }

    /// <summary>For one or two seconds after the line the game goes on counting the lap before. So long we count ourselves.</summary>
    private float LapTime(in Row row, double time)
    {
        var laps = row.Whole("LapCompleted");
        if (laps == _ownLaps + 1 && laps > 0) _lineAt = time - (row.Double("LapDist") / Math.Max(5, row.Double("Speed")));
        else if (laps != _ownLaps) _lineAt = double.NaN;     // the first lap counts from the green flag, not from the line
        _ownLaps = laps;
        var shown = row.Single("LapCurrentLapTime");
        var ours = (float)(time - _lineAt);
        return ours < OldLapClock && shown > ours + 0.5f ? ours : shown > 0 ? shown : float.NaN;
    }

    private void FillWarnings(Frame frame, in Row row)
    {
        var player = frame.Player;
        var warnings = row.Bits("EngineWarnings");
        player.PitLimiter = (warnings & 0x10) != 0;
        player.RepairNeeded = (warnings & 0x80) != 0 || (row.Bits("SessionFlags") & 0x100000) != 0;
        player.OptionalRepairNeeded = (warnings & 0x100) != 0;
        player.Trouble = One(0x1, CarTrouble.WaterHot) | One(0x2, CarTrouble.FuelPressure) | One(0x4, CarTrouble.OilPressure) | One(0x8, CarTrouble.Stalled) | One(0x40, CarTrouble.OilHot);
        frame.Known |= KnownFacts.RepairNeeded;
        player.AbsActive = row.Yes("BrakeABSactive");
        _absSeen |= player.AbsActive;
        // The game has this value for every car, also for those without ABS.
        if (_car?.HasAbs ?? _absSeen) frame.Known |= KnownFacts.Abs;
        else player.Controls[(int)InCarControl.Abs] = float.NaN;

        CarTrouble One(uint bit, CarTrouble trouble) => (warnings & bit) != 0 ? trouble : CarTrouble.None;
    }

    /// <summary>Ride heights, hot pressures, surface temperatures and wheel speeds are only in the telemetry files.</summary>
    private void FillTyres(PlayerSample player, in Row row)
    {
        Copy(row, Distance, player.TyreDistance);
        Copy(row, Shock, player.ShockDeflection);
        Copy(row, ShockSpeed, player.ShockVelocity);
        player.FrontHeaveDeflection = row.Single("HFshockDefl");
        player.RearHeaveDeflection = row.Single("HRshockDefl");
        Copy(row, BrakePressure, player.BrakePressure);
        foreach (var pressure in player.BrakePressure) _hardestBrake = Math.Max(_hardestBrake, float.IsNaN(pressure) ? 0 : pressure);
        for (var wheel = 0; wheel < PlayerSample.Wheels; wheel++)
        {
            player.BrakePressure[wheel] = _hardestBrake > 5 ? player.BrakePressure[wheel] / _hardestBrake : float.NaN;     // bar
            var fast = row[FastShockSpeed[wheel]];
            for (var slice = 0; slice < PlayerSample.FastSlices; slice++) player.FastShockVelocity[(wheel * PlayerSample.FastSlices) + slice] = fast.Single(slice);
        }
        var bumps = row["VertAccel_ST"];
        for (var slice = 0; slice < PlayerSample.FastSlices; slice++) player.FastVertAccel[slice] = bumps.Single(slice);
        player.HasFastData = bumps.Count == PlayerSample.FastSlices;
    }

    private static void Copy(in Row row, string[] names, float[] to)
    {
        for (var i = 0; i < names.Length; i++) to[i] = row.Single(names[i]);
    }

    /// <summary>The tank, what the crew shall do and what it does.</summary>
    private void FillPitStop(Frame frame, in Row row)
    {
        var player = frame.Player;
        frame.Known |= KnownFacts.PitRequest;
        player.FuelLitres = row.Single("FuelLevel");
        player.FuelFraction = row.Single("FuelLevelPct");
        player.InPitStall = row.Yes("PlayerCarInPitStall");
        player.PitServiceActive = row.Yes("PitstopActive");
        player.StallStatus = row.Whole("PlayerCarPitSvStatus", 0) switch
        {
            1 => PitStallStatus.InProgress, 2 => PitStallStatus.Complete, 100 => PitStallStatus.TooFarLeft, 101 => PitStallStatus.TooFarRight, 102 => PitStallStatus.TooFarForward,
            103 => PitStallStatus.TooFarBack, 104 => PitStallStatus.BadAngle, 105 => PitStallStatus.CannotRepair, _ => PitStallStatus.None,
        };
        // Leaving the pit lane, the game asks for everything for a single tick. What two rows in a row say is true.
        var flags = row.Bits("PitSvFlags");
        if (flags == _pitFlags) _calmPitFlags = flags;
        _pitFlags = flags;
        player.PitRequest = (PitService)(_calmPitFlags & (uint)(PitService.AllTyres | PitService.Fuel | PitService.Windscreen | PitService.FastRepair));
        if (row.Yes("dpFuelAutoFillActive")) player.PitRequest |= PitService.AutoFuel;
        player.PitFuelRequest = row.Single("PitSvFuel");
        player.PitTyreRequest = row.Whole("PitSvTireCompound");
        player.RepairSeconds = row.Single("PitRepairLeft");
        player.OptionalRepairSeconds = row.Single("PitOptRepairLeft");
        if (row.Whole("PlayerCarDryTireSetLimit", 0) > 0 && row.Whole("TireSetsAvailable") is >= 0 and < NoLimit and var sets) player.TyreSetsLeft = sets;
        if (row.Whole("FastRepairAvailable") is >= 0 and < NoLimit and var repairs) player.FastRepairsLeft = repairs;
    }

    /// <summary>All cars. Gives back how many metres of the lap lie between the player and the nearest one.</summary>
    /// <param name="clock">What the speeds are worked out by, 0 = the clock of the session.</param>
    /// <param name="alone">See <see cref="SessionItem.Alone"/>.</param>
    // private double FillCars(Frame frame, in Row row, RaceInfo info, SessionFacts facts, bool isRace, double clock = 0)  // 261226-111726 CLA
    private double FillCars(Frame frame, in Row row, RaceInfo info, SessionFacts facts, bool isRace, bool alone = false, double clock = 0)  // 261226-111726 CLA
    {
        Channel place = row["CarIdxLapDistPct"], surface = row["CarIdxTrackSurface"], pitRoad = row["CarIdxOnPitRoad"], lap = row["CarIdxLap"], done = row["CarIdxLapCompleted"];
        Channel position = row["CarIdxPosition"], classPosition = row["CarIdxClassPosition"], last = row["CarIdxLastLapTime"], best = row["CarIdxBestLapTime"], behind = row["CarIdxF2Time"];
        Channel estimate = row["CarIdxEstTime"], compound = row["CarIdxTireCompound"], flags = row["CarIdxSessionFlags"], repairs = row["CarIdxFastRepairsUsed"];
        Channel rpm = row["CarIdxRPM"], gear = row["CarIdxGear"], steer = row["CarIdxSteer"];
        var me = frame.PlayerIndex;
        var mine = place[me];
        var nearest = double.PositiveInfinity;
        var length = info.Track.LengthMetres;
        var racing = frame.Phase >= SessionPhase.Racing;
        _speeds.Next(clock > 0 ? clock : frame.SessionTime);
        for (var i = 0; i < Frame.MaxCars; i++)
        {
            ref var car = ref frame.Cars[i];
            // One car in twenty is a hair before 0 when it crosses the line. Only -1 means that it is not there.
            // And in a lone qualifying the others are on roads of their own: nobody can meet them, and he does not see them.
            // var isThere = place[i] > -0.5 && surface.Whole(i) is >= 0 and <= 3;  // 261226-111726 CLA
            var isThere = place[i] > -0.5 && surface.Whole(i) is >= 0 and <= 3 && (!alone || i == me);  // 261226-111726 CLA
            var fraction = Math.Clamp(place.Single(i), 0, LineAhead);
            var result = facts.Results[i];
            // While the driver watches a replay the game forgets all places: then the list of results has them.
            if (position.Whole(i) is > 0 and var now) _places[i] = (now, Math.Max(0, classPosition.Whole(i)));
            else if (result.Place > 0) _places[i] = (result.Place, result.ClassPlace);
            (car.Position, car.ClassPosition) = _places[i];
            if (isThere || car.Position > 0 || i == me || info.Driver(i) is not null) frame.CarCount = i + 1;
            _speeds.Put(i, isThere ? place.Single(i) : float.NaN);
            // A lap that does not count has no time. The text still shows the one before it for a while.
            car.LastLap = last[i] > 0 ? last.Single(i) : result.Place > 0 && result.Laps >= done.Whole(i) ? result.LastLap : float.NaN;
            car.BestLap = best[i] > 0 ? best.Single(i) : result.Place > 0 ? result.BestLap : float.NaN;
            car.Outcome = result.Place > 0 ? result.Outcome : CarOutcome.Unknown;
            car.Incidents = i < facts.Incidents.Length ? facts.Incidents[i] : -1;
            car.FastRepairsUsed = repairs.Whole(i);
            car.TyreIndex = compound.Whole(i);
            car.Tyre = _tyres[i] is { } marks && (uint)car.TyreIndex < (uint)marks.Count ? marks[car.TyreIndex] : TyreMark.Unknown;
            var own = flags.Bits(i);
            if ((own & 0x10000) != 0) car.Flags |= CarFlags.Black;
            if ((own & 0x20000) != 0) (car.Flags, car.Outcome) = (car.Flags | CarFlags.Disqualified, CarOutcome.Disqualified);
            if ((own & 0x80000) != 0) car.Flags |= CarFlags.Warning;
            if ((own & 0x100000) != 0) car.Flags |= CarFlags.Repair;
            if (isRace && racing) car.TimeBehindLeader = car.Position == 1 ? 0 : behind[i] > FirstGap || (behind[i] > 0 && done.Whole(i) > 0) ? behind.Single(i) : float.NaN;
            if (!isThere)
            {
                if (result.Place > 0) (car.LapsCompleted, car.Lap) = (result.Laps, result.Laps + 1);
                continue;
            }
            car.SeenAt = frame.SessionTime;
            car.Spot = (TrackSpot)surface.Whole(i);
            car.OnPitRoad = pitRoad.Yes(i);
            car.LapFraction = fraction;
            // The formation lap crosses the line too: the game counts it and takes it back five seconds later.
            (car.LapsCompleted, car.Lap) = isRace && !racing ? (-1, 0) : (Math.Max(-1, done.Whole(i)), Math.Max(0, lap.Whole(i)));
            if (estimate[i] > 0 || fraction < 0.001f) car.SimTimeAtPosition = estimate.Single(i);
            if (car.Outcome == CarOutcome.Unknown) car.Outcome = CarOutcome.Running;
            car.Rpm = rpm[i] >= 0 ? rpm.Single(i) : float.NaN;
            car.Gear = (sbyte)gear.Whole(i, sbyte.MinValue);
            car.Steering = steer.Single(i);
            car.Speed = _speeds.Of(i, length);
            if (i == me || car.OnPitRoad) continue;
            var apart = Math.Abs(fraction - mine);
            nearest = Math.Min(nearest, Math.Min(apart, 1 - apart) * length);
        }
        if (me < 0) return nearest;
        ref var player = ref frame.Cars[me];
        if (frame.Player.Driving) player.Speed = frame.Player.Speed;
        if (frame.Player.TeamIncidents >= 0) player.Incidents = frame.Player.TeamIncidents;
        return nearest;
    }

    /// <summary>The game's word for cars beside. It says "nobody" too when it does not look: in the formation lap, just after the start, off the track, and for quick cars of another class.</summary>
    private void FillSpotter(Frame frame, in Row row, double nearest)
    {
        if (!frame.Player.Driving) return;
        var looks = frame.Phase == SessionPhase.Racing && frame.SessionTime - _greenAt > SpotterSleeps && frame.HasPlayer && frame.PlayerCar.Spot == TrackSpot.OnTrack && nearest > CarLength;
        frame.Player.Beside = row.Whole("CarLeftRight") switch
        {
            1 when looks => SideBySide.Clear, 2 => SideBySide.Left, 3 => SideBySide.Right, 4 => SideBySide.Both, 5 => SideBySide.TwoLeft, 6 => SideBySide.TwoRight, _ => SideBySide.Unknown,
        };
    }

    private static void FillSurroundings(Frame frame, in Row row)
    {
        frame.Weather = new WeatherSample
        {
            AirTemp = row.Single("AirTemp"), TrackTemp = row.Single("TrackTempCrew"), Wetness = (byte)Math.Clamp(row.Whole("TrackWetness", 0), 0, 7), DeclaredWet = row.Yes("WeatherDeclaredWet"),
            Rain = row.Single("Precipitation"), WindSpeed = row.Single("WindVel"), WindFrom = Around(row.Single("WindDir")), Humidity = row.Single("RelativeHumidity"), AirDensity = row.Single("AirDensity"),
            Fog = row.Single("FogLevel"), Rubber = float.NaN, SunHeight = row.Single("SolarAltitude"), SunFrom = Around(row.Single("SolarAzimuth")),
        };
        if (row.Has("WeatherDeclaredWet")) frame.Known |= KnownFacts.WetDeclared;
        frame.Machine = new MachineSample
        {
            FrameRate = row.Single("FrameRate"), CpuMain = row.Single("CpuUsageFG"), CpuPhysics = row.Single("CpuUsageBG"), Gpu = row.Single("GpuUsage"), PageFaults = row.Single("MemPageFaultSec"),
            ClockSkew = row.Single("ChanClockSkew"),
        };
    }

    /// <summary>The same direction between 0 and a full turn.</summary>
    private static float Around(float angle) => angle - (MathF.Tau * MathF.Floor(angle / MathF.Tau));

    private static GroundKind GroundOf(int material) => material switch
    {
        >= 1 and <= 8 => GroundKind.Road, 9 or 10 => GroundKind.Paint, >= 11 and <= 14 => GroundKind.Kerb, >= 15 and <= 18 => GroundKind.Grass, >= 23 and <= 25 => GroundKind.Gravel,
        > 18 => GroundKind.Other, _ => GroundKind.Unknown,
    };
}
