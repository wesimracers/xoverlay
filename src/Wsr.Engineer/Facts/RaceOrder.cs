using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>
/// Who is in front of whom at this moment, and by how much. iRacing counts places and gaps only at the line: whoever stops behind it is
/// told for most of a lap that he leads with the next car a second behind him, while that one is 40 seconds up the road. So while a race
/// runs the road decides. Side by side, and before the start and after the flag, the game's word counts.
/// </summary>
internal sealed class RaceOrder(RaceState race)
{
    /// <summary>Of a lap: about the length of a car. Closer than that they are side by side.</summary>
    private const double Beside = 0.001;
    private static readonly (float, int, Trust) Unknown = (float.NaN, 0, Trust.Unknown);
    private readonly Dictionary<ClassTable, Line> _classes = [];
    private Line? _all;

    /// <summary>The same cars as the game counts them and as they really are.</summary>
    private readonly record struct Line(int[] Game, int[] Road)
    {
        public int PlaceOf(int car, int byTheGame) => byTheGame > 0 ? byTheGame + Array.IndexOf(Road, car) - Array.IndexOf(Game, car) : 0;
    }

    /// <summary>The first car of the driver's class, -1 when there is none.</summary>
    public int Leader => race.Standings.Mine is { Count: > 0 } mine ? In(mine)[0] : -1;

    /// <summary>The cars of a class, the first one in front.</summary>
    public int[] In(ClassTable table) => LineOf(table).Road;

    /// <summary>His place in his class, 0 when nobody knows.</summary>
    public int PlaceOf(int car) => TableOf(car) is { } table && race.Standings.TryRow(car, out var row) ? LineOf(table).PlaceOf(car, row.ClassPosition) : 0;

    /// <summary>His place among all cars, 0 when nobody knows.</summary>
    public int PlaceInAll(int car)
    {
        if (!race.Standings.TryRow(car, out var row)) return 0;
        _all ??= Sort([.. race.Standings.Classes.ToArray().SelectMany(table => table.Rows.ToArray()).OrderBy(one => one.Position > 0 ? one.Position : int.MaxValue).Select(one => one.Car)]);
        return _all.Value.PlaceOf(car, row.Position);
    }

    /// <summary>The next car of the class that still races, <paramref name="step"/> -1 = in front, +1 = behind. -1 when there is none.</summary>
    public int Next(int car, int step)
    {
        if (TableOf(car) is not { } table) return -1;
        var cars = In(table);
        var at = Array.IndexOf(cars, car);
        if (at < 0) return -1;
        for (at += step; (uint)at < (uint)cars.Length; at += step)
            if (!IsOut(cars[at])) return cars[at];
        return -1;
    }

    /// <summary>
    /// How long the car behind needs to where the one in front is now, as the relative shows it, or whole laps when it is a lap or more.
    /// Unknown with one of the two in the pit lane: there a gap says nothing.
    /// </summary>
    public (float Seconds, int Laps, Trust Trust) Gap(int front, int back)
    {
        var laps = Distance(front) - Distance(back);
        if (double.IsNaN(laps) || race.Laps[front].Finished || race.Laps[back].Finished) return AtTheLine(front, back);
        if (laps >= 1) return (float.NaN, (int)laps, Trust.Measured);
        if (laps < -Beside || race.Pits[front].InLane || race.Pits[back].InLane) return Unknown;
        if ((front == race.Me || back == race.Me) && race.Relative.TryRow(front == race.Me ? back : front, out var road) && road.LapsApart == 0) return (MathF.Abs(road.Interval), 0, road.Trust);
        var gap = laps < 0 ? race.Curves.Gap(front, back) : race.Curves.Gap(back, front);
        return (gap.Value, 0, gap.Trust);
    }

    /// <summary>For cars that have finished, and for those the game does not show: what it has counted.</summary>
    private (float Seconds, int Laps, Trust Trust) AtTheLine(int front, int back)
    {
        if (!race.Standings.TryRow(front, out var first) || !race.Standings.TryRow(back, out var second)) return Unknown;
        if (second.LapsDown > first.LapsDown) return (float.NaN, second.LapsDown - first.LapsDown, Trust.Measured);
        var seconds = second.GapToLeader - (float.IsNaN(first.GapToLeader) ? 0 : first.GapToLeader);
        return seconds > 0 ? (seconds, 0, Trust.Measured) : Unknown;
    }

    private bool IsOut(int car) => race.Session.IsRace && (race.Status[car] is CarStatus.Gone or CarStatus.Disqualified || race.Frame.Cars[car].Outcome is CarOutcome.Retired or CarOutcome.Disqualified);

    private ClassTable? TableOf(int car)
    {
        if (race.Info.Driver(car) is { } driver)
            foreach (var table in race.Standings.Classes)
                if (table.ClassId == driver.ClassId) return table;
        return null;
    }

    private Line LineOf(ClassTable table)
    {
        if (!_classes.TryGetValue(table, out var line)) _classes[table] = line = Sort([.. table.Rows.ToArray().Select(row => row.Car)]);
        return line;
    }

    /// <summary>Cars that are not on the road keep the place the game gives them, the others change places among themselves.</summary>
    private Line Sort(int[] game)
    {
        int[] cars = [.. game];
        if (race.Session is not { IsRace: true, Phase: SessionPhase.Racing } || !double.IsNaN(race.Session.WonAt)) return new Line(game, cars);
        int[] places = [.. Enumerable.Range(0, cars.Length).Where(at => !double.IsNaN(Distance(cars[at])))];
        for (var i = 1; i < places.Length; i++)
        {
            var (car, at) = (cars[places[i]], i);
            for (; at > 0 && Distance(car) - Distance(cars[places[at - 1]]) > Beside; at--) cars[places[at]] = cars[places[at - 1]];
            cars[places[at]] = car;
        }
        return new Line(game, cars);
    }

    private double Distance(int car) => race.Frame.Cars[car].RaceDistance;
}
