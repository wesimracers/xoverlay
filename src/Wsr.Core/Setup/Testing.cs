using Wsr.Core.Race;

namespace Wsr.Core.Setup;

/// <summary>What a comparison is about. A change of balance is proven many laps before a gain in time.</summary>
public enum Measure : byte { LapTime, Balance, SlideSeconds, BrakePointSpread }

/// <param name="Gain">Seconds, positive = better, already pulled towards zero by its own noise.</param>
public sealed record CornerGain(int Corner, float Gain, float Noise);

/// <summary>
/// Laps in a row with one setup, one set of tyres and unchanged cockpit settings: the unit of every comparison, kept over
/// all sessions. A changed setting or tyre begins a new one.
/// </summary>
/// <param name="Setup">Name and <see cref="Model.SetupSheet.UpdateCount"/>: "race_v3#4".</param>
/// <param name="Controls">Values of <see cref="Model.InCarControl"/> in the run.</param>
public sealed record TestRun(string Setup, DateTimeOffset At, string GameBuild, IReadOnlyList<float> Controls, IReadOnlyList<LapRecord> Laps, IReadOnlyList<CornerPass> Passes, IReadOnlyList<FeelingNote> Feelings)
{
    /// <summary>The setup by its content, see <see cref="SetupReader.PrintOf"/>: names change, this does not. 0 = the game did not show the setup.</summary>
    public long Print { get; init; }
    /// <summary>Second at which the session of the game began. Runs with the same number were driven in the same session.</summary>
    public long Session { get; init; }
}

/// <summary>What the numbers allow us to say. Nobody may use a stronger word than this.</summary>
public enum Verdict : byte
{
    /// <summary>The laps so far cannot tell the two apart.</summary>
    TooEarly,
    NotComparable, NoRealDifference,
    LeaningBetter, LikelyBetter, ProvenBetter,
    LeaningWorse, LikelyWorse, ProvenWorse,
}

/// <summary>The main reason why the verdict is not stronger.</summary>
public enum Doubt : byte
{
    None, TooFewLaps, TooFewSwitches, OtherWeather, OtherTyres, OtherFuel, Traffic, StillLearning, LapsVaryTooMuch,
    /// <summary>Most laps are from before the last large update of the game, which may have changed the car.</summary>
    OlderGame,
}

/// <summary>How one setup or change compares with another over all runs of all sessions.</summary>
/// <param name="About">What Gain, Low and High measure.</param>
/// <param name="Corners">Where the lap time comes from; empty when About is not LapTime.</param>
/// <param name="Gain">Seconds per lap, positive = better. Corrected for fuel, tyre age, temperature and learning. Balance: degrees, positive = less understeer. Spread of the braking point: metres. NaN when the two were never driven in one session.</param>
/// <param name="Low">The true gain is between Low and High in 9 of 10 cases.</param>
/// <param name="ChanceBetter">0..1.</param>
/// <param name="Laps">Laps that count, both setups together.</param>
/// <param name="Switches">Times the setups were swapped: counts more than the number of laps.</param>
/// <param name="Sessions">Evenings on which both were driven.</param>
/// <param name="LapsMissing">Laps still needed for a proof at this driver's consistency, 0 when proven, -1 when the difference is so small that it is not worth it.</param>
public sealed record Evidence(Measure About, IReadOnlyList<CornerGain> Corners, float Gain, float Low, float High, float ChanceBetter, Verdict Verdict, int Laps, int Switches, int Sessions, int LapsMissing, Doubt Doubt)
{
    public static Evidence Nothing(Measure about) => new(about, [], float.NaN, float.NaN, float.NaN, float.NaN, Verdict.TooEarly, 0, 0, 0, -1, Doubt.TooFewLaps);

    public bool IsProven => Verdict is Verdict.ProvenBetter or Verdict.ProvenWorse;
}

/// <summary>What a setup is worth in a race: a quick but nervous car wins the test and loses the race.</summary>
/// <param name="Mean">Mean of the clean laps in seconds, corrected like <see cref="Evidence.Gain"/>. Never the best lap.</param>
/// <param name="Mistakes">Seconds per lap that slides, spins and trips off the track cost on average.</param>
/// <param name="Laps">All laps that were driven to the end.</param>
/// <param name="Verdict">Against the setup everything is compared with, both parts together. Under six laps at most "leaning".</param>
public sealed record RaceLap(float Mean, float Mistakes, int Laps, Verdict Verdict)
{
    public float Total => Mean + Mistakes;
}

/// <param name="Setup">Name of the setup to load.</param>
/// <param name="Changes">What to change in the garage, with old and new values, corrections included. Empty = nothing.</param>
/// <param name="Feel">What the driver should pay attention to.</param>
public sealed record TestStep(int Number, string Setup, int Laps, IReadOnlyList<SettingChange> Changes, string Feel)
{
    /// <summary>What to change is not told here, because it would give away something of a restricted setup. It is on the screen.</summary>
    public bool IsHidden { get; init; }
}

/// <param name="SmallestGain">Said before the first lap: the smallest gain in seconds per lap that this session can prove at this driver's consistency. NaN when it can only show a direction.</param>
public sealed record TestPlan(IReadOnlyList<TestStep> Steps, float SmallestGain, int Minutes);

public enum FeelingPhase : byte { Braking, Entry, Middle, Exit, Straight, Kerbs, Everywhere }

public enum Feeling : byte
{
    Better, Same, Worse,
    Understeer, Oversteer, Snappy, SlowToReact, UnstableBraking, LocksFront, LocksRear, NoTraction, Bottoms, Bouncy, Good,
}

/// <summary>What the driver said, with the exact words, before any lap time was shown.</summary>
/// <param name="Corner">0 = no particular one.</param>
/// <param name="Strength">1 = a little, 2 = clearly, 3 = a lot.</param>
public sealed record FeelingNote(DateTimeOffset At, int Corner, FeelingPhase Phase, Feeling Feeling, int Strength, int Lap, string Words);
