using System.Text.Json;
using Wsr.Core.Model;

namespace Wsr.Lab;

/// <summary>
/// Reads the debug recordings of the old Python app (two samples per second) and hands them out as frames. For checks on
/// our own machines only: such files contain other people's races and are never published.
/// </summary>
internal sealed partial class OldRecording(string path)
{
    private RaceInfo _info = RaceInfo.Empty;
    private int _driversHash, _points = -1;
    private readonly (int All, int InClass)[] _places = new (int, int)[Frame.MaxCars];
    private long _placesOf;
    /// <summary>What was on the list for the stop a moment ago, and when a wheel was last taken off it.</summary>
    private PitService _asked;
    private double _wheelAt = double.NegativeInfinity;

    /// <summary>What the old app showed on the screen at the moment of the frame that was handed out last.</summary>
    public JsonElement Shown { get; private set; }

    public IEnumerable<(Frame Frame, RaceInfo Info)> Read()
    {
        var frame = new Frame();
        var (tick, allowed, tank) = (0L, AllowedShare(), 0f);
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length < 10) continue;
            using var block = JsonDocument.Parse(line);
            if (!block.RootElement.TryGetProperty("meta", out var meta)) continue;
            var samples = block.RootElement.GetProperty("samples");
            // At the end of an event the texts of the next one come some samples early.
            if (_info.Track.Key.Length == 0 || KeyOf(meta) == _info.Track.Key || samples.EnumerateArray().FirstOrDefault() is not { ValueKind: JsonValueKind.Object } first || Int(first, "SessionUniqueID") != frame.SessionId) UpdateInfo(meta);
            foreach (var sample in samples.EnumerateArray())
            {
                Fill(frame, sample, ++tick);
                ReportPoints(frame);
                KeepPlaces(frame);
                if (_info.SessionId != frame.SessionId) _info = _info with { SessionId = frame.SessionId };
                // The oldest recordings leave out in the facts which car is the player's.
                if (_info.PlayerCar.Path.Length == 0 && _info.Driver(frame.PlayerIndex) is { CarPath.Length: > 0 } mine) _info = _info with { PlayerCar = new PlayerCarInfo { Path = mine.CarPath, Name = mine.CarName } };
                // Nearly empty it does not tell its size any more, and the facts are written anew whenever somebody joins or leaves.
                if (frame.Player.FuelFraction > 0.1f) tank = MathF.Round(frame.Player.FuelLitres / frame.Player.FuelFraction);
                if (_info.PlayerCar.TankLitres is not > 0 && tank > 0) _info = _info with { PlayerCar = _info.PlayerCar with { TankLitres = tank * allowed, WholeTankLitres = tank } };
                Shown = sample.TryGetProperty("_widgets", out var shown) ? shown : default;
                yield return (frame, _info);
            }
        }
    }

    /// <summary>
    /// How much of the tank the rules allow. The old app did not write it down, but half a tank is common, and where it is that little everybody
    /// starts with all of it: as full as it ever was, up to the next tenth.
    /// </summary>
    private float AllowedShare()
    {
        var most = File.ReadLines(path).SelectMany(static line => FuelShare().Matches(line)).Select(static share => float.Parse(share.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(1).Max();
        return most > 0 ? Math.Min(1, MathF.Ceiling((most * 10) - 0.01f) / 10) : 1;
    }

    [System.Text.RegularExpressions.GeneratedRegex("\"FuelLevelPct\": ?([0-9.]+)")]
    private static partial System.Text.RegularExpressions.Regex FuelShare();

    /// <summary>The real reader tells every incident. What it was is shown for a sixtieth of a second: here it is hardly ever caught.</summary>
    private void ReportPoints(Frame frame)
    {
        var points = frame.Player.Incidents;
        if (_points >= 0 && points > _points) frame.Report(new GameReport(GameReportKind.Incident, frame.PlayerIndex, -1, points - _points));
        _points = points;
    }

    /// <summary>As in the real reader a known place never falls back to 0: some seconds after the driver has left his car iRacing has none for anybody, while others still drive home.</summary>
    private void KeepPlaces(Frame frame)
    {
        if (frame.SessionId != _placesOf) Array.Clear(_places);
        _placesOf = frame.SessionId;
        for (var i = 0; i < frame.CarCount; i++)
        {
            ref var car = ref frame.Cars[i];
            if (car.Position > 0) _places[i].All = car.Position;
            if (car.ClassPosition > 0) _places[i].InClass = car.ClassPosition;
            (car.Position, car.ClassPosition) = _places[i];
        }
    }

    private static string KeyOf(JsonElement meta) => $"iracing-{(int)Loose(meta.GetProperty("WeekendInfo"), "TrackID")}";

    private void UpdateInfo(JsonElement meta)
    {
        if (!meta.TryGetProperty("DriverInfo", out var driverInfo) || driverInfo.ValueKind != JsonValueKind.Object) return;
        var raw = driverInfo.GetRawText() + meta.GetProperty("Session").GetProperty("SessionNum") + meta.GetProperty("WeekendInfo").GetProperty("TrackID");
        var hash = raw.GetHashCode(StringComparison.Ordinal);
        if (hash == _driversHash) return;
        _driversHash = hash;
        var weekend = meta.GetProperty("WeekendInfo");
        var session = meta.GetProperty("Session");
        var drivers = new DriverEntry?[80];
        foreach (var d in driverInfo.GetProperty("Drivers").EnumerateArray())
        {
            var index = (int)Loose(d, "CarIdx");
            if (index >= drivers.Length) continue;
            var carName = Text(d, "CarScreenNameShort");
            drivers[index] = new DriverEntry
            {
                CarIndex = index, EntryId = (long)Loose(d, "TeamID") * 1000 + index + 1, Name = Text(d, "UserName"), TeamName = Text(d, "TeamName"), DriverId = (long)Loose(d, "UserID"), CarNumber = Text(d, "CarNumber"), CarPath = Text(d, "CarPath"),
                CarName = carName, ClassId = (int)Loose(d, "CarClassID"), ClassName = ClassOf(carName, Text(d, "CarPath")), ReferenceLap = (float)Loose(d, "CarClassEstLapTime"),
                IsPaceCar = Loose(d, "CarIsPaceCar") != 0,
            };
        }
        var length = Text(weekend, "TrackLength").Split(' ');
        var me = (int)Loose(driverInfo, "DriverCarIdx");
        var number = (int)Loose(session, "SessionNum");
        var kind = Text(session, "SessionType");
        var sessions = new SessionItem[number + 1];
        for (var i = 0; i <= number; i++) sessions[i] = new SessionItem(i, i < number ? SessionKind.Unknown : kind.Contains("Race", StringComparison.Ordinal) ? SessionKind.Race : kind.Contains("Qual", StringComparison.Ordinal) ? SessionKind.Qualifying : SessionKind.Practice, Text(session, "SessionName"), double.NaN, -1);
        _info = new RaceInfo
        {
            Sim = Sim.IRacing, Version = _info.Version + 1, Drivers = drivers, Sessions = sessions,
            Track = new TrackInfo { Key = KeyOf(meta), Name = Text(weekend, "TrackDisplayName") is { Length: > 0 } shown ? shown : Text(weekend, "TrackName"), LengthMetres = length.Length > 1 && float.TryParse(length[0], out var km) ? km * 1000 : 5430 },
            PlayerCar = new PlayerCarInfo { Path = me < 0 ? "" : drivers[me]?.CarPath ?? "", Name = me < 0 ? "" : drivers[me]?.CarName ?? "" },
            // The series is not written down. Where several classes race together, his crews changed the tyres beside the fuel, else after it.
            Rules = new EventRules { SeriesTag = drivers.Where(driver => driver is { IsPaceCar: false }).DistinctBy(driver => driver!.ClassId).Count() > 1 ? "IMSA" : "" },
        };
    }

    private static string ClassOf(string name, string path) =>
        name.Contains("GTP", StringComparison.OrdinalIgnoreCase) || path.Contains("963", StringComparison.Ordinal) || path.Contains("cadillacvseries", StringComparison.Ordinal) || path.Contains("arx06", StringComparison.Ordinal) || path.Contains("bmwlmdh", StringComparison.Ordinal) || path.Contains("valkyrie", StringComparison.Ordinal) || path.Contains("499p", StringComparison.Ordinal) ? "GTP"
        : path.Contains("p217", StringComparison.Ordinal) ? "LMP2" : path.Contains("p320", StringComparison.Ordinal) ? "LMP3" : path.Contains("gt4", StringComparison.Ordinal) ? "GT4" : path.Contains("gt3", StringComparison.Ordinal) ? "GT3" : name;

    private static string Text(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) ? value.ToString() : "";

    private void Fill(Frame frame, JsonElement s, long tick)
    {
        frame.Clear();
        frame.Sim = Sim.IRacing;
        frame.Tick = tick;
        frame.SessionTime = Double(s, "SessionTime");
        frame.Clock = frame.SessionTime;
        frame.SessionId = Int(s, "SessionUniqueID");
        frame.SessionIndex = Int(s, "SessionNum");
        frame.Phase = Int(s, "SessionState") switch { 1 => SessionPhase.Garage, 2 => SessionPhase.WarmUp, 3 => SessionPhase.Formation, 4 => SessionPhase.Racing, 5 => SessionPhase.Checkered, 6 => SessionPhase.CoolDown, _ => SessionPhase.Unknown };
        var left = Double(s, "SessionTimeRemain");
        frame.TimeRemaining = left is >= 0 and < 604000 && frame.Phase == SessionPhase.Racing ? left : double.NaN;
        var laps = Int(s, "SessionLapsTotal");
        frame.LapLimit = laps is > 0 and < 32767 ? laps : -1;
        var flags = (uint)s.GetProperty("SessionFlags").GetInt64();
        if ((flags & 0x4) != 0) frame.Flags |= TrackFlags.Green;
        if ((flags & 0x108) != 0) frame.Flags |= TrackFlags.Yellow;
        if ((flags & 0xC000) != 0) frame.Flags |= TrackFlags.Caution;
        if ((flags & 0x20) != 0) frame.Flags |= TrackFlags.Blue;
        if ((flags & 0x2) != 0) frame.Flags |= TrackFlags.White;
        if ((flags & 0x1) != 0) frame.Flags |= TrackFlags.Checkered;
        frame.PlayerIndex = Int(s, "PlayerCarIdx");
        var place = s.GetProperty("CarIdxLapDistPct");
        frame.CarCount = Math.Min(place.GetArrayLength(), Frame.MaxCars);
        for (var i = 0; i < frame.CarCount; i++)
        {
            ref var car = ref frame.Cars[i];
            car.Spot = (TrackSpot)IntAt(s, "CarIdxTrackSurface", i);
            var fraction = place[i].GetSingle();
            // At the line the game writes a hair less than zero: only -1 means that the car is not there.
            car.LapFraction = fraction < -0.5f ? float.NaN : Math.Max(0, fraction);
            car.OnPitRoad = s.GetProperty("CarIdxOnPitRoad")[i].GetBoolean();
            car.SeenAt = frame.SessionTime;
            car.Lap = IntAt(s, "CarIdxLap", i);
            car.LapsCompleted = IntAt(s, "CarIdxLapCompleted", i);
            car.SimTimeAtPosition = Positive(FloatAt(s, "CarIdxEstTime", i));
            car.LastLap = Positive(FloatAt(s, "CarIdxLastLapTime", i));
            car.BestLap = Positive(FloatAt(s, "CarIdxBestLapTime", i));
            car.Position = Math.Max(0, IntAt(s, "CarIdxPosition", i));
            car.ClassPosition = Math.Max(0, IntAt(s, "CarIdxClassPosition", i));
            car.TimeBehindLeader = car.Position == 1 ? 0 : Positive(FloatAt(s, "CarIdxF2Time", i));
            car.TyreIndex = IntAt(s, "CarIdxTireCompound", i);
            car.Tyre = car.TyreIndex switch { 0 => 'D', 1 => 'W', _ => TyreMark.Unknown };
            var own = (uint)s.GetProperty("CarIdxSessionFlags")[i].GetInt64();
            car.Flags = ((own & 0x10000) != 0 ? CarFlags.Black : 0) | ((own & 0x20000) != 0 ? CarFlags.Disqualified : 0) | ((own & 0x100000) != 0 ? CarFlags.Repair : 0) | ((own & 0x80000) != 0 ? CarFlags.Warning : 0);
            car.Rpm = Positive(FloatAt(s, "CarIdxRPM", i));
            car.Gear = (sbyte)IntAt(s, "CarIdxGear", i);
        }
        var player = frame.Player;
        player.Driving = Bool(s, "IsOnTrack");
        player.InGarage = Bool(s, "IsInGarage");
        player.Speed = Single(s, "Speed");
        // Without a driver in the car the game writes 0 litres.
        var seesTank = player.Driving || Bool(s, "PlayerCarInPitStall");
        player.FuelLitres = seesTank ? Single(s, "FuelLevel") : float.NaN;
        player.FuelFraction = seesTank ? Single(s, "FuelLevelPct") : float.NaN;
        player.FuelUseKgPerHour = Single(s, "FuelUsePerHour");
        player.Incidents = Int(s, "PlayerCarMyIncidentCount");
        player.TeamIncidents = Int(s, "PlayerCarTeamIncidentCount");
        player.CurrentLapTime = Single(s, "LapCurrentLapTime");
        player.InPitStall = Bool(s, "PlayerCarInPitStall");
        player.PitServiceActive = Bool(s, "PitstopActive");
        player.PitRequest = (PitService)(Int(s, "PitSvFlags") & 0x7F);
        player.PitFuelRequest = Single(s, "PitSvFuel");
        // The old app kept no repair times. In nine of thirteen stops the crew ended with the last order and in one with the last two wheels, in the others it went on for 9 and 23 seconds and for three minutes.
        if ((_asked & ~player.PitRequest & PitService.AllTyres) != 0) _wheelAt = frame.SessionTime;
        _asked = player.PitRequest;
        var repairs = player is { InPitStall: true, PitServiceActive: true } && frame.SessionTime - _wheelAt > 10
            && (player.PitRequest & (PitService.AllTyres | PitService.Fuel | PitService.Windscreen | PitService.FastRepair)) == 0;
        (player.RepairSeconds, player.OptionalRepairSeconds) = (repairs ? 1 : 0, 0);
        frame.Known = KnownFacts.PitRequest;
        string[] wheels = ["LF", "RF", "LR", "RR"], temps = ["tempCL", "tempCM", "tempCR"], wears = ["wearL", "wearM", "wearR"];
        for (var wheel = 0; wheel < 4; wheel++)
        {
            for (var zone = 0; zone < 3; zone++)
            {
                player.CarcassTemp[(wheel * 3) + zone] = Single(s, wheels[wheel] + temps[zone]);
                player.TyreWear[(wheel * 3) + zone] = Single(s, wheels[wheel] + wears[zone]);
            }
        }
        frame.Weather = WeatherSample.Unknown with { AirTemp = Single(s, "AirTemp"), TrackTemp = Single(s, "TrackTempCrew"), Wetness = (byte)Math.Clamp(Int(s, "TrackWetness"), 0, 7) };
        if (s.TryGetProperty("_widgets", out var shown) && shown.ValueKind == JsonValueKind.Object) ReadOverlays(frame, shown);
    }

    /// <summary>Rain, wind, direction and the time of day were not written down, but the old overlays showed them.</summary>
    private static void ReadOverlays(Frame frame, JsonElement shown)
    {
        if (shown.TryGetProperty("weather", out var weather) && weather.ValueKind == JsonValueKind.Object && float.TryParse(Text(weather, "Prec"), out var rain)) frame.Weather.Rain = rain;
        if (shown.TryGetProperty("wind", out var wind) && wind.ValueKind == JsonValueKind.Object) (frame.Weather.WindSpeed, frame.Weather.WindFrom, frame.Player.Heading) = (Single(wind, "wind_vel_ms"), Single(wind, "wind_dir_rad"), Single(wind, "yaw_north_rad"));
        if (shown.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object && Text(info, "sim_str").Split(':') is [var hours, var minutes] && int.TryParse(hours, out var hour) && int.TryParse(minutes, out var minute)) frame.TimeOfDay = (hour * 3600) + (minute * 60);
    }

    /// <summary>Some recordings hold numbers as text.</summary>
    private static double Loose(JsonElement parent, string name) => double.TryParse(Text(parent, name), out var value) ? value : -1;

    private static float Positive(float value) => value > 0 ? value : float.NaN;
    private static int Int(JsonElement s, string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : -1;
    private static bool Bool(JsonElement s, string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static double Double(JsonElement s, string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
    private static float Single(JsonElement s, string name) => (float)Double(s, name);
    private static int IntAt(JsonElement s, string name, int i) => s.TryGetProperty(name, out var v) && i < v.GetArrayLength() && v[i].ValueKind == JsonValueKind.Number ? v[i].GetInt32() : -1;
    private static float FloatAt(JsonElement s, string name, int i) => s.TryGetProperty(name, out var v) && i < v.GetArrayLength() && v[i].ValueKind == JsonValueKind.Number ? v[i].GetSingle() : float.NaN;
}
