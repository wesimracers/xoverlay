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
    private const double LookEvery = 10;
    /// <summary>Metres. A car that has moved farther was not driving.</summary>
    private const float FarthestMove = 60;
    private readonly (float Place, float X, float Y, double At)[] _before = new (float, float, float, double)[Frame.MaxCars];
    private readonly (double X, double Y, int Cars)[] _sum = new (double, double, int)[Points];
    private double _nextLook;
    private int _wanted;

    /// <summary>A new list with every better shape, empty until the whole lap is known.</summary>
    public IReadOnlyList<TrackPoint> Shape { get; private set; } = [];

    public void Reset()
    {
        Shape = [];
        Array.Fill(_before, (float.NaN, float.NaN, float.NaN, double.NaN));
        Array.Clear(_sum);
        (_nextLook, _wanted) = (0, 1);
    }

    public void Forget(int car) => _before[car].At = double.NaN;

    /// <summary>From an earlier session. Only many more lines are better.</summary>
    public void Take(IReadOnlyList<TrackPoint> shape) => (Shape, _wanted) = (shape, Enough);

    /// <summary>From the player's own way, where no positions are known.</summary>
    public void Take(TrackLap lap)
    {
        if (!lap.HasWay || _sum[0].Cars > 0) return;
        var each = lap.Steps / Points;
        Shape = [.. Enumerable.Range(0, Points).Select(point => new TrackPoint(lap.X[point * each] - lap.X[0], lap.Y[point * each] - lap.Y[0]))];
    }

    /// <summary>Where a car is now, every time it was measured.</summary>
    public void Note(int car, in CarSample sample)
    {
        ref var before = ref _before[car];
        if (sample.SeenAt == before.At) return;
        var from = before;
        before = (sample.LapFraction, sample.X, sample.Z, sample.SeenAt);
        if (sample.OnPitRoad || sample.Spot != TrackSpot.OnTrack || float.IsNaN(sample.X)) before.At = double.NaN;
        var moved = before.Place - from.Place;
        moved -= MathF.Round(moved);
        var (x, y) = (before.X - from.X, before.Y - from.Y);
        if (double.IsNaN(before.At + from.At) || moved is not (> 0 and < 0.05f) || (x * x) + (y * y) > FarthestMove * FarthestMove) return;
        for (var point = (int)MathF.Floor(from.Place * Points) + 1; point <= (from.Place + moved) * Points; point++)
        {
            var part = ((point / (float)Points) - from.Place) / moved;
            ref var sum = ref _sum[point % Points];
            sum = (sum.X + from.X + (x * part), sum.Y + from.Y + (y * part), sum.Cars + 1);
        }
    }

    /// <summary>Now and then: has the field been everywhere once, or much more often than last time?</summary>
    public void Look(double now)
    {
        if (now < _nextLook || _wanted > Enough) return;
        _nextLook = now + LookEvery;
        var fewest = int.MaxValue;
        foreach (var (_, _, cars) in _sum) fewest = Math.Min(fewest, cars);
        if (fewest < _wanted) return;
        _wanted = fewest * 3;
        var (x, y) = (_sum[0].X / _sum[0].Cars, _sum[0].Y / _sum[0].Cars);
        var shape = new TrackPoint[Points];
        for (var i = 0; i < Points; i++) shape[i] = new TrackPoint((float)((_sum[i].X / _sum[i].Cars) - x), (float)((_sum[i].Y / _sum[i].Cars) - y));
        Shape = shape;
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
}
