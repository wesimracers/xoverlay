using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// The player's incidents, close calls and the budget left before a penalty. Each one is stored with everything that was
/// true at that moment, so that patterns can be found later. It never blames and never says "caused by".
/// </summary>
public sealed class IncidentBook(RaceState race) : RaceModule(race)
{
    /// <summary>Points that count towards the limit (the team's in team races), -1 when the game has none.</summary>
    public int Points { get; private set; } = -1;
    /// <summary>Points at which the next penalty comes, -1 when there is no limit.</summary>
    public int NextPenaltyAt { get; private set; } = -1;
    public int DisqualifyAt { get; private set; } = -1;
    /// <summary>Points left before the next penalty, -1 when there is no limit.</summary>
    public int Left => NextPenaltyAt < 0 || Points < 0 ? -1 : Math.Max(0, NextPenaltyAt - Points);
    /// <summary>LMU: track-limit points and their limit, NaN elsewhere.</summary>
    public float TrackLimitPoints { get; private set; } = float.NaN;
    public float TrackLimitAt { get; private set; } = float.NaN;

    /// <summary>Chance to reach the next penalty before the flag at the present rate, counted as events per hour. NaN without a limit.</summary>
    public float PenaltyChance { get; private set; } = float.NaN;
    /// <summary>Lap on which the points will probably be gone.</summary>
    public Reading GoneAtLap { get; private set; } = Reading.Unknown;

    /// <summary>Incidents and close calls of this session, oldest first.</summary>
    public IReadOnlyList<IncidentRecord> Session { get; private set; } = [];
    /// <summary>Places on this track where things keep happening to this driver, strongest first.</summary>
    public IReadOnlyList<HotSpot> HotSpots { get; private set; } = [];
    /// <summary>A known hot spot is coming up within ten seconds and today's conditions match it.</summary>
    public HotSpot? Approaching { get; private set; }

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
