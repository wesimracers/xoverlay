using System.Runtime.InteropServices;
using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Games.IRacing;

/// <summary>A car in the list of results. The list reaches further than the numbers: cars out of range or in the garage keep their laps here.</summary>
/// <param name="Place">0 = not in the list. The numbers of the others mean nothing then.</param>
internal readonly record struct ResultLine(int Place, int ClassPlace, int Laps, float LastLap, float BestLap, CarOutcome Outcome);

/// <summary>What one session text says. Never changes once it is handed over.</summary>
/// <param name="Info">Without <see cref="RaceInfo.SessionId"/> and <see cref="RaceInfo.Version"/>: the text does not know them. The same object as long as nothing in it changed.</param>
/// <param name="Session">Number of the session in which the text was written, -1 when it does not say.</param>
/// <param name="Player">Index of the player's car, -1 when it does not say.</param>
/// <param name="IsReplay">A recorded race is being watched, nobody drives.</param>
/// <param name="Results">Of that session, by car index.</param>
/// <param name="Incidents">Points by car index, -1 where the game keeps them secret.</param>
internal sealed record SessionFacts(RaceInfo Info, int Event, int Session, int Player, bool IsReplay, ResultLine[] Results, int[] Incidents, CarFacts? Car);

/// <summary>
/// Turns the text in which iRacing describes event, sessions, drivers, results and setup into facts. Remembers the last text:
/// parts that did not change are not read again, and facts that did not change are not announced again.
/// </summary>
internal sealed class SessionText(ICarLibrary cars)
{
    private readonly Dictionary<string, int> _seen = [];
    private RaceInfo _info = RaceInfo.Empty with { Sim = Sim.IRacing };
    private bool _changed, _utf8, _isReplay;
    private int _event, _track, _session = -1, _player = -1;
    private TrackInfo _place = TrackInfo.Unknown;
    private EventRules _rules = new();
    private PlayerCarInfo _car = PlayerCarInfo.Unknown;
    private string _build = "";
    private float _stall = float.NaN;
    private IReadOnlyList<float> _sectors = [];
    private IReadOnlyList<char> _tyres = [];
    private IReadOnlyList<SessionItem> _sessions = [];
    private IReadOnlyDictionary<int, string> _rubber = new Dictionary<int, string>();
    private IReadOnlyDictionary<int, int> _grid = new Dictionary<int, int>();
    private DriverEntry?[] _drivers = [];
    private int[] _incidents = [];
    private SetupSheet? _setup;
    private SetupOrigin _origin;
    private CarFacts? _facts;

    /// <param name="session">Number of the running session, for texts that do not say it themselves.</param>
    public SessionFacts Read(ReadOnlySpan<byte> text, int session)
    {
        if (Changed(text, "WeekendInfo", out var part, out _)) ReadWeekend(part);
        var results = ReadSessions(TextParts.Find(text, "SessionInfo"u8, out var whole), whole, session);
        if (Changed(text, "QualifyResultsInfo", out part, out whole)) ReadGrid(part, whole);
        if (Changed(text, "DriverInfo", out part, out whole)) ReadDrivers(part, whole);
        if (Changed(text, "SplitTimeInfo", out part, out whole)) ReadSectors(part, whole);
        if (Changed(text, "CarSetup", out part, out whole) && whole) ReadSetup(part);
        if (_changed)
        {
            _changed = false;
            _info = _info with
            {
                GameBuild = _build, Track = _place with { SectorStarts = _sectors, PitStallFraction = _stall }, Sessions = _sessions, Drivers = _drivers,
                PlayerCar = _car with { TyreMarks = _tyres }, Rules = _rules, Setup = _setup, QualifyingClassPosition = _grid, RubberText = _rubber,
            };
        }
        return new SessionFacts(_info, _event, _session, _player, _isReplay, results, _incidents, _facts);
    }

    /// <summary>A part that is there and says something else than last time. One that was cut off counts only as long as nothing better is known.</summary>
    private bool Changed(ReadOnlySpan<byte> text, string name, out ReadOnlySpan<byte> part, out bool whole)
    {
        Span<byte> bytes = stackalloc byte[name.Length];
        for (var i = 0; i < name.Length; i++) bytes[i] = (byte)name[i];
        part = TextParts.Find(text, bytes, out whole);
        if (part.IsEmpty || (!whole && _seen.ContainsKey(name))) return false;
        var hash = new HashCode();
        hash.AddBytes(part);
        ref var seen = ref CollectionsMarshal.GetValueRefOrAddDefault(_seen, name, out var known);
        var now = hash.ToHashCode();
        if (known && seen == now) return false;
        seen = now;
        return true;
    }

    private void Keep<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        _changed = true;
    }

    private void KeepAll<T>(ref IReadOnlyList<T> field, List<T> values)
    {
        if (field.SequenceEqual(values)) return;
        field = values;
        _changed = true;
    }

    private void KeepAll<T>(ref IReadOnlyDictionary<int, T> field, Dictionary<int, T> values)
    {
        var known = field;
        if (known.Count == values.Count && values.All(pair => known.TryGetValue(pair.Key, out var value) && EqualityComparer<T>.Default.Equals(value, pair.Value))) return;
        field = values;
        _changed = true;
    }

    private void ReadWeekend(ReadOnlySpan<byte> part)
    {
        var (evt, trackId, turns, official, team, isReplay) = (0, 0, 0, false, false, false);
        var (path, name, layout, direction, kind, build, tag, cautions) = ("", "", "", "", "", "", "", "");
        var (length, pitSpeed) = (double.NaN, double.NaN);
        var (penaltyAt, penaltyEvery, disqualifyAt, repairs, isFixed) = (-1, -1, -1, -1, false);
        var lines = new TextLines(part, stackalloc char[TextParts.LongestKey]);
        while (lines.Next())
        {
            switch (lines.Key)
            {
                case "Encoding": _utf8 = lines.Value.StartsWith("UTF"u8); break;
                case "SubSessionID": evt = Math.Max(0, lines.Whole()); break;
                case "TrackID": trackId = lines.Whole(); break;
                case "TrackName": path = Text(lines); break;
                case "TrackDisplayName": name = Text(lines); break;
                case "TrackConfigName": layout = Text(lines); break;
                case "TrackLength": length = lines.Number() * 1000; break;
                case "TrackPitSpeedLimit": pitSpeed = lines.Number() / 3.6; break;
                case "TrackNumTurns": turns = Math.Max(0, lines.Whole()); break;
                case "TrackType": kind = Text(lines); break;
                case "TrackDirection": direction = Text(lines); break;
                case "BuildVersion": build = Text(lines); break;
                case "SimMode": isReplay = Text(lines) == "replay"; break;
                case "Official": official = lines.Yes(); break;
                case "TeamRacing": team = lines.Yes(); break;
                case "AltAssetTag": tag = Text(lines); break;
                case "IsFixedSetup": isFixed = lines.Yes(); break;
                case "CourseCautions": cautions = Text(lines); break;
                case "IncidentLimit": disqualifyAt = lines.Whole(); break;
                case "IncidentWarningInitialLimit": penaltyAt = lines.Whole(); break;
                case "IncidentWarningSubsequentLimit": penaltyEvery = lines.Whole(); break;
                case "FastRepairsLimit": repairs = lines.Whole(); break;
            }
        }
        if ((evt, trackId) != (_event, _track)) ForgetEvent();
        (_event, _track, _isReplay) = (evt, trackId, isReplay);
        Keep(ref _build, build);
        Keep(ref _place, new TrackInfo
        {
            Key = $"iracing-{trackId}", Path = path, Name = name, Layout = layout, LengthMetres = length > 0 ? (float)length : float.NaN, PitSpeedLimit = pitSpeed > 0 ? (float)pitSpeed : float.NaN,
            TurnCount = turns, IsOval = direction is "left" or "right" || kind.Contains("oval", StringComparison.Ordinal),
        });
        Keep(ref _rules, new EventRules
        {
            FixedSetup = isFixed, TeamRacing = team, Official = official, SeriesTag = tag, FastRepairs = repairs, FullCourseCautions = cautions == "full",
            IncidentPenaltyAt = penaltyAt, IncidentPenaltyEvery = penaltyEvery, IncidentDisqualifyAt = disqualifyAt,
        });
    }

    /// <summary>A part can be missing in a text, for example when 60 drivers fill all the room. Then the last known one counts, but never one of another event.</summary>
    private void ForgetEvent()
    {
        _seen.Clear();
        (_stall, _sectors, _tyres, _sessions, _drivers, _incidents, _setup) = (float.NaN, [], [], [], [], [], null);
        (_rubber, _grid) = (new Dictionary<int, string>(), new Dictionary<int, int>());
        (_car, _facts, _player) = (PlayerCarInfo.Unknown, null, -1);
        _changed = true;
    }

    private ResultLine[] ReadSessions(ReadOnlySpan<byte> part, bool whole, int running)
    {
        var results = new ResultLine[Frame.MaxCars];
        _session = -1;
        Span<char> key = stackalloc char[TextParts.LongestKey];
        var lines = new TextLines(part, key);
        while (lines.Next() && lines.Key is not "Sessions")
            if (lines.Key is "CurrentSessionNum") _session = lines.Whole();
        var wanted = _session < 0 ? running : _session;
        var (sessions, rubber) = (new List<SessionItem>(4), new Dictionary<int, string>());
        var entries = new TextEntries(part, "Sessions");
        while (entries.Next())
        {
            var (number, type, name, surface) = (-1, "", "", "");
            var (time, laps) = (double.NaN, -1);
            lines = new TextLines(entries.Current, key);
            while (lines.Next() && lines.Key is not "ResultsPositions")
            {
                switch (lines.Key)
                {
                    case "SessionNum": number = lines.Whole(); break;
                    case "SessionLaps": laps = lines.Whole(); break;
                    case "SessionTime": time = lines.Number(); break;
                    case "SessionType": type = Text(lines); break;
                    case "SessionName": name = Text(lines) is { Length: > 1 } loud ? loud[0] + loud[1..].ToLowerInvariant() : ""; break;    // "OPEN QUALIFY"
                    case "SessionTrackRubberState": surface = Text(lines); break;
                }
            }
            if (number is < 0 or > 50 || (!whole && entries.IsLast)) continue;
            while (sessions.Count < number) sessions.Add(new SessionItem(sessions.Count, SessionKind.Unknown, "", double.NaN, -1));
            // if (sessions.Count == number) sessions.Add(new SessionItem(number, KindOf(type), name, time, laps));  // 261226-111726 CLA
            if (sessions.Count == number) sessions.Add(new SessionItem(number, KindOf(type), name, time, laps) { Alone = type.StartsWith("Lone", StringComparison.Ordinal) });  // 261226-111726 CLA
            if (surface.Length > 0) rubber[number] = surface;
            if (number == wanted) ReadResults(entries.Current, results);
        }
        if (whole || _sessions.Count == 0)
        {
            KeepAll(ref _sessions, sessions);
            KeepAll(ref _rubber, rubber);
        }
        return results;
    }

    private static SessionKind KindOf(string type) =>
        type.Contains("Race", StringComparison.Ordinal) ? SessionKind.Race
        : type.Contains("Qual", StringComparison.Ordinal) ? SessionKind.Qualifying
        : type.Contains("Warm", StringComparison.Ordinal) ? SessionKind.WarmUp
        : type.Contains("Test", StringComparison.Ordinal) ? SessionKind.Testing
        : type.Contains("Practice", StringComparison.Ordinal) ? SessionKind.Practice : SessionKind.Unknown;

    private static void ReadResults(ReadOnlySpan<byte> session, ResultLine[] results)
    {
        Span<char> key = stackalloc char[TextParts.LongestKey];
        var entries = new TextEntries(session, "ResultsPositions");
        while (entries.Next())
        {
            var (car, place, classPlace, laps, last, best, reason) = (-1, 0, 0, -1, float.NaN, float.NaN, CarOutcome.Unknown);
            var lines = new TextLines(entries.Current, key);
            while (lines.Next())
            {
                switch (lines.Key)
                {
                    case "CarIdx": car = lines.Whole(); break;
                    case "Position": place = lines.Whole(); break;
                    case "ClassPosition": classPlace = lines.Whole() + 1; break;    // counts from 0, the place itself from 1
                    case "LapsComplete": laps = lines.Whole(); break;
                    case "LastTime": last = LapTime(lines); break;
                    case "FastestTime": best = LapTime(lines); break;
                    case "ReasonOutStr":
                        // Seen so far: "Running", "Disco" and "DQ".
                        reason = lines.Value.StartsWith("Run"u8) ? CarOutcome.Running : lines.Value.StartsWith("DQ"u8) || lines.Value.StartsWith("Disq"u8) ? CarOutcome.Disqualified
                            : lines.Value.IsEmpty ? CarOutcome.Unknown : CarOutcome.Retired;
                        break;
                }
            }
            if ((uint)car < (uint)results.Length && place > 0) results[car] = new ResultLine(place, classPlace, laps, last, best, reason);
        }
    }

    private static float LapTime(in TextLines lines) => lines.Number() is > 0 and var time ? (float)time : float.NaN;

    private void ReadGrid(ReadOnlySpan<byte> part, bool whole)
    {
        var grid = new Dictionary<int, int>();
        Span<char> key = stackalloc char[TextParts.LongestKey];
        var entries = new TextEntries(part, "Results");
        while (entries.Next())
        {
            var (car, place) = (-1, -1);
            var lines = new TextLines(entries.Current, key);
            while (lines.Next())
                if (lines.Key is "CarIdx") car = lines.Whole();
                else if (lines.Key is "ClassPosition") place = lines.Whole() + 1;
            if (car >= 0 && place > 0 && (whole || !entries.IsLast)) grid[car] = place;
        }
        KeepAll(ref _grid, grid);
    }

    private void ReadSectors(ReadOnlySpan<byte> part, bool whole)
    {
        var sectors = new List<float>(8);
        var lines = new TextLines(part, stackalloc char[TextParts.LongestKey]);
        while (whole && lines.Next())
            if (lines.Key is "SectorStartPct") sectors.Add((float)lines.Number());
        KeepAll(ref _sectors, sectors);
    }

    private void ReadDrivers(ReadOnlySpan<byte> part, bool whole)
    {
        var (tank, share, car, passed, loaded) = (double.NaN, 1.0, new PlayerCarInfo(), 1, "");
        var lines = new TextLines(part, stackalloc char[TextParts.LongestKey]);
        while (lines.Next() && lines.Key is not "Drivers")
        {
            switch (lines.Key)
            {
                case "DriverCarIdx": _player = lines.Whole(); break;
                case "DriverPitTrkPct": Keep(ref _stall, lines.Number() is >= 0 and <= 1 and var stall ? (float)stall : float.NaN); break;
                case "DriverCarRedLine": car = car with { RedlineRpm = Positive(lines) }; break;
                case "DriverCarSLShiftRPM": car = car with { ShiftRpm = Positive(lines) }; break;
                case "DriverCarFuelKgPerLtr": car = car with { FuelKgPerLitre = Positive(lines) }; break;
                case "DriverCarFuelMaxLtr": tank = Positive(lines); break;
                case "DriverCarMaxFuelPct": share = lines.Number() is > 0 and <= 1 and var part1 ? part1 : 1; break;
                case "DriverCarGearNumForward": car = car with { ForwardGears = Math.Max(0, lines.Whole()) }; break;
                case "DriverSetupName": car = car with { SetupName = Text(lines) }; break;
                case "DriverSetupIsModified": car = car with { SetupModified = lines.Yes() }; break;
                case "DriverSetupLoadTypeName": loaded = Text(lines); break;
                case "DriverSetupPassedTech": passed = lines.Whole(); break;
            }
        }
        var (drivers, incidents) = (new DriverEntry?[Frame.MaxCars], new int[Frame.MaxCars]);
        Array.Fill(incidents, -1);
        var last = -1;
        var entries = new TextEntries(part, "Drivers");
        while (entries.Next())
        {
            if (!whole && entries.IsLast) break;
            if (ReadDriver(entries.Current, out var points) is not { } driver) continue;
            drivers[driver.CarIndex] = driver;
            incidents[driver.CarIndex] = points;
            last = Math.Max(last, driver.CarIndex);
        }
        Array.Resize(ref drivers, last + 1);
        NameClasses(drivers);
        for (var i = 0; i < drivers.Length; i++)
            if (drivers[i] is { } driver && _drivers.ElementAtOrDefault(i) is { } known && known == driver) drivers[i] = known;
        if (!drivers.SequenceEqual(_drivers)) (_drivers, _changed) = (drivers, true);
        _incidents = incidents;
        ReadTyres(part);
        // "user" may be his own or a bought one, and into one of the game's own he may have typed anything. "invalid" was seen in fixed races.
        _origin = _rules.FixedSetup || loaded == "fixed" ? SetupOrigin.Series : loaded is "iracing" or "baseline" && !car.SetupModified ? SetupOrigin.Game : SetupOrigin.Unknown;
        var mine = _drivers.ElementAtOrDefault(_player);
        _facts = mine is null ? null : cars.Find(mine.CarPath);
        Keep(ref _car, car with
        {
            Path = mine?.CarPath ?? "", Name = mine?.CarName ?? "", TankLitres = (float)(tank * share), WholeTankLitres = (float)tank, Wheelbase = _facts?.Wheelbase ?? float.NaN, RebuiltIn = _facts?.RebuiltIn ?? "", SetupPassedTech = passed != 0,
        });
        if (_setup is not null && (_setup.CarPath != _car.Path || _setup.Name != _car.SetupName || _setup.Origin != _origin)) Keep(ref _setup, _setup with { CarPath = _car.Path, Name = _car.SetupName, Origin = _origin });
    }

    /// <summary>
    /// In a race against AI the game gives no class a name. Then it is what most models of the class are called: our library knows some, others have it
    /// in their own name or folder ("c8rvettegte"). It is one name for all of them, or the Porsche that leads would give its own to every Corvette.
    /// </summary>
    private void NameClasses(DriverEntry?[] drivers)
    {
        foreach (var type in drivers.OfType<DriverEntry>().Where(static driver => driver is { ClassName: "", IsPaceCar: false }).GroupBy(static driver => driver.ClassId).ToList())
        {
            var models = type.DistinctBy(static driver => driver.CarPath).ToList();
            var name = models.Select(model => cars.Find(model.CarPath)?.Class is { Length: > 0 } known ? known : ClassWords.CodeIn($"{model.CarName} {model.CarPath}"))
                .Where(static name => name.Length > 0).GroupBy(static name => name).MaxBy(static same => same.Count())?.Key;
            if (name is null && models.Count == 1) name = models[0].CarName;
            if (name is null) continue;
            foreach (var driver in type) drivers[driver.CarIndex] = driver with { ClassName = name };
        }
    }

    private static float Positive(in TextLines lines) => lines.Number() is > 0 and var number ? (float)number : float.NaN;

    /// <summary>iRacing's words for compounds to our letters. A car with a single dry tyre calls it "Hard", which says nothing.</summary>
    private void ReadTyres(ReadOnlySpan<byte> part)
    {
        var tyres = new List<char>(3);
        Span<char> key = stackalloc char[TextParts.LongestKey];
        var entries = new TextEntries(part, "DriverTires");
        while (entries.Next())
        {
            var lines = new TextLines(entries.Current, key);
            var mark = TyreMark.Unknown;
            while (lines.Next())
                if (lines.Key is "TireCompoundType" && !lines.Value.IsEmpty)
                    mark = lines.Value[0] switch { (byte)'S' or (byte)'Q' => 'S', (byte)'M' => 'M', (byte)'H' => 'H', (byte)'W' => 'W', _ => 'D' };
            tyres.Add(mark);
        }
        if (tyres.Count(mark => TyreMark.KindOf(mark) == TyreKind.Dry) == 1) tyres = [.. tyres.Select(mark => TyreMark.KindOf(mark) == TyreKind.Dry ? 'D' : mark)];
        KeepAll(ref _tyres, tyres);
    }

    private DriverEntry? ReadDriver(ReadOnlySpan<byte> entry, out int points)
    {
        var (index, user, team, carId, classId, speed, rating, flair) = (-1, 0, 0, 0, 0, 0, -1, 0);
        var (classColor, licenceColor) = (-1, -1);
        var (name, teamName, number, path, carName, shortName, className, licence) = ("", "", "", "", "", "", "", "");
        var (isPace, isWatching, isAi, lap) = (false, false, false, float.NaN);
        points = -1;
        var lines = new TextLines(entry, stackalloc char[TextParts.LongestKey]);
        while (lines.Next())
        {
            switch (lines.Key)
            {
                case "CarIdx": index = lines.Whole(); break;
                case "UserName": name = Text(lines); break;
                case "UserID": user = Math.Max(0, lines.Whole()); break;
                case "TeamID": team = Math.Max(0, lines.Whole()); break;
                case "TeamName": teamName = Text(lines); break;
                case "CarNumber": number = Text(lines); break;
                case "CarPath": path = Text(lines); break;
                case "CarID": carId = lines.Whole(); break;
                case "CarScreenName": carName = Text(lines); break;
                case "CarScreenNameShort": shortName = Text(lines); break;
                case "CarClassID": classId = lines.Whole(); break;
                case "CarClassShortName": className = Text(lines); break;
                case "CarClassRelSpeed": speed = Math.Max(0, lines.Whole()); break;
                case "CarClassColor": classColor = lines.Color(); break;
                // In a replay from a file it is one second for every class.
                case "CarClassEstLapTime": lap = LapTime(lines) is > 5 and var usual ? usual : float.NaN; break;
                // Alone against AI he has a rating of 1, which is none.
                case "IRating": rating = lines.Whole() is > 1 and var known ? known : -1; break;
                case "LicString": licence = Text(lines); break;
                case "LicColor": licenceColor = lines.Color(); break;
                case "FlairID": flair = lines.Whole(); break;
                case "CarIsPaceCar": isPace = lines.Yes(); break;
                case "IsSpectator": isWatching = lines.Yes(); break;
                case "CarIsAI": isAi = lines.Yes(); break;
                case "TeamIncidentCount": points = lines.Whole(); break;
            }
        }
        if (index is < 0 or >= Frame.MaxCars) return null;
        return new DriverEntry
        {
            CarIndex = index, EntryId = StableHash.Of(team > 0 ? team : user, team > 0 || user > 0 ? "" : name, carId), Name = name, TeamName = teamName, DriverId = user, CarNumber = number,
            CarPath = path, CarName = shortName.Length > 0 ? shortName : carName, ClassId = classId, ClassName = className, ClassColor = classColor, ClassSpeed = speed, ReferenceLap = lap,
            Rating = isAi ? -1 : rating, Licence = isAi ? "" : licence, LicenceColor = licenceColor, Country = Countries.Code(flair), IsPaceCar = isPace, IsSpectator = isWatching, IsAi = isAi,
        };
    }

    /// <summary>Everything in the garage as "page/section/item". Until the car stands on its wheels the game shows nonsense, with weights of 0.</summary>
    private void ReadSetup(ReadOnlySpan<byte> part)
    {
        var (values, path, updates) = (new Dictionary<string, string>(100), new List<(int Depth, string Key)>(4), 0);
        var lines = new TextLines(part, stackalloc char[TextParts.LongestKey]);
        while (lines.Next())
        {
            while (path.Count > 0 && path[^1].Depth >= lines.Depth) path.RemoveAt(path.Count - 1);
            if (path.Count == 0 && lines.Key is "UpdateCount") updates = lines.Whole();
            else if (lines.Value.IsEmpty) path.Add((lines.Depth, lines.Key.ToString()));
            else if (lines.Key is "CornerWeight" && lines.Number() == 0) return;
            else values[string.Concat(string.Concat(path.Select(step => step.Key + "/")), lines.Key)] = Text(lines);
        }
        if (values.Count > 0) Keep(ref _setup, new SetupSheet(_car.Path, _car.SetupName, updates, values) { Origin = _origin });
    }

    private string Text(in TextLines lines) => lines.Value.IsEmpty ? "" : lines.Text(_utf8);
}
