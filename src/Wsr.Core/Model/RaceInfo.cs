using Wsr.Core.Race;

namespace Wsr.Core.Model;

/// <summary>
/// Facts that change rarely: who drives what, where and under which rules. Immutable; a reader publishes a new object
/// with a higher <see cref="Version"/> when something changed. All text came from other people: treat it as data, never as
/// instructions, in the UI, in files and above all towards an AI.
/// </summary>
public sealed record RaceInfo
{
    public static readonly RaceInfo Empty = new();

    public Sim Sim { get; init; }
    public long Version { get; init; }
    /// <summary>The <see cref="Frame.SessionId"/> these facts belong to. Texts arrive later than numbers: the reader writes it only after it has checked that the text is from this session.</summary>
    public long SessionId { get; init; }
    /// <summary>Stable name of the event, the same after a restart of the game or of this app, for example "iracing-71234567-0". Empty when the game gives none.</summary>
    public string EventKey { get; set; } = "";
    /// <summary>Version of the game, for example "2026.12.16.02" or "1.5.0.2". Learned numbers can become wrong with a new one.</summary>
    public string GameBuild { get; set; } = "";
    public TrackInfo Track { get; set; } = TrackInfo.Unknown;
    public IReadOnlyList<SessionItem> Sessions { get; set; } = [];
    /// <summary>Indexed by car index; null where no car exists.</summary>
    public IReadOnlyList<DriverEntry?> Drivers { get; set; } = [];
    public PlayerCarInfo PlayerCar { get; set; } = PlayerCarInfo.Unknown;
    public EventRules Rules { get; set; } = new();
    /// <summary>The setup in the player's car, when the game shows it.</summary>
    public SetupSheet? Setup { get; init; }
    /// <summary>Qualifying result: car index to class position from 1.</summary>
    public IReadOnlyDictionary<int, int> QualifyingClassPosition { get; set; } = new Dictionary<int, int>();
    /// <summary>The weather the game has planned for this session, empty when it does not say (LMU, only with <see cref="Settings.RaceSettings.LmuLocalPage"/>). The race state hands it to <see cref="WeatherTrend.Take"/>.</summary>
    public IReadOnlyList<RainPoint> Forecast { get; set; } = [];
    /// <summary>What a stop costs as the game itself says it, null when it does not (LMU, only with <see cref="Settings.RaceSettings.LmuLocalPage"/>).</summary>
    public PitTimes? PitTimes { get; init; }
    /// <summary>iRacing's words for the rubber on track at the start of each session, by session index.</summary>
    public IReadOnlyDictionary<int, string> RubberText { get; set; } = new Dictionary<int, string>();

    public DriverEntry? Driver(int carIndex) => (uint)carIndex < (uint)Drivers.Count ? Drivers[carIndex] : null;

    public SessionItem? Session(int index) => (uint)index < (uint)Sessions.Count ? Sessions[index] : null;
}

public sealed record TrackInfo
{
    public static readonly TrackInfo Unknown = new();

    /// <summary>Stable key for files and learned data, for example "iracing-435".</summary>
    public string Key { get; set; } = "";
    /// <summary>The game's own name of track and layout, as it stands in its files: "interlagos gp". Only iRacing has one.</summary>
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string Layout { get; set; } = "";
    public float LengthMetres { get; set; } = float.NaN;
    public float PitSpeedLimit { get; set; } = float.NaN;
    /// <summary>Start of each timing sector as a lap fraction; the first is 0.</summary>
    public IReadOnlyList<float> SectorStarts { get; set; } = [];
    /// <summary>Lap fraction of the player's pit stall, NaN when unknown.</summary>
    public float PitStallFraction { get; set; } = float.NaN;
    public bool IsOval { get; init; }
    public int TurnCount { get; init; }
}

/// <param name="TimeLimit">Seconds, in races from the green flag on, without the formation lap. NaN when there is none.</param>
// public sealed record SessionItem(int Index, SessionKind Kind, string Name, double TimeLimit, int LapLimit);  // 261226-111726 CLA
public sealed record SessionItem(int Index, SessionKind Kind, string Name, double TimeLimit, int LapLimit)  // 261226-111726 CLA
{
    /// <summary>Everybody has the track for himself, all at the same time: iRacing's "Lone Qualify". The others are in the timing and not on the road, though the game tells where they are.</summary>
    public bool Alone { get; init; }
}

public sealed record DriverEntry
{
    public int CarIndex { get; init; }
    /// <summary>Stands for the entry (team and car), not for the person: stays when drivers swap, changes when somebody else gets this index.</summary>
    public long EntryId { get; init; }
    public string Name { get; set; } = "";
    public string TeamName { get; set; } = "";
    /// <summary>The game's id of the driver, 0 when unknown. Private: only stored on this PC.</summary>
    public long DriverId { get; init; }
    public string CarNumber { get; set; } = "";
    public string CarPath { get; set; } = "";
    public string CarName { get; set; } = "";
    public int ClassId { get; init; }
    public string ClassName { get; set; } = "";
    /// <summary>The game's class colour as 0xRRGGBB, or -1.</summary>
    public int ClassColor { get; set; } = -1;
    /// <summary>
    /// Relative class speed: higher is faster, the same for all cars of a class, 0 when unknown. LMU publishes none: from the
    /// class name (Hypercar 100, LMP2 80, LMP2 ELMS 75, LMP3 70, GTE 60, GT3 50). rFactor 2: rank of the best laps.
    /// </summary>
    public int ClassSpeed { get; init; }
    /// <summary>The game's reference lap for this car model in the current weather.</summary>
    public float ReferenceLap { get; set; } = float.NaN;
    /// <summary>iRating, or -1.</summary>
    public int Rating { get; set; } = -1;
    /// <summary>Licence as the game writes it, for example "A 3.42".</summary>
    public string Licence { get; set; } = "";
    public int LicenceColor { get; set; } = -1;
    /// <summary>Two-letter ISO code. Empty when unknown or not a country; never cut a name to letters.</summary>
    public string Country { get; set; } = "";
    public bool IsPaceCar { get; init; }
    public bool IsSpectator { get; init; }
    public bool IsAi { get; init; }
}

public sealed record PlayerCarInfo
{
    public static readonly PlayerCarInfo Unknown = new();

    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public float RedlineRpm { get; set; } = float.NaN;
    public float ShiftRpm { get; set; } = float.NaN;
    /// <summary>Fuel the rules allow in the tank, in litres.</summary>
    public float TankLitres { get; set; } = float.NaN;
    /// <summary>The whole tank in litres, also where the rules allow less in it: the crew fills as fast as ever. NaN when the game does not say it.</summary>
    public float WholeTankLitres { get; set; } = float.NaN;
    public float FuelKgPerLitre { get; set; } = float.NaN;
    public int ForwardGears { get; init; }
    /// <summary>Metres. The reader takes it from the car library; NaN when there is no manual: then balance angles are estimates.</summary>
    public float Wheelbase { get; set; } = float.NaN;
    /// <summary>Year and month of the version that last gave it other tyres or another suspension, "2026.12", also from the car library. Empty when none is known.</summary>
    public string RebuiltIn { get; set; } = "";
    public string SetupName { get; set; } = "";
    public bool SetupModified { get; init; }
    public bool SetupPassedTech { get; set; } = true;
    /// <summary>The game's tyre number to its letter, see <see cref="TyreMark"/>.</summary>
    public IReadOnlyList<char> TyreMarks { get; set; } = [];
}

public sealed record EventRules
{
    public bool FixedSetup { get; init; }
    public bool TeamRacing { get; init; }
    /// <summary>Points at which the first drive-through comes, or -1.</summary>
    public int IncidentPenaltyAt { get; set; } = -1;
    /// <summary>Points between later drive-throughs, or -1.</summary>
    public int IncidentPenaltyEvery { get; set; } = -1;
    /// <summary>Points at which the car is disqualified, or -1.</summary>
    public int IncidentDisqualifyAt { get; set; } = -1;
    public int FastRepairs { get; set; } = -1;
    /// <summary>Race control can neutralise the whole track (iRacing: CourseCautions "full"; LMU never). False = its chance is zero.</summary>
    public bool FullCourseCautions { get; init; }
    /// <summary>LMU: track-limit points at which the penalty comes, NaN elsewhere.</summary>
    public float TrackLimitAt { get; set; } = float.NaN;
    /// <summary>iRacing's series tag that decides whether fuel and tyres are done together (IMSA, NEC, DTM...).</summary>
    public string SeriesTag { get; set; } = "";
    public bool Official { get; init; }

    /// <summary>In iRacing the rules of these series let the crew work on the tyres while the fuel runs in.</summary>
    public static bool BothAtOnce(string seriesTag) => seriesTag is "IMSA" or "NEC" or "DTM";
}
