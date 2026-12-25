using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Where the pit lane begins and ends. A car changes from track to lane between two readings; every further car makes that
/// stretch shorter. Even with two readings per second a race brings it down to less than a metre.
/// </summary>
internal sealed class TrackPitLane
{
    private const float FastestCar = 100;
    private readonly (float Place, bool Lane, double At)[] _before = new (float, bool, double)[Frame.MaxCars];
    private Line _entry = Line.Unknown, _exit = Line.Unknown;

    public float Entry => _entry.Place;
    public float Exit => _exit.Place;
    /// <summary>From and until of the entry and the exit, for the knowledge store.</summary>
    public float[] Lines
    {
        get => [_entry.From, _entry.Until, _exit.From, _exit.Until];
        set => (_entry, _exit) = value is [var a, var b, var c, var d] ? (new Line(a, b, default), new Line(c, d, default)) : (Line.Unknown, Line.Unknown);
    }

    public void Reset()
    {
        (_entry, _exit) = (Line.Unknown, Line.Unknown);
        Array.Fill(_before, (float.NaN, false, double.NaN));
    }

    public void Forget(int car) => _before[car] = (float.NaN, false, double.NaN);

    public void Note(int car, in CarSample sample, float length)
    {
        var from = _before[car];
        if (sample.SeenAt == from.At) return;
        _before[car] = (sample.InWorld ? sample.LapFraction : float.NaN, sample.OnPitRoad, sample.SeenAt);
        if (sample.OnPitRoad == from.Lane || float.IsNaN(from.Place) || !sample.InWorld) return;
        var moved = sample.LapFraction - from.Place;
        moved -= MathF.Round(moved);
        // Whoever was towed or put into his box has not passed the line.
        if (sample.SeenAt - from.At is not (> 0 and < 2) || moved <= 0 || moved * length > (FastestCar * (sample.SeenAt - from.At)) + 1 || sample.Spot == TrackSpot.PitStall) return;
        var line = sample.OnPitRoad ? _entry : _exit;
        line = line.Narrow(from.Place, from.Place + moved, 2 / length);
        if (sample.OnPitRoad) _entry = line;
        else _exit = line;
    }

    /// <summary>The line lies somewhere between two places; Until may lie beyond the end of the lap.</summary>
    /// <param name="Others">Where the last cars that disagreed saw it, and how many of them agree with each other.</param>
    private readonly record struct Line(float From, float Until, (float From, float Until, int Cars) Others)
    {
        public static readonly Line Unknown = new(float.NaN, float.NaN, default);

        public float Place => (From + Until) / 2 is var middle ? middle - MathF.Floor(middle) : float.NaN;

        /// <param name="slack">So far apart two cars may be and still agree: flag and place are not always from the same moment.</param>
        public Line Narrow(float from, float until, float slack)
        {
            if (float.IsNaN(From)) return new Line(from, until, default);
            if (Common(From, Until, from, until, slack) is var (low, high)) return new Line(low, high, default);
            // A single car can be wrong, above all online. Three that say the same are right.
            var others = Common(Others.From, Others.Until, from, until, slack) is var (a, b) && Others.Cars > 0 ? (a, b, Others.Cars + 1) : (from, until, 1);
            return others.Item3 < 3 ? this with { Others = others } : new Line(others.Item1, others.Item2, default);
        }

        /// <summary>What two stretches have in common, null when they are apart. The second may be counted on another lap.</summary>
        private static (float From, float Until)? Common(float from, float until, float otherFrom, float otherUntil, float slack)
        {
            var lap = MathF.Round((from + until - otherFrom - otherUntil) / 2);
            var (low, high) = (Math.Max(from, otherFrom + lap), Math.Min(until, otherUntil + lap));
            if (low <= high) return (low, high);
            return low - high < slack ? ((low + high) / 2, (low + high) / 2) : null;
        }
    }
}
