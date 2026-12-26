using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Setup;

/// <summary>A car on a track.</summary>
internal sealed record LabPlace(Sim Sim, string Car, string CarName, string Track, string TrackName);

/// <summary>Where the driver has tested, the newest first. The page can open them without the game.</summary>
internal sealed record PlacesDocument : KnowledgeDocument
{
    public IReadOnlyList<LabPlace> Places { get; set; } = [];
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
    /// <summary>Changes that he did not like in this session, and against which complaint they were meant.</summary>
    public IReadOnlyList<(Feeling Complaint, string Setting, int Up)> Refused { get; init; } = [];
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
    public Suits Suits { get; init; }
    public IReadOnlyList<FeelingCheck> Feelings { get; init; } = [];
    /// <summary>What the clicks in the cockpit brought in this session.</summary>
    public IReadOnlyList<ClickEffect> Clicks { get; init; } = [];
    public bool ClicksDoNotHelp { get; init; }
    /// <summary>Settings that an update of the game has brought or taken away since the last visit.</summary>
    public (IReadOnlyList<string> New, IReadOnlyList<string> Gone) GarageNews { get; init; } = ([], []);

    public ShelfEntry? Entry(long print) => Setups.FirstOrDefault(entry => entry.Setup.Print == print);
}

/// <summary>A result as an AI may see it.</summary>
/// <param name="Changes">Null when one of the two setups is restricted.</param>
public sealed record ResultForAi(string Setup, Evidence Time, IReadOnlyList<SettingChange>? Changes);

/// <summary>One dial in the cockpit that is worth a try.</summary>
/// <param name="Dial">Null when no game shows it.</param>
/// <param name="From">As the game shows it now, NaN when it does not.</param>
/// <param name="To">Where it should stand, NaN when there is no number for it.</param>
public sealed record DialTurn(InCarControl? Dial, SettingChange Change, float From, float To);

/// <summary>What the driver has said about a setup, in his own words. It may have been weeks ago.</summary>
public sealed record WordsForAi(string Setup, FeelingNote Note);

/// <summary>The running test as an AI may see it.</summary>
/// <param name="Setup">Label of the setup that is driven or comes next.</param>
/// <param name="ToDo">What to change in the garage, null when it would tell something about a restricted setup: then say that the list is on the screen.</param>
/// <param name="Answers">What Better, Same and Worse mean at the moment, in this order; empty when nothing is asked.</param>
/// <param name="Next">What the button for the next step means at the moment, empty when it means nothing special.</param>
/// <param name="Found">Null as long as the driver has not said how it felt: ask first.</param>
public sealed record TestForAi(TestPhase Phase, int Run, int Runs, string Setup, int Laps, int LapsWanted, IReadOnlyList<SettingChange>? ToDo, string Question, IReadOnlyList<string> Answers, string Next, Evidence? Found, bool StopChanging)
{
    /// <summary>One thing after the other, and what he feels decides whether it stays: nothing is proven, and nothing driven twice.</summary>
    public bool IsByFeel { get; init; }
    /// <summary>One more for every run that is asked for. What takes the place of a change that was left out has the same <see cref="Run"/>, and on a restricted setup the same label.</summary>
    public int Number { get; init; }
    /// <summary>A complete setup is driven or comes next, and no change of the first one.</summary>
    public bool IsWhole { get; init; }
    /// <summary>What is asked for now was driven before in this test, and is not the first setup.</summary>
    public bool IsAgain { get; init; }
    /// <summary>The first setup again, after something new.</summary>
    public bool IsWayBack { get; init; }
    /// <summary>The part of the car that this run changes: says where it can be felt. Null when nothing is changed, and when it would tell something about a restricted setup.</summary>
    public Area? Area { get; init; }
    /// <summary>What he wants to get rid of, <see cref="Feeling.Good"/> when nothing bothers him.</summary>
    public Feeling Complaint { get; init; } = Feeling.Good;
    /// <summary>What he has changed besides. From then on it belongs to the test. Null when it would tell something about a restricted setup.</summary>
    public IReadOnlyList<SettingChange>? Also { get; init; } = [];
    /// <summary>What shall be driven is on the car, in the end what he keeps.</summary>
    public bool IsOnCar { get; init; }
    /// <summary>By feel: the same that has just helped, one step more.</summary>
    public bool IsFurther { get; init; }
    /// <summary>By feel: when he likes it, one step more of the same comes next.</summary>
    public bool HasFurther { get; init; }
    /// <summary>What was tried last is what he goes on with.</summary>
    public bool IsLastKept { get; init; }
    /// <summary>The last lap was driven with another setup than the one that was asked for.</summary>
    public bool IsOtherSetup { get; init; }
    /// <summary>What is on the car is still what he has driven in the run before.</summary>
    public bool IsUnchanged { get; init; }
    /// <summary>Laps of this run that did not count although nobody had expected that.</summary>
    public int Lost { get; init; }
    /// <summary>How it felt against the run before, null as long as he has not said it.</summary>
    public Feeling? Answer { get; init; }
    /// <summary>What is on trial feels better than the first setup, or cures his complaint: that decides where the clock cannot.</summary>
    public bool IsLiked { get; init; }
    /// <summary>What splits the two most likely causes of his complaint, as long as that is asked.</summary>
    public EitherOr? Either { get; init; }
    /// <summary>What became of his complaint: known many laps before the lap time is, so say which of the two is proven. Null like Found, and when it cannot be measured.</summary>
    public Evidence? Felt { get; init; }
    /// <summary>The answer that the numbers speak for, while he decides how to go on: what the button for the next step does then.</summary>
    public CommandKind Suggested { get; init; } = CommandKind.NextTestStep;
    /// <summary>What was tried against the first setup so far, without the one that is asked about now.</summary>
    public IReadOnlyList<TriedForAi> Tried { get; init; } = [];
    /// <summary>What the first setup is now against the one the evening began with: he has kept something. Null when it would tell something about a restricted setup.</summary>
    public IReadOnlyList<SettingChange>? Kept { get; init; } = [];
}

/// <summary>Something that was tried in a test.</summary>
/// <param name="Changes">The main one first. Empty for a complete setup, null when it would tell something about a restricted one.</param>
public sealed record TriedForAi(string Setup, IReadOnlyList<SettingChange>? Changes, Evidence Found);

/// <summary>A plan as an AI may see it. When the driver agrees it goes back to <see cref="SetupLab.Start(PlanForAi)"/>.</summary>
public sealed class PlanForAi
{
    internal PlanForAi(TestPlan plan, Route route, int minutes, Feeling complaint, FeelingPhase where) => (Plan, Route, Minutes, Complaint, Where) = (plan, route, minutes, complaint, where);

    public TestPlan Plan { get; }
    internal Route Route { get; }
    internal int Minutes { get; }
    internal Feeling Complaint { get; }
    internal FeelingPhase Where { get; }
}

/// <summary>The setup lab as an AI may see it. Nothing in here can lead back to a value of a restricted setup.</summary>
public sealed record LabForAi
{
    /// <summary>The car, as the game writes it, and the key of the track that all this is about. Empty when there is none.</summary>
    public (string Car, string Track) Place { get; init; } = ("", "");
    /// <summary>A car on a track and a setup for it are known. Without them there is nothing to plan yet.</summary>
    public bool IsReady { get; init; }
    /// <summary>The series has a fixed setup: nothing can be changed in the garage, only corners can be tried.</summary>
    public bool IsFixed { get; init; }
    public SetupForAi? OnCar { get; init; }
    /// <summary>For the shortest fair comparison: there, over to the other setup, and back.</summary>
    public int LeastMinutes { get; init; }
    /// <summary>The settings in the order in which the manual of the car goes through them, where it is another one than ours: "front heave spring".</summary>
    public IReadOnlyList<string> ManualOrder { get; init; } = [];
    /// <summary>What a corner is called, by the number it has everywhere in here.</summary>
    public IReadOnlyDictionary<int, string> Corners { get; init; } = new Dictionary<int, string>();
    /// <summary>What he does in a corner today, by the same number: the gear at the slowest point, and the metres before the corner where he brakes.</summary>
    public IReadOnlyDictionary<int, (int Gear, float BrakePoint)> Habits { get; init; } = new Dictionary<int, (int, float)>();
    /// <summary>Label of the setup that the results are compared with, the best one for a race first.</summary>
    public string Reference { get; init; } = "";
    public IReadOnlyList<ResultForAi> Results { get; init; } = [];
    public TestForAi? Test { get; init; }
    public TrialPlan? Trial { get; init; }
    public TrialResult? TrialResult { get; init; }
    /// <summary>The next pass of the corner under test is one with the second way, and the last one has counted.</summary>
    public bool WantsSecond { get; init; }
    public bool LastPassCounted { get; init; } = true;
    public IReadOnlyList<FeelingScore> Scores { get; init; } = [];
    public Suits Suits { get; init; }
    public IReadOnlyList<FeelingCheck> Feelings { get; init; } = [];
    public IReadOnlyList<WordsForAi> Said { get; init; } = [];
    /// <summary>What the clicks in the cockpit brought in this session, and that the last four brought nothing.</summary>
    public IReadOnlyList<ClickEffect> Clicks { get; init; } = [];
    public bool ClicksDoNotHelp { get; init; }
}
