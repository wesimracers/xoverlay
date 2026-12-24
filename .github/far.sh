set -o pipefail
mkdir -p out
export WSR_REPO=$PWD; mkdir -p /tmp/exp && cd /tmp/exp && cat > Program.cs <<'EOF_PROGRAM'
using System.Diagnostics;
using System.Reflection;
using Wsr.Core.Util;

var what = args.Length > 0 ? args[0] : "all";
var n = args.Length > 1 ? int.Parse(args[1]) : 0;
switch (what)
{
    case "false": FalseAlarms(n == 0 ? 20 : n); break;
    case "wetref": WetReference(); break;
    case "news": News(n == 0 ? 60 : n); break;
    case "speed": Speed(); break;
    case "round": Rounding(); break;
    case "first": First(); break;
    case "tracks": Tracks(n == 0 ? 24 : n); break;
    case "pack": Pack(); break;
    case "line": Line(); break;
    case "wrong": Wrong(); break;
    case "day": Day(n == 0 ? 24 : n); break;
    case "own": Own(); break;
    case "shower": Shower(); break;
    case "train": Train(); break;
    case "laps": LapCosts(n == 0 ? 6 : n); break;
    case "rain": Rain(n == 0 ? 20 : n); break;
    case "why": Why(n == 0 ? 12 : n, args.Length > 2 ? int.Parse(args[2]) : 32); break;
}

static (RaceState, RaceSimulator, Frame) Start(DemoScript s, IKnowledge? k = null) => (new RaceState(k ?? NoKnowledge.Instance), new RaceSimulator(s), new Frame());

// Only the modules the scout needs: the others cost time here and change nothing.
static void Lean(RaceState race)
{
    var modules = (RaceModule[])typeof(RaceState).GetField("_modules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(race)!;
    for (var i = 1; i < modules.Length; i++) if (modules[i] is not (FieldScout or TrafficPrices or TrackModel or PaceCurves)) modules[i] = new Nothing(race);
}

static void Rounding()
{
    for (var k = 0; k < 40; k++)
    {
        var from = k / 40f;
        if ((int)(from * 40) != k) Console.WriteLine($"part {k}: from {from:R} * 40 = {from * 40:R}");
        var to = (k + 1) / 40f;
        if ((int)(to * 40) != k + 1) Console.WriteLine($"to {to:R} -> {(int)(to * 40)} instead of {k + 1}");
    }
    Console.WriteLine("rounding done");
}

// Dry races without anything planted: how often does the scout speak?
static void FalseAlarms(int seeds)
{
    var scripts = new (string, DemoScript)[]
    {
        ("dry 32 cars", DemoScript.Dry), ("busy 64 cars", DemoScript.Busy), ("one class 30 cars", DemoScript.Dry with { Field = [(DemoScript.Gt3, 30)] }), ("22 cars", DemoScript.Dry with { Field = [(DemoScript.Gtp, 6), (DemoScript.Gt3, 16)] }),
        ("uneven drivers", DemoScript.Dry with { Noise = 0.012f }), ("passes cost", DemoScript.Dry with { PassCost = [0.5f, 0.1f, 0.3f, 0.6f] }), ("busy, passes cost, lmu", DemoScript.Busy with { PassCost = [0.5f, 0.1f, 0.3f, 0.6f], Sim = Sim.LeMansUltimate }),
        ("offs everywhere", DemoScript.Dry with { Plants = [.. Enumerable.Range(0, 10).Select(k => new Plant(PlantKind.OffTrack, 60, 9999, -1, (k + 0.3f) / 10, Strength: 0.01f))] }),
        ("one corner bites", DemoScript.Dry with { Plants = [new Plant(PlantKind.OffTrack, 60, 9999, -1, 0.34f, Strength: 0.1f)] }),
    };
    Parallel.ForEach(scripts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, one =>
    {
        var (name, script) = one;
        var (alarms, races, lines) = (0, 0, new List<string>());
        for (var seed = 100; seed < 100 + seeds; seed++)
        {
            var (race, sim, frame) = Start(script with { Seed = seed });
            Lean(race);
            var last = -999.0;
            var step = script.Sim == Sim.IRacing ? 0.5 : 0.2;
            sim.RunUntil(3660, step, frame, f =>
            {
                race.Update(f, sim.Info);
                foreach (var s in race.Field.Slippery)
                {
                    if (sim.Time - last > 60) { alarms++; lines.Add($"   seed {seed} {sim.Time:F0} s {s.From:P1}-{s.To:P1} {s.Slower:P1} {s.Cars} cars"); }
                    last = sim.Time;
                }
            });
            races++;
        }
        lock (scripts) { Console.WriteLine($"{name}: {alarms} alarms in {races} races of an hour"); foreach (var line in lines.Take(6)) Console.WriteLine(line); }
    });
}

// The track has dried, some cars stay on wets.
static void WetReference()
{
    var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 8)], Player = 5, Weather = [new(0, 5, 0.3f), new(500, 2, 0)], Plants = [new(PlantKind.ChangesTyres, 0, 9999, 5, Strength: 1), new(PlantKind.ChangesTyres, 0, 9999, 6, Strength: 1), new(PlantKind.ChangesTyres, 0, 9999, 7, Strength: 1)] };
    var (race, sim, frame) = Start(script);
    sim.RunUntil(1300, 0.25, frame, f => race.Update(f, sim.Info));
    for (var car = 4; car < 12; car++)
    {
        var lap = Enumerable.Range(0, 40).Sum(p => race.Field.DryTime(car, p).Value);
        Console.WriteLine($"car {car} on {sim.Tyre(car)}: dry reference {lap:F1} s, {race.Field.DryTime(car, 7).Trust}; its last lap {Enumerable.Range(0, 40).Sum(p => race.Field.Time(car, p)):F1}; true dry lap of the class {DemoTrack.Default.LapTimeOf(DemoScript.Gt3):F1}");
    }
}

// How often is the same stretch news?
static void News(int starts)
{
    foreach (var (name, script, step) in new[] { ("dry 2 Hz", DemoScript.Dry, 0.5), ("busy 2 Hz", DemoScript.Busy, 0.5), ("dry lmu", DemoScript.Dry with { Sim = Sim.LeMansUltimate }, 0.2), ("22 cars", DemoScript.Dry with { Field = [(DemoScript.Gtp, 6), (DemoScript.Gt3, 16)] }, 0.5) })
        foreach (var strength in new[] { 0.07f, 0.10f, 0.20f })
        {
            var (late, never, wrong) = (0, 0, 0);
            var (delays, news, sinces, open, wide) = (new List<double>(), new List<int>(), new List<int>(), new List<double>(), new List<float>());
            Parallel.For(0, starts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                var random = new Random(k * 7919);
                var at = 600 + (random.NextDouble() * 1800);
                var place = (float)random.NextDouble();
                var (race, sim, frame) = Start(script with { Seed = 1000 + k, Plants = [new(PlantKind.SlowPlace, (float)at, (float)at + 240, -1, place, 0.075f, strength)] });
                Lean(race);
                var (hit, begun, was, since, seen, over) = (double.NaN, 0, false, new HashSet<double>(), 0, 0.0);
                sim.RunUntil(at - 500, 0.5, frame, _ => { });
                sim.RunUntil(at + 330, step, frame, f =>
                {
                    race.Update(f, sim.Info);
                    var isOn = race.Field.Slippery.Length > 0;
                    if (sim.Time < at) { if (isOn) Interlocked.Increment(ref wrong); return; }
                    if (isOn && !was) { begun++; if (double.IsNaN(hit)) hit = sim.Time - at; }
                    foreach (var s in race.Field.Slippery) { since.Add(s.Since); lock (wide) wide.Add((s.To - s.From + 1) % 1); }
                    if (isOn && sim.Time < at + 240) seen++;
                    if (isOn) over = sim.Time - at - 240;
                    was = isOn;
                });
                lock (delays)
                {
                    if (double.IsNaN(hit)) never++; else { delays.Add(hit); if (hit > 45) late++; }
                    news.Add(begun); sinces.Add(since.Count); open.Add(over);
                }
            });
            delays.Sort(); open.Sort();
            Console.WriteLine($"{name} +{strength:P0}: never {never}, later than 45 s {late}, half within {delays[delays.Count / 2]:F0} s, 90% within {delays[delays.Count * 9 / 10]:F0}; begins {news.Average():F2} times (most {news.Max()}), different Since {sinces.Average():F2} (most {sinces.Max()}); width mean {wide.Average():P1} largest {wide.Max():P1}; last seen after the end: half {open[open.Count / 2]:F0} s, 90% {open[open.Count * 9 / 10]:F0} s; readings with an alarm before {wrong}");
        }
}

// Why does a stretch end while it is still slippery?
static void Why(int starts, int cars)
{
    var script = cars == 22 ? DemoScript.Dry with { Field = [(DemoScript.Gtp, 6), (DemoScript.Gt3, 16)] } : DemoScript.Dry;
    object Get(FieldScout field, string name) => typeof(FieldScout).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(field)!;
    for (var k = 0; k < starts; k++)
    {
        var random = new Random(k * 7919);
        var at = 600 + (random.NextDouble() * 1800);
        var place = (float)random.NextDouble();
        var (race, sim, frame) = Start(script with { Seed = 1000 + k, Plants = [new(PlantKind.SlowPlace, (float)at, (float)at + 240, -1, place, 0.075f, 0.10f)] });
        Lean(race);
        var was = "";
        sim.RunUntil(at - 500, 0.5, frame, _ => { });
        Console.WriteLine($"start {k}: at {at:F0}, place {place * 40:F2} to {(place + 0.075) * 40:F2} parts");
        sim.RunUntil(at + 300, 0.5, frame, f =>
        {
            race.Update(f, sim.Info);
            if (sim.Time < at) return;
            var now = string.Join(" ", race.Field.Slippery.ToArray().Select(s => $"{s.From * 40:F0}-{s.To * 40:F0}"));
            if (now == was) return;
            was = now;
            var on = Enumerable.Range(0, f.CarCount).Count(c => f.Cars[c].InWorld && !f.Cars[c].OnPitRoad);
            var hazard = (double[])Get(race.Field, "_hazard");
            Console.WriteLine($"   +{sim.Time - at:F0} s: [{now}] enough {Get(race.Field, "_enoughCars")} on track {on}, middle {Get(race.Field, "_middle"):P1}, lately {Get(race.Field, "_lately"):P1}, " +
                string.Join(" ", Enumerable.Range((int)(place * 40), 4).Select(p => $"{p % 40}:{race.Field.Slow(p % 40):P1}{(sim.Time - hazard[p % 40] < 10 ? "H" : "")}")));
        });
    }
}

// What the lap book says a lap has lost to traffic against the truth, lap by lap.
static void LapCosts(int seeds)
{
    float[] price = [.. Enumerable.Range(0, 20).Select(p => p switch { 2 => 0.5f, 7 => 0.3f, 12 => 0.6f, 16 => 0.4f, 19 => 0.5f, _ => 0.05f })];
    foreach (var (name, script, step) in new[] { ("dry", DemoScript.Dry, 0.1), ("busy", DemoScript.Busy, 0.1), ("dry 2 Hz", DemoScript.Dry, 0.5), ("dry lmu", DemoScript.Dry with { Sim = Sim.LeMansUltimate }, 0.1) })
    {
        var all = new List<(float Told, float True, int Number, bool Faster, float Time)>();
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var (race, sim, frame) = Start(script with { PassCost = price, Seed = 500 + seed });
            sim.RunUntil(2460, step, frame, f => race.Update(f, sim.Info));
            for (var car = 0; car < sim.CarCount; car++)
            {
                var mine = sim.Passes.Where(p => p.Faster == car || p.Slower == car).ToList();
                var laps = race.Laps[car].All.ToArray();
                foreach (var lap in laps)
                {
                    if (!lap.IsClean) continue;
                    // A pass is paid for after it, 0.3 s in every second: what is paid behind the line belongs to the next lap.
                    var (truth, free) = (0f, 0.0);
                    foreach (var p in mine)
                    {
                        var (from, cost) = (Math.Max(p.At, free), p.Faster == car ? p.CostFaster : p.CostSlower);
                        free = from + (cost / 0.3);
                        truth += 0.3f * (float)Math.Max(0, Math.Min(free, lap.EndedAt) - Math.Max(from, lap.EndedAt - lap.Time));
                    }
                    lock (all) all.Add((lap.TrafficCost, truth, lap.Number, sim.ClassOf(car).Id == 1, lap.Time));
                }
            }
        });
        foreach (var (what, some) in new[] { ("all laps", all.Where(l => l.Number > 1)), ("laps with traffic", all.Where(l => l.True > 0)), ("laps without", all.Where(l => l.True == 0 && l.Number > 1)), ("laps 10 and later", all.Where(l => l.Number >= 10)) })
        {
            var list = some.ToList(); if (list.Count == 0) continue;
            var errors = list.Select(l => l.Told - l.True).ToList();
            Console.WriteLine($"{name}, {what}: {list.Count}, true mean {list.Average(l => l.True):F3}, told {list.Average(l => l.Told):F3}, error: mean {errors.Average():+0.000;-0.000}, typical {Math.Sqrt(errors.Average(e => e * e)):F3}, worst {errors.Max(Math.Abs):F2}; spread of the truth {Math.Sqrt(list.Average(l => l.True * l.True) - Math.Pow(list.Average(l => l.True), 2)):F3}");
        }
    }
}

// Rain over the whole track and the way back to dry: how often does the scout call a stretch slippery?
static void Rain(int seeds)
{
    foreach (var (name, script) in new[] { ("rain begins", DemoScript.RainBegins), ("rain begins fast", DemoScript.RainBegins with { Weather = [new(0, 1, 0), new(900, 3, 0.2f), new(1000, 4, 0.4f), new(1200, 5, 0.5f)] }), ("drying", DemoScript.Drying), ("shower", DemoScript.Dry with { Weather = [new(0, 1, 0), new(1200, 3, 0.2f), new(1400, 4, 0.3f), new(1700, 3, 0), new(2000, 2, 0), new(2400, 1, 0)] }), ("rain begins, 64 cars", DemoScript.Busy with { Weather = DemoScript.RainBegins.Weather }) })
    {
        var (alarms, lines) = (0, new List<string>());
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var (race, sim, frame) = Start(script with { Seed = 300 + seed });
            Lean(race);
            var last = -999.0;
            sim.RunUntil(3660, 0.5, frame, f =>
            {
                race.Update(f, sim.Info);
                foreach (var s in race.Field.Slippery)
                {
                    if (sim.Time - last > 60) lock (lines) { alarms++; lines.Add($"   seed {300 + seed} {sim.Time:F0} s {s.From:P1}-{s.To:P1} {s.Slower:P1} {s.Cars} cars, wetness {f.Weather.Wetness}"); }
                    last = sim.Time;
                }
            });
        });
        Console.WriteLine($"{name}: {alarms} alarms in {seeds} races of an hour"); foreach (var line in lines.Take(8)) Console.WriteLine(line);
    }
}

static void Train()
{
    var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 14), (DemoScript.Gt3, 10)], Seed = 5, Noise = 0, Plants = [.. Enumerable.Range(0, 14).Select(car => new Plant(PlantKind.SlowPlace, 420, 490, car, 0.4f, 0.075f, 0.25f))] };
    var (race, sim, frame) = Start(script);
    var last = new double[40]; Array.Fill(last, double.NaN);
    sim.RunUntil(510, 0.5, frame, f =>
    {
        race.Update(f, sim.Info);
        foreach (ref readonly var pass in race.Field.Finished)
            if (pass.Part == 17 && sim.Time > 400) Console.WriteLine($"{pass.Until:F2} car {pass.Car} part 17 {(pass.Until - pass.From) / pass.Usual - 1:P1}");
        foreach (var s in race.Field.Slippery) Console.WriteLine($"{sim.Time:F1}: {s}");
    });
}

// Small fields, one shower: which race shows it best?
static void Shower()
{
    for (var seed = 1; seed <= 12; seed++)
        foreach (var place in new[] { 0.15f, 0.6f })
        {
            var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 6), (DemoScript.Gt3, 16)], Player = 10, Seed = seed, Plants = [new(PlantKind.SlowPlace, 750, 990, -1, place, 0.075f, 0.1f)] };
            var (race, sim, frame) = Start(script);
            var (begun, was, since, first) = (0, false, new HashSet<double>(), 0.0);
            sim.RunUntil(990, 0.5, frame, f =>
            {
                race.Update(f, sim.Info);
                var now = !race.Field.Slippery.IsEmpty;
                if (now && !was) { begun++; if (first == 0) first = sim.Time; }
                was = now;
                foreach (var s in race.Field.Slippery) since.Add(s.Since);
            });
            Console.WriteLine($"seed {seed} place {place}: first {first}, begun {begun}, since {since.Count}");
        }
}

// LMU and rFactor 2 as our readers show them: the own car in every frame, the others five times per second.
static void Own()
{
    foreach (var (name, script) in new[] { ("the player is the only prototype", DemoScript.Dry with { Field = [(DemoScript.Gtp, 1), (DemoScript.Gt3, 24)], Player = 0 }), ("the player is the only GT3", DemoScript.Dry with { Field = [(DemoScript.Gtp, 24), (DemoScript.Gt3, 1)], Player = 24 }) })
        foreach (var fresh in new[] { false, true })
        {
            var one = script with { PassCost = [0.3f], Sim = Sim.LeMansUltimate, Seed = 31 };
            var (race, sim, frame) = Start(one);
            var (real, truth) = (new RaceSimulator(one with { Sim = Sim.IRacing }), new Frame());
            var told = 0f; var before = 0f;
            while (sim.Time < 2400)
            {
                sim.Step(1 / 30.0, frame); real.Step(1 / 30.0, truth);
                if (fresh) frame.PlayerCar = frame.PlayerCar with { LapFraction = truth.PlayerCar.LapFraction, SeenAt = truth.PlayerCar.SeenAt, LapsCompleted = truth.PlayerCar.LapsCompleted, Lap = truth.PlayerCar.Lap };
                race.Update(frame, sim.Info);
                if (race.Passed(race.Me, 0, out _)) told += before;
                before = race.Prices.OnThisLap(race.Me);
            }
            told += before;
            var mine = sim.Passes.Sum(p => p.Faster == script.Player ? p.CostFaster : p.Slower == script.Player ? p.CostSlower : 0);
            Console.WriteLine($"{name}, own car {(fresh ? "in every frame" : "five times per second")}: passes seen {race.Prices.Known} of {sim.Passes.Count}, cost told {told:F1} s, true {mine:F1} s");
        }
}

// A whole day with 128 cars.
static void Day(int hours)
{
    var script = DemoScript.Busy with { Field = [(DemoScript.Gtp, 40), (DemoScript.Lmp2, 36), (DemoScript.Gt3, 52)], RaceSeconds = hours * 3600, PassCost = [0.4f, 0.1f, 0.2f, 0.05f], Plants = [new(PlantKind.OffTrack, 60, 1e9f, -1, 0.34f, Strength: 0.004f), new(PlantKind.OffTrack, 60, 1e9f, -1, 0.72f, Strength: 0.001f)] };
    var (race, sim, frame) = Start(script);
    Lean(race);
    var failures = (int[])typeof(RaceState).GetField("_failures", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(race)!;
    var (alarms, was, next, watch, frames, spent) = (0, false, 3600.0, new Stopwatch(), 0, 0L);
    sim.RunUntil((hours * 3600) + 60, 0.5, frame, f =>
    {
        watch.Restart(); race.Update(f, sim.Info); spent += watch.ElapsedTicks; frames++;
        if (failures.Any(x => x > 0)) throw new InvalidOperationException($"a module failed at {sim.Time}");
        var isOn = !race.Field.Slippery.IsEmpty;
        if (isOn && !was) alarms++;
        if (isOn != was) Console.WriteLine($"   {sim.Time:F0} {(isOn ? "begins" : "ends")} {string.Join(" ", race.Field.Slippery.ToArray().Select(s => $"{s.From:F3}-{s.To:F3} {s.Slower:P1} {s.Cars} cars"))}");
        was = isOn;
        if (sim.Time < next) return;
        var price = Enumerable.Range(0, 4).Select(q => race.Prices.Price(3, 1, (q + 0.5f) / 4).Value.ToString("F2"));
        if ((int)(next / 3600) % 4 == 1 || next > (hours - 1) * 3600) Console.WriteLine($"{next / 3600:F0} h: memory {GC.GetTotalMemory(true) / 1024} KB, {spent * 1e6 / Stopwatch.Frequency / frames:F1} us per reading, passes {race.Prices.Known} of {sim.Passes.Count}, GT3 passed by GTP {string.Join(" ", price)}, traps {string.Join(" ", race.Field.Traps.ToArray().Select(t => $"{t.Fraction:F3}:{t.Moments}/{t.Cars}"))}, alarms {alarms}, cars on track {f.Cars.Count(c => c.InWorld && !c.OnPitRoad)}");
        (spent, frames) = (0, 0);
        next += 3600;
    });
    var began = Stopwatch.GetTimestamp(); race.Keep(); Console.WriteLine($"stored in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:F1} ms");
}

// iRacing shows wets on a car that is on dry tyres: from the start, from some moment on, or only for a second now and then.
static void Wrong()
{
    foreach (var (name, plants, flicker) in new (string, Plant[], bool)[] { ("from the start", [new(PlantKind.ShowsWrongTyre, 0, 9999, 5)], false), ("from 600 s on", [new(PlantKind.ShowsWrongTyre, 600, 9999, 5)], false), ("flickers", [], true) })
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 8)], Player = 6, Plants = plants, FuelAtStart = 0.6f };
        var (race, sim, frame) = Start(script);
        var compared = new int[2]; var all = new int[2];
        sim.RunUntil(3000, 0.25, frame, f =>
        {
            if (flicker && f.SessionTime % 97 < 1) f.Cars[5].Tyre = 'W';
            race.Update(f, sim.Info);
            foreach (ref readonly var pass in race.Field.Finished) for (var i = 0; i < 2; i++) if (pass.Car == 5 + (i * 3) && sim.Time > 700) { all[i]++; if (pass.Usual > 0) compared[i]++; }
        });
        var lap = Enumerable.Range(0, 40).Sum(p => race.Field.DryTime(5, p).Value);
        Console.WriteLine($"{name}: tyre book says {race.Tyres.Kind(5)}, dry reference {lap:F1} s {race.Field.DryTime(5, 7).Trust}; compared with its own passes {compared[0]} of {all[0]} parts, a car without the fault {compared[1]} of {all[1]}");
    }
}

static void Line()
{
    var slower = DemoScript.Gt3 with { Name = "SLOW", CarPath = "demoslow", Id = 4, TopSpeed = 58, Grip = 11, Power = 210 };
    foreach (var (name, cost) in new (string, float[])[] { ("only at the line", [.. Enumerable.Range(0, 20).Select(p => p == 19 ? 0.6f : 0f)]), ("only at place 10", [.. Enumerable.Range(0, 20).Select(p => p == 10 ? 0.6f : 0f)]), ("nowhere", [0f]), ("everywhere 0.3", [0.3f]) })
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 12), (slower, 12)], Player = 15, Seed = 3, PassCost = cost };
        var (race, sim, frame) = Start(script);
        sim.RunUntil(1200, 0.2, frame, f => race.Update(f, sim.Info));
        foreach (var (from, to) in new[] { (0, 12), (12, 24) })
        {
            var (real, told, laps, passes) = (0f, 0f, 0, 0);
            var rows = new List<string>();
            for (var car = from; car < to; car++)
                foreach (var lap in race.Laps[car].All)
                {
                    if (lap.EndedAt < 400) continue;
                    var met = sim.Passes.Where(p => (p.Faster == car || p.Slower == car) && p.At > lap.EndedAt - lap.Time && p.At <= lap.EndedAt).ToList();
                    var truth = met.Sum(p => p.Faster == car ? p.CostFaster : p.CostSlower);
                    real += truth; told += lap.TrafficCost; laps++; passes += met.Count;
                    if (lap.TrafficCost - truth > 0.7f) rows.Add($"      car {car} lap {lap.Number} {lap.Time:F1} s marks {lap.Marks}: told {lap.TrafficCost:F2}, true {truth:F2}, passes {string.Join(" ", met.Select(p => $"{p.Place * 40:F1}"))}");
                }
            Console.WriteLine($"{name}, {(from == 0 ? "prototypes" : "slow class")}: {laps} laps, {passes} passes, true {real:F1} s, told {told:F1} s");
            foreach (var row in rows.Take(6)) Console.WriteLine(row);
        }
    }
}

static void Pack()
{
    var slower = DemoScript.Gt3 with { Name = "SLOW", CarPath = "demoslow", Id = 4, TopSpeed = 58, Grip = 11, Power = 210 };
    foreach (var (name, field, cost, until) in new (string, (DemoClass, int)[], float, int)[] { ("12+12 slow", [(DemoScript.Gtp, 12), (slower, 12)], 0.6f, 1000), ("12+12 slow", [(DemoScript.Gtp, 12), (slower, 12)], 0.3f, 1000), ("12+12 slow", [(DemoScript.Gtp, 12), (slower, 12)], 0.4f, 1000), ("12+12 slow", [(DemoScript.Gtp, 12), (slower, 12)], 0.3f, 2400), ("dry", DemoScript.Dry.Field.ToArray(), 0.3f, 2400), ("busy", DemoScript.Busy.Field.ToArray(), 0.3f, 2400) })
    {
        var script = DemoScript.Dry with { Field = field, Player = 15, Seed = 3, PassCost = [cost] };
        var (race, sim, frame) = Start(script);
        Lean(race);
        sim.RunUntil(until, 0.5, frame, f => race.Update(f, sim.Info));
        var tables = (System.Collections.IDictionary)typeof(TrafficPrices).GetField("_tables", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(race.Prices)!;
        foreach (System.Collections.DictionaryEntry entry in tables)
        {
            var (mine, other, wet) = ((int, int, bool))entry.Key;
            if (mine < other || wet) continue;
            var row = (PriceRow)entry.Value!.GetType().GetMethod("ToRow")!.Invoke(entry.Value, null)!;
            var n = row.Passes.Sum(); if (n == 0) { Console.WriteLine($"{name} cost {cost} until {until}: class {mine} meets {other}: nothing measured"); continue; }
            Console.WriteLine($"{name} cost {cost} until {until}: class {mine} meets {other}: measured {n} of {sim.Passes.Count(p => sim.ClassOf(p.Slower).Id == mine && sim.ClassOf(p.Faster).Id == other)}, mean {row.Passes.Zip(row.Seconds, (p, s) => p * s).Sum() / n:F3}, places known {row.Passes.Count(p => p >= 10)}");
        }
    }
}

// Short and long tracks: 40 parts everywhere.
static void Tracks(int starts)
{
    static DemoTrack Of(string name, float length, int bends) => new(name, length, [.. Enumerable.Range(0, bends).Select(b => new Bend((b + 0.4f) / bends, 60 + (b * 37 % 70), (b % 2 == 0 ? 1 : -1) * (35 + (b * 53 % 160))))]);
    foreach (var (track, cars) in new[] { (Of("short", 2200, 6), 30), (Of("short", 2200, 6), 44), (Of("long", 13600, 18), 60), (Of("very long", 24000, 40), 60) })
        foreach (var (sim, step) in new[] { (Sim.IRacing, 0.1), (Sim.LeMansUltimate, 0.2), (Sim.IRacing, 0.5) })
        {
            var script = DemoScript.Dry with { Track = track, Field = [(DemoScript.Gtp, cars / 3), (DemoScript.Gt3, cars - (cars / 3))], Sim = sim, PassCost = [0.3f, 0.1f] };
            var lap = track.LapTimeOf(DemoScript.Gt3);
            var (never, late, news, alarms) = (0, 0, new List<int>(), 0);
            var delays = new List<double>();
            Parallel.For(0, starts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                var random = new Random(k * 7919);
                var at = 60 + (lap * (5 + (random.NextDouble() * 4)));
                var place = (float)random.NextDouble();
                var (race, sm, frame) = Start(script with { Seed = 1000 + k, RaceSeconds = 20000, Plants = [new(PlantKind.SlowPlace, (float)at, (float)at + 240, -1, place, 0.075f, 0.1f)] });
                Lean(race);
                var (hit, since) = (double.NaN, new HashSet<double>());
                sm.RunUntil(at + 300, step, frame, f =>
                {
                    race.Update(f, sm.Info);
                    if (race.Field.Slippery.Length == 0) return;
                    if (sm.Time < at) { Interlocked.Increment(ref alarms); return; }
                    if (double.IsNaN(hit)) hit = sm.Time - at;
                    foreach (var s in race.Field.Slippery) since.Add(s.Since);
                });
                lock (delays) { if (double.IsNaN(hit)) never++; else { delays.Add(hit); if (hit > 45) late++; } news.Add(since.Count); }
            });
            delays.Sort();
            Console.WriteLine($"{track.Name} {track.Length:F0} m, GT3 lap {lap:F0} s, {cars} cars, {sim} every {step} s: never {never}, later than 45 s {late}, half within {(delays.Count > 0 ? delays[delays.Count / 2] : double.NaN):F0} s, news {news.Average():F2} (most {news.Max()}), readings with a false alarm {alarms}");
        }
}

static void First()
{
    var slower = DemoScript.Gt3 with { Name = "SLOW", CarPath = "demoslow", Id = 4, TopSpeed = 58, Grip = 11, Power = 210 };
    foreach (var seed in new[] { 3, 4, 5, 6 })
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 12), (slower, 12)], Player = 15, Seed = seed, PassCost = [.. Enumerable.Range(0, 20).Select(place => place switch { 2 => 0.5f, 7 => 0.3f, 12 => 0.6f, 16 => 0.4f, _ => 0f })] };
        var (race, sim, frame) = Start(script);
        sim.RunUntil(390, 0.5, frame, f => race.Update(f, sim.Info));
        Console.WriteLine($"seed {seed}: seen {race.Prices.Known} of {sim.Passes.Count}");
        for (var car = 12; car < 24; car++)
        {
            var met = sim.Passes.Where(p => p.Slower == car && p.At > sim.LineCrossings(car)[^1]).ToList();
            Console.WriteLine($"   car {car} lap since {sim.LineCrossings(car)[^1]:F0}, told {race.Prices.OnThisLap(car) / 0.2f:F2} passes, true until 385 {met.Count(p => p.At < 385)}, until 390 {met.Count}: {string.Join(" ", met.Select(p => $"{p.At:F0}@{p.Place * 40:F1}"))}, pits {f(car)}");
        }
        string f(int c) => $"{frame.Cars[c].OnPitRoad} stops {sim.Stops(c)}";
    }
}

static void Speed()
{
    foreach (var s in new[] { DemoScript.Busy, DemoScript.Busy with { Field = [(DemoScript.Gtp, 40), (DemoScript.Lmp2, 36), (DemoScript.Gt3, 52)] } })
        foreach (var hz in new[] { 60.0, 5.0 })
        {
            var (race, sim, frame) = Start(s with { PassCost = [0.2f], Sim = hz == 5 ? Sim.LeMansUltimate : Sim.IRacing });
            Lean(race);
            sim.RunUntil(900, 0.1, frame, f => race.Update(f, sim.Info));
            var frames = Enumerable.Range(0, 3000).Select(_ => { var copy = new Frame(); sim.Step(1 / 60.0, copy); return copy; }).ToArray();
            var update = typeof(RaceState).GetProperty("Frame")!.GetSetMethod(true)!;
            var (field, prices, worst, worstAt) = (0L, 0L, 0L, 0);
            for (var i = 0; i < frames.Length; i++)
            {
                race.Update(frames[i], sim.Info);
            }
            // Once more over the same frames with a watch around the two modules only.
            var watched = new Watched(race.Field); var watchedPrices = new Watched(race.Prices);
            var modules = (RaceModule[])typeof(RaceState).GetField("_modules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(race)!;
            for (var i = 0; i < modules.Length; i++) if (modules[i] is FieldScout) modules[i] = watched; else if (modules[i] is TrafficPrices) modules[i] = watchedPrices;
            var more = Enumerable.Range(0, 3000).Select(_ => { var copy = new Frame(); sim.Step(1 / 60.0, copy); return copy; }).ToArray();
            foreach (var f in more) race.Update(f, sim.Info);
            Console.WriteLine($"{sim.CarCount} cars, {(hz == 5 ? "measured 5 times per second" : "every frame")}: scout {watched.Mean:F2} us per frame (99% under {watched.High:F1}, longest {watched.Longest:F1}), prices {watchedPrices.Mean:F2} us (99% under {watchedPrices.High:F1}, longest {watchedPrices.Longest:F1})");
        }
}

sealed class Nothing(RaceState race) : RaceModule(race) { public override void Reset() { } public override void Update() { } }

sealed class Watched(RaceModule inner) : RaceModule(null!)
{
    private readonly List<double> _times = new(4000);
    public double Mean => _times.Average();
    public double High => _times.Order().ElementAt(_times.Count * 99 / 100);
    public double Longest => _times.Max();
    public override void Reset() => inner.Reset();
    public override void Update() { var from = Stopwatch.GetTimestamp(); inner.Update(); _times.Add(Stopwatch.GetElapsedTime(from).TotalMicroseconds); }
}
EOF_PROGRAM
cat > exp.csproj <<'EOF_PROJECT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>latest</LangVersion><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><AllowUnsafeBlocks>true</AllowUnsafeBlocks><InvariantGlobalization>true</InvariantGlobalization><AssemblyName>Wsr.Core.Tests</AssemblyName><NoWarn>$(NoWarn);CS8321;CS0219</NoWarn></PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$(WSR_REPO)/src/Wsr.Core/Wsr.Core.csproj" />
    <Using Include="Wsr.Core.Demo" /><Using Include="Wsr.Core.Knowledge" /><Using Include="Wsr.Core.Model" /><Using Include="Wsr.Core.Race" />
  </ItemGroup>
</Project>
EOF_PROJECT
dotnet build -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u
cd bin/Release/net10.0
echo "--- news 60"; time dotnet Wsr.Core.Tests.dll news 60
echo "--- false 24"; time dotnet Wsr.Core.Tests.dll false 24
echo "--- rain 20"; time dotnet Wsr.Core.Tests.dll rain 20
echo "--- own"; time dotnet Wsr.Core.Tests.dll own
echo "--- speed"; time dotnet Wsr.Core.Tests.dll speed
echo "--- laps 6"; time dotnet Wsr.Core.Tests.dll laps 6
