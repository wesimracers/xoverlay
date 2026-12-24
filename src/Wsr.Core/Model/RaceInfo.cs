using System.Text.Json.Serialization;
using Wsr.Core.Setup;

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
    public string EventKey { get; init; } = "";
    /// <summary>Version of the game, for example "2026.12.16.02" or "1.5.0.2". Learned numbers can become wrong with a new one.</summary>
    public string GameBuild { get; init; } = "";
    public TrackInfo Track { get; init; } = TrackInfo.Unknown;
    public IReadOnlyList<SessionItem> Sessions { get; init; } = [];
    /// <summary>Indexed by car index; null where no car exists.</summary>
    public IReadOnlyList<DriverEntry?> Drivers { get; init; } = [];
    public PlayerCarInfo PlayerCar { get; init; } = PlayerCarInfo.Unknown;
    public EventRules Rules { get; init; } = new();
    /// <summary>The setup in the player's car, when the game shows it.</summary>
    public SetupSheet? Setup { get; init; }
    /// <summary>Qualifying result: car index to class position from 1.</summary>
    public IReadOnlyDictionary<int, int> QualifyingClassPosition { get; init; } = new Dictionary<int, int>();
    /// <summary>iRacing's words for the rubber on track at the start of each session, by session index.</summary>
    public IReadOnlyDictionary<int, string> RubberText { get; init; } = new Dictionary<int, string>();

    public DriverEntry? Driver(int carIndex) => (uint)carIndex < (uint)Drivers.Count ? Drivers[carIndex] : null;

    public SessionItem? Session(int index) => (uint)index < (uint)Sessions.Count ? Sessions[index] : null;
}

public sealed record TrackInfo
{
    public static readonly TrackInfo Unknown = new();

    /// <summary>Stable key for files and learned data, for example "iracing-435".</summary>
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Layout { get; init; } = "";
    public float LengthMetres { get; init; } = float.NaN;
    public float PitSpeedLimit { get; init; } = float.NaN;
    /// <summary>Start of each timing sector as a lap fraction; the first is 0.</summary>
    public IReadOnlyList<float> SectorStarts { get; init; } = [];
    /// <summary>Lap fraction of the player's pit stall, NaN when unknown.</summary>
    public float PitStallFraction { get; init; } = float.NaN;
    public bool IsOval { get; init; }
    public int TurnCount { get; init; }
}

/// <param name="TimeLimit">Seconds, in races from the green flag on, without the formation lap. NaN when there is none.</param>
public sealed record SessionItem(int Index, SessionKind Kind, string Name, double TimeLimit, int LapLimit);

public sealed record DriverEntry
{
    public int CarIndex { get; init; }
    /// <summary>Stands for the entry (team and car), not for the person: stays when drivers swap, changes when somebody else gets this index.</summary>
    public long EntryId { get; init; }
    public string Name { get; init; } = "";
    public string TeamName { get; init; } = "";
    /// <summary>The game's id of the driver, 0 when unknown. Private: only stored on this PC.</summary>
    public long DriverId { get; init; }
    public string CarNumber { get; init; } = "";
    public string CarPath { get; init; } = "";
    public string CarName { get; init; } = "";
    public int ClassId { get; init; }
    public string ClassName { get; init; } = "";
    /// <summary>The game's class colour as 0xRRGGBB, or -1.</summary>
    public int ClassColor { get; init; } = -1;
    /// <summary>
    /// Relative class speed: higher is faster, the same for all cars of a class, 0 when unknown. LMU publishes none: from the
    /// class name (Hypercar 100, LMP2 80, LMP2 ELMS 75, LMP3 70, GTE 60, GT3 50). rFactor 2: rank of the best laps.
    /// </summary>
    public int ClassSpeed { get; init; }
    /// <summary>The game's reference lap for this car model in the current weather.</summary>
    public float ReferenceLap { get; init; } = float.NaN;
    /// <summary>iRating, or -1.</summary>
    public int Rating { get; init; } = -1;
    /// <summary>Licence as the game writes it, for example "A 3.42".</summary>
    public string Licence { get; init; } = "";
    public int LicenceColor { get; init; } = -1;
    /// <summary>Two-letter ISO code. Empty when unknown or not a country; never cut a name to letters.</summary>
    public string Country { get; init; } = "";
    public bool IsPaceCar { get; init; }
    public bool IsSpectator { get; init; }
    public bool IsAi { get; init; }
}

public sealed record PlayerCarInfo
{
    public static readonly PlayerCarInfo Unknown = new();

    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public float RedlineRpm { get; init; } = float.NaN;
    public float ShiftRpm { get; init; } = float.NaN;
    /// <summary>Fuel the rules allow in the tank, in litres.</summary>
    public float TankLitres { get; init; } = float.NaN;
    public float FuelKgPerLitre { get; init; } = float.NaN;
    public int ForwardGears { get; init; }
    /// <summary>Metres. The reader takes it from the car library; NaN when there is no manual: then balance angles are estimates.</summary>
    public float Wheelbase { get; init; } = float.NaN;
    public string SetupName { get; init; } = "";
    public bool SetupModified { get; init; }
    public bool SetupPassedTech { get; init; } = true;
    /// <summary>The game's tyre number to its letter, see <see cref="TyreMark"/>.</summary>
    public IReadOnlyList<char> TyreMarks { get; init; } = [];
}

public sealed record EventRules
{
    public bool FixedSetup { get; init; }
    public bool TeamRacing { get; init; }
    /// <summary>Points at which the first drive-through comes, or -1.</summary>
    public int IncidentPenaltyAt { get; init; } = -1;
    /// <summary>Points between later drive-throughs, or -1.</summary>
    public int IncidentPenaltyEvery { get; init; } = -1;
    /// <summary>Points at which the car is disqualified, or -1.</summary>
    public int IncidentDisqualifyAt { get; init; } = -1;
    public int FastRepairs { get; init; } = -1;
    /// <summary>Race control can neutralise the whole track (iRacing: CourseCautions "full"; LMU never). False = its chance is zero.</summary>
    public bool FullCourseCautions { get; init; }
    /// <summary>LMU: track-limit points at which the penalty comes, NaN elsewhere.</summary>
    public float TrackLimitAt { get; init; } = float.NaN;
    /// <summary>iRacing's series tag that decides whether fuel and tyres are done together (IMSA, NEC, DTM...).</summary>
    public string SeriesTag { get; init; } = "";
    public bool Official { get; init; }
}

/// <summary>
/// A car setup as a flat list of "Section/Item" to text with units. Its values can be read inside Wsr.Core only: the engineer
/// lives in another project and gets setups through <see cref="ISetupShelf"/>, which knows what may leave this PC.
/// </summary>
public sealed record SetupSheet
{
    public SetupSheet(string carPath, string name, int updateCount, IReadOnlyDictionary<string, string> values) => (CarPath, Name, UpdateCount, Values) = (carPath, name, updateCount, values);

    public string CarPath { get; init; }
    public string Name { get; init; }
    public int UpdateCount { get; init; }
    /// <summary>What the game itself says: fixed by the series, or delivered with the game. Unknown when it says nothing; the driver's own word is on the shelf.</summary>
    public SetupOrigin Origin { get; init; }

    [JsonInclude]
    internal IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>
    /// The position of each setting where the game counts them (LMU), same keys. Compare these, not the texts: LMU writes
    /// the texts in the language of the game. One step in the garage is one position.
    /// </summary>
    [JsonInclude]
    internal IReadOnlyDictionary<string, SettingPosition> Positions { get; init; } = new Dictionary<string, SettingPosition>();
}

/// <param name="Lowest">Lowest and highest position the car allows, both -1 when unknown (setup files do not say it).</param>
/// <param name="Locked">A fixed-setup session does not let the driver change it.</param>
public readonly record struct SettingPosition(int Now, int Lowest = -1, int Highest = -1, bool Locked = false);
