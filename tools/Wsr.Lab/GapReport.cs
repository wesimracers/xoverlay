using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays a recorded race and compares every gap with what really happened: the seconds until the car behind reached the
/// place where the car ahead was.
/// </summary>
internal static class GapReport
{
    private const double EverySeconds = 5, LongestGap = 25;

    public static int Run(string path)
    {
        var history = new Dictionary<int, List<(double Time, double Distance)>>();
        var claims = new List<(double Time, int Behind, double Place, float Gap, bool SameClass, Trust Trust)>();
        var race = new RaceState(NoKnowledge.Instance);
        var next = 0.0;
        var start = double.NaN;
        var frames = 0;
        foreach (var (frame, info) in new OldRecording(path).Read())
        {
            race.Update(frame, info);
            frames++;
            if (frame.Phase != SessionPhase.Racing || info.Session(frame.SessionIndex)?.Kind != SessionKind.Race) continue;
            if (double.IsNaN(start)) start = frame.SessionTime;
            for (var car = 0; car < frame.CarCount; car++)
            {
                ref readonly var sample = ref frame.Cars[car];
                if (!sample.InWorld || sample.LapsCompleted < 0) continue;
                if (!history.TryGetValue(car, out var track)) history[car] = track = [];
                var distance = sample.LapsCompleted + (double)sample.LapFraction;
                if (track.Count > 0 && distance < track[^1].Distance - 0.5) distance++;
                track.Add((frame.SessionTime, distance));
            }
            if (frame.SessionTime < next || frame.SessionTime < start + 240) continue;
            next = frame.SessionTime + EverySeconds;
            foreach (var row in race.Relative.Ahead) Claim(race.Me, row.Car, row.Interval, row.Trust);
            foreach (var row in race.Relative.Behind) Claim(row.Car, race.Me, -row.Interval, row.Trust);

            void Claim(int behind, int ahead, float gap, Trust trust)
            {
                if (gap > LongestGap || frame.Cars[behind].OnPitRoad || frame.Cars[ahead].OnPitRoad) return;
                var road = frame.Cars[ahead].LapFraction - (double)frame.Cars[behind].LapFraction;
                road -= Math.Floor(road);
                claims.Add((frame.SessionTime, behind, history[behind][^1].Distance + road, gap, race.SameClass(behind, ahead), trust));
            }
        }
        Console.WriteLine($"{frames} samples, {claims.Count} gaps checked");
        foreach (var same in new[] { true, false })
            foreach (var (from, to) in new[] { (0f, 3f), (3f, 10f), (10f, 25f) })
                Print(same, from, to);
        return 0;

        void Print(bool same, float from, float to)
        {
            var errors = new List<float>();
            foreach (var claim in claims.Where(claim => claim.SameClass == same && claim.Gap >= from && claim.Gap < to))
                if (Arrival(history[claim.Behind], claim.Time, claim.Place) is { } arrived && arrived - claim.Time < LongestGap * 1.6) errors.Add(MathF.Abs((float)(arrived - claim.Time) - claim.Gap));
            errors.Sort();
            if (errors.Count > 0)
                Console.WriteLine($"{(same ? "same class " : "other class")}  gap {from,2}-{to,2} s  {errors.Count,6} checked   typical error {errors[errors.Count / 2]:F3} s   9 of 10 within {errors[errors.Count * 9 / 10]:F2} s   worse than 0.5 s: {errors.Count(error => error > 0.5f) * 100.0 / errors.Count:F1}%");
        }
    }

    private static double? Arrival(List<(double Time, double Distance)> track, double from, double place)
    {
        var low = track.BinarySearch((from, 0), Comparer<(double Time, double Distance)>.Create((a, b) => a.Time.CompareTo(b.Time)));
        for (var i = Math.Max(1, low < 0 ? ~low : low); i < track.Count; i++)
        {
            if (track[i].Distance < place) continue;
            var (before, after) = (track[i - 1], track[i]);
            if (after.Time - before.Time > 2 || after.Distance - before.Distance is <= 0 or > 0.05) return null;
            return before.Time + ((after.Time - before.Time) * (place - before.Distance) / (after.Distance - before.Distance));
        }
        return null;
    }
}
