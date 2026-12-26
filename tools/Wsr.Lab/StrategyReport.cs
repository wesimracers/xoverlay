using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// The report card of the strategist. Plays a race, writes down every forecast at the moment it was made, and scores it with what
/// happened: gaps, passes, stops of the others, the place after a stop, the place at the flag, and how calm the own plan stays.
/// A race is played once for every car that is asked for in the place of the player. Prints no names.
/// </summary>
internal sealed class StrategyReport
{
    private static readonly double[] Quarters = [0.3, 0.5, 0.75, 0.9];
    /// <summary>Forecasts for gaps look so many laps ahead.</summary>
    private static readonly int[] Ahead = [5, 10];

    private readonly record struct GapSaid(int Chaser, int Target, int Lap, int Laps, CatchForecast Said);
    private readonly record struct StopSaid(int Car, int Lap, float Until, float Soon);
    private readonly record struct PlaceSaid(double Gone, int Place, int Net, int End);
    /// <summary>Of another car of the class: whether it was said to stop again, and how often it had stopped by then.</summary>
    private readonly record struct OwedSaid(double Gone, int Car, bool Again, int Made);

    private readonly List<GapSaid> _gaps = [];
    private readonly List<StopSaid> _stops = [];
    private readonly List<PlaceSaid> _places = [];
    private readonly List<(double Gone, bool Said, bool Was)> _owed = [];
    /// <summary>Laps of the race, said too many (+) or too few (-).</summary>
    private readonly List<(double Gone, int Off)> _lengths = [];
    /// <summary>After a stop of the player: places off, seconds that the gap to the car ahead was off, and the said loss against the time in the lane.</summary>
    private readonly List<(int Places, float Gap, float Loss)> _exits = [];
    /// <summary>In the first laps after a stop of the player: seconds since he left the lane, the net place that was told, and that of three laps later, when everybody around him has his stop behind him.</summary>
    private readonly List<(double Since, int Net, int Settled)> _fresh = [];
    private readonly List<string> _shown = [];
    private int _changes, _stints, _words, _laps, _saving;
    private double _hours;
    /// <summary>The first race that was played: the forecasts about the others are taken from it.</summary>
    private RaceState? _first;

    /// <param name="shows">Prints every plan, every change and every exit, too.</param>
    /// <param name="obeys">In an invented race the player stops as the strategist says.</param>
    public static int Run(string[] races, int[] cars, bool shows, bool obeys)
    {
        Core.Util.Log.Written += static text => { if (text.Contains("error", StringComparison.Ordinal)) Console.WriteLine($"LOG {text}"); };
        foreach (var name in races)
        {
            var (report, film) = (new StrategyReport(), StrategyFilm.Of(name, obeys));
            foreach (var car in cars.Length > 0 ? cars : [film.Player])
            {
                film.Learn(car);
                report.Play(film, car, shows);
            }
            Console.WriteLine($"## {Path.GetFileNameWithoutExtension(name)}: {film.RaceSeconds / 60:F0} minutes, {film.CarCount} cars");
            report.Print(film.CarCount);
        }
        return 0;
    }

    private void Play(StrategyFilm film, int me, bool shows)
    {
        var race = new RaceState(film.Knowledge);
        var isFirst = _first is null;
        _first ??= race;
        var (exits, asked, far) = (new Dictionary<int, RejoinForecast>(), new List<PlaceSaid>(), new double[Frame.MaxCars]);
        var (owed, lengths) = (new List<OwedSaid>(), new List<(double Gone, int Laps)>());
        var (before, word, words) = ((StopOption?)null, GoalKind.None, "");
        var (seen, quarter, stops, scored, end) = (0L, 0, 0, -1, 0);
        var (told, next) = (new List<(double Since, int Net, int Stop)>(), 0.0);
        film.Play(race, me, frame =>
        {
            while (race.Events.TryNext(ref seen, out var news))
                if (news.Kind == RaceEventKind.LapCompleted && isFirst && race.Session.IsRace) NoteForecasts(race, news.Car, news.Lap);
            if (!race.Session.IsRace || race.Me < 0 || end > 0) return;
            for (var car = 0; car < frame.CarCount; car++)
                if (frame.Cars[car].InWorld) far[car] = frame.Cars[car].RaceDistance;
            if (race.Session.Phase == SessionPhase.Checkered) end = PlaceOf(race, me, far);
            if (race.Session.Phase != SessionPhase.Racing) return;

            var (desk, pits, lap) = (race.Strategy, race.Pits[me], frame.PlayerCar.Lap);
            // He is out again, and the traffic has settled: is he where it was said a lap before?
            if (pits.Stops is [.., { DriveThrough: false, StandSeconds: < 75 } stop] && frame.SessionTime - stop.EnteredAt - stop.LaneSeconds is > 4 and < 30 && stop.Lap != scored)
            {
                scored = stop.Lap;
                if (exits.TryGetValue(stop.Lap, out var said)) ScoreExit(race, me, said, stop, PlaceOf(race, me, far), shows);
            }
            if (pits.Stops is [.., { DriveThrough: false } last] && !pits.InLane && frame.SessionTime >= next && desk.NetPosition > 0)
            {
                next = frame.SessionTime + 10;
                var (since, usual) = (frame.SessionTime - last.EnteredAt - last.LaneSeconds, race.Pace[me].Typical);
                if (since < 2 * usual) told.Add((since, desk.NetPosition, pits.Count));
                else if (since < 3.2 * usual && told.Count > 0 && told[^1].Stop == pits.Count && since > 3 * usual)
                {
                    _fresh.AddRange(told.Select(one => (one.Since, one.Net, desk.NetPosition)));
                    told.Clear();
                }
            }
            // A plan without the stop that was just made is the same plan.
            if (pits.Count > stops) (_stints, stops, before) = (_stints + 1, pits.Count, null);
            if (before is not null && desk.Plan is { } plan && !pits.InLane && IsChange(before, plan, lap))
            {
                _changes++;
                if (shows) _shown.Add($"CHANGE car {me} L{lap}: {Words(before)} becomes {Words(plan)}");
            }
            if (!pits.InLane) before = desk.Plan;
            if (desk.Goal.Kind != word) (_words, word) = (_words + 1, desk.Goal.Kind);
            if (word != GoalKind.None) _hours += 0.5 / 3600;
            if (frame.PlayerCar.LapFraction is > 0.5f and < 0.9f && !pits.InLane && desk.IfStopNow.ClassPosition > 0) exits[lap] = desk.IfStopNow;
            if (quarter < Quarters.Length && race.Session.TimeGone / film.RaceSeconds >= Quarters[quarter])
            {
                var gone = Quarters[quarter++];
                asked.Add(new PlaceSaid(gone, race.Standings.PlaceOf(me), desk.NetPosition, 0));
                lengths.Add((gone, race.Finish.LapsTotal));
                for (var car = 0; car < frame.CarCount; car++)
                    if (car != me && race.SameClass(car, me) && desk.PlanOf(car) is { Trust: not Trust.Unknown } his && !race.Pits[car].InLane) owed.Add(new OwedSaid(gone, car, his.StopsOwed > 0, race.Pits[car].Stops.Length));
            }
            if (!shows || !isFirst || Words(race) is var now && now == words) return;
            _shown.Add($"L{lap,-3} {race.Session.TimeGone / 60,5:F1} min  {words = now}");
        });
        // When the recording ends before the race nobody knows the rest. And who gave up later says nothing about his tank.
        if (end > 0)
        {
            _places.AddRange(asked.Select(line => line with { End = end }));
            foreach (var line in owed)
                if (race.Status[line.Car] is not (CarStatus.Gone or CarStatus.Disqualified)) _owed.Add((line.Gone, line.Again, race.Pits[line.Car].Stops.ToArray().Skip(line.Made).Any(stop => !stop.DriveThrough)));
        }
        if (race.Finish.Finished) _lengths.AddRange(lengths.Where(line => line.Laps > 0).Select(line => (line.Gone, line.Laps - race.Finish.LapsTotal)));
        if (shows) _shown.Add($"PLACES car {me}: {string.Join(", ", asked.Select(line => $"{line.Gone:P0} P{line.Place} net P{line.Net}"))}, at the flag P{end}");
        // The next car starts with what was learned.
        race.Keep();
    }

    private static bool IsChange(StopOption old, StopOption now, int lap) =>
        old.Stops.Count != now.Stops.Count || (now.Stops is [var next, ..] && Math.Abs(next.Lap - Math.Max(lap, old.Stops[0].Lap)) >= 3);

    private static string Words(StopOption? plan)
    {
        if (plan is null) return "no plan";
        var stops = plan.Stops.Select(stop => $"L{stop.Lap} {stop.Fuel:F0} L{(stop.Tyres == TyreMark.Unknown ? "" : $" {stop.Tyres}")}");
        return $"[{string.Join(", ", stops)}{(plan.Save > 0 ? $" save {plan.Save:F2}" : "")}]";
    }

    private static string Words(RaceState race)
    {
        var desk = race.Strategy;
        var others = desk.Options.Where(option => option != desk.Plan).Select(option => $"{Words(option)} +{option.Cost:F1} s ({option.Chance:P0})");
        var doors = desk.Doors.Select(door => $"{door.Kind} until L{door.LastLap} {door.Worth:F0} s");
        return $"plan {Words(desk.Plan)} +{desk.Plan?.Cost:F1} s window {desk.Window.First}-{desk.Window.Last} net P{desk.NetPosition} {desk.Goal.Kind} {desk.Goal.Ahead:F0}/{desk.Goal.Behind:F0}, others {string.Join(" ", others)}, "
            + $"doors {string.Join(", ", doors)}, laps {race.Finish.LapsTotal}/{race.Finish.LapsTotalSafe}, loss {desk.PitLoss.Value:F0}, use {race.Fuel.PerLap:F2}";
    }

    // ---- what was said ----

    private void NoteForecasts(RaceState race, int car, int lap)
    {
        var plan = race.Strategy.PlanOf(car);
        if (race.SameClass(car, race.Me) && car != race.Me) (_laps, _saving) = (_laps + 1, _saving + (plan.SavingFuel ? 1 : 0));
        if (plan.Trust != Trust.Unknown) _stops.Add(new(car, lap, plan.LapsUntilStop, plan.StopSoon));
        if (lap < 3) return;
        foreach (var table in race.Standings.Classes)
            for (var i = 1; i < table.Count; i++)
            {
                if (table.Rows[i].Car != car) continue;
                foreach (var laps in Ahead)
                    if (race.Strategy.Catch(car, table.Rows[i - 1].Car, laps) is { Trust: Trust.Estimated, Gap: > 0 and < 15 } said) _gaps.Add(new(car, table.Rows[i - 1].Car, lap, laps, said));
            }
    }

    private static int PlaceOf(RaceState race, int me, double[] far)
    {
        var place = 1;
        for (var car = 0; car < race.Frame.CarCount; car++)
            if (car != me && race.SameClass(car, me) && far[car] > far[me]) place++;
        return place;
    }

    private void ScoreExit(RaceState race, int me, in RejoinForecast said, in PitStop stop, int place, bool shows)
    {
        var cars = race.Frame.Cars;
        var gap = said.CarAhead < 0 ? float.NaN : race.Curves.Seconds(me, cars[me].LapFraction, cars[said.CarAhead].LapFraction).Value;
        // On a round track a car just behind is also one nearly a lap ahead.
        var (off, lap) = (gap - said.GapAhead, race.Pace[me].Typical);
        off -= MathF.Round(off / lap) * lap;
        _exits.Add((place - said.ClassPosition, off, said.PitLoss - stop.LaneSeconds));
        if (shows)
            _shown.Add($"EXIT car {me} L{stop.Lap}: said P{said.ClassPosition}, {said.GapAhead:F1} s behind car {said.CarAhead}; was P{place}, gap {off:F1} s off; "
                + $"said loss {said.PitLoss:F1} s, in the lane {stop.LaneSeconds:F1} s, stood {stop.StandSeconds:F1} s");
    }

    // ---- what came true ----

    private void Print(int cars)
    {
        foreach (var words in _shown) Console.WriteLine($"  {words}");
        var race = _first!;
        var line = new Dictionary<(int Car, int Lap), double>();
        for (var car = 0; car < cars; car++)
            foreach (var lap in race.Laps[car].All)
                if ((lap.Marks & LapMarks.Incomplete) == 0) line[(car, lap.Number)] = lap.EndedAt;
        foreach (var laps in Ahead) PrintGaps(race, line, laps);
        PrintCatches(race, line);
        PrintStops(race, cars);
        Console.WriteLine($"rivals said to be saving fuel: {_saving} of {_laps} laps ({race.Track.Corners.Count} corners known)");
        Console.WriteLine($"own plan: {_changes} changes in {_stints + 1} stints; how hard to drive: {_words} changes in {_hours:F1} hours with a word");
        if (_exits.Count > 0)
            Console.WriteLine($"after a stop: {_exits.Count} times, {_exits.Average(exit => Math.Abs(exit.Places)):F2} places off, gap ahead off by {Middle(_exits.Select(exit => Math.Abs(exit.Gap))):F1} s in the middle, "
                + $"within 2 s {Share(_exits.Count(exit => Math.Abs(exit.Gap) < 2), _exits.Count)}; said loss against time in the lane {Middle(_exits.Select(exit => exit.Loss)):+0.0;-0.0} s");
        foreach (var group in _fresh.GroupBy(one => (int)(one.Since / 30)).OrderBy(group => group.Key))
            Console.WriteLine($"net place {group.Key * 30,3} to {(group.Key + 1) * 30} s after a stop: {group.Average(one => Math.Abs(one.Net - one.Settled)):F2} off against three laps later, {group.Average(one => one.Net - one.Settled):+0.00;-0.00} too far back, {group.Count()} looks");
        foreach (var group in _owed.GroupBy(line => line.Gone))
            Console.WriteLine($"who stops again, asked at {group.Key:P0}: right for {Share(group.Count(line => line.Said == line.Was), group.Count())} of {group.Count()}; "
                + $"said and done {group.Count(line => line.Said && line.Was)}, only said {group.Count(line => line.Said && !line.Was)}, only done {group.Count(line => !line.Said && line.Was)}");
        foreach (var group in _lengths.GroupBy(line => line.Gone))
            Console.WriteLine($"laps of the race, asked at {group.Key:P0}: right {Share(group.Count(line => line.Off == 0), group.Count())}, off by one {Share(group.Count(line => Math.Abs(line.Off) == 1), group.Count())} of {group.Count()}");
        foreach (var group in _places.GroupBy(line => line.Gone))
        {
            var net = group.Where(line => line.Net > 0).Select(line => (double)Math.Abs(line.Net - line.End)).DefaultIfEmpty(double.NaN).Average();
            Console.WriteLine($"place at the flag, asked at {group.Key:P0}: place of now {group.Average(line => Math.Abs(line.Place - line.End)):F2} off, net place {net:F2}");
        }
    }

    private void PrintGaps(RaceState race, Dictionary<(int, int), double> line, int laps)
    {
        var (errors, inside, passes) = (new List<double>(), 0, new List<(double Said, bool Was)>());
        foreach (var said in _gaps.Where(said => said.Laps == laps))
        {
            if (HasStopped(race, said.Chaser, said.Lap, said.Lap + laps) || HasStopped(race, said.Target, said.Lap, said.Lap + laps + 1)) continue;
            if (!line.TryGetValue((said.Chaser, said.Lap + laps), out var mine) || !line.TryGetValue((said.Target, said.Lap + laps), out var his)) continue;
            var (gap, error) = (mine - his, (mine - his - said.Said.Expected) / race.Pace[said.Chaser].Typical * 100);
            if (double.IsNaN(error)) continue;
            errors.Add(error);
            if (gap >= said.Said.Low && gap <= said.Said.High) inside++;
            passes.Add((said.Said.Chance, gap < 0));
        }
        if (errors.Count < 20) return;
        Console.WriteLine($"gaps after {laps,2} laps: {errors.Count} checked, off by {Middle(errors.Select(Math.Abs)):F1}% of a lap in the middle, "
            + $"in the 80% range {Share(inside, errors.Count)}; who is in front: {Scored(passes)}");
    }

    private void PrintCatches(RaceState race, Dictionary<(int, int), double> line)
    {
        var (said, right) = (0, 0);
        foreach (var (chaser, target, lap, _, forecast) in _gaps.Where(said => said.Laps == Ahead[^1] && said.Said.Laps > 0))
        {
            var (met, isOver) = (0, false);
            for (var n = 1; n <= forecast.Latest && met == 0 && !isOver; n++)
            {
                isOver = HasStopped(race, chaser, lap, lap + n) || HasStopped(race, target, lap, lap + n + 1) || !line.ContainsKey((chaser, lap + n)) || !line.ContainsKey((target, lap + n));
                if (!isOver && line[(chaser, lap + n)] - line[(target, lap + n)] < 0.5) met = n;
            }
            // A stop has ended the chase before the last lap that was given: nobody knows.
            if (isOver) continue;
            (said, right) = (said + 1, right + (met >= forecast.Earliest && met <= forecast.Latest ? 1 : 0));
        }
        if (said > 0) Console.WriteLine($"catching: said {said} times, contact in the given laps {Share(right, said)}");
    }

    private static bool HasStopped(RaceState race, int car, int from, int to)
    {
        foreach (var stop in race.Pits[car].Stops)
            if (stop.Lap > from && stop.Lap <= to) return true;
        foreach (var lap in race.Laps[car].All)
            if (lap.Number > from && lap.Number <= to && (lap.Marks & (LapMarks.In | LapMarks.Out | LapMarks.Incomplete)) != 0) return true;
        return false;
    }

    private void PrintStops(RaceState race, int cars)
    {
        const int early = 5, repair = 60;
        var (soon, off) = (new List<(double Said, bool Was)>(), new List<(double Laps, bool IsRepair)>());
        foreach (var said in _stops.Where(said => said.Car < cars).GroupBy(said => said.Car))
        {
            var stops = race.Pits[said.Key].Stops.ToArray().Where(stop => !stop.DriveThrough).ToList();
            foreach (var stop in stops)
                if (said.FirstOrDefault(line => line.Lap == stop.Lap - early) is { Lap: > 0 } line) off.Add((Math.Abs(line.Lap + line.Until - stop.Lap), stop.StandSeconds > repair));
            foreach (var line in said) soon.Add((line.Soon, stops.Any(stop => stop.Lap > line.Lap && stop.Lap <= line.Lap + 3)));
        }
        var normal = off.Where(stop => !stop.IsRepair).ToList();
        if (off.Count > 0)
            Console.WriteLine($"next stop of the others, said {early} laps before: {off.Count} stops, within one lap {Share(off.Count(stop => stop.Laps <= 1.5), off.Count)}, within two {Share(off.Count(stop => stop.Laps <= 2.5), off.Count)}; "
                + $"without a repair {normal.Count}: within one lap {Share(normal.Count(stop => stop.Laps <= 1.5), normal.Count)}");
        if (soon.Count > 0) Console.WriteLine($"stops within three laps: {Scored(soon)}");
    }

    /// <summary>Mean square error of chances, beside that of somebody who always says the average, and what came true of small and large ones.</summary>
    private static string Scored(List<(double Said, bool Was)> chances)
    {
        var usual = chances.Average(one => one.Was ? 1.0 : 0);
        var bins = chances.GroupBy(one => (int)Math.Min(4, one.Said * 5)).OrderBy(bin => bin.Key)
            .Select(bin => $"{bin.Average(one => one.Said):P0}>{bin.Average(one => one.Was ? 1.0 : 0):P0} ({bin.Count()})");
        return $"Brier {chances.Average(one => Math.Pow(one.Said - (one.Was ? 1 : 0), 2)):F3}, always the average {usual * (1 - usual):F3}, said>was {string.Join(" ", bins)}";
    }

    private static double Middle(IEnumerable<double> values) => values.Order().ToArray() is { Length: > 0 } sorted ? sorted[sorted.Length / 2] : double.NaN;

    private static double Middle(IEnumerable<float> values) => Middle(values.Select(value => (double)value));

    private static string Share(int part, int all) => $"{100.0 * part / Math.Max(1, all):F0}%";
}
