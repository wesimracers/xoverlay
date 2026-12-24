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
public sealed record TestRun(string Setup, DateTimeOffset At, string GameBuild, IReadOnlyList<float> Controls, IReadOnlyList<LapRecord> Laps, IReadOnlyList<CornerPass> Passes, IReadOnlyList<FeelingNote> Feelings);

/// <summary>What the numbers allow us to say. Nobody may use a stronger word than this.</summary>
public enum Verdict : byte
{
    TooEarly, NotComparable, NoRealDifference,
    LeaningBetter, LikelyBetter, ProvenBetter,
    LeaningWorse, LikelyWorse, ProvenWorse,
}

/// <summary>The main reason why the verdict is not stronger.</summary>
public enum Doubt : byte { None, TooFewLaps, TooFewSwitches, OtherWeather, OtherTyres, OtherFuel, Traffic, StillLearning, LapsVaryTooMuch }

/// <summary>How one setup or change compares with another over all runs of all sessions.</summary>
/// <param name="About">What Gain, Low and High measure.</param>
/// <param name="Corners">Where the lap time comes from; empty when About is not LapTime.</param>
/// <param name="Gain">Seconds per lap, positive = better. Corrected for fuel, tyre age, temperature and learning.</param>
/// <param name="Low">The true gain is between Low and High in 9 of 10 cases.</param>
/// <param name="ChanceBetter">0..1.</param>
/// <param name="Switches">Times the setups were swapped: counts more than the number of laps.</param>
/// <param name="LapsMissing">Laps still needed for a proof at this driver's consistency, 0 when proven.</param>
public sealed record Evidence(Measure About, IReadOnlyList<CornerGain> Corners, float Gain, float Low, float High, float ChanceBetter, Verdict Verdict, int Laps, int Switches, int Sessions, int LapsMissing, Doubt Doubt);

/// <param name="Setup">Name of the setup to load.</param>
/// <param name="Changes">What to change in the garage, with old and new values, corrections included. Empty = nothing.</param>
/// <param name="Feel">What the driver should pay attention to.</param>
public sealed record TestStep(int Number, string Setup, int Laps, IReadOnlyList<SettingChange> Changes, string Feel);

/// <param name="SmallestGain">Said before the first lap: the smallest gain in seconds per lap that this session can prove at this driver's consistency.</param>
public sealed record TestPlan(IReadOnlyList<TestStep> Steps, float SmallestGain, int Minutes);

public enum FeelingPhase : byte { Braking, Entry, Middle, Exit, Straight, Kerbs, Everywhere }

public enum Feeling : byte
{
    Better, Same, Worse,
    Understeer, Oversteer, Snappy, SlowToReact, UnstableBraking, LocksFront, LocksRear, NoTraction, Bottoms, Bouncy, Good,
}

/// <summary>What the driver said, with the exact words, before any lap time was shown.</summary>
/// <param name="Strength">1 = a little, 2 = clearly, 3 = a lot.</param>
public sealed record FeelingNote(DateTimeOffset At, int Corner, FeelingPhase Phase, Feeling Feeling, int Strength, int Lap, string Words);
