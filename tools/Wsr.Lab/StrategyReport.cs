using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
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
    private static readonly double[] Quarters = [0.25, 0.5, 0.75, 0.9];
    private readonly record struct GapSaid(int Chaser, int Target, int Lap, int TargetLap, int Laps, CatchForecast Said);
    private readonly record struct StopSaid(int Car, int Lap, float Until, float Soon, Trust Trust);
    private readonly List<GapSaid> _gaps = [];
    private readonly List<StopSaid> _stops = [];
    private readonly List<(double Loss, double Real)> _losses = [];
    private readonly List<(int Off, float Gap)> _exits = [];
    private readonly List<(double Gone, int Place, int Net, float[] Chances, int End, int Cars)> _places = [];
    private readonly List<string> _plans = [];
    private int _changes, _stints, _goals, _laps, _saving;
    private double _goalHours;

    public static int Run(string[] races, int[] cars, bool shows, bool obeys)
    {
        Film.Obeys = obeys;
        Wsr.Core.Util.Log.Written += text => { if (text.Contains("error")) Console.WriteLine("LOG " + text); };
        foreach (var name in races)
        {
            var report = new StrategyReport();
            var film = Film.Of(name);
            Console.WriteLine($"## {Path.GetFileName(name)[..Math.Min(12, Path.GetFileName(name).Length)]}: {film.Minutes:F0} minutes, {film.CarCount} cars");
            int[] players = cars.Length > 0 ? cars : [film.Player];
            foreach (var car in players)
            {
                film.Learn(car);
                report.Play(film, car, isFirst: car == players[0], shows);
            }
            report.Print(film);
        }
        return 0;
    }

    private void Play(Film film, int me, bool isFirst, bool shows)
    {
        var race = new RaceState(film.Knowledge);
        var (seen, told, quarter, before) = (0L, 0L, 0, (StopOption?)null);
        var exits = new List<(int Lap, RejoinForecast Said)>();
        var asked = new List<(double Gone, int Place, int Net, float[] Chances)>();
        var (goal, line, scored, counted) = (GoalKind.None, "", -1, 0);
        var (end, cars, far) = (0, 0, new double[Frame.MaxCars]);
        film.Play(race, me, frame =>
        {
            if (race.Session.IsRace && end == 0 && race.Session.Racing)
            {
                for (var car = 0; car < frame.CarCount; car++)
                    if (frame.Cars[car].InWorld) far[car] = frame.Cars[car].RaceDistance;
                if (race.Session.Phase == SessionPhase.Checkered) (end, cars) = (PlaceOf(race, me, far), Enumerable.Range(0, frame.CarCount).Count(car => race.SameClass(car, me)));
            }
            if (race.Me >= 0 && race.Pits[me].Stops is [.., { DriveThrough: false } made] && frame.SessionTime - made.EnteredAt - made.LaneSeconds is > 4 and < 30 && made.Lap != scored)
            {
                scored = made.Lap;
                foreach (var (lap, said) in exits)
                    if (lap == made.Lap && made.StandSeconds < 75) ScoreExit(race, me, said, made, PlaceOf(race, me, far));
            }
            while (race.Events.TryNext(ref seen, out var news))
            {
                if (news.Kind == RaceEventKind.LapCompleted && isFirst && race.Session.IsRace) NoteForecasts(race, news.Car, news.Lap);
            }
            if (!race.Session.IsRace || race.Me < 0 || race.Session.Phase != SessionPhase.Racing) return;
            var plan = race.Strategy.Plan;
            // A plan without the stop that was just made is the same plan.
            if (race.Pits[me].Count > counted) (_stints, counted, before) = (_stints + 1, race.Pits[me].Count, null);
            if (plan is not null && before is not null && !ReferenceEquals(plan, before) && !race.Pits[me].InLane && IsChange(before, plan, frame.PlayerCar.Lap))
            {
                _changes++;
                if (shows) Console.WriteLine($"CHANGE car {me} L{frame.PlayerCar.Lap} [{string.Join(" ", before.Stops.Select(stop => $"L{stop.Lap}"))} save {before.Save:F2}] to [{string.Join(" ", plan.Stops.Select(stop => $"L{stop.Lap}"))} save {plan.Save:F2}] total {race.Finish.LapsTotal}/{race.Finish.LapsTotalOther}/{race.Finish.LapsTotalSafe} cert {race.Finish.Certainty:F2} use {race.Fuel.PerLap:F2} left {race.Fuel.LapsLeft:F1} wet {frame.Weather.Wetness} {race.Tyres.Kind(me)} options {string.Join(" ", race.Strategy.Options.Select(option => $"{option.Stops.Count}@{(option.Stops.Count > 0 ? option.Stops[0].Lap : 0)}+{option.Cost:F1}({option.Chance:P0})"))}");
            }
            if (!race.Pits[me].InLane) before = plan;
            if (race.Strategy.Goal.Kind != goal)
            {
                if (shows) Console.WriteLine($"GOAL car {me} L{frame.PlayerCar.Lap} {goal}>{race.Strategy.Goal.Kind} {race.Strategy.Goal.Reason} {race.Strategy.Goal.Ahead:F0}/{race.Strategy.Goal.Behind:F0}");
                goal = race.Strategy.Goal.Kind;
                _goals++;
            }
            if (goal != GoalKind.None) _goalHours += 0.5 / 3600;
            var fraction = frame.PlayerCar.LapFraction;
            if (fraction is > 0.5f and < 0.9f && !race.Pits[me].InLane && race.Strategy.IfStopNow.ClassPosition > 0 && (exits.Count == 0 || exits[^1].Lap != frame.PlayerCar.Lap)) exits.Add((frame.PlayerCar.Lap, race.Strategy.IfStopNow));
            var gone = race.Session.TimeGone / film.RaceSeconds;
            if (quarter < Quarters.Length && gone >= Quarters[quarter]) asked.Add((Quarters[quarter++], frame.PlayerCar.ClassPosition, race.Strategy.NetPosition, [.. race.Strategy.PlaceChances]));
            if (!shows || !isFirst) return;
            var now = Words(race);
            if (now != line) _plans.Add($"  L{frame.PlayerCar.Lap,-3} {race.Session.TimeGone / 60,5:F1} min  {now}");
            line = now;
        });
        // The next car starts with what was learned.
        race.Keep();
        if (isFirst) _last = race;
        foreach (var (gone, place, net, chances) in asked)
            if (end > 0) _places.Add((gone, place, net, chances, end, cars));
    }

    private RaceState? _last;

    private static bool IsChange(StopOption old, StopOption now, int lap) =>
        old.Stops.Count != now.Stops.Count || (now.Stops is [var next, ..] && Math.Abs(next.Lap - Math.Max(lap, old.Stops[0].Lap)) >= 3);

    private static string Words(RaceState race)
    {
        var desk = race.Strategy;
        var stops = desk.Plan is { } plan ? string.Join(" ", plan.Stops.Select(stop => $"L{stop.Lap}:{stop.Fuel:F0}L{(stop.Tyres == '\0' ? "" : " " + stop.Tyres)}")) + (plan.Save > 0 ? $" save {plan.Save:F2}" : "") : "-";
        return $"plan [{stops}] window {desk.Window.First}-{desk.Window.Last} net P{desk.NetPosition} {desk.Goal.Kind} {desk.Goal.Ahead:F0}/{desk.Goal.Behind:F0}  others {string.Join(" ", desk.Options.Skip(1).Select(option => $"{option.Stops.Count}@{(option.Stops.Count > 0 ? option.Stops[0].Lap : 0)}+{option.Cost:F1}s({option.Chance:P0})"))} litre {desk.LitreWorth:F2} doors {string.Join(",", desk.Doors.Select(door => $"{door.Kind} L{door.LastLap} {door.Worth:F0}s"))} total {race.Finish.LapsTotal}/{race.Finish.LapsTotalSafe} loss {desk.PitLoss.Value:F0} use {race.Fuel.PerLap:F2}";
    }

    // ---- what was said ----

    private void NoteForecasts(RaceState race, int car, int lap)
    {
        if (race.SameClass(car, race.Me) && car != race.Me) (_laps, _saving) = (_laps + 1, _saving + (race.Strategy.PlanOf(car).SavingFuel ? 1 : 0));
        if (race.Strategy.PlanOf(car) is { Trust: not Trust.Unknown } plan) _stops.Add(new(car, lap, plan.LapsUntilStop, plan.StopSoon, plan.Trust));
        if (lap < 3) return;
        foreach (var table in race.Standings.Classes)
            for (var i = 1; i < table.Count; i++)
            {
                if (table.Rows[i].Car != car) continue;
                var target = table.Rows[i - 1].Car;
                foreach (var laps in new[] { 5, 10 })
                    if (race.Strategy.Catch(car, target, laps) is { Trust: Trust.Estimated, Gap: > 0 and < 15 } said) _gaps.Add(new(car, target, lap, race.Frame.Cars[target].LapsCompleted, laps, said));
            }
    }

    private static int PlaceOf(RaceState race, int me, double[] far)
    {
        var place = 1;
        for (var car = 0; car < race.Frame.CarCount; car++)
            if (car != me && race.SameClass(car, me) && far[car] > far[me]) place++;
        return place;
    }

    /// <summary>He has just come out of the pits. Is he where it was said a lap before?</summary>
    private void ScoreExit(RaceState race, int me, in RejoinForecast said, in PitStop stop, int place)
    {
        var frame = race.Frame;
        var gap = said.CarAhead < 0 ? float.NaN : race.Curves.Seconds(me, frame.PlayerCar.LapFraction, frame.Cars[said.CarAhead].LapFraction).Value;
        var (lap, off) = (race.Pace[me].Typical, gap - said.GapAhead);
        // On a round track a car just behind is also one nearly a lap ahead.
        _exits.Add((place - said.ClassPosition, off - (MathF.Round(off / lap) * lap)));
        _losses.Add((said.PitLoss, stop.LaneSeconds));
        Console.WriteLine($"EXIT car {me} L{stop.Lap} said P{said.ClassPosition} ahead {said.CarAhead} {said.GapAhead:F1}s behind {said.CarBehind} {said.GapBehind:F1}s loss {said.PitLoss:F1} traffic {said.TrafficCost:F1}; was P{place} {gap:F1}s lane {stop.LaneSeconds:F1} stood {stop.StandSeconds:F1}");
    }

    // ---- what came true ----

    private void Print(Film film)
    {
        var race = _last!;
        var line = new Dictionary<(int, int), double>();
        for (var car = 0; car < film.CarCount; car++)
            foreach (var lap in race.Laps[car].All)
                if ((lap.Marks & LapMarks.Incomplete) == 0) line[(car, lap.Number)] = lap.EndedAt;
        foreach (var words in _plans) Console.WriteLine(words);
        PrintGaps(race, line);
        PrintStops(race, film);
        Console.WriteLine($"rivals said to be saving fuel: {_saving} of {_laps} laps, {race.Track.Corners.Count} corners known");
        Console.WriteLine($"own plan: {_changes} changes in {_stints + 1} stints; how hard to drive: {_goals} changes in {_goalHours:F1} hours with a word");
        if (_exits.Count > 0)
            Console.WriteLine($"after a stop: {_exits.Count} times, {_exits.Average(exit => Math.Abs(exit.Off)):F2} places off, gap ahead off by {Middle(_exits.Select(exit => Math.Abs(exit.Gap))):F1} s in the middle, within 2 s {Share(_exits.Count(exit => Math.Abs(exit.Gap) < 2), _exits.Count)}; said loss against time in the lane {Middle(_losses.Select(loss => loss.Loss - loss.Real)):+0.0;-0.0}");
        foreach (var group in _places.GroupBy(line => line.Gone))
        {
            var known = group.Where(line => line.Chances.Length > 0).ToList();
            Console.WriteLine($"place at the flag, asked at {group.Key:P0}: now {group.Average(line => Math.Abs(line.Place - line.End)):F2} places off, net {group.Where(line => line.Net > 0).Select(line => (double)Math.Abs(line.Net - line.End)).DefaultIfEmpty(double.NaN).Average():F2}, mean of the chances {known.Select(line => Math.Abs(line.Chances.Select((chance, place) => chance * (place + 1)).Sum() - line.End)).DefaultIfEmpty(float.NaN).Average():F2}; in the 80% range {Share(known.Count(InRange), Math.Max(1, known.Count))} of {known.Count}");
        }
    }

    private static bool InRange((double Gone, int Place, int Net, float[] Chances, int End, int Cars) line)
    {
        var (below, upTo) = (line.Chances.Take(line.End - 1).Sum(), line.Chances.Take(line.End).Sum());
        return below < 0.9f && upTo > 0.1f;
    }

    private void PrintGaps(RaceState race, Dictionary<(int, int), double> line)
    {
        foreach (var laps in new[] { 5, 10 })
        {
            var (errors, inside, brier, base_, all) = (new List<double>(), 0, 0.0, 0.0, new List<(double Said, bool Was)>());
            foreach (var said in _gaps.Where(said => said.Laps == laps))
            {
                if (HasStopped(race, said.Chaser, said.Lap, said.Lap + laps) || HasStopped(race, said.Target, said.Lap, said.Lap + laps + 1)) continue;
                if (!line.TryGetValue((said.Chaser, said.Lap + laps), out var mine) || !line.TryGetValue((said.Target, said.Lap + laps), out var his)) continue;
                var gap = mine - his;
                var lap = race.Pace[said.Chaser].Typical;
                if (!double.IsNaN(gap - said.Said.Expected + lap)) errors.Add((gap - said.Said.Expected) / lap * 100);
                if (gap >= said.Said.Low && gap <= said.Said.High) inside++;
                all.Add((said.Said.Chance, gap < 0));
            }
            if (errors.Count < 20) continue;
            var usual = all.Average(one => one.Was ? 1.0 : 0);
            brier = all.Average(one => Math.Pow(one.Said - (one.Was ? 1 : 0), 2));
            base_ = usual * (1 - usual);
            var bins = all.GroupBy(one => (int)Math.Min(4, one.Said * 5)).OrderBy(bin => bin.Key).Select(bin => $"{bin.Average(one => one.Said):P0}>{bin.Average(one => one.Was ? 1.0 : 0):P0}({bin.Count()})");
            Console.WriteLine($"gaps after {laps,2} laps: {errors.Count} checked, spread {Math.Sqrt(errors.Average(error => error * error)):F1}% of a lap (middle {Middle(errors.Select(Math.Abs)):F1}), mean {errors.Average():+0.0;-0.0}, in the 80% range {Share(inside, errors.Count)}; who is in front: Brier {brier:F3}, always the average {base_:F3}, said>was {string.Join(" ", bins)}");
        }
        var (met, right) = (0, 0);
        foreach (var said in _gaps.Where(said => said.Laps == 10 && said.Said.Laps > 0))
        {
            var (when, isOver) = (0, false);
            for (var n = 1; n <= said.Said.Latest && when == 0 && !isOver; n++)
            {
                isOver = HasStopped(race, said.Chaser, said.Lap, said.Lap + n) || HasStopped(race, said.Target, said.Lap, said.Lap + n + 1) || !line.ContainsKey((said.Chaser, said.Lap + n)) || !line.ContainsKey((said.Target, said.Lap + n));
                if (!isOver && line[(said.Chaser, said.Lap + n)] - line[(said.Target, said.Lap + n)] < 0.5) when = n;
            }
            // A stop has ended the chase before the last lap that was given: nobody knows.
            if (isOver) continue;
            met++;
            if (when >= said.Said.Earliest && when <= said.Said.Latest) right++;
        }
        if (met > 0) Console.WriteLine($"catching: said {met} times, contact in the given laps {Share(right, met)}");
    }

    private static bool HasStopped(RaceState race, int car, int from, int to)
    {
        foreach (var stop in race.Pits[car].Stops)
            if (stop.Lap > from && stop.Lap <= to) return true;
        return race.Laps[car].All.ToArray().Any(lap => lap.Number > from && lap.Number <= to && (lap.Marks & (LapMarks.In | LapMarks.Out | LapMarks.Incomplete)) != 0);
    }

    private void PrintStops(RaceState race, Film film)
    {
        var (all, one, two, normal, normalOne) = (0, 0, 0, 0, 0);
        var soon = new List<(double Said, bool Was)>();
        for (var car = 0; car < film.CarCount; car++)
        {
            var said = _stops.Where(stop => stop.Car == car).ToList();
            var stops = race.Pits[car].Stops.ToArray().Where(stop => !stop.DriveThrough).ToList();
            foreach (var stop in stops)
            {
                var early = said.Where(line => line.Lap == stop.Lap - 5).ToList();
                if (early.Count == 0) continue;
                var off = Math.Abs(early[0].Lap + early[0].Until - stop.Lap);
                all++;
                one += off <= 1.5 ? 1 : 0;
                two += off <= 2.5 ? 1 : 0;
                if (stop.StandSeconds > 60) continue;
                normal++;
                normalOne += off <= 1.5 ? 1 : 0;
            }
            foreach (var line in said) soon.Add((line.Soon, stops.Any(stop => stop.Lap > line.Lap && stop.Lap <= line.Lap + 3)));
        }
        if (all > 0) Console.WriteLine($"next stop of the others, said five laps before: {all} stops, within one lap {Share(one, all)}, within two {Share(two, all)}; stops without a repair {normal}: within one lap {Share(normalOne, normal)}");
        if (soon.Count > 0) Console.WriteLine($"stops within three laps: Brier {soon.Average(line => Math.Pow(line.Said - (line.Was ? 1 : 0), 2)):F3}, always the average {soon.Average(line => line.Was ? 1.0 : 0) * (1 - soon.Average(line => line.Was ? 1.0 : 0)):F3}, said>was {string.Join(" ", soon.GroupBy(line => (int)Math.Min(4, line.Said * 5)).OrderBy(bin => bin.Key).Select(bin => $"{bin.Average(line => line.Said):P0}>{bin.Average(line => line.Was ? 1.0 : 0):P0}({bin.Count()})"))}");
    }

    private static double Middle(IEnumerable<double> values) => values.Order().ToArray() is { Length: > 0 } sorted ? sorted[sorted.Length / 2] : double.NaN;

    private static double Middle(IEnumerable<float> values) => Middle(values.Select(value => (double)value));

    private static string Share(int part, int all) => $"{100.0 * part / Math.Max(1, all):F0}%";
}

/// <summary>A race in memory, to be played again with other cars in the place of the player. Their fuel is made up from the stops they really made.</summary>
internal sealed class Film
{
    private readonly List<(Frame Facts, CarSample[] Cars, RaceInfo Info)> _frames = [];
    private readonly Dictionary<int, List<int>> _stops = [];
    private DemoScript? _script;

    public static bool Obeys;
    public double Far { get; private set; }
    public int Player { get; private set; } = -1;
    public int CarCount { get; private set; }
    public double RaceSeconds { get; private set; }
    public double Minutes => RaceSeconds / 60;

    public static Film Of(string name)
    {
        var film = new Film();
        DemoScript? script = name switch
        {
            "dry" => DemoScript.Dry, "long" => DemoScript.Dry with { RaceSeconds = 9600 }, "two" => DemoScript.Dry with { RaceSeconds = 6000 }, "together" => DemoScript.Dry with { RaceSeconds = 6000, TyresBesideFuel = true },
            "busy" => DemoScript.Busy, "traffic" => DemoScript.Busy with { RaceSeconds = 5400, PassCost = [0.4f, 0.1f, 0.3f, 0, 0.2f] }, "drying" => DemoScript.Drying, "rain" => DemoScript.RainBegins,
            "lmu" => DemoScript.Dry with { Sim = Sim.LeMansUltimate }, _ => null,
        };
        if (script is not null)
        {
            // As in the real game: four tyres take 20 s, and the crew needs a moment to begin and to end.
            if (script.Sim == Sim.IRacing) script = script with { TyreSeconds = 20, SeriesTag = script.TyresBesideFuel ? "IMSA" : "", Plants = [.. script.Plants, new Plant(PlantKind.LateLaunch, 0, float.MaxValue, Strength: 1.3f)] };
            (film._script, film.Player, film.RaceSeconds, film.CarCount) = (script, script.Player, script.RaceSeconds, script.Field.Sum(group => group.Cars));
            film.Play(new RaceState(NoKnowledge.Instance), script.Player, film.Keep);
            return film;
        }
        var track = "";
        foreach (var file in name.Split('+'))
            foreach (var (frame, info) in new OldRecording(file).Read())
            {
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key == track) film.Keep(frame, info);
            }
        var race = film._frames.Where(frame => frame.Facts.Phase == SessionPhase.Racing && frame.Info.Session(frame.Facts.SessionIndex)?.Kind == SessionKind.Race).ToList();
        film.RaceSeconds = race[^1].Facts.SessionTime - race[0].Facts.SessionTime;
        var length = race[0].Facts.TimeRemaining > 0 ? Math.Round(race[0].Facts.TimeRemaining / 60) * 60 : double.NaN;
        film._frames.RemoveAll(frame => frame.Facts.SessionId != race[0].Facts.SessionId);
        for (var i = 0; i < film._frames.Count; i++)
        {
            var (facts, cars, info) = film._frames[i];
            film._frames[i] = (facts, cars, info with { Sessions = [.. info.Sessions.Select(session => session with { TimeLimit = length })], PlayerCar = info.PlayerCar with { TankLitres = 89 }, Rules = info.Rules with { SeriesTag = "IMSA" } });
        }
        film.FindStops();
        return film;
    }

    public IKnowledge Knowledge { get; } = new Notes();

    /// <summary>What was learned, in memory.</summary>
    private sealed class Notes : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _pages = [];

        public T? Load<T>(KnowledgeKey key, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : KnowledgeDocument => _pages.GetValueOrDefault(key) as T;

        public void Save<T>(KnowledgeKey key, T document, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : KnowledgeDocument => _pages[key] = document;
    }

    private RaceInfo? _simulated;

    private void Keep(Frame frame) => Keep(frame, _simulated!);

    private void Keep(Frame frame, RaceInfo info)
    {
        if (Player < 0 && frame.PlayerIndex >= 0) Player = frame.PlayerIndex;
        CarCount = Math.Max(CarCount, frame.CarCount);
        var facts = new Frame();
        Copy(frame, facts);
        var cars = frame.Cars.AsSpan(0, frame.CarCount).ToArray();
        if (_script is null && _frames.Count > 0) AddSpeeds(cars, _frames[^1].Cars, frame.SessionTime - _frames[^1].Facts.SessionTime, info.Track.LengthMetres);
        _frames.Add((facts, cars, info));
    }

    /// <summary>The recordings do not hold the speed of other cars.</summary>
    private static void AddSpeeds(CarSample[] cars, CarSample[] before, double seconds, float metres)
    {
        for (var car = 0; car < Math.Min(cars.Length, before.Length); car++)
        {
            var way = cars[car].LapFraction - before[car].LapFraction;
            if (cars[car].InWorld && before[car].InWorld && seconds is > 0.2 and < 2) cars[car].Speed = (float)((way - Math.Floor(way)) * metres / seconds) is < 120 and var speed ? speed : float.NaN;
        }
    }

    /// <summary>Everything but the cars.</summary>
    private static void Copy(Frame from, Frame to)
    {
        (to.Sim, to.Known, to.Tick, to.SessionTime, to.Clock, to.SessionId, to.SessionIndex, to.Phase, to.TimeRemaining, to.LapLimit, to.Flags, to.PlayerIndex, to.CarCount, to.Weather) =
            (from.Sim, from.Known, from.Tick, from.SessionTime, from.Clock, from.SessionId, from.SessionIndex, from.Phase, from.TimeRemaining, from.LapLimit, from.Flags, from.PlayerIndex, from.CarCount, from.Weather);
        (to.Player.Driving, to.Player.FuelLitres, to.Player.FuelFraction, to.Player.Speed, to.Player.InPitStall, to.Player.PitServiceActive, to.Player.PitRequest, to.Player.Incidents) =
            (from.Player.Driving, from.Player.FuelLitres, from.Player.FuelFraction, from.Player.Speed, from.Player.InPitStall, from.Player.PitServiceActive, from.Player.PitRequest, from.Player.Incidents);
    }

    /// <summary>An invented race driven before with the same car: then its crew is known, and the pit lane.</summary>
    public void Learn(int me)
    {
        if (_script is null || !Obeys) return;
        var race = new RaceState(Knowledge);
        Play(race, me, _ => { });
        race.Keep();
    }

    private void FindStops()
    {
        for (var car = 0; car < CarCount; car++)
        {
            var (inLane, stood, stops) = (false, 0, new List<int>());
            foreach (var (facts, cars, _) in _frames)
            {
                if (facts.Phase != SessionPhase.Racing || car >= cars.Length || !cars[car].InWorld) continue;
                if (cars[car].OnPitRoad && !inLane) (inLane, stood) = (true, 0);
                if (cars[car].Spot == TrackSpot.PitStall) stood++;
                if (cars[car].OnPitRoad || !inLane) continue;
                inLane = false;
                if (stood > 8) stops.Add(cars[car].LapsCompleted);
            }
            _stops[car] = stops;
        }
    }

    public void Play(RaceState race, int me, Action<Frame> each)
    {
        var frame = new Frame();
        if (_script is not null)
        {
            var simulator = new RaceSimulator(_script with { Player = me });
            var (rest, told) = (0f, RaceInfo.Empty);
            simulator.RunUntil(_script.Formation + _script.RaceSeconds + 200, 0.5, frame, one =>
            {
                if (!ReferenceEquals(told, simulator.Info))
                {
                    // LMU tells how long the crew takes.
                    told = simulator.Info;
                    _simulated = told.Sim == Sim.LeMansUltimate ? told with { PitTimes = new PitTimes { LitresPerSecond = 2.18f, EnergyPerSecond = 2.18f / told.PlayerCar.TankLitres, FourTyres = _script.TyreSeconds, TwoTyres = 4.5f } } : told;
                }
                race.Update(one, _simulated!);
                each(one);
                if (Obeys && race.Strategy.Plan is { } plan && !race.Pits[me].InLane)
                {
                    if (plan.Stops is [var next, ..]) simulator.Order(me, next.Lap, next.Fuel, TyreMark.KindOf(next.Tyres));
                    else simulator.Order(me, -1, 0, TyreKind.Unknown);
                }
                if (one.SessionTime <= _script.Formation + _script.RaceSeconds) Far = simulator.Distance(me);
                if (!simulator.Finished(me)) rest = simulator.Fuel(me);
            });
            Console.WriteLine($"car {me} drove {Far:F3} laps in the time of the race, stops {string.Join(" ", simulator.PitVisits(me).Select(stop => $"L{stop.Lap}:{stop.Fuel:F0}L{(stop.NewTyres ? "+T" : "")} {stop.Stood:F0}s"))}, fuel left at the flag {rest:F1}");
            return;
        }
        // A tank of 89 litres that lasts a lap longer than his longest stint.
        var (stops, longest, from) = (_stops[me], 0, 0);
        foreach (var stop in stops) (longest, from) = (Math.Max(longest, stop - from), stop);
        var use = 88f / Math.Max(29.5f, Math.Min(longest + 1, 33));
        var (level, last, own) = (89f, 0.0, me == Player);
        foreach (var (facts, cars, info) in _frames)
        {
            frame.Clear();
            Copy(facts, frame);
            cars.CopyTo(frame.Cars, 0);
            frame.PlayerIndex = me;
            if (!own)
            {
                var car = me < cars.Length ? cars[me] : CarSample.Unknown;
                if (car.InWorld && facts.Phase >= SessionPhase.Racing)
                {
                    var moved = car.RaceDistance - last;
                    if (moved is > 0 and < 0.5) level = Math.Max(0.5f, level - (use * (float)moved));
                    if (moved > 0) last = car.RaceDistance;
                    if (car.Spot == TrackSpot.PitStall) level = Math.Min(89, level + (2.225f * 0.53f));
                }
                frame.Player.Clear();
                (frame.Player.Driving, frame.Player.FuelLitres, frame.Player.FuelFraction) = (true, level, level / 89);
            }
            race.Update(frame, own ? info : info with { PlayerCar = info.PlayerCar with { Path = info.Driver(me)?.CarPath ?? "" } });
            each(frame);
        }
    }
}
