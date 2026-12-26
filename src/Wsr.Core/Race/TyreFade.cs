using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Takes the player's laps apart: what does the fuel on board cost, and what does the age of the tyres? Within one stint
/// both are straight lines and look the same: then flat lap times hide tyres that fade. Only after a stop for fuel alone, or
/// one with another fill, do they part. The drift of the whole field (temperature, rubber) and traffic are taken off first.
/// </summary>
internal static class TyreFade
{
    /// <summary>Seconds. Older stints say little about now; the field is looked at in pieces of five minutes.</summary>
    private const double LookBack = 5400, Minutes = 300;
    private const int MostLaps = 80, FewestLaps = 12;
    /// <summary>Known to this many seconds per lap, or not at all.</summary>
    private const float Sure = 0.0125f;

    /// <summary>Seconds per lap that one more lap of age costs on a dry track, never below 0, and the laps it rests on. (NaN, 0) while it cannot be told.</summary>
    public static (float PerLap, int Laps) Find(RaceState race, int me, char tyre)
    {
        Span<Point> points = stackalloc Point[MostLaps];
        var laps = race.Laps[me].All;
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && count < MostLaps && laps[^1].EndedAt - laps[i].EndedAt < LookBack; i--)
            if (laps[i] is { CountsForPace: true, TyreLaps: > 0, FuelUsed: > 0 } lap && TyreNote.TrackOf(lap.Wetness) == TyreNote.DryTrack && lap.Tyre == tyre && lap.EndedAt > 0)
                points[count++] = new Point(lap.EndedAt, lap.Time - Known(lap.TrafficCost), lap.FuelLeft + (lap.FuelUsed / 2), lap.TyreLaps);
        points = points[..count];
        if (count < FewestLaps) return (float.NaN, 0);
        var second = Usual(laps) / 95;     // a second of a normal lap, for tracks of any length
        if (!(Fit(points, second, race.Info.PlayerCar.FuelKgPerLitre).Error < Sure * second)) return (float.NaN, 0);
        TakeOffDrift(race, me, points);
        var (perLap, error) = Fit(points, second, race.Info.PlayerCar.FuelKgPerLitre);
        return error < Sure * second ? (Math.Max(0, perLap), count) : (float.NaN, 0);
    }

    private struct Point(double at, float time, float fuel, float age)
    {
        public readonly double At = at;
        public readonly float Fuel = fuel, Age = age;
        public float Time = time, Weight = 1;
    }

    private static float Known(float cost) => float.IsNaN(cost) ? 0 : cost;

    /// <summary>
    /// Time = base + weight x fuel + fade x age. What is usual for fuel (0.03 s per kg on a lap of 95 s) and tyres (0.06 s)
    /// only helps while the laps say little. Slow laps are far more common than fast ones, so they count less.
    /// </summary>
    /// <returns>The fade, and how far it can be off by the laps alone.</returns>
    private static (float PerLap, float Error) Fit(Span<Point> points, float second, float density)
    {
        var (weightUsual, fadeUsual) = (0.03 * (density > 0 ? density : 0.745) * second, 0.06 * second);
        var (perLap, error) = (float.NaN, float.PositiveInfinity);
        var noise = 0.6 * second;
        Span<float> off = stackalloc float[MostLaps];
        foreach (ref var point in points) point.Weight = 1;
        for (var round = 0; round < 4; round++)
        {
            double sum = 0, time = 0, fuel = 0, age = 0, ff = 0, aa = 0, fa = 0, ft = 0, at = 0;
            foreach (ref readonly var point in points)
                (sum, time, fuel, age) = (sum + point.Weight, time + (point.Weight * point.Time), fuel + (point.Weight * point.Fuel), age + (point.Weight * point.Age));
            (time, fuel, age) = (time / sum, fuel / sum, age / sum);
            foreach (ref readonly var point in points)
            {
                var (w, f, a, t) = ((double)point.Weight, point.Fuel - fuel, point.Age - age, point.Time - time);
                (ff, aa, fa, ft, at) = (ff + (w * f * f), aa + (w * a * a), fa + (w * f * a), ft + (w * f * t), at + (w * a * t));
            }
            var apart = (ff * aa) - (fa * fa);
            error = apart > 1e-6 * ff * aa ? (float)(noise * Math.Sqrt(ff / apart)) : float.PositiveInfinity;
            var (trust, trustWeight, trustFade) = (noise * noise, 9 / (weightUsual * weightUsual), 1 / (fadeUsual * fadeUsual));
            (ff, aa, ft, at) = (ff + (trust * trustWeight), aa + (trust * trustFade), ft + (trust * trustWeight * weightUsual), at + (trust * trustFade * fadeUsual));
            var both = (ff * aa) - (fa * fa);
            var (perLitre, perAge) = (((ft * aa) - (at * fa)) / both, ((at * ff) - (ft * fa)) / both);
            perLap = (float)perAge;

            for (var i = 0; i < points.Length; i++) off[i] = (float)Math.Abs(points[i].Time - time - (perLitre * (points[i].Fuel - fuel)) - (perAge * (points[i].Age - age)));
            off[..points.Length].Sort();
            noise = Math.Max(0.2 * second, 1.48 * off[points.Length / 2]);
            foreach (ref var point in points)
            {
                var strange = (point.Time - time - (perLitre * (point.Fuel - fuel)) - (perAge * (point.Age - age))) / noise;
                point.Weight = strange > 1.5 ? (float)(1.5 / strange) : strange < -2.5 ? (float)(-2.5 / strange) : 1;
            }
        }
        return (perLap, error);
    }

    /// <summary>How much slower or faster than usual all the others were in the same minutes.</summary>
    private static void TakeOffDrift(RaceState race, int me, Span<Point> points)
    {
        const int pieces = (int)(LookBack / Minutes) + 1, most = 256;
        Span<float> shares = stackalloc float[pieces * most];
        Span<int> counts = stackalloc int[pieces];
        var newest = points[0].At;
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            var laps = race.Laps[car].All;
            var usual = car == me ? float.NaN : Usual(laps);
            for (var i = laps.Length - 1; i >= 0 && !float.IsNaN(usual); i--)
            {
                var piece = (int)((newest - laps[i].EndedAt) / Minutes);
                if (piece >= pieces) break;
                if (piece >= 0 && laps[i].CountsForPace && counts[piece] < most) shares[(piece * most) + counts[piece]++] = laps[i].Time / usual;
            }
        }
        for (var piece = 0; piece < pieces; piece++) shares.Slice(piece * most, counts[piece]).Sort();
        foreach (ref var point in points)
        {
            var piece = (int)((newest - point.At) / Minutes);
            if (counts[piece] >= 8) point.Time /= shares[(piece * most) + (counts[piece] / 2)];
        }
    }

    /// <summary>The middle one of the laps of the last hour and a half, NaN with fewer than six.</summary>
    private static float Usual(ReadOnlySpan<LapRecord> laps)
    {
        Span<float> times = stackalloc float[MostLaps];
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && count < MostLaps && laps[^1].EndedAt - laps[i].EndedAt < LookBack; i--)
            if (laps[i].CountsForPace) times[count++] = laps[i].Time;
        times[..count].Sort();
        return count < 6 ? float.NaN : times[count / 2];
    }
}
