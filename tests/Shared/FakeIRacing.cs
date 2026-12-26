using System.Buffers.Binary;
using System.Text;
using Wsr.Core.Games;
using Wsr.Core.Model;

namespace Wsr.Tests;

/// <summary>
/// Writes memory the way iRacing does: header, list of variables, three rows in turn, session text. It is fed with the frames of
/// a simulated race and turns them back into iRacing's own language, with all its habits: 0 and -1 for "nothing", a lap clock
/// that starts late, the wheel from lock to lock. It obeys the two official commands, and it can misbehave the way the real one
/// did in our recordings.
/// </summary>
internal sealed partial class FakeIRacing : IGameMemory
{
    private const int HeaderSize = 112, TextRoom = 524_288, ListStart = HeaderSize + TextRoom, MostVars = 4096, VarSize = 144, RowRoom = 24_576, Rows = 3;
    private const int Char = 0, Bool = 1, Int = 2, Bits = 3, Float = 4, Double = 5;
    private static readonly string[] Wheels = ["LF", "RF", "LR", "RR"];
    private readonly Dictionary<string, (int Type, int Start, int Count)> _vars = [];
    private readonly byte[] _row = new byte[RowRoom];
    private int _rowLength, _turn;
    private float _lapClock, _lapBefore;

    /// <param name="cars">Length of the lists with one value per car. More than 64 since December 2026, with pace cars behind the others.</param>
    /// <param name="more">Variables only some cars have, or only telemetry files.</param>
    public FakeIRacing(int cars = 72, params string[] more)
    {
        Cars = cars;
        Define();
        foreach (var name in more) Add(name is "Lat" or "Lon" ? Double : Float, name);
        WriteHeader();
    }

    public byte[] Block { get; } = new byte[ListStart + (MostVars * VarSize) + (Rows * RowRoom) + 3984];
    public int Cars { get; }
    /// <summary>The program runs and has created its memory.</summary>
    public bool Exists { get; set; } = true;
    public bool IsOpen { get; private set; }
    public ReadOnlySpan<byte> Bytes => Block;
    public int Tick { get; set; } = 1000;
    public int TextNumber { get; private set; }
    /// <summary>A version from before 2026: it does not announce a row before it writes it.</summary>
    public bool IsOld { get; init; }
    public float LapMetres { get; set; } = 5000;

    public bool TryOpen() => IsOpen = Exists;

    public void Close() => IsOpen = false;

    public void Dispose() => Close();

    // ---- the parts of the block ----

    private void Define()
    {
        Add(Double, "SessionTime", "SessionTimeRemain", "ReplaySessionTime");
        Add(Int, "SessionTick", "SessionNum", "SessionState", "SessionUniqueID", "SessionLapsTotal", "PlayerCarIdx", "PlayerCarMyIncidentCount", "PlayerCarTeamIncidentCount", "PlayerIncidents",
            "PlayerTrackSurface", "PlayerTireCompound", "PlayerTrackSurfaceMaterial", "PlayerCarPitSvStatus", "PlayerCarDryTireSetLimit", "TireSetsAvailable", "FastRepairAvailable", "PitSvTireCompound", "ReplayFrameNum", "ReplayFrameNumEnd", "ReplaySessionNum", "CamCarIdx",
            "CarLeftRight", "TrackWetness", "Gear", "Lap", "LapCompleted");
        // Odd places from here on: nothing in a row is aligned.
        Add(Bool, "IsOnTrack", "IsReplayPlaying", "IsInGarage", "IsGarageVisible", "PitsOpen", "WeatherDeclaredWet", "DriverMarker", "BrakeABSactive", "LapDeltaToBestLap_OK", "PlayerCarInPitStall",
            "PitstopActive", "OnPitRoad", "IsDiskLoggingEnabled", "IsDiskLoggingActive");
        Add(Bits, "SessionFlags", "EngineWarnings", "PitSvFlags");
        Add(Float, "SessionTimeOfDay", "Throttle", "Brake", "Clutch", "HandbrakeRaw", "SteeringWheelAngle", "SteeringWheelAngleMax", "SteeringWheelTorque", "RPM", "PlayerCarSLShiftRPM", "Speed",
            "VelocityX", "VelocityY", "YawRate", "Pitch", "Roll", "LatAccel", "LongAccel", "VertAccel", "YawNorth", "LapDist", "LapDistPct", "LapCurrentLapTime", "LapLastLapTime", "LapBestLapTime", "LapDeltaToBestLap", "FuelLevel", "FuelLevelPct",
            "FuelUsePerHour", "WaterTemp", "OilTemp", "PitSvFuel", "dpFuelAutoFillActive", "PitRepairLeft", "PitOptRepairLeft", "PlayerCarTowTime", "AirTemp", "TrackTempCrew", "Precipitation", "WindVel", "WindDir",
            "RelativeHumidity", "AirDensity", "FogLevel", "SolarAltitude", "SolarAzimuth", "FrameRate", "CpuUsageFG", "CpuUsageBG", "GpuUsage", "MemPageFaultSec", "ChanClockSkew", "dcBrakeBias", "dcTractionControl", "dcABS");
        foreach (var wheel in Wheels)
        {
            Add(Float, wheel + "tempCL", wheel + "tempCM", wheel + "tempCR", wheel + "wearL", wheel + "wearM", wheel + "wearR", wheel + "odometer", wheel + "brakeLinePress", wheel + "shockDefl", wheel + "shockVel");
            Add(Float, 6, inTime: true, wheel + "shockVel_ST");
        }
        Add(Float, 6, inTime: true, "VertAccel_ST");
        Add(Int, Cars, false, "CarIdxLap", "CarIdxLapCompleted", "CarIdxTrackSurface", "CarIdxPosition", "CarIdxClassPosition", "CarIdxTireCompound", "CarIdxFastRepairsUsed", "CarIdxGear");
        Add(Float, Cars, false, "CarIdxLapDistPct", "CarIdxEstTime", "CarIdxF2Time", "CarIdxLastLapTime", "CarIdxBestLapTime", "CarIdxRPM", "CarIdxSteer");
        Add(Bool, Cars, false, "CarIdxOnPitRoad");
        Add(Bits, Cars, false, "CarIdxSessionFlags");
    }

    private void Add(int type, params string[] names) => Add(type, 1, false, names);

    private void Add(int type, int count, bool inTime, params string[] names)
    {
        foreach (var name in names)
        {
            var entry = Block.AsSpan(ListStart + (_vars.Count * VarSize), VarSize);
            entry.Clear();
            Put(entry, 0, type);
            Put(entry, 4, _rowLength);
            Put(entry, 8, count);
            entry[12] = inTime ? (byte)1 : (byte)0;
            Encoding.ASCII.GetBytes(name, entry[16..]);
            _vars[name] = (type, _rowLength, count);
            _rowLength += count * (type is Char or Bool ? 1 : type == Double ? 8 : 4);
        }
    }

    /// <summary>Another car: a variable more, and everything behind the first ones moves.</summary>
    public void AddVariable(string name)
    {
        Add(Float, name);
        WriteHeader();
    }

    private void WriteHeader()
    {
        var block = Block.AsSpan();
        foreach (var (at, value) in new[] { (0, 2), (4, 1), (8, 60), (16, TextRoom), (20, HeaderSize), (24, _vars.Count), (28, ListStart), (32, Rows), (36, _rowLength) }) Put(block, at, value);
        for (var i = 0; i < Rows; i++) Put(block, 48 + (i * 16) + 4, ListStart + (MostVars * VarSize) + (i * RowRoom));
    }

    /// <summary>The connected bit.</summary>
    public bool Connected
    {
        set => Put(Block, 4, value ? 1 : 0);
    }

    public void Set(string name, double value, int index = 0)
    {
        var (type, start, count) = _vars[name];
        if (index >= count) return;
        var row = _row.AsSpan(start);
        switch (type)
        {
            case Char or Bool: row[index] = (byte)value; break;
            case Int: Put(row, index * 4, (int)value); break;
            case Bits: BinaryPrimitives.WriteUInt32LittleEndian(row[(index * 4)..], (uint)value); break;
            case Float: BinaryPrimitives.WriteSingleLittleEndian(row[(index * 4)..], (float)value); break;
            default: BinaryPrimitives.WriteDoubleLittleEndian(row[(index * 8)..], value); break;
        }
    }

    /// <summary>The list of variables and the prepared row, for telemetry files.</summary>
    public ReadOnlySpan<byte> List => Block.AsSpan(ListStart, _vars.Count * VarSize);
    public ReadOnlySpan<byte> Row => _row.AsSpan(0, _rowLength);

    private static void Put(Span<byte> bytes, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes[at..], value);

    /// <summary>Hands out the prepared row: first the tick is announced, then the row is written, then the tick is confirmed.</summary>
    /// <param name="finish">False: the game stops in the middle.</param>
    public void Publish(bool finish = true)
    {
        Tick++;
        AnswerCommands();
        Set("SessionTick", Tick);
        _turn = (_turn + 1) % Rows;
        var entry = Block.AsSpan(48 + (_turn * 16));
        if (!IsOld) Put(entry, 8, Tick);
        Thread.MemoryBarrier();
        var start = BinaryPrimitives.ReadInt32LittleEndian(entry[4..]);
        _row.AsSpan(0, finish ? _rowLength : _rowLength / 2).CopyTo(Block.AsSpan(start));
        Thread.MemoryBarrier();
        if (!finish) return;
        Put(entry, 0, Tick);
        Put(Block, 40, Tick);
        Block[44] = (byte)_turn;
    }

    /// <summary>The text is written first and its number raised afterwards.</summary>
    public void WriteText(string text, bool utf8 = true, bool raise = true)
    {
        var bytes = utf8 ? Encoding.UTF8.GetBytes(text) : Encoding.Latin1.GetBytes(text);
        var room = Block.AsSpan(HeaderSize, TextRoom);
        room.Clear();
        bytes.AsSpan(0, Math.Min(bytes.Length, TextRoom - 1)).CopyTo(room);
        if (raise) RaiseTextNumber();
    }

    public void RaiseTextNumber() => Put(Block, 12, ++TextNumber);

    // ---- a frame in iRacing's words ----

    /// <param name="more">Everything else a test wants to have in the row.</param>
    public void Take(Frame frame, Action<FakeIRacing>? more = null)
    {
        var player = frame.Player;
        Set("SessionTime", frame.SessionTime);
        Set("SessionNum", frame.SessionIndex);
        Set("SessionUniqueID", frame.SessionIndex + 1);
        Set("SessionState", frame.Phase switch { SessionPhase.Garage => 1, SessionPhase.WarmUp => 2, SessionPhase.Formation => 3, SessionPhase.Racing => 4, SessionPhase.Checkered => 5, SessionPhase.CoolDown => 6, _ => 0 });
        Set("SessionTimeRemain", !double.IsNaN(frame.TimeRemaining) ? frame.TimeRemaining : frame.Phase < SessionPhase.Racing ? -1 : 604_800);
        Set("SessionLapsTotal", frame.LapLimit > 0 ? frame.LapLimit : 32_767);
        Set("SessionTimeOfDay", frame.TimeOfDay);
        Set("SessionFlags", 0x10040000 | One(TrackFlags.Green, 0x4) | One(TrackFlags.Checkered, 0x1) | One(TrackFlags.White, 0x2) | One(TrackFlags.Blue, 0x20) | One(TrackFlags.Yellow, 0x100) | One(TrackFlags.Caution, 0x4000));
        Set("PitsOpen", 1);
        Set("PlayerCarIdx", frame.PlayerIndex);
        Set("IsOnTrack", player.Driving ? 1 : 0);
        Set("IsInGarage", player.InGarage ? 1 : 0);
        Set("IsGarageVisible", player.GarageScreenVisible ? 1 : 0);
        Set("IsReplayPlaying", player.Driving ? 0 : 1);
        Set("ReplaySessionNum", player.Driving ? 0 : frame.SessionIndex);
        Set("ReplayFrameNumEnd", player.Driving ? 40_000 : 1);
        Set("PlayerCarMyIncidentCount", player.Incidents);
        Set("PlayerCarTeamIncidentCount", player.TeamIncidents);
        TakePlayer(frame, player);
        for (var i = 0; i < Cars; i++) TakeCar(i, i < Frame.MaxCars ? frame.Cars[i] : CarSample.Unknown);
        var weather = frame.Weather;
        (string, double)[] around = [("AirTemp", weather.AirTemp), ("TrackTempCrew", weather.TrackTemp), ("TrackWetness", weather.Wetness), ("WeatherDeclaredWet", weather.DeclaredWet ? 1 : 0), ("Precipitation", weather.Rain),
            ("WindVel", weather.WindSpeed), ("WindDir", weather.WindFrom), ("RelativeHumidity", weather.Humidity), ("AirDensity", weather.AirDensity), ("FogLevel", weather.Fog)];
        foreach (var (name, value) in around) Set(name, value);
        more?.Invoke(this);

        uint One(TrackFlags flag, uint bits) => (frame.Flags & flag) != 0 ? bits : 0;
    }

    private void TakePlayer(Frame frame, PlayerSample player)
    {
        var inCar = player.Driving;
        // Outside the car iRacing writes 0 into all of these. Only while it stands in its box the crew and the tank go on.
        string[] inTheBox = ["FuelLevel", "FuelLevelPct", "PlayerCarInPitStall", "PitstopActive"];
        (string Name, float Value)[] numbers =
        [
            ("Throttle", player.Throttle), ("Brake", player.Brake), ("Clutch", 1 - player.ClutchPedal), ("SteeringWheelAngle", player.Steering), ("SteeringWheelAngleMax", player.SteeringLock * 2), ("Gear", player.Gear),
            ("RPM", player.Rpm), ("Speed", player.Speed), ("VelocityX", player.ForwardSpeed), ("VelocityY", player.SideSpeed), ("YawRate", player.YawRate), ("YawNorth", player.Heading), ("LatAccel", player.LatAccel),
            ("LongAccel", player.LongAccel), ("VertAccel", player.VertAccel), ("LapCurrentLapTime", LapClock(player.CurrentLapTime)), ("FuelLevel", player.FuelLitres), ("FuelLevelPct", player.FuelFraction),
            ("PlayerCarInPitStall", player.InPitStall ? 1 : 0), ("PitstopActive", player.PitServiceActive ? 1 : 0), ("EngineWarnings", player.PitLimiter ? 0x10 : 0), ("BrakeABSactive", player.AbsActive ? 1 : 0),
            ("FastRepairAvailable", player.FastRepairsLeft), ("dcBrakeBias", player.Control(InCarControl.BrakeBias)), ("dcTractionControl", player.Control(InCarControl.TractionControl)),
            ("CarLeftRight", player.Beside switch { SideBySide.Clear => 1, SideBySide.Left => 2, SideBySide.Right => 3, _ => 0 }),
        ];
        foreach (var (name, value) in numbers) Set(name, (inCar || (player.InPitStall && inTheBox.Contains(name))) && !float.IsNaN(value) ? value : 0);
        var me = frame.HasPlayer ? frame.PlayerCar : CarSample.Unknown;
        Set("Lap", me.Lap);
        Set("LapCompleted", me.LapsCompleted);
        Set("LapDistPct", me.InWorld ? me.LapFraction : -1);
        Set("LapDist", me.InWorld ? me.LapFraction * LapMetres : 0);
        Set("LapLastLapTime", float.IsNaN(me.LastLap) ? -1 : me.LastLap);
        Set("LapBestLapTime", float.IsNaN(me.BestLap) ? -1 : me.BestLap);
        Set("OnPitRoad", me.OnPitRoad ? 1 : 0);
        Set("PlayerTrackSurface", (int)me.Spot);
        Set("PlayerTireCompound", me.TyreIndex);
        for (var zone = 0; zone < PlayerSample.Zones; zone++)
        {
            var wheel = Wheels[zone / 3];
            Set(wheel + "tempC" + "LMR"[zone % 3], player.CarcassTemp[zone]);
            Set(wheel + "wear" + "LMR"[zone % 3], player.TyreWear[zone]);
        }
    }

    /// <summary>For a second and a half after the line it goes on counting the lap before.</summary>
    private float LapClock(float time)
    {
        if (time < _lapClock) _lapBefore = _lapClock;
        _lapClock = time;
        return time < 1.5f ? _lapBefore + time : time;
    }

    private void TakeCar(int i, in CarSample car)
    {
        var there = car.InWorld;
        Set("CarIdxLap", there ? car.Lap : -1, i);
        Set("CarIdxLapCompleted", there ? car.LapsCompleted : -1, i);
        Set("CarIdxLapDistPct", there ? car.LapFraction : -1, i);
        Set("CarIdxTrackSurface", there ? (int)car.Spot : -1, i);
        Set("CarIdxOnPitRoad", there && car.OnPitRoad ? 1 : 0, i);
        Set("CarIdxPosition", car.Position, i);
        Set("CarIdxClassPosition", car.ClassPosition, i);
        Set("CarIdxEstTime", there ? car.SimTimeAtPosition : 0, i);
        Set("CarIdxF2Time", Zero(car.TimeBehindLeader), i);
        Set("CarIdxLastLapTime", there ? None(car.LastLap) : -1, i);
        Set("CarIdxBestLapTime", there ? None(car.BestLap) : -1, i);
        Set("CarIdxTireCompound", there ? car.TyreIndex : -1, i);
        Set("CarIdxRPM", there ? car.Rpm : -1, i);
        Set("CarIdxGear", there ? car.Gear : -1, i);
        Set("CarIdxSteer", there ? Zero(car.Steering) : 0, i);
        Set("CarIdxFastRepairsUsed", 0, i);
        Set("CarIdxSessionFlags", there ? 0x40000 | ((car.Flags & CarFlags.Black) != 0 ? 0x10000u : 0) | ((car.Flags & CarFlags.Repair) != 0 ? 0x100000u : 0) : 0, i);

        static float Zero(float value) => float.IsNaN(value) ? 0 : value;
        static float None(float value) => float.IsNaN(value) ? -1 : value;
    }
}
