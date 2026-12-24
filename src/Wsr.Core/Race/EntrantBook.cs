namespace Wsr.Core.Race;

/// <param name="DriverId">0 when the game does not tell (everybody online in LMU).</param>
public sealed record Entrant(long DriverId, string Name, string TeamName, string CarNumber, string ClassName, int Car);

/// <summary>
/// Everybody who drove since the green flag of the latest race, including those who left and every driver of a team. For
/// the review after the race, so a reset does not clear it; only the next green flag of a race does.
/// </summary>
public sealed class EntrantBook(RaceState race) : RaceModule(race)
{
    private readonly List<Entrant> _all = [];
    private long _seenVersion = -1;
    private double _greenAt = double.NaN;

    /// <summary>A new list after every change, because the review page reads it on another thread.</summary>
    public IReadOnlyList<Entrant> All { get; private set; } = [];

    /// <summary>Nothing: the review happens after the race.</summary>
    public override void Reset()
    {
    }

    public override void Update()
    {
        if (!Race.Session.IsRace || double.IsNaN(Race.Session.GreenAt)) return;
        if (!_greenAt.Equals(Race.Session.GreenAt))
        {
            _greenAt = Race.Session.GreenAt;
            _all.Clear();
            _seenVersion = -1;
        }
        if (Info.Version == _seenVersion) return;
        _seenVersion = Info.Version;
        foreach (var driver in Info.Drivers)
        {
            if (driver is not { IsPaceCar: false, IsSpectator: false } || _all.Exists(known => known.Car == driver.CarIndex && known.DriverId == driver.DriverId && known.Name == driver.Name)) continue;
            _all.Add(new Entrant(driver.DriverId, driver.Name, driver.TeamName, driver.CarNumber, driver.ClassName, driver.CarIndex));
        }
        All = [.. _all];
    }
}
