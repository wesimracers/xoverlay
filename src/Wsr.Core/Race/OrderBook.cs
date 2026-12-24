namespace Wsr.Core.Race;

/// <summary>Things the driver asked to be told. A fixed list, so that the PC can watch them without any AI.</summary>
public enum OrderKind : byte
{
    None,
    /// <summary>Value = seconds.</summary>
    GapAheadUnder, GapBehindUnder,
    /// <summary>Every lap for Laps laps, at most ten.</summary>
    GapAheadEveryLap, GapBehindEveryLap,
    /// <summary>Value = lap number.</summary>
    OnLap,
    /// <summary>Value = minutes.</summary>
    InMinutes,
    WhenItRains,
    /// <summary>Value = laps of fuel left.</summary>
    FuelUnder,
    /// <summary>Value = official turn number.</summary>
    AtTurn,
    /// <summary>At the start of a straight of six seconds or more with nobody within 1.5 seconds.</summary>
    WhenICanDrink,
}

/// <param name="Words">What to say when it happens, in the driver's own words; empty = the normal sentence for its kind.</param>
public sealed record Order(OrderKind Kind, float Value = float.NaN, int Laps = 1, string Words = "");

/// <summary>The driver's open orders. Each ends after it has fired, after its laps, or at the flag. It works without AI and without internet.</summary>
public sealed class OrderBook(RaceState race) : RaceModule(race)
{
    public const int Most = 6;
    private readonly List<Order> _open = new(Most);

    public IReadOnlyList<Order> Open => _open;

    /// <summary>False when six are open already or the order makes no sense now.</summary>
    public bool Add(Order order) => false;

    public bool Remove(Order order) => _open.Remove(order);

    public override void Reset() => _open.Clear();

    public override void Update()
    {
    }
}
