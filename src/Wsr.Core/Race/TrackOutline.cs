using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// The shape of the track. LMU and rFactor 2 tell where every car is: there the whole field draws it, often within a lap.
/// iRacing tells it for nobody: there it comes from the speed and the direction of the player's own laps.
/// </summary>
internal sealed class TrackOutline
{
    public const int Points = 400;
    /// <summary>Lines of cars through a point after which it hardly moves any more, and seconds between two looks.</summary>
    private const int Enough = 30;
    private const double LookEvery = 2;
    /// <summary>So much of a line is a whole one: from there on the point is known.</summary>
    private const float Whole = 0.95f;
    /// <summary>Metres. A car that has moved farther was not driving.</summary>
    private const float FarthestMove = 60;
    /// <summary>
    /// Points over which the line of a car comes in and goes out again. Everybody drives some metres beside the others: where a line simply began or ended the road would have a
    /// step. And so many points before and behind the pit lane do not count at all: there a car is on its way from far beside the road.
    /// </summary>
    private const int Soft = 12;
    /// <summary>Where every car was, how many points it has passed since then without a break, and how many it still has to pass before they count.</summary>
    private readonly (float Place, float X, float Y, double At, int Passed, int Aside)[] _before = new (float, float, float, double, int, int)[Frame.MaxCars];
    /// <summary>The last points of every car: how much they count is known when it has gone on.</summary>
    private readonly (int Point, float X, float Y)[] _open = new (int, float, float)[Frame.MaxCars * Soft];
    private readonly (double X, double Y, double Lines)[] _sum = new (double, double, double)[Points];
    private double _nextLook, _wanted;

    /// <summary>A new list with every better shape, empty until the whole lap is known.</summary>
    public IReadOnlyList<TrackPoint> Shape { get; private set; } = [];

    /// <summary>The cars have drawn it. Then the player's own way adds nothing.</summary>
    private bool IsDrawn => _sum[0].Lines > 0;

    public void Reset()
    {
        Shape = [];
        Array.Fill(_before, Nowhere);
        Array.Clear(_sum);
        (_nextLook, _wanted) = (0, Whole);
    }

    private static readonly (float, float, float, double, int, int) Nowhere = (float.NaN, float.NaN, float.NaN, double.NaN, 0, 0);

    public void Forget(int car) => _before[car] = Nowhere;

    /// <summary>From an earlier session. Only many more lines are better.</summary>
    public void Take(IReadOnlyList<TrackPoint> shape) => (Shape, _wanted) = (shape, Enough);

    /// <summary>From the player's own way, where no positions are known.</summary>
    public void Take(TrackLap lap)
    {
        if (!lap.HasWay || IsDrawn) return;
        var each = lap.Steps / Points;
        Shape = [.. Enumerable.Range(0, Points).Select(point => new TrackPoint(lap.X[point * each] - lap.X[0], lap.Y[point * each] - lap.Y[0]))];
    }

    /// <summary>Where a car is now, every time it was measured.</summary>
    public void Note(int car, in CarSample sample)
    {
        ref var before = ref _before[car];
        if (sample.SeenAt == before.At) return;
        var from = before;
        before = (sample.LapFraction, sample.X, sample.Z, sample.SeenAt, from.Passed, sample.OnPitRoad ? Soft : from.Aside);
        if (sample.OnPitRoad || sample.Spot != TrackSpot.OnTrack || float.IsNaN(sample.X)) before.At = double.NaN;
        var moved = LapPlace.Way(from.Place, before.Place);
        var (x, y) = (before.X - from.X, before.Y - from.Y);
        if (double.IsNaN(before.At + from.At) || moved is not (>= 0 and < 0.05f) || (x * x) + (y * y) > FarthestMove * FarthestMove)
        {
            if (!sample.OnPitRoad) End(car, from.Passed);
            before.Passed = 0;
            return;
        }
        for (var point = (int)MathF.Floor(from.Place * Points) + 1; point <= (from.Place + moved) * Points; point++)
        {
            if (before.Aside > 0)
            {
                before.Aside--;
                continue;
            }
            var part = ((point / (float)Points) - from.Place) / moved;
            ref var open = ref _open[(car * Soft) + (before.Passed % Soft)];
            if (before.Passed >= Soft) Add(open, Math.Min(1, (before.Passed - Soft + 1) / (float)Soft));
            open = (point % Points, from.X + (x * part), from.Y + (y * part));
            before.Passed++;
        }
    }

    /// <summary>The line of a car ends here: its last points count less and less. A short one says nothing: it may be a car that rolls to the side.</summary>
    private void End(int car, int passed)
    {
        for (var back = 1; back <= Soft && passed > Soft; back++) Add(_open[(car * Soft) + ((passed - back) % Soft)], Math.Min(back, passed - back + 1) / (float)(Soft + 1));
    }

    private void Add(in (int Point, float X, float Y) open, float share)
    {
        ref var sum = ref _sum[open.Point];
        sum = (sum.X + (open.X * share), sum.Y + (open.Y * share), sum.Lines + share);
    }

    /// <summary>Now and then: has the field been everywhere once, or much more often than last time?</summary>
    public void Look(double now)
    {
        if (now < _nextLook || _wanted > Enough) return;
        _nextLook = now + LookEvery;
        var fewest = double.MaxValue;
        foreach (var (_, _, lines) in _sum) fewest = Math.Min(fewest, lines);
        if (fewest < _wanted) return;
        _wanted = fewest * 3;
        var shape = new TrackPoint[Points];
        for (var i = 0; i < Points; i++) shape[i] = new TrackPoint(Middle(i, static sum => sum.X) - Middle(0, static sum => sum.X), Middle(i, static sum => sum.Y) - Middle(0, static sum => sum.Y));
        Shape = shape;
    }

    /// <summary>The middle of all lines at a point, with a little of its neighbours in it: places shake by some tenths of a metre. A hairpin stays as wide as it is.</summary>
    private float Middle(int point, Func<(double X, double Y, double Lines), double> part)
    {
        ReadOnlySpan<int> weights = [-3, 12, 17, 12, -3];
        var sum = 0.0;
        for (var i = 0; i < weights.Length; i++)
        {
            ref readonly var near = ref _sum[(point + i - 2 + Points) % Points];
            sum += part(near) / near.Lines * weights[i];
        }
        return (float)(sum / 35);
    }

    /// <summary>Direction of the track, radians clockwise from north. NaN while the shape is unknown.</summary>
    public float DirectionAt(float place)
    {
        if (Shape.Count == 0 || float.IsNaN(place)) return float.NaN;
        var point = (int)MathF.Round(place * Points) + Points;
        var (from, to) = (Shape[(point - 1) % Points], Shape[(point + 1) % Points]);
        var direction = MathF.Atan2(to.X - from.X, to.Y - from.Y);
        return direction < 0 ? direction + MathF.Tau : direction;
    }

    /// <summary>A smooth curve between the two middle ones of four points in a row. <paramref name="part"/> goes from 0 to 1.</summary>
    public static float Between(float before, float from, float to, float after, float part) =>
        from + (0.5f * part * (to - before + (part * ((2 * before) - (5 * from) + (4 * to) - after + (part * ((3 * (from - to)) + after - before))))));
}
