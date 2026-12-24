using System.Text.Json;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays a recorded race once and asks afterwards: how early was the number of laps right, for the player and for others of the
/// field in his place? Do the gaps agree with the clock at the line, and where does the old app differ? How well does the pace
/// forecast the next laps? Prints no names.
/// </summary>
internal sealed class TimingReport
{
    private static readonly double[] MinutesLeft = [0, 5, 10, 20, 30, 45, 60, 90, 1000];
    /// <summary>The same race without a player, because his fuel is not that of the others, and what each of them would be told in his place.</summary>
    private readonly RaceState _field = new(NoKnowledge.Instance);
    private readonly Dictionary<int, RaceFinish> _others = [];
    private readonly Dictionary<int, List<(double At, int Total, int Other, int Safe, float Certainty)>> _said = [];
    private readonly List<(double At, int Total)> _oldSaid = [];
    private readonly RaceState _race = new(NoKnowledge.Instance);
    private readonly List<(int Car, int Ahead, int Lap, int AheadLap, float Gap, float Old, bool Lapped)> _gaps = [];
    private readonly List<(int Car, int Lap, float Now, float Forecast)> _pace = [];
    private readonly List<float> _sectors = [], _delta = [];
    private readonly Dictionary<RaceEventKind, int> _events = [];
    private float _lastDelta = float.NaN, _bestLap = float.NaN;
    private long _seen;
    private int _me = -1;

    /// <param name="sectorStarts">The recordings do not hold them. Fitted ones make it possible to compare with the sector times the old app showed.</param>
    public static int Run(string[] paths, float[] sectorStarts)
    {
        var report = new TimingReport();
        var (track, samples) = ("", 0);
        foreach (var path in paths)
        {
            var recording = new OldRecording(path);
            foreach (var (frame, recorded) in recording.Read())
            {
                // The last block of a recording can already name the next event.
                if (track.Length == 0) track = recorded.Track.Key;
                if (recorded.Track.Key != track) break;
                var info = sectorStarts.Length == 0 ? recorded : recorded with { Track = recorded.Track with { SectorStarts = sectorStarts } };
                report.Take(frame, info, recording.Shown, samples++);
            }
        }
        report.PrintTotals();
        report.PrintGaps();
        report.PrintPace();
        Print("sectors of the last lap against those the old app showed", report._sectors);
        Print("the player's delta at the line against the difference of the lap times", report._delta);
        Console.WriteLine("events " + string.Join(", ", report._events.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key} {pair.Value}")));
        return 0;
    }

    private void Take(Frame frame, RaceInfo info, JsonElement shown, int sample)
    {
        (_me, frame.PlayerIndex) = (frame.PlayerIndex, -1);
        _field.Update(frame, info);
        frame.PlayerIndex = _me;
        _race.Update(frame, info);
        while (_race.Events.TryNext(ref _seen, out var happened)) Note(happened);
        if (_me >= 0 && frame.Cars[_me].LapFraction > 0.1f) _lastDelta = _race.Delta.Against(DeltaAgainst.SessionBest);
        if (_race.Session is not { IsRace: true, Phase: >= SessionPhase.Racing }) return;
        Hear(_me, _race.Finish);
        if (Path(shown, "fuel", "finish_projection", "finish_lap") is { ValueKind: JsonValueKind.Number } old && !_race.Finish.Finished) _oldSaid.Add((frame.SessionTime, (int)old.GetDouble()));
        if (sample % 4 == 0 && _race.Session.Phase == SessionPhase.Racing) NoteGaps(frame, shown);
        if (sample % 20 == 0) NoteSectors(shown);
        for (var car = 0; car < frame.CarCount; car++)
        {
            if (car == _me || info.Driver(car) is not { IsPaceCar: false }) continue;
            if (!_others.TryGetValue(car, out var finish)) _others[car] = finish = new RaceFinish(_field);
            frame.PlayerIndex = car;
            finish.Update();
            Hear(car, finish);
        }
    }

    private void Hear(int car, RaceFinish finish)
    {
        if (car < 0 || finish.Finished || _race.Session.Settling) return;
        if (!_said.TryGetValue(car, out var said)) _said[car] = said = [];
        said.Add((_race.Frame.SessionTime, finish.LapsTotal, finish.LapsTotalOther, finish.LapsTotalSafe, finish.Certainty));
    }

    private void Note(in RaceEvent happened)
    {
        if (happened.Kind is RaceEventKind.PositionGained or RaceEventKind.PositionLost or RaceEventKind.PaceSlower or RaceEventKind.PaceFaster) _events[happened.Kind] = _events.GetValueOrDefault(happened.Kind) + 1;
        if (happened.Kind != RaceEventKind.LapCompleted) return;
        var pace = _race.Pace[happened.Car];
        if (pace.Now > 0) _pace.Add((happened.Car, happened.Lap, pace.Now, pace.Forecast));
        if (happened.Car != _me) return;
        if (!_race.Laps[happened.Car].All[^1].IsClean) return;
        if (!float.IsNaN(_lastDelta)) _delta.Add(MathF.Abs(happened.Value - _bestLap - _lastDelta));
        _bestLap = float.MinNumber(_bestLap, happened.Value);
    }

    // ---- laps in total ----

    private void PrintTotals()
    {
        var won = _race.Session.WonAt;
        if (double.IsNaN(won))
        {
            Console.WriteLine("The recording ends before the race does: nobody knows the right number of laps.");
            return;
        }
        var bins = new (int All, int Right, int OneOfTwo, int Safe, double Certainty)[MinutesLeft.Length - 1];
        var early = new List<double>();
        foreach (var (car, said) in _said.OrderBy(pair => pair.Key == _me ? 0 : 1))
        {
            if (TotalOf(car, won) is not (> 0 and var truth)) continue;
            said.RemoveAll(line => line.At >= won || line.Total < 0);
            if (said.Count == 0) continue;
            foreach (var (at, total, other, safe, certainty) in said)
            {
                ref var bin = ref bins[Array.FindLastIndex(MinutesLeft, minutes => minutes <= (won - at) / 60)];
                bin = (bin.All + 1, bin.Right + (total == truth ? 1 : 0), bin.OneOfTwo + (total == truth || other == truth ? 1 : 0), bin.Safe + (safe >= truth ? 1 : 0), bin.Certainty + certainty);
            }
            early.Add(RightFrom(said.Select(line => (line.At, line.Total)), truth, won));
            if (car == _me) Console.WriteLine($"the player drove {truth} laps: the total was right for good from {early[^1]:F1} minutes before the winner's flag, and {Share(said.Count(line => line.Total == truth), said.Count)} of the time; one of the two numbers {Share(said.Count(line => line.Total == truth || line.Other == truth), said.Count)}; it changed {Changes(said.Select(line => line.Total))} times");
            if (car == _me && _oldSaid.RemoveAll(line => line.At >= won) >= 0 && _oldSaid.Count > 0)
                Console.WriteLine($"the old app: right for good from {RightFrom(_oldSaid, truth, won):F1} minutes before, and {Share(_oldSaid.Count(line => line.Total == truth), _oldSaid.Count)} of the time; it changed {Changes(_oldSaid.Select(line => line.Total))} times");
        }
        early.Sort();
        Console.WriteLine($"{early.Count} cars in the place of the player: right for good from {early[early.Count / 2]:F1} minutes before the winner's flag (middle), {early[early.Count / 4]:F1} for the worst quarter");
        for (var i = 0; i < bins.Length; i++)
            if (bins[i].All > 0) Console.WriteLine($"  {MinutesLeft[i],3} to {MinutesLeft[i + 1],4} minutes left: right {Share(bins[i].Right, bins[i].All)}, said to be {bins[i].Certainty / bins[i].All:P0}; one of two {Share(bins[i].OneOfTwo, bins[i].All)}; safe number large enough {Share(bins[i].Safe, bins[i].All)}");
    }

    private static int Changes(IEnumerable<int> totals) => totals.Zip(totals.Skip(1)).Count(pair => pair.First != pair.Second);

    private static double RightFrom(IEnumerable<(double At, int Total)> said, int truth, double won)
    {
        var from = double.NaN;
        foreach (var (at, total) in said) from = total != truth ? double.NaN : double.IsNaN(from) ? at : from;
        return double.IsNaN(from) ? 0 : (won - from) / 60;
    }

    /// <summary>
    /// The first lap that ended with or after the winner's. When the recording stops before that, the lap that was running: leaving
    /// these cars out would leave out just the ones that were close, over the line shortly before the winner. -1 for a car that had stopped racing.
    /// </summary>
    private int TotalOf(int car, double won)
    {
        var laps = _race.Laps[car].All;
        foreach (ref readonly var lap in laps)
            if (lap.EndedAt > won - 0.3) return lap.Number;
        return laps.Length > 0 && _race.Frame.Cars[car] is { InWorld: true, OnPitRoad: false } ? laps[^1].Number + 1 : -1;
    }

    // ---- gaps ----

    private void NoteGaps(Frame frame, JsonElement shown)
    {
        var old = new Dictionary<int, float>();
        if (Path(shown, "standings", "rows") is { ValueKind: JsonValueKind.Array } rows)
            foreach (var row in rows.EnumerateArray())
                if (row.TryGetProperty("_idx", out var car) && float.TryParse(row.GetProperty("gap").GetString(), out var gap)) old[car.GetInt32()] = gap;
        foreach (var table in _race.Standings.Classes)
            for (var i = 1; i < table.Count; i++)
            {
                var (row, leader) = (table.Rows[i], table.Rows[0].Car);
                ref readonly var car = ref frame.Cars[row.Car];
                if (car.InWorld && car.LapsCompleted > 0) _gaps.Add((row.Car, leader, car.LapsCompleted, frame.Cars[leader].LapsCompleted, row.GapToLeader, old.GetValueOrDefault(row.Car, float.NaN), row.LapsDown > 0));
            }
    }

    /// <summary>The truth: both cars at the line after the same number of laps. It is known only later, therefore afterwards.</summary>
    private void PrintGaps()
    {
        var line = new Dictionary<(int Car, int Lap), double>();
        for (var car = 0; car < Frame.MaxCars; car++)
            foreach (var lap in _race.Laps[car].All)
                if ((lap.Marks & LapMarks.Incomplete) == 0) line[(car, lap.Number)] = lap.EndedAt;
        var (ours, oldSame, oldOther) = (new List<float>(), new List<float>(), new List<float>());
        foreach (var gap in _gaps)
        {
            if (gap.Lapped || TruthAt(gap.Lap) is not { } truth) continue;
            // Right after the line the game still shows the time of the lap before.
            var before = TruthAt(gap.Lap - 1) ?? truth;
            ours.Add(Off(gap.Gap));
            if (!float.IsNaN(gap.Old)) (gap.Lap == gap.AheadLap ? oldSame : oldOther).Add(Off(gap.Old));

            float Off(float said) => (float)Math.Min(Math.Abs(said - truth), Math.Abs(said - before));
            double? TruthAt(int lap) => line.TryGetValue((gap.Car, lap), out var mine) && line.TryGetValue((gap.Ahead, lap), out var ahead) ? mine - ahead : null;
        }
        Print("gap to the class leader against the clock at the line, cars on his lap", ours);
        Print("  the old app, both cars in the same lap", oldSame);
        Print("  the old app, leader one lap further for a moment", oldOther);
    }

    private void NoteSectors(JsonElement shown)
    {
        if (_race.Sectors.Count == 0 || Path(shown, "longest_sector", "sectors") is not { ValueKind: JsonValueKind.Array } numbers || Path(shown, "longest_sector", "rows") is not { ValueKind: JsonValueKind.Array } rows) return;
        foreach (var row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("_idx", out var car) || row.TryGetProperty("_player_reference", out _)) continue;
            foreach (var (name, i) in new[] { ("sector", 0), ("sector_2", 1), ("sector_3", 2) })
                if (i < numbers.GetArrayLength() && row.GetProperty(name).GetString()?.Split(':') is [var minutes, var seconds])
                    _sectors.Add(MathF.Abs((float.Parse(minutes) * 60) + float.Parse(seconds) - _race.Sectors.Last(car.GetInt32(), numbers[i].GetInt32() - 1)));
        }
    }

    // ---- pace ----

    private void PrintPace()
    {
        foreach (var group in _pace.GroupBy(line => _race.Info.Driver(line.Car)?.ClassName ?? ""))
            foreach (var ahead in new[] { 5, 10 })
            {
                var (now, forecast) = (new List<float>(), new List<float>());
                foreach (var line in group)
                {
                    var next = _race.Laps[line.Car].All.ToArray().Where(lap => lap.Number > line.Lap && lap.Number <= line.Lap + ahead).ToArray();
                    if (next.Length < ahead || next.Any(lap => (lap.Marks & (LapMarks.In | LapMarks.Out | LapMarks.Incomplete)) != 0 || !(lap.Time > 0))) continue;
                    var mean = next.Average(lap => lap.Time);
                    now.Add((line.Now - mean) / mean * 100);
                    forecast.Add((line.Forecast - mean) / mean * 100);
                }
                if (now.Count > 20) Console.WriteLine($"{group.Key,-5} pace against the next {ahead,2} laps without a stop: now {Error(now)}, forecast {Error(forecast)} ({now.Count} times)");
            }

        static string Error(List<float> percent) => $"{Math.Sqrt(percent.Average(value => value * value)):F2}% off, {Math.Round(percent.Average(), 2) + 0.0:+0.00;-0.00}% on average";
    }

    // ---- small things ----

    private static JsonElement Path(JsonElement from, params string[] names)
    {
        foreach (var name in names)
            if (from.ValueKind != JsonValueKind.Object || !from.TryGetProperty(name, out from)) return default;
        return from;
    }

    private static string Share(int part, int all) => $"{100.0 * part / all:F0}%";

    private static void Print(string what, List<float> errors)
    {
        errors.RemoveAll(float.IsNaN);
        errors.Sort();
        if (errors.Count > 0) Console.WriteLine($"{what}: {errors.Count} checked, typical error {errors[errors.Count / 2]:F3} s, 9 of 10 within {errors[errors.Count * 9 / 10]:F3} s, worse than 1 s: {errors.Count(error => error > 1) * 100.0 / errors.Count:F1}%");
    }
}
