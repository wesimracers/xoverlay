namespace Wsr.Core.Race;

/// <summary>When the driver wants to be told something. A fixed list, so that the PC can watch for it without any AI.</summary>
public enum OrderWhen : byte
{
    /// <summary>Value in laps, a lap number, laps or minutes.</summary>
    EveryLaps, OnLap, InLaps, InMinutes,
    /// <summary>The gap to the car on <see cref="Order.Side"/> falls below or grows above so many seconds.</summary>
    GapUnder, GapOver,
    /// <summary>Fuel for fewer laps than this.</summary>
    FuelUnder,
    RainStarts, RivalPits, LastLap,
    /// <summary>At this corner, by its official number.</summary>
    AtTurn,
    /// <summary>At the start of a straight of six seconds or more with nobody within 1.5 seconds.</summary>
    CanDrink,
}

/// <summary>Which car the driver spoke of. Unsaid: ask back, or take the one the engineer spoke of last.</summary>
public enum Side : byte { Unsaid, Ahead, Behind, Leader }

/// <summary>Something to say later, checked on this PC.</summary>
/// <param name="Topic">What to say then, as in <see cref="Util.CommandKind.QuickAsk"/>: "fuel", "gap-ahead". Empty = only the reminder itself.</param>
/// <param name="ForLaps">Ends after so many laps, 0 = when it has fired or the driver stops it.</param>
/// <param name="Words">The reminder in the driver's own words. Empty = the normal sentence for its kind.</param>
public sealed record Order(OrderWhen When, float Value = 0, string Topic = "", Side Side = Side.Unsaid, int ForLaps = 0, string Words = "");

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
