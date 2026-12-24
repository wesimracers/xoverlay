using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays recorded races through the scout and the price list and compares them with what really happened: slippery stretches
/// that nobody planted, how soon a planted one is found and whether it is news only once, how many later off-tracks happen at
/// the traps, whether two races give the same prices, and whether laps look alike once the traffic is taken off.
/// </summary>
internal static class ScoutReport
{
    /// <summary>Seconds a race runs before a slow patch is laid, and how long it stays.</summary>
    private const double Warm = 800, Patience = 240;
    private const int Starts = 100;

    /// <summary>
    /// Recordings, the files of one race joined with a plus; or "dry", "busy", "rain" for a simulated race in which passes cost
    /// 0.5 s at four places and cars leave the track at two.
    /// </summary>
    public static int Run(string[] races)
    {
        var done = new List<(RaceState Race, Tape Tape)>();
        foreach (var race in races) done.Add(Report(race switch
        {
            "dry" => Tape.Of(Planted(DemoScript.Dry)),
            "busy" => Tape.Of(Planted(DemoScript.Busy)),
            "rain" => Tape.Of(Planted(DemoScript.RainBegins)),
            _ => Tape.Read(race.Split('+')),
        }));
        for (var i = 0; i < done.Count; i++)
            for (var j = i + 1; j < done.Count; j++)
                if (done[i].Tape.Info.Track.Key == done[j].Tape.Info.Track.Key) Compare(done[i].Race, done[j].Race, done[i].Tape);
        return 0;

        static DemoScript Planted(DemoScript script) => script with
        {
            PassCost = [.. Enumerable.Range(0, TrafficPrices.Places).Select(place => place is 2 or 7 or 12 or 16 ? 0.5f : 0.05f)],
            Plants = [new(PlantKind.OffTrack, 0, 9999, -1, 0.34f, Strength: 0.05f), new(PlantKind.OffTrack, 0, 9999, -1, 0.88f, Strength: 0.05f)],
        };
    }

    private static (RaceState, Tape) Report(Tape tape)
    {
        Console.WriteLine($"== {tape.Info.Track.Name}, {(tape.Times[^1] - tape.Times[0]) / 60:F0} minutes, {tape.Times.Count} readings, normally {tape.OnTrack} cars on track");
        var race = new RaceState(NoKnowledge.Instance);
        var laps = new LapWatch(tape.Info);
        Alarms(tape, race, laps);
        foreach (var longer in new[] { 0.08f, 0.10f, 0.15f }) Planted(tape, longer);
        Traps(tape);
        Prices(race, tape);
        laps.Print();
        return (race, tape);
    }

    /// <summary>The whole race as it was.</summary>
    private static void Alarms(Tape tape, RaceState race, LapWatch laps)
    {
        var begun = new List<(double At, SlipperyStretch Stretch, bool Wet)>();
        tape.Play(race, tape.Times[0], tape.Times[^1], frame =>
        {
            foreach (var stretch in race.Field.Slippery)
                if (!begun.Any(known => frame.SessionTime - known.At < 120 && Apart(known.Stretch.From, stretch.From) < 0.1f))
                    begun.Add((frame.SessionTime, stretch, frame.Weather.Wetness >= 3));
            laps.Watch(race);
        });
        var hours = (tape.Times[^1] - tape.Times[0]) / 3600;
        Console.WriteLine($"slippery, nothing planted: {begun.Count} times, {begun.Count / hours:F1} an hour, {begun.Count(alarm => !alarm.Wet)} of them on a dry track");
        foreach (var (at, stretch, wet) in begun)
            Console.WriteLine($"   {at,6:F0} s  {stretch.From:P1} to {stretch.To:P1}  {stretch.Slower:P0} slower, {stretch.Cars} cars{(wet ? ", wet" : "")}");
    }

    /// <summary>A patch of 7.5% of the lap becomes slower at a random moment and place.</summary>
    private static void Planted(Tape tape, float longer)
    {
        const int fewest = 20;
        if (tape.Times.Count(time => tape.CountAt(time) >= fewest) < tape.Times.Count / 20)
        {
            Console.WriteLine($"slippery, {longer:P0} planted: not tried, there are hardly ever {fewest} cars on track");
            return;
        }
        var random = new Random(2);
        var (found, before, again) = (new List<double>(), 0, 0);
        for (var n = 0; n < Starts;)
        {
            var at = tape.Times[0] + Warm + (random.NextDouble() * (tape.Times[^1] - tape.Times[0] - Warm - Patience));
            var patch = new SlowPatch(at, random.Next(FieldScout.Parts) / (float)FieldScout.Parts, 0.075f, longer);
            if (tape.CountAt(patch.At) < fewest) continue;
            n++;
            var race = new RaceState(NoKnowledge.Instance);
            var (seen, arrived, news) = (double.NaN, double.NaN, new HashSet<double>());
            tape.Play(race, patch.At - Warm + 100, patch.At + Patience, frame =>
            {
                if (frame.SessionTime < patch.At) return;
                foreach (var stretch in race.Field.Slippery)
                {
                    if (Apart(stretch.From, patch.From) >= 0.06f && Apart(stretch.To, patch.From + patch.Length) >= 0.06f) continue;
                    if (double.IsNaN(seen)) seen = frame.SessionTime - patch.At;
                    news.Add(stretch.Since);
                }
                if (double.IsNaN(arrived) && frame.PlayerCar.InWorld && (frame.PlayerCar.LapFraction - patch.From + 1) % 1 < 0.025f) arrived = frame.SessionTime - patch.At;
            }, patch);
            if (double.IsNaN(seen)) continue;
            found.Add(seen);
            if (news.Count > 1) again++;
            if (!(arrived < seen)) before++;
        }
        found.Sort();
        var half = found.Count > 0 ? found[found.Count / 2] : double.NaN;
        Console.WriteLine($"slippery, {longer:P0} planted: found {found.Count} of {Starts}, {found.Count(seconds => seconds <= 45)} within 45 s, half of them within {half:F0} s, " +
            $"{before} before the driver came there, {again} told twice");
    }

    /// <summary>What was a trap at half time against what happened afterwards, for every class. A car counts once per place.</summary>
    private static void Traps(Tape tape)
    {
        var half = (tape.Times[0] + tape.Times[^1]) / 2;
        Console.WriteLine("traps known at half time, and the first off-tracks of every car there in the second half:");
        foreach (var (type, name) in ClassesOf(tape.Info))
        {
            var race = new RaceState(NoKnowledge.Instance);
            var known = new Dictionary<bool, TrapPlace[]>();
            var later = new HashSet<(bool Wet, int Car, int Place)>();
            var one = tape.Info.Drivers.First(driver => driver?.ClassId == type)!.CarIndex;
            tape.Play(race, tape.Times[0], tape.Times[^1], frame =>
            {
                var wet = frame.Weather.Wetness >= 3;
                if (frame.SessionTime < half)
                {
                    known[wet] = race.Field.Traps.ToArray();
                    return;
                }
                for (var car = 0; car < frame.CarCount; car++)
                    if (frame.Cars[car] is { InWorld: true, Spot: TrackSpot.OffTrack, OnPitRoad: false } sample && tape.Info.Driver(car)?.ClassId == type)
                        later.Add((wet, car, (int)(sample.LapFraction * 50)));
            }, player: one);
            foreach (var (wet, traps) in known)
            {
                var all = later.Count(moment => moment.Wet == wet);
                var hit = later.Count(moment => moment.Wet == wet && traps.Any(trap => Apart(trap.Fraction, (moment.Place + 0.5f) / 50) <= 0.02f));
                var places = string.Join(", ", traps.Select(trap => $"{trap.Fraction:P1} ({trap.Moments} by {trap.Cars} cars)"));
                Console.WriteLine($"   {name,-6}{(wet ? "wet" : "dry")}  {hit} of {all} on {traps.Length * 4}% of the lap   {places}");
            }
        }
    }

    private static void Prices(RaceState race, Tape tape)
    {
        Console.WriteLine($"prices from {race.Prices.Known} passes:");
        foreach (var (mine, mineName, other, otherName) in Pairs(tape.Info))
        {
            var prices = PricesOf(race, mine, other).Where(price => !float.IsNaN(price)).Order().ToList();
            if (prices.Count < 5) continue;
            Console.WriteLine($"   {mineName,-5} meets {otherName,-5} {prices.Count,2} places known, mean {prices.Average():F2} s, cheapest five {prices.Take(5).Average():F2} s, " +
                $"dearest five {prices.TakeLast(5).Average():F2} s, cheapest at {race.Prices.Cheapest(mine, other):P0}");
        }
    }

    /// <summary>Two races on the same track should give the same list.</summary>
    private static void Compare(RaceState one, RaceState two, Tape tape)
    {
        Console.WriteLine("the same prices in two races on this track:");
        foreach (var (mine, mineName, other, otherName) in Pairs(tape.Info))
        {
            var both = PricesOf(one, mine, other).Zip(PricesOf(two, mine, other)).Where(pair => !float.IsNaN(pair.First) && !float.IsNaN(pair.Second)).ToList();
            if (both.Count < 6) continue;
            var (a, b) = (both.Average(pair => pair.First), both.Average(pair => pair.Second));
            var (varies, alsoVaries) = (both.Sum(pair => (pair.First - a) * (pair.First - a)), both.Sum(pair => (pair.Second - b) * (pair.Second - b)));
            var correlation = both.Sum(pair => (pair.First - a) * (pair.Second - b)) / MathF.Sqrt(varies * alsoVaries);
            var there = two.Prices.Price(mine, other, one.Prices.Cheapest(mine, other)).Value;
            var here = one.Prices.Price(mine, other, two.Prices.Cheapest(mine, other)).Value;
            Console.WriteLine($"   {mineName,-5} meets {otherName,-5} {both.Count,2} places, mean {a:F2} and {b:F2} s, correlation {correlation:F2}; " +
                $"the cheapest place of each costs in the other race {there:F2} and {here:F2} s");
        }
    }

    private static List<float> PricesOf(RaceState race, int mine, int other) =>
        [.. Enumerable.Range(0, TrafficPrices.Places).Select(place => race.Prices.Price(mine, other, (place + 0.5f) / TrafficPrices.Places).Value)];

    private static IEnumerable<(int Id, string Name)> ClassesOf(RaceInfo info) =>
        info.Drivers.Where(driver => driver is { IsPaceCar: false }).Select(driver => (driver!.ClassId, driver.ClassName)).DistinctBy(type => type.ClassId);

    private static IEnumerable<(int Mine, string MineName, int Other, string OtherName)> Pairs(RaceInfo info) =>
        from mine in ClassesOf(info) from other in ClassesOf(info) where mine.Id != other.Id select (mine.Id, mine.Name, other.Id, other.Name);

    private static float Apart(float one, float other) => MathF.Abs(one - other - MathF.Round(one - other));

    /// <summary>Laps against the car's own laps around them, sorted by how many cars of other classes it met.</summary>
    private sealed class LapWatch(RaceInfo info)
    {
        private readonly Dictionary<int, List<(float Time, float Cost, int Met, bool Clean)>> _laps = [];
        private readonly (double At, double[] Others, bool Clean)[] _running = new (double, double[], bool)[Frame.MaxCars];

        public void Watch(RaceState race)
        {
            var frame = race.Frame;
            for (var car = 0; car < frame.CarCount; car++)
            {
                ref readonly var sample = ref frame.Cars[car];
                if (!sample.InWorld || sample.OnPitRoad || sample.Spot != TrackSpot.OnTrack) _running[car].Clean = false;
                if (!race.Passed(car, 0, out var at)) continue;
                // Whole laps to every other car: one more or less at the next line means that one of them went by.
                var here = sample.RaceDistance;
                var others = Enumerable.Range(0, frame.CarCount).Select(other => Math.Floor(frame.Cars[other].RaceDistance - here)).ToArray();
                if (_running[car] is { Others: { } before } lap)
                {
                    var met = 0;
                    for (var other = 0; other < Math.Min(before.Length, others.Length); other++)
                    {
                        if (info.Driver(other) is not { IsPaceCar: false } driver || driver.ClassId == info.Driver(car)?.ClassId || frame.Cars[other].OnPitRoad) continue;
                        if (Math.Abs(others[other] - before[other]) is 1) met++;
                    }
                    if (!_laps.TryGetValue(car, out var list)) _laps[car] = list = [];
                    list.Add(((float)(at - lap.At), _cost[car], met, lap.Clean));
                }
                _running[car] = (at, others, true);
            }
            for (var car = 0; car < frame.CarCount; car++) _cost[car] = race.Prices.OnThisLap(car);
        }

        /// <summary>What the price list said one frame before: when the lap ends it has begun to count the next one.</summary>
        private readonly float[] _cost = new float[Frame.MaxCars];

        public void Print()
        {
            Console.WriteLine("laps against the car's own usual lap: as they were, and with the traffic taken off");
            foreach (var (type, name) in ClassesOf(info))
            {
                var laps = new List<(int Met, float Raw, float Free)>();
                foreach (var (car, list) in _laps.Where(entry => info.Driver(entry.Key)?.ClassId == type))
                    for (var i = 0; i < list.Count; i++)
                    {
                        if (!list[i].Clean) continue;
                        var around = list.GetRange(Math.Max(0, i - 6), Math.Min(list.Count, i + 7) - Math.Max(0, i - 6)).Where(lap => lap.Clean).ToList();
                        if (around.Count < 6) continue;
                        var (raw, free) = (list[i].Time - Middle(around.Select(lap => lap.Time)), list[i].Time - list[i].Cost - Middle(around.Select(lap => lap.Time - lap.Cost)));
                        if (Math.Abs(raw) < 4) laps.Add((list[i].Met, raw, free));
                    }
                if (laps.Count < 30) continue;
                string Mean(Func<int, bool> which) =>
                    laps.Where(lap => which(lap.Met)).ToList() is { Count: > 5 } some ? $"{some.Average(lap => lap.Raw):F2} -> {some.Average(lap => lap.Free):F2}" : "too few";
                Console.WriteLine($"   {name,-5} {laps.Count,4} laps   met nobody {Mean(met => met == 0)}   one or two {Mean(met => met is 1 or 2)}   more {Mean(met => met > 2)}   " +
                    $"spread {Spread(laps.Select(lap => lap.Raw)):F2} -> {Spread(laps.Select(lap => lap.Free)):F2} s");
            }
        }

        private static float Middle(IEnumerable<float> values) => values.Order().ToList() is var sorted ? sorted[sorted.Count / 2] : float.NaN;

        private static float Spread(IEnumerable<float> values)
        {
            var all = values.ToList();
            var middle = Middle(all);
            return 1.4826f * Middle(all.Select(value => MathF.Abs(value - middle)));
        }
    }
}
