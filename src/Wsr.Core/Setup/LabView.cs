using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>A car on a track.</summary>
internal sealed record LabPlace(Sim Sim, string Car, string CarName, string Track, string TrackName);

/// <summary>Where the driver has tested, the newest first. The page can open them without the game.</summary>
internal sealed record PlacesDocument : KnowledgeDocument
{
    public IReadOnlyList<LabPlace> Places { get; init; } = [];
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PlacesDocument))]
internal sealed partial class PlacesJson : JsonSerializerContext;

/// <param name="Title">See <see cref="SetupShelf.Titles"/>.</param>
/// <param name="Restricted">Nothing of it goes to an AI.</param>
/// <param name="LapsHere">Laps on this track that count.</param>
/// <param name="Said">What the driver has said about it here last, in his own words.</param>
/// <param name="Shop">Where it was bought, empty when nobody knows.</param>
internal sealed record ShelfEntry(ShelfSetup Setup, string Title, SetupOrigin Origin, bool Restricted, int LapsHere, IReadOnlyList<FeelingNote> Said, string Shop);

/// <summary>A setup against the one that everything is compared with.</summary>
/// <param name="Other">A race lap of the one it is compared with, from the same evenings. Never compare race laps of different results.</param>
/// <param name="Balance">Another balance shows many laps before another lap time does, and so do slides.</param>
internal sealed record SetupResult(ShelfSetup Setup, Evidence Time, RaceLap Race, RaceLap Other, Evidence Balance, Evidence Slides)
{
    /// <summary>Seconds per lap over a race distance, mistakes included. Positive = better.</summary>
    public float RaceGain => Other.Total - Race.Total;
}

/// <summary>A test of one corner.</summary>
/// <param name="IsOver">He has ended it, and only looks at what came out.</param>
internal sealed record TrialView(TrialPlan Plan, bool WantsSecond, int Done, TrialResult Result, bool LastCounted, bool IsOver);

/// <summary>Everything the page shows. Made on the worker and replaced as a whole.</summary>
internal sealed record LabView
{
    public static readonly LabView Empty = new();

    public LabPlace? Place { get; init; }
    public IReadOnlyList<LabPlace> Places { get; init; } = [];
    public CarFacts? Facts { get; init; }
    public IReadOnlyDictionary<string, float> Steps { get; init; } = new Dictionary<string, float>();
    /// <summary>The one that was on the car last first.</summary>
    public IReadOnlyList<ShelfEntry> Setups { get; init; } = [];
    /// <summary>Print of the setup on the car, 0 when the game does not show it.</summary>
    public long OnCar { get; init; }
    /// <summary>The session does not allow changes in the garage.</summary>
    public bool IsFixed { get; init; }
    /// <summary>The driver's own spread in percent of the lap, NaN until it is known.</summary>
    public double Noise { get; init; } = double.NaN;
    /// <summary>Seconds, NaN when unknown.</summary>
    public double Lap { get; init; } = double.NaN;
    public TestView? Test { get; init; }
    public TrialView? Trial { get; init; }
    /// <summary>The setup everything is compared with, 0 without any laps.</summary>
    public long Reference { get; init; }
    public IReadOnlyList<SetupResult> Results { get; init; } = [];
    /// <summary>What a corner is called, by its number.</summary>
    public IReadOnlyDictionary<int, string> Corners { get; init; } = new Dictionary<int, string>();
    /// <summary>What he does in a corner today, from his last runs: the gear at the slowest point and the metres before the corner where he brakes.</summary>
    public IReadOnlyDictionary<int, (int Gear, float BrakePoint)> Habits { get; init; } = new Dictionary<int, (int, float)>();
    /// <summary>The knobs in the cockpit as they stood in his last run, by <see cref="InCarControl"/>. NaN = the car does not have it. Empty without a run.</summary>
    public IReadOnlyList<float> Controls { get; init; } = [];
    public IReadOnlyList<FeelingScore> Scores { get; init; } = [];
    public IReadOnlyList<FeelingCheck> Feelings { get; init; } = [];
    /// <summary>What the clicks in the cockpit brought in this session.</summary>
    public IReadOnlyList<ClickEffect> Clicks { get; init; } = [];
    public bool ClicksDoNotHelp { get; init; }
    /// <summary>Settings that an update of the game has brought or taken away since the last visit.</summary>
    public (IReadOnlyList<string> New, IReadOnlyList<string> Gone) GarageNews { get; init; } = ([], []);

    public ShelfEntry? Entry(long print) => Setups.FirstOrDefault(entry => entry.Setup.Print == print);
}

/// <summary>A result as an AI may see it.</summary>
/// <param name="Race">A lap over a race distance, and beside it one with the setup it is compared with, from the same evenings.</param>
/// <param name="Balance">Often known before a gain in time is: say which of the two is proven.</param>
/// <param name="Changes">Null when one of the two setups is restricted.</param>
public sealed record ResultForAi(string Setup, SetupOrigin Origin, Evidence Time, RaceLap Race, RaceLap Other, Evidence Balance, Evidence Slides, IReadOnlyList<SettingChange>? Changes);

/// <summary>What the driver has said about a setup, in his own words. It may have been weeks ago.</summary>
public sealed record WordsForAi(string Setup, FeelingNote Note);

/// <summary>The running test as an AI may see it.</summary>
/// <param name="Setup">Label of the setup that is driven or comes next.</param>
/// <param name="ToDo">What to change in the garage, null when it would tell something about a restricted setup: then say that the list is on the screen.</param>
/// <param name="Feel">What to pay attention to. Empty when it would tell what was changed on a restricted setup.</param>
/// <param name="Answers">What Better, Same and Worse mean at the moment, in this order; empty when nothing is asked.</param>
/// <param name="Next">What the button for the next step means at the moment, empty when it means nothing special.</param>
/// <param name="Found">Null as long as the driver has not said how it felt: ask first.</param>
public sealed record TestForAi(TestPhase Phase, int Run, int Runs, string Setup, int Laps, int LapsWanted, IReadOnlyList<SettingChange>? ToDo, string Feel, string Question, IReadOnlyList<string> Answers, string Next, Evidence? Found, bool StopChanging, float SecondsLeft);

/// <summary>A plan as an AI may see it. When the driver agrees it goes back to <see cref="SetupLab.Start(PlanForAi)"/>.</summary>
public sealed class PlanForAi
{
    internal PlanForAi(TestPlan plan, Route route, int minutes, Feeling complaint, FeelingPhase where) => (Plan, Route, Minutes, Complaint, Where) = (plan, route, minutes, complaint, where);

    public TestPlan Plan { get; }
    /// <summary>Seconds per lap from which it at least points the right way.</summary>
    public float SmallestHint => Route.SmallestHint;
    internal Route Route { get; }
    internal int Minutes { get; }
    internal Feeling Complaint { get; }
    internal FeelingPhase Where { get; }
}

/// <summary>The setup lab as an AI may see it. Nothing in here can lead back to a value of a restricted setup.</summary>
public sealed record LabForAi
{
    public SetupForAi? OnCar { get; init; }
    /// <summary>What a corner is called, by the number it has everywhere in here.</summary>
    public IReadOnlyDictionary<int, string> Corners { get; init; } = new Dictionary<int, string>();
    /// <summary>Label of the setup that the results are compared with, the best one for a race first.</summary>
    public string Reference { get; init; } = "";
    public IReadOnlyList<ResultForAi> Results { get; init; } = [];
    public TestForAi? Test { get; init; }
    public TrialPlan? Trial { get; init; }
    public TrialResult? TrialResult { get; init; }
    public IReadOnlyList<FeelingScore> Scores { get; init; } = [];
    public IReadOnlyList<FeelingCheck> Feelings { get; init; } = [];
    public IReadOnlyList<WordsForAi> Said { get; init; } = [];
    /// <summary>What the clicks in the cockpit brought in this session, and that the last four brought nothing.</summary>
    public IReadOnlyList<ClickEffect> Clicks { get; init; } = [];
    public bool ClicksDoNotHelp { get; init; }
}
