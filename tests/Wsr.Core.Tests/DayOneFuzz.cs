using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class DayOneFuzz(ITestOutputHelper output)
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, FuelAtStart = 0.3f };

    [Fact]
    public void Evenings()
    {
        var wanted = Environment.GetEnvironmentVariable("EVENINGS") ?? "1-3";
        var seeds = wanted.Split('-') is [var from, var to] ? Enumerable.Range(int.Parse(from), int.Parse(to) - int.Parse(from) + 1).ToArray() : [.. wanted.Split(',').Select(int.Parse)];
        var (bad, good, notes, details) = (new List<string>(), 0, new Dictionary<string, int>(), new List<string>());
        Parallel.ForEach(seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var told = new List<string>();
            try
            {
                Evening(seed, told);
                Interlocked.Increment(ref good);
            }
            catch (Exception error)
            {
                lock (bad) bad.Add($"{seed}: {error.Message} [{string.Join("; ", told.TakeLast(12))}]");
            }
            lock (notes)
                foreach (var line in told)
                {
                    if (line.StartsWith("note", StringComparison.Ordinal)) notes[Bare(line)] = notes.GetValueOrDefault(Bare(line)) + 1;
                    if (line.StartsWith("\n  STATUS", StringComparison.Ordinal)) notes[line[..line.IndexOf(':')].Trim()] = notes.GetValueOrDefault(line[..line.IndexOf(':')].Trim()) + 1;
                    if (line.StartsWith("\n  SECONDS", StringComparison.Ordinal) || line.StartsWith("\n  FINISHED", StringComparison.Ordinal)) details.Add(line);
                }
        });
        output.WriteLine($"{good} good, {bad.Count} bad");
        foreach (var line in Wide.Say()) output.WriteLine(line);
        foreach (var (line, count) in notes.OrderByDescending(pair => pair.Value)) output.WriteLine($"  {count} x {line}");
        foreach (var line in details.Where(line => !line.Contains("laps  \n")).Take(12)) output.WriteLine(line);
        foreach (var line in bad.Take(40)) output.WriteLine(line);
        Assert.Empty(bad);

        static string Bare(string line) => string.Concat(line.Select(letter => char.IsDigit(letter) ? '#' : letter)).Replace("##", "#").Replace("##", "#");
    }

    private static void Evening(int seed, List<string> told)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");
        var random = new Random(seed);
        var sim = (seed % 3) switch { 0 => Sim.IRacing, 1 => Sim.LeMansUltimate, _ => Sim.RFactor2 };
        var script = Small with
        {
            Sim = sim, Seed = seed, RaceSeconds = 900, FuelAtStart = 0.12f + (0.1f * random.NextSingle()), Noise = 0.004f,
            Plants = random.Next(2) == 0 ? [] : [new Plant(PlantKind.Penalty, 200, 201, random.Next(12))],
        };
        var game = new RunningGame(script, sim == Sim.IRacing ? "iracing-71-0" : "");
        double Steady() => game.Clock + game.Wall;
        // Some cars lose the connection for a while, and he hands the car over.
        var gone = Enumerable.Range(0, random.Next(4)).Select(_ => (Car: random.Next(12), From: random.Next(40, 750), For: random.Next(3, 120))).ToList();
        var (rest, back) = (random.Next(2) == 0 ? 9999 : random.Next(200, 800), random.Next(60, 300));
        game.Twist = frame =>
        {
            foreach (var (car, from, span) in gone)
                if (frame.SessionTime > from && frame.SessionTime < from + span) frame.Cars[car] = CarSample.Unknown with { LapsCompleted = frame.Cars[car].LapsCompleted, PitStops = frame.Cars[car].PitStops };
            if (frame.SessionTime > rest && frame.SessionTime < rest + back) frame.Player.Driving = false;
            // The real one does not say who has finished.
            for (var car = 0; sim == Sim.IRacing && car < frame.CarCount; car++) if (frame.Cars[car].InWorld) frame.Cars[car].Outcome = CarOutcome.Running;
        };
        using var whole = new AppRun(folder + "-whole", new GameWindow(game, 1), Steady, time: new WallClock(Steady));
        AppRun Open() => new(folder, game, time: new WallClock(game));
        var (app, visit) = (Open(), 0L);
        var step = new[] { 0.1, 0.25, 0.4 }[random.Next(3)];
        for (var events = 0; events < 7; events++)
        {
            game.Run(Math.Min(1150, game.Race.Time + random.Next(events == 0 ? 8 : 15, 200)), step, whole, app);
            var what = random.Next(8);
            told.Add($"{game.Race.Time:F0} event {what}");
            switch (what)
            {
                case 0 or 1 or 2:
                    if (what == 0) app.Dispose();
                    else app.Crash();
                    if (random.Next(2) == 0) game.Reboot();
                    game.Run(game.Race.Time + random.Next(1, 90), step, whole);
                    app = Open();
                    game.Run(game.Race.Time + 5, step, whole, app);
                    told.Add("note after a restart: " + app.Comeback!.Note);
                    break;
                case 3:     // leaves the server and comes back
                    game.Run(game.Race.Time + random.Next(1, 90), step, whole);
                    if (sim != Sim.IRacing) app.Look(new GameWindow(game, 50_000 + ++visit));
                    game.Run(game.Race.Time + 5, step, whole, app);
                    told.Add("note after another visit: " + app.Comeback!.Note);
                    break;
                case 4:     // looks into another session
                    var before = new GameWindow(game, sim == Sim.IRacing ? 40_000 : 50_000 + ++visit);
                    var other = new RunningGame(Small with { Sim = sim, Seed = seed + 500 }, sim == Sim.IRacing ? "iracing-99-0" : "");
                    other.Facts = other.Facts with { Track = other.Facts.Track with { Key = "elsewhere" } };
                    app.Look(new GameWindow(other, 60_000 + ++visit));
                    for (var until = game.Race.Time + random.Next(20, 100); game.Race.Time < until;)
                    {
                        other.Step(step);
                        game.Step(step);
                        whole.Step();
                        app.Step();
                    }
                    app.Look(before);
                    game.Run(game.Race.Time + 5, step, whole, app);
                    told.Add("note after another session: " + app.Comeback!.Note);
                    break;
                case 5 when sim == Sim.IRacing:
                    app.Look(new Bare());
                    game.Run(game.Race.Time + random.Next(5, 60), step, whole, app);
                    app.Look(new GameWindow(game, 40_000));
                    game.Run(game.Race.Time + 5, step, whole, app);
                    told.Add("note after a replay file: " + app.Comeback!.Note);
                    break;
                case 6:
                    app.Memory.Record(false);
                    game.Run(game.Race.Time + random.Next(5, 60), step, whole, app);
                    app.Memory.Record(true);
                    break;
                default: app.Race.Events.Add(RaceEventKind.DriverMark, app.Race.Me); break;
            }
            Compare("");
            game.Run(game.Race.Time + 25, step, whole, app);
            Compare("late ");
        }
        game.Run(1300, step, whole, app);
        Compare("end ");
        told.Add("note at the end: " + app.Comeback!.Note);
        app.Dispose();
        Directory.Delete(folder + "-whole", recursive: true);
        Directory.Delete(folder, recursive: true);

        void Compare(string when)
        {
            if (Environment.GetEnvironmentVariable("CAR") is { } wantedCar) told.Add($"\n  CAR {when}at {whole.Race.Frame.SessionTime:F1}\n    whole {Say(whole.Race, int.Parse(wantedCar))}\n    again {Say(app.Race, int.Parse(wantedCar))}");
            if (Math.Abs(whole.Race.Finish.SecondsToGo - app.Race.Finish.SecondsToGo) > 60) told.Add($"\n  SECONDS {seed} {when}at {whole.Race.Frame.SessionTime:F0}: whole {Go(whole.Race)}\n      again {Go(app.Race)}");
            if (whole.Race.Finish.Finished != app.Race.Finish.Finished) told.Add($"\n  FINISHED {seed} {sim} {when}at {whole.Race.Frame.SessionTime:F1}: whole {Say(whole.Race, 1)}\n      again {Say(app.Race, 1)}\n   leader {game.Race.LineCrossings(0)[^1]:F1} {game.Race.LineCrossings(1)[^1]:F1}");
            for (var car = 0; car < 12 && when.Length > 0; car++) if (whole.Race.Status[car] != app.Race.Status[car]) told.Add($"\n  STATUS {whole.Race.Status[car]} is {app.Race.Status[car]}: {seed} {sim} {when}at {whole.Race.Frame.SessionTime:F1} car {car} {app.Race.Frame.Cars[car].Outcome} {whole.Race.Frame.Cars[car].Outcome} {Say(app.Race, car)}");
            if (!app.Race.Session.Settling) Wide.Compare(whole.Race, app.Race, when, $"{seed} {sim} at {whole.Race.Frame.SessionTime:F0}");
            try
            {
                DayOneComebackTests.AssertNothingInvented(whole.Race, app.Race);
            }
            catch (Exception) when (app.Race.Session.Settling)
            {
                // Who has begun empty knows nothing in the first seconds.
            }
            catch (Exception error) when (System.Text.RegularExpressions.Regex.Match(error.Message, @"car (\d+)") is { Success: true } found)
            {
                var car = int.Parse(found.Groups[1].Value);
                throw new InvalidOperationException($"{sim} step {step} {error.Message}\n   truth {string.Join(" ", game.Race.PitVisits(car).Select(visit => $"(lap {visit.Lap} in {visit.In:F1} out {visit.Out:F1} stood {visit.Stood:F1})"))}\n   whole {Say(whole.Race, car)}\n   again {Say(app.Race, car)}\n   gone {string.Join(" ", gone.Where(one => one.Car == car))} player away {rest}+{back}, penalty {string.Join(" ", script.Plants)}", error);
            }
        }

        static string Go(RaceState race) => $"to go {race.Finish.LapsToGo:F1} laps {race.Finish.SecondsToGo:F0} s, forecast {race.Pace[1].Forecast:F1} early {race.Pace[1].Early:F1} clean {race.Pace[1].CleanLaps} fuel {race.Fuel.Level:F1} of {race.Fuel.Capacity:F0} per lap {race.Fuel.PerLap:F2} energy {race.Energy.Level:F1} per lap {race.Energy.PerLap:F2} loss {race.Strategy.PitLoss.Value:F1} class {race.Pace.ClassGuess(race.Info.Driver(1)!.ClassId):F1} learned {race.Pace.Learned(race.Info.Driver(1)!.ClassId):F1} shows {string.Join(" ", Enumerable.Range(0, 4).Select(car => $"{race.Frame.Cars[car].LastLap:F1}/{race.Frame.Cars[car].BestLap:F1}/{race.Pace[car].Early:F1}/{race.Pace[car].Now:F1}"))} {Say(race, 1)}";

        static string Say(RaceState race, int car) => $"count {race.Pits[car].Count} complete {race.Pits[car].Complete} stint {race.Pits[car].StintFrom} tyres {race.Pits[car].TyresFrom} best {race.Laps[car].Best:F1} won {race.Session.WonAt:F1} finished {race.Laps[car].Finished} laps {string.Join(" ", race.Laps[car].All.ToArray().TakeLast(3).Select(lap => $"{lap.Number}@{lap.EndedAt:F1}{((lap.Marks & LapMarks.Incomplete) != 0 ? "?" : "")}"))} "
            + string.Join(" ", race.Pits[car].Stops.ToArray().Select(stop => $"(lap {stop.Lap} in {stop.EnteredAt:F1} lane {stop.LaneSeconds:F1} stood {stop.StandSeconds:F1} {stop.TyreBefore}{stop.TyreAfter} {(stop.NewTyres ? "new" : "old")})"));
    }

    private sealed class Bare : IGameReader
    {
        public Sim Sim => Sim.IRacing;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public string? Problem => null;
        public RaceInfo Info => RaceInfo.Empty;

        public ReadResult Read(Frame frame)
        {
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.Player.InReplay) = (Sim.IRacing, 1, true);
            return ReadResult.Fresh;
        }

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>Every number that somebody can see: the same, unknown or wrong.</summary>
internal static class Wide
{
    private static readonly Dictionary<string, (int Same, int Unknown, int Wrong, double Worst, string Example)> Found = [];

    public static void Compare(RaceState whole, RaceState again, string when, string where)
    {
        var (one, two) = (Numbers(whole).ToList(), Numbers(again).ToDictionary(number => number.Name + number.Car));
        lock (Found)
        {
            foreach (var (what, car, value, tolerance) in one)
            {
                var name = when + what;
                var known = Found.GetValueOrDefault(name);
                if (!two.TryGetValue(what + car, out var other) || double.IsNaN(other.Value)) known.Unknown++;
                else if (double.IsNaN(value) ? true : Math.Abs(value - other.Value) <= tolerance) known.Same++;
                else
                {
                    known.Wrong++;
                    if (Math.Abs(value - other.Value) > known.Worst || known.Example is null) (known.Worst, known.Example) = (Math.Abs(value - other.Value), $"{where} car {car}: {value:F2} is {other.Value:F2}");
                }
                Found[name] = known;
            }
        }
    }

    public static IEnumerable<string> Say() => Found.Where(pair => pair.Value.Wrong > 0).OrderByDescending(pair => pair.Value.Wrong / (double)(pair.Value.Same + pair.Value.Wrong + 1)).Select(pair => $"{pair.Key,-22} same {pair.Value.Same,7} unknown {pair.Value.Unknown,6} wrong {pair.Value.Wrong,6}  worst {pair.Value.Worst:F2}: {pair.Value.Example}");

    private static double Or(int number) => number < 0 ? double.NaN : number;

    private static IEnumerable<(string Name, int Car, double Value, double Tolerance)> Numbers(RaceState race)
    {
        foreach (var table in race.Standings.Classes.ToArray())
            foreach (var row in table.Rows.ToArray())
            {
                yield return ("place", row.Car, row.ClassPosition, 0);
                yield return ("gained", row.Car, row.PlacesGained ?? double.NaN, 0);
                yield return ("laps down", row.Car, row.LapsDown, 0);
                yield return ("gap", row.Car, row.GapToLeader, 0.3);
                yield return ("interval", row.Car, row.Interval, 0.3);
            }
        foreach (var row in race.Relative.Ahead.ToArray()) yield return (Math.Abs(row.Interval) < 6 ? "relative near" : "relative far", row.Car, row.Interval, Math.Abs(row.Interval) < 6 ? 0.2 : 1);
        foreach (var row in race.Relative.Behind.ToArray()) yield return (Math.Abs(row.Interval) < 6 ? "relative near" : "relative far", row.Car, row.Interval, Math.Abs(row.Interval) < 6 ? 0.2 : 1);
        for (var car = 0; car < race.Frame.CarCount; car++)
        {
            yield return ("last", car, race.Laps[car].Last, 0.02);
            yield return ("best", car, race.Laps[car].Best, 0.02);
            yield return ("average", car, race.Laps[car].AverageOf(5), 0.5);
            yield return ("status", car, (int)race.Status[car], 0);
            yield return ("tyre laps", car, Or(race.Tyres.LapsOf(car)), 0);
            yield return ("last stop", car, Or(race.Pits[car].LastStopLap), 0);
            yield return ("pace", car, race.Pace[car].Now, 0.6);
            yield return ("penalties", car, Or(race.Status.OpenPenalties(car)), 0);
            for (var sector = 0; sector < race.Sectors.Count; sector++) yield return ("sector", (car * 100) + sector, race.Sectors.Last(car, sector), 0.05);
        }
        foreach (var plan in new[] { race.Fuel, race.Energy })
        {
            yield return ($"{plan.Kind} used", 0, plan.Used, 0.3);
            yield return ($"{plan.Kind} per lap", 0, plan.PerLap, 0.15);
            yield return ($"{plan.Kind} last", 0, plan.LastLap, 0.1);
            yield return ($"{plan.Kind} left", 0, plan.LapsLeft, 1);
            yield return ($"{plan.Kind} to add", 0, plan.ToAdd, 3);
        }
        yield return ("points", 0, Or(race.Incidents.Points), 0);
        yield return ("chance", 0, race.Incidents.PenaltyChance, 0.2);
        yield return ("laps total", 0, Or(race.Finish.LapsTotal), 0);
        yield return ("laps safe", 0, Or(race.Finish.LapsTotalSafe), 0);
        yield return ("to go", 0, race.Finish.LapsToGo, 0.2);
        yield return ("seconds to go", 0, race.Finish.SecondsToGo, 15);
        yield return ("finished", 0, race.Finish.Finished ? 1 : 0, 0);
        yield return ("last lap", 0, race.Finish.LastLap ? 1 : 0, 0);
        yield return ("green", 0, race.Session.GreenAt, 0.5);
        yield return ("gone", 0, race.Session.TimeGone, 0.5);
        yield return ("delta", 0, race.Delta.Against(DeltaAgainst.SessionBest), 0.1);
        yield return ("time lost", 0, race.Traffic.TimeLost, 1);
        yield return ("tyre laps own", 0, Or(race.Tyres.Laps), 0);
        yield return ("clean laps", 0, race.Pace[race.Me].CleanLaps, 3);
    }
}
