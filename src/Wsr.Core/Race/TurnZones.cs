namespace Wsr.Core.Race;

/// <summary>The piece of road that counts for a turn: from a little before the driver brakes for it until a little after he is straight again.</summary>
/// <param name="Turn">The number of the turn.</param>
/// <param name="From">Lap fractions. The piece may go over the line.</param>
public readonly record struct TurnZone(int Turn, float From, float To)
{
    public bool Holds(float place) => LapPlace.Ahead(From, place) < LapPlace.Ahead(From, To);
}

/// <summary>
/// Which turn does something on the lap belong to? What happens just before a turn and just after it counts for it: whoever is hit in the braking zone or loses the car on the
/// exit kerb has had his trouble there. Where turn follows turn no metre counts twice. The border is the place where the driver brakes or lifts for the next one: until then he still
/// is busy with the last one. Where he does neither it lies half way between the two slowest points. What is left over is a straight.
/// </summary>
public static class TurnZones
{
    /// <summary>Metres before the braking and behind the exit that still count.</summary>
    private const float Before = 80, After = 100;

    /// <param name="corners">In driving order. Two halves of one turn have the same number and become one piece.</param>
    /// <param name="length">Metres of a lap.</param>
    /// <param name="number">What a corner is called.</param>
    public static IReadOnlyList<TurnZone> Of(IReadOnlyList<Corner> corners, float length, Func<Corner, int> number)
    {
        if (corners.Count == 0 || !(length > 0)) return [];
        var (before, after) = (Before / length, After / length);
        var ends = new (float From, float To)[corners.Count];
        for (var i = 0; i < corners.Count; i++)
        {
            var (one, next) = (corners[i], corners[(i + 1) % corners.Count]);
            // Everything is measured from the slowest point of the first one.
            var whole = corners.Count == 1 ? 1 : LapPlace.Ahead(one.Apex, next.Apex);
            var exit = LapPlace.Ahead(one.Apex, one.Exit) is var out1 && out1 < whole ? out1 : whole;
            var brakes = LapPlace.Ahead(one.Apex, next.BrakingStart) is var in2 && in2 < whole ? in2 : 0;
            var room = brakes - exit;
            var (to, from) = room >= before + after ? (exit + after, brakes - before)
                : room >= 0 ? (exit + (room * after / (before + after)), exit + (room * after / (before + after)))
                // He brakes for the next one before he is straight again.
                : next.Slows && brakes > 0 ? (brakes, brakes) : (whole / 2, whole / 2);
            ends[i].To = LapPlace.Within(one.Apex + to);
            ends[(i + 1) % corners.Count].From = LapPlace.Within(one.Apex + from);
        }
        var zones = new List<TurnZone>(corners.Count);
        for (var i = 0; i < corners.Count; i++)
        {
            var turn = number(corners[i]);
            if (zones.Count > 0 && zones[^1].Turn == turn) zones[^1] = zones[^1] with { To = ends[i].To };
            else zones.Add(new TurnZone(turn, ends[i].From, ends[i].To));
        }
        // The first and the last can be the two halves of a turn that lies on the line.
        if (zones.Count > 1 && zones[0].Turn == zones[^1].Turn)
        {
            zones[0] = zones[0] with { From = zones[^1].From };
            zones.RemoveAt(zones.Count - 1);
        }
        return zones;
    }

    /// <summary>The turn that this place counts for, 0 on a straight.</summary>
    public static int TurnAt(IReadOnlyList<TurnZone> zones, float place)
    {
        if (float.IsNaN(place)) return 0;
        foreach (var zone in zones)
            if (zone.Holds(place)) return zone.Turn;
        return 0;
    }

    /// <summary>The turn that lies before this place, 0 when there is none.</summary>
    public static int TurnBefore(IReadOnlyList<TurnZone> zones, float place)
    {
        var (turn, nearest) = (0, float.PositiveInfinity);
        foreach (var zone in zones)
            if (LapPlace.Ahead(zone.To, place) is var way && way < nearest) (turn, nearest) = (zone.Turn, way);
        return turn;
    }
}
