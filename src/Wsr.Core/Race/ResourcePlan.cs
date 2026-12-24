namespace Wsr.Core.Race;

public enum ResourceKind : byte
{
    /// <summary>Fuel in litres.</summary>
    Fuel,
    /// <summary>Virtual energy in percent (LMU).</summary>
    Energy,
}

/// <summary>
/// What is left in the tank, what a lap costs, and what it takes to finish. The same rules serve fuel and virtual energy.
/// Use per lap comes from the last laps that count for fuel, as the driver chose in the race settings. The finish is always
/// <see cref="RaceFinish.LapsTotalSafe"/>. All values NaN until known.
/// </summary>
public sealed class ResourcePlan(RaceState race, ResourceKind kind) : RaceModule(race)
{
    public ResourceKind Kind { get; } = kind;
    /// <summary>The car has this resource and we know its level.</summary>
    public bool Available { get; private set; }
    public float Level { get; private set; } = float.NaN;
    public float Capacity { get; private set; } = float.NaN;
    /// <summary>Use on the last lap that counts for fuel.</summary>
    public float LastLap { get; private set; } = float.NaN;
    /// <summary>Use per lap that every plan is based on, safety margin included.</summary>
    public float PerLap { get; private set; } = float.NaN;
    /// <summary>Spread of the use per lap.</summary>
    public float Noise { get; private set; } = float.NaN;
    /// <summary>Laps behind <see cref="PerLap"/>; 0 means it comes from an earlier session (an estimate).</summary>
    public int LapsKnown { get; private set; }
    /// <summary>Total used in this session.</summary>
    public float Used { get; private set; } = float.NaN;
    /// <summary>Laps the current level lasts after taking off the reserve.</summary>
    public float LapsLeft { get; private set; } = float.NaN;
    /// <summary>Laps too many (+) or too few (-) at the finish without another stop.</summary>
    public float Margin { get; private set; } = float.NaN;
    /// <summary>What to add at the next stop to reach the finish: leans to the thirsty laps, plus reserve, rounded up, never more than fits. 0 when enough.</summary>
    public float ToAdd { get; private set; } = float.NaN;
    /// <summary>The finish needs more than the tank can take, so another stop is unavoidable.</summary>
    public bool ToAddIsFullTank { get; private set; }
    /// <summary>Use per lap that would avoid the stop. NaN when already enough, or when it would take more than 15% saving.</summary>
    public float SaveTarget { get; private set; } = float.NaN;
    /// <summary>Of fuel and energy, this one runs out first.</summary>
    public bool Limiting => Available && (!Other.Available || LapsLeft <= Other.LapsLeft);

    private ResourcePlan Other => Kind == ResourceKind.Fuel ? Race.Energy : Race.Fuel;

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
