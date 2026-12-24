using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays a recorded race and compares our laps with the lap times the game published in it. Those are collected here a
/// second time, afterwards and in the simplest way, so both can only agree when they are right. Prints no names.
/// </summary>
internal static class LapReport
{
    public static int Run(string[] paths)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var game = new Dictionary<(int Car, int Lap), (double At, float Time)>();
        var shown = new (int Laps, float Time, double RoseAt)[Frame.MaxCars];
        var events = new Dictionary<RaceEventKind, (int Count, int Burst, double Second, int Now)>();
        var seen = 0L;
        var track = "";
        foreach (var path in paths)
        {
            foreach (var (frame, info) in new OldRecording(path).Read())
            {
                // The last block of a recording can already name the next event.
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key != track) break;
                race.Update(frame, info);
                while (race.Events.TryNext(ref seen, out var next)) Note(events, next);
                if (race.Session is { IsRace: true, Phase: >= SessionPhase.Racing }) Collect(frame, shown, game);
            }
        }
        Compare(race, game);
        PrintMarks(race);
        PrintStops(race);
        Console.WriteLine("events " + string.Join(", ", events.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key} {pair.Value.Count}{(pair.Value.Burst > 3 ? $" (up to {pair.Value.Burst} within a second)" : "")}")));
        return 0;
    }

    private static void Note(Dictionary<RaceEventKind, (int Count, int Burst, double Second, int Now)> events, RaceEvent next)
    {
        var (count, burst, second, now) = events.GetValueOrDefault(next.Kind);
        now = next.Clock - second < 1 ? now + 1 : 1;
        events[next.Kind] = (count + 1, Math.Max(burst, now), now == 1 ? next.Clock : second, now);
    }

    /// <summary>The time that appears after the lap counter went up belongs to that lap. A lap the game takes back is none.</summary>
    private static void Collect(Frame frame, (int Laps, float Time, double RoseAt)[] shown, Dictionary<(int Car, int Lap), (double At, float Time)> game)
    {
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref readonly var sample = ref frame.Cars[car];
            if (!sample.InWorld) continue;
            var (laps, time, roseAt) = shown[car];
            if (sample.LapsCompleted < laps) game.Remove((car, laps));
            if (sample.LapsCompleted > laps && sample.LapsCompleted > 0) (roseAt, game[(car, sample.LapsCompleted)]) = (frame.SessionTime, (frame.SessionTime, float.NaN));
            if (sample.LastLap > 0 && sample.LastLap != time && frame.SessionTime - roseAt < 8 && game.ContainsKey((car, sample.LapsCompleted))) game[(car, sample.LapsCompleted)] = (roseAt, sample.LastLap);
            shown[car] = (sample.LapsCompleted, sample.LastLap > 0 ? sample.LastLap : time, roseAt);
        }
    }

    private static void Compare(RaceState race, Dictionary<(int Car, int Lap), (double At, float Time)> game)
    {
        var (same, other, extra, unknown) = (0, 0, 0, 0);
        var (own, wrong) = (new List<float>(), new List<string>());
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            var before = double.NaN;
            var number = -1;
            foreach (var lap in race.Laps[car].All)
            {
                if (lap.Number == number + 1 && (lap.Marks & (LapMarks.Incomplete | LapMarks.First)) == 0 && lap.Time > 0) own.Add(MathF.Abs((float)(lap.EndedAt - before) - lap.Time));
                (before, number) = (lap.EndedAt, lap.Number);
                if (!game.Remove((car, lap.Number), out var published)) extra++;
                else if (float.IsNaN(published.Time)) unknown++;
                else if (published.Time == lap.Time) same++;
                else
                {
                    other++;
                    wrong.Add($"  car {car} lap {lap.Number}: ours {lap.Time:F3}, game {published.Time:F3}, {lap.Marks}");
                }
            }
        }
        own.Sort();
        // Laps without a time that ended when the recording did were never complete.
        foreach (var lap in game.Where(lap => float.IsNaN(lap.Value.Time)).Select(lap => lap.Key).ToArray()) game.Remove(lap);
        Console.WriteLine($"{same} laps with exactly the game's time, {other} with another, {unknown} for which the game gives none, {game.Count} missing, {extra} that the game did not count");
        Console.WriteLine($"our own clock at the line against the game's lap time: typical {At(own, 0.5):F3} s, 19 of 20 within {At(own, 0.95):F3} s, 99 of 100 within {At(own, 0.99):F3} s");
        foreach (var line in wrong.Take(20)) Console.WriteLine(line);
        foreach (var ((car, lap), (at, time)) in game.Take(20)) Console.WriteLine($"  missing: car {car} lap {lap} at {at:F0} s, {time:F3}");
    }

    private static void PrintMarks(RaceState race)
    {
        var (counts, spread) = (new int[16], new List<float>());
        var (all, clean, pace) = (0, 0, 0);
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            foreach (var lap in race.Laps[car].All)
            {
                all++;
                clean += lap.IsClean ? 1 : 0;
                pace += lap.CountsForPace ? 1 : 0;
                for (var bit = 0; bit < counts.Length; bit++) counts[bit] += ((int)lap.Marks >> bit) & 1;
                if (lap.CountsForPace) spread.Add(lap.Time / race.Laps[car].AverageOf(1));
            }
        }
        Console.WriteLine($"{all} laps, {clean} clean, {pace} count for pace; " + string.Join(", ", counts.Select((count, bit) => (count, bit)).Where(pair => pair.count > 0).Select(pair => $"{(LapMarks)(1 << pair.bit)} {pair.count}")));
    }

    private static void PrintStops(RaceState race)
    {
        var (lane, stand, driving) = (new List<float>(), new List<float>(), new List<float>());
        var (through, complete, cars, tyres) = (0, 0, 0, 0);
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            if (race.Laps[car].All.Length == 0) continue;
            cars++;
            complete += race.Pits[car].Complete ? 1 : 0;
            foreach (var stop in race.Pits[car].Stops)
            {
                through += stop.DriveThrough ? 1 : 0;
                tyres += stop.NewTyres ? 1 : 0;
                if (stop.DriveThrough) continue;
                lane.Add(stop.LaneSeconds);
                stand.Add(stop.StandSeconds);
                driving.Add(stop.LaneSeconds - stop.StandSeconds);
            }
        }
        foreach (var list in new[] { lane, stand, driving }) list.Sort();
        Console.WriteLine($"{lane.Count} stops and {through} drive-throughs of {cars} cars, {complete} watched from the start, {tyres} with new tyres; lane {At(lane, 0.5):F1} s, standing {At(stand, 0.5):F1} s, driving {At(driving, 0.1):F1} / {At(driving, 0.5):F1} / {At(driving, 0.9):F1} s");
        if (race.Me < 0) return;
        Console.WriteLine($"  driving through the lane at its best in the player's class: {race.Pits.BestDriven(race.Info.Driver(race.Me)?.ClassId ?? -1).Value:F1} s");
        foreach (var stop in race.Pits[race.Me].Stops)
            Console.WriteLine($"  player: lap {stop.Lap}, lane {stop.LaneSeconds:F1} s, driving {stop.LaneSeconds - stop.StandSeconds:F1} s ({stop.ApproachSeconds:F1} s to the box), standing {stop.StandSeconds:F1} s ({stop.WaitSeconds:F1} s after the work), {stop.FuelAdded:F1} L, {TyreMark.KindOf(stop.TyreBefore)} to {TyreMark.KindOf(stop.TyreAfter)} tyres, new {stop.NewTyres}");
    }

    private static float At(List<float> sorted, double share) => sorted.Count == 0 ? float.NaN : sorted[(int)((sorted.Count - 1) * share)];
}
