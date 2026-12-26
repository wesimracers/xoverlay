namespace Wsr.Core.Setup;

/// <summary>What a higher number of a setting does. Unknown means: never state a direction, let the driver's test decide.</summary>
public enum Direction : sbyte { Unknown = 0, HigherIsMore = 1, HigherIsLess = -1 }

/// <summary>Average ride height on track in millimetres at which the car works best. NaN = the note says it in words.</summary>
public sealed record RideHeightTarget(float Front, float Rear, string Note)
{
    /// <inheritdoc cref="SettingFacts.Checked"/>
    public bool Checked { get; init; }
}

/// <summary>
/// What must change together with the rear wing to keep the balance: one of the two, in millimetres for a change of 1 in the
/// number of the wing, whatever its smallest step is. Up and down differ on some cars (LMP2: front -3.0 mm for +1, but +2.0 mm for -1).
/// </summary>
public sealed record WingRule(float FrontPerStepUp, float RearPerStepUp, float FrontPerStepDown, float RearPerStepDown, float MostDownforceWing)
{
    /// <inheritdoc cref="SettingFacts.Checked"/>
    public bool Checked { get; init; }
}

/// <summary>Direction of the balance when the number goes up, by phase: a differential can do the opposite on entry and exit.</summary>
public readonly record struct BalanceEffect(Direction Entry, Direction Middle, Direction Exit);

/// <summary>One adjustable thing on one car. All numbers are those the game shows.</summary>
/// <param name="Id">Our own stable name: "rear-wing", "front-bar", "traction-control".</param>
/// <param name="Amount">More of what the name says: more wing, a stiffer bar, more help, more camber, a wider gap, a raised corner for perches and pushrods.</param>
/// <param name="MoreOversteer">HigherIsMore = more oversteer in that phase.</param>
/// <param name="Step">Smallest step, NaN when unknown.</param>
/// <param name="Off">The number that switches it off, NaN when it cannot be switched off.</param>
public sealed record SettingFacts(string Id, string Name, Direction Amount, BalanceEffect MoreOversteer, float Step, float Min, float Max, float Off, string Effect)
{
    /// <summary>"mm", "N/mm", "degrees", "clicks"; empty for plain numbers.</summary>
    public string Unit { get; init; } = "";
    /// <summary>Everything there is to choose from where it has no even steps: "Soft", "Medium", "Stiff". A later place counts like a higher number. Empty when unknown.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];
    /// <summary>What is special about it on this car, empty when nothing is.</summary>
    public string Note { get; init; } = "";
    /// <summary>
    /// The numbers were read in the official manual, in the game or in its release notes, not only taken over from somewhere,
    /// and no later update is known to have changed them. False = say "probably". Directions need no such mark: a doubtful one is Unknown.
    /// </summary>
    public bool Checked { get; init; }
}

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
    /// <summary>Metres.</summary>
    public float Wheelbase { get; init; } = float.NaN;
    /// <summary>Dry, as the manual says. The balance of performance moves it every season: work with the corner weights.</summary>
    public float WeightKg { get; init; } = float.NaN;
    public bool HasAbs { get; init; }
    public RideHeightTarget? RideHeight { get; init; }
    public WingRule? Wing { get; init; }
    public IReadOnlyList<SettingFacts> Settings { get; init; } = [];
    /// <summary>Setting ids in the order worth testing on this car.</summary>
    public IReadOnlyList<string> TestOrder { get; init; } = [];
    /// <summary>The order the car's own manual recommends, where it is another one (GTP and LMP2: ride height before wing).</summary>
    public IReadOnlyList<string> ManualOrder { get; init; } = [];
    /// <summary>The game's own variable and what it really is on this car, only where its name misleads: "dcABS" is brake migration on the Cadillac GTP.</summary>
    public IReadOnlyDictionary<string, Model.InCarControl> ControlNames { get; init; } = new Dictionary<string, Model.InCarControl>();
    /// <summary>Which setting a cockpit control turns, only where it is not the one of the same name: the first traction control is the slip on most GTP cars and the gain on the LMP2.</summary>
    public IReadOnlyDictionary<Model.InCarControl, string> Dials { get; init; } = new Dictionary<Model.InCarControl, string>();
    /// <summary>Setting ids the driver can change while driving, as the manuals have it. What the game shows counts more, see <see cref="DialOf"/>.</summary>
    public IReadOnlyList<string> InCockpit { get; init; } = [];
    /// <summary>Setting ids that can be changed at a pit stop.</summary>
    public IReadOnlyList<string> InPits { get; init; } = [];
    /// <summary>Short facts that fit nowhere else, for example how the hybrid modes behave.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>Year and month of the game's update that last gave the car other tyres or another suspension, "2026.12": what laps from before it tell about the car is out of date. Empty = none is known.</summary>
    public string RebuiltIn { get; init; } = "";
    /// <summary>Empty when the car has no official manual: then the engineer must say so.</summary>
    public string ManualUrl { get; init; } = "";

    /// <summary>The control that turns a setting while driving. Null when no game shows one for it.</summary>
    public Model.InCarControl? DialOf(string setting)
    {
        foreach (var (control, turned) in Dials) if (turned == setting) return control;
        Model.InCarControl? usual = setting switch
        {
            "brake-bias" => Model.InCarControl.BrakeBias, "abs" => Model.InCarControl.Abs, "traction-control" => Model.InCarControl.TractionControl,
            "front-bar" => Model.InCarControl.AntiRollFront, "rear-bar" => Model.InCarControl.AntiRollRear, "diff-preload" => Model.InCarControl.DiffPreload, _ => null,
        };
        return usual is { } own && Dials.ContainsKey(own) ? null : usual;
    }
    /// <summary>For wheelbase and weight, see <see cref="SettingFacts.Checked"/>.</summary>
    public bool Checked { get; init; }
}

public interface ICarLibrary
{
    /// <summary>Null when nothing at all is known about the car. Any thread.</summary>
    CarFacts? Find(string carPath);
}

/// <summary>A library without a single car.</summary>
public sealed class NoCars : ICarLibrary
{
    public static readonly NoCars Instance = new();

    public CarFacts? Find(string carPath) => null;
}
