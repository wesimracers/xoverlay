using System.Runtime.InteropServices;

namespace Wsr.Core.Race;

/// <summary>One line of the standings.</summary>
public struct StandingRow
{
    public int Car;
    /// <summary>From 1. When the game has no class positions yet: ordered by laps and distance.</summary>
    public int ClassPosition;
    public int Position;
    /// <summary>Seconds behind the class leader, NaN when unknown.</summary>
    public float GapToLeader;
    /// <summary>Seconds behind the car one place ahead in class, NaN for the leader.</summary>
    public float Interval;
    /// <summary>Whole laps behind the class leader. When above 0, show laps instead of seconds.</summary>
    public int LapsDown;
    /// <summary>Places gained (+) or lost (-) since qualifying, or since the green flag when there was no qualifying. Null when neither is known, for example after joining late.</summary>
    public int? PlacesGained;
}

public sealed class ClassTable
{
    internal StandingRow[] Buffer = new StandingRow[16];

    public int ClassId { get; internal set; }
    public string Name { get; internal set; } = "";
    /// <summary>The game's class colour as 0xRRGGBB, -1 when it has none.</summary>
    public int Color { get; internal set; } = -1;
    public int Count { get; internal set; }
    /// <summary>Strength of field from the iRatings, -1 when unknown.</summary>
    public int StrengthOfField { get; internal set; } = -1;
    /// <summary>Leader first.</summary>
    public ReadOnlySpan<StandingRow> Rows => Buffer.AsSpan(0, Count);
}

/// <summary>
/// The order in every class. Gap and interval keep the method of the old app, which is correct: the game's own time behind
/// the leader where it exists.
/// </summary>
public sealed class StandingsBoard(RaceState race) : RaceModule(race)
{
    private readonly List<ClassTable> _classes = new(8);

    /// <summary>Fastest class first. Pace car and spectators are left out.</summary>
    public ReadOnlySpan<ClassTable> Classes => CollectionsMarshal.AsSpan(_classes);
    /// <summary>The player's class, null when unknown.</summary>
    public ClassTable? Mine { get; private set; }

    /// <summary>Row of a car, or false when it is not classified.</summary>
    public bool TryRow(int car, out StandingRow row)
    {
        foreach (var table in _classes)
            foreach (ref readonly var candidate in table.Rows)
                if (candidate.Car == car)
                {
                    row = candidate;
                    return true;
                }
        row = default;
        return false;
    }

    public override void Reset()
    {
        _classes.Clear();
        Mine = null;
    }

    public override void Update()
    {
    }
}
