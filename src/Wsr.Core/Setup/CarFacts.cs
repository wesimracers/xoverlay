namespace Wsr.Core.Setup;

/// <summary>What a higher number of a setting does. Unknown means: never state a direction, let the driver's test decide.</summary>
public enum Direction : sbyte { Unknown = 0, HigherIsMore = 1, HigherIsLess = -1 }

/// <summary>Average ride height on track in millimetres at which the car works best.</summary>
public sealed record RideHeightTarget(float Front, float Rear, string Note);

/// <summary>What must change together with one step of rear wing to keep the balance: one of the two. Up and down differ on some cars (LMP2: front -3.0 mm for +1, but +2.0 mm for -1).</summary>
public sealed record WingRule(float FrontPerStepUp, float RearPerStepUp, float FrontPerStepDown, float RearPerStepDown, float MostDownforceWing);

/// <summary>Direction of the balance when the number goes up, by phase: a differential can do the opposite on entry and exit.</summary>
public readonly record struct BalanceEffect(Direction Entry, Direction Middle, Direction Exit);

/// <summary>One adjustable thing on one car.</summary>
/// <param name="Id">Our own stable name: "rear-wing", "front-bar", "traction-control".</param>
/// <param name="MoreOversteer">HigherIsMore = more oversteer in that phase.</param>
/// <param name="Step">Smallest step, NaN when unknown.</param>
/// <param name="Off">The number that switches it off, NaN when it cannot be switched off.</param>
public sealed record SettingFacts(string Id, string Name, Direction Amount, BalanceEffect MoreOversteer, float Step, float Min, float Max, float Off, string Phase, string Effect);

/// <summary>
/// Facts about one car, in our own words, from the official manuals. Never the manual's text. Order of trust when they
/// disagree: live data, the driver's own tests, this.
/// </summary>
public sealed record CarFacts
{
    /// <summary>The names the game uses for this car.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];
    public string Name { get; init; } = "";
    public string Class { get; init; } = "";
    public float Wheelbase { get; init; } = float.NaN;
    public float WeightKg { get; init; } = float.NaN;
    public bool Hybrid { get; init; }
    public bool HasAbs { get; init; }
    public bool HasTractionControl { get; init; }
    public RideHeightTarget? RideHeight { get; init; }
    public WingRule? Wing { get; init; }
    public IReadOnlyList<SettingFacts> Settings { get; init; } = [];
    /// <summary>Setting ids in the order worth testing on this car.</summary>
    public IReadOnlyList<string> TestOrder { get; init; } = [];
    /// <summary>The game's own variable and what it really is on this car, only where its name misleads: "dcABS" is brake migration on the Cadillac GTP.</summary>
    public IReadOnlyDictionary<string, Model.InCarControl> ControlNames { get; init; } = new Dictionary<string, Model.InCarControl>();
    /// <summary>Setting ids the driver can change while driving.</summary>
    public IReadOnlyList<string> InCockpit { get; init; } = [];
    /// <summary>Short facts that fit nowhere else, for example how the hybrid modes behave.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string ManualUrl { get; init; } = "";
    /// <summary>The numbers were checked by a person, not only read by a script.</summary>
    public bool Checked { get; init; }
}

public interface ICarLibrary
{
    /// <summary>Null when there is no manual for the car: then the engineer must say so.</summary>
    CarFacts? Find(string carPath);
}

/// <summary>A library without a single car.</summary>
public sealed class NoCars : ICarLibrary
{
    public static readonly NoCars Instance = new();

    public CarFacts? Find(string carPath) => null;
}
