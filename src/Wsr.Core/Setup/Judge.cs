using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Setup;

/// <summary>A run and which side of a comparison it stands on.</summary>
/// <param name="Other">Driven with the second setup, false = with the first.</param>
/// <param name="Rest">What else was different from the first setup, as text. Only runs with the same rest stand against each other.</param>
internal readonly record struct RunSide(TestRun Run, bool Other, string Rest = "");

/// <summary>What is normal for a measure, in percent of the lap, degrees, seconds or metres. "Spread" = how far off the expectation may be.</summary>
/// <param name="Noise">From lap to lap.</param>
/// <param name="RunNoise">From run to run with nothing changed.</param>
/// <param name="Learning">What a driver may gain or lose per lap during an evening.</param>
/// <param name="WarmUp">How much worse the first lap of an evening is; four laps later a third of it is left.</param>
/// <param name="Small">Differences below it make no difference.</param>
internal sealed record Scale(double Noise, double RunNoise, double Learning, double WarmUp, double WarmUpSpread, double PerLitre, double PerLitreSpread, double PerTyreLap, double PerDegree, double PerDegreeSpread, double Small)
{
    public static Scale Of(Measure about) => about switch
    {
        // Measured in recorded races and simulators, except temperature, tyre age and warm-up: careful guesses that the laps correct.
        Measure.LapTime => new(0.35, 0.12, 0.05, 0.3, 0.5, 0.03, 0.015, 0.03, 0.02, 0.03, 0.1),
        Measure.Balance => new(0.15, 0.05, 0.01, 0, 0.15, 0, 0.004, 0.015, 0, 0.015, 0.1),
        Measure.SlideSeconds => new(0.4, 0.15, 0.01, 0, 0.3, 0, 0.005, 0.02, 0, 0.01, 0.1),
        _ => new(2.5, 1, 0.05, 1, 2, 0, 0.02, 0.05, 0, 0.03, 0.5),
    };

    /// <summary>For a piece of the lap.</summary>
    public Scale Part(double share, double noise) => new(noise, noise * 0.3, Learning * share, WarmUp * share, WarmUpSpread * share, PerLitre * share, PerLitreSpread * share, PerTyreLap * share, PerDegree * share, PerDegreeSpread * share, Small * share);
}

/// <summary>
/// Compares two setups over many runs and evenings and says how sure that is. Setups are compared within an evening only
/// and the evenings are added up, so that a good day or a cold track never counts as a good setup. Fuel, tyre age,
/// temperature and the driver's own learning are taken out, each with what is known about it.
/// </summary>
internal static class Judge
{
    public const double FuelApart = 10, DegreesApart = 5;
    private const double HoursBetweenEvenings = 4;

    private readonly record struct Row(int Side, int Block, LapRecord Lap, double Value);

    /// <param name="expected">How large the difference can be, in the unit of the scale: standard deviation.</param>
    /// <param name="noise">The driver's own spread from lap to lap, NaN when unknown. Percent of the lap for lap times.</param>
    /// <param name="season">Of the game as it is now, see <see cref="SeasonOf"/>.</param>
    public static Evidence Compare(IReadOnlyList<RunSide> sides, Measure about, double expected, double noise = double.NaN, FeelingPhase phase = FeelingPhase.Everywhere, int season = 0)
    {
        var usual = MiddleOf(sides.SelectMany(side => Counted(side.Run)).Select(lap => (double)lap.Time));
        var rows = InOneWeather(RowsOf(sides, about, phase, usual), sides);
        var (first, second) = (rows.Count(row => !sides[row.Side].Other), rows.Count(row => sides[row.Side].Other));
        var behindOthers = sides.Sum(side => side.Run.Laps.Count(lap => lap.CountsForPace && (lap.Marks & LapMarks.Traffic) != 0));
        if (first < 2 || second < 2) return Evidence.Nothing(about) with { Laps = first + second, Doubt = behindOthers > first + second ? Doubt.Traffic : Doubt.TooFewLaps };

        var blocks = rows.GroupBy(row => (sides[row.Side].Run.Session, sides[row.Side].Rest, row.Lap.Tyre)).Where(HasBoth).Select(block => (Block: block.ToList(), Doubt: WhyUnfair(block, sides))).ToList();
        if (blocks.Count == 0)
        {
            var otherTyres = rows.GroupBy(row => (sides[row.Side].Run.Session, sides[row.Side].Rest)).Any(HasBoth);
            return Evidence.Nothing(about) with { Laps = first + second, Verdict = otherTyres ? Verdict.NotComparable : Verdict.TooEarly, Doubt = otherTyres ? Doubt.OtherTyres : Doubt.TooFewSwitches };
        }
        var unfair = blocks.Any(block => block.Doubt == Doubt.None) ? Doubt.None : blocks[0].Doubt;
        rows = [.. blocks.Where(block => unfair != Doubt.None || block.Doubt == Doubt.None).SelectMany((block, i) => block.Block.Select(row => row with { Block = i }))];

        var scale = Scale.Of(about);
        season = Math.Max(season, rows.Max(row => SeasonOf(sides[row.Side].Run.GameBuild)));
        var (model, learned) = Build(rows, sides, scale, expected, season);
        var found = model.Solve(double.IsNaN(noise) ? scale.Noise : noise, double.IsNaN(noise) ? 0.6 : 0.3, scale.RunNoise, mistakesHappen: about is Measure.LapTime or Measure.Balance);
        var (swaps, evenings) = (rows.GroupBy(row => row.Block).Sum(block => Swaps(block, sides)), Evenings(rows.Select(row => sides[row.Side].Run.Session)));
        var verdict = unfair != Doubt.None ? Verdict.NotComparable : VerdictOf(found, swaps, evenings, scale.Small);
        var missing = verdict is Verdict.ProvenBetter or Verdict.ProvenWorse ? 0 : LapsMissing(found, model.Sharpness(found.Noise, scale.RunNoise), expected, scale.RunNoise, swaps, evenings);
        var correction = learned.Zip(model.Effects(found.Noise, scale.RunNoise)).Sum(pair => pair.First * pair.Second);
        var doubt = unfair != Doubt.None ? unfair : DoubtOf(verdict, found, swaps, evenings, correction, behindOthers > rows.Count, rows.Count(row => SeasonOf(sides[row.Side].Run.GameBuild) < season) * 2 > rows.Count, scale);
        var unit = about == Measure.LapTime ? usual / 100 : 1;
        return new Evidence(about, about == Measure.LapTime ? Corners(rows, sides, scale, usual, season) : [], (float)(found.Mean * unit), (float)(found.Low * unit), (float)(found.High * unit), (float)found.ChancePositive,
            verdict, rows.Count, swaps, evenings, missing, doubt);

        bool HasBoth(IEnumerable<Row> block) => block.Any(row => sides[row.Side].Other) && block.Any(row => !sides[row.Side].Other);
    }

    /// <summary>The words that the numbers allow.</summary>
    public static Verdict VerdictOf(in Estimate found, int swaps, int evenings, double small)
    {
        var better = found.Mean > 0;
        if (found.Odds >= Estimate.Proof && (swaps >= 3 || evenings >= 2)) return better ? Verdict.ProvenBetter : Verdict.ProvenWorse;
        if (found.Low > -small && found.High < small) return Verdict.NoRealDifference;
        var chance = better ? found.ChancePositive : 1 - found.ChancePositive;
        if (chance > 0.9 && (swaps >= 2 || evenings >= 2)) return better ? Verdict.LikelyBetter : Verdict.LikelyWorse;
        return chance <= 0.7 ? Verdict.TooEarly : better ? Verdict.LeaningBetter : Verdict.LeaningWorse;
    }

    private static Doubt DoubtOf(Verdict verdict, in Estimate found, int swaps, int evenings, double correction, bool behindOthers, bool isOld, Scale scale)
    {
        if (verdict is Verdict.ProvenBetter or Verdict.ProvenWorse or Verdict.NoRealDifference) return Doubt.None;
        if (swaps < 2 && evenings < 2) return Doubt.TooFewSwitches;
        if (Math.Abs(correction) > Math.Max(scale.Small, Math.Abs(found.Mean))) return Doubt.StillLearning;
        if (behindOthers) return Doubt.Traffic;
        if (isOld) return Doubt.OlderGame;
        if (found.Noise > scale.Noise * 1.7) return Doubt.LapsVaryTooMuch;
        return found.Odds >= Estimate.Proof ? Doubt.TooFewSwitches : Doubt.TooFewLaps;
    }

    /// <summary>Laps that can be compared, without the first ones on fresh tyres and those behind somebody.</summary>
    public static List<LapRecord> Counted(TestRun run)
    {
        var laps = run.Laps.Where(lap => lap.CountsForPace && (lap.Marks & LapMarks.Traffic) == 0 && lap.TyreLaps is < 0 or > 1).ToList();
        var middle = MiddleOf(laps.Select(lap => (double)lap.Time));
        return [.. laps.Where(lap => lap.Time < middle * 1.03)];
    }

    /// <summary>The middle one, NaN when there are none.</summary>
    public static double MiddleOf(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? double.NaN : (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
    }

    /// <summary>Mean of a measure over the laps that count, in its own unit. NaN when it was never measured.</summary>
    public static double MeanOf(IEnumerable<TestRun> runs, Measure about, FeelingPhase phase, int corner = 0) => MeanOf(runs.SelectMany(run => run.Passes.Where(pass => !pass.Traffic && (corner == 0 || pass.Corner == corner)).GroupBy(pass => pass.Lap)), lap => about switch
    {
        Measure.Balance => MeanOf(lap, pass => BalanceIn(pass, phase)),
        Measure.SlideSeconds => lap.Sum(pass => Known(pass.SlideSeconds)),
        _ => double.NaN,
    });

    // ---- how many laps ----

    /// <summary>Laps until a proof, for a difference of the size that is likely now. A swap of setups is worth three laps. -1 = more than 300: nobody should drive them.</summary>
    /// <param name="known">1 / variance of what the laps so far say.</param>
    public static int LapsMissing(in Estimate found, double known, double expected, double runNoise, int swaps, int evenings)
    {
        var deviation = (found.High - found.Low) / (2 * Estimate.NineInTen);
        var size = Math.Sqrt((found.Mean * found.Mean) + (deviation * deviation));
        // What one more lap tells when setups are swapped every three laps: runs differ too, and a quarter goes into telling learning from setup.
        var perLap = 1 / (5 * ((found.Noise * found.Noise) + (3 * runNoise * runNoise)));
        for (var laps = evenings >= 2 ? 1 : Math.Max(1, 3 * (3 - swaps)); laps <= 300; laps++)
            if (size >= Provable(known + (laps * perLap), expected, sure: 0)) return laps;
        return -1;
    }

    /// <summary>The smallest true difference that leads to a proof.</summary>
    /// <param name="information">1 / variance of the difference as the laps alone tell it.</param>
    /// <param name="sure">0 = in half of all cases, 0.84 = in four of five.</param>
    public static double Provable(double information, double expected, double sure)
    {
        var pull = 1 / (1 + (1 / (information * expected * expected)));
        var deviation = Math.Sqrt(pull / information);
        return (Math.Sqrt(2 * Math.Log(Estimate.Proof * expected / deviation) / pull) + sure) / Math.Sqrt(information);
    }

    /// <summary>What runs in this order would tell, before a lap is driven: 1 / variance of the difference in percent of the lap.</summary>
    /// <param name="order">True = with the second setup, false = with the first, null = with another one that is not asked about.</param>
    public static double Foresee(IReadOnlyList<bool?> order, int lapsEach, double noise)
    {
        var sides = new List<RunSide>();
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] is not { } other) continue;
            var laps = Enumerable.Range(3, lapsEach).Select(lap => new LapRecord((i * (lapsEach + 2)) + lap, 100, LapMarks.None, 0, TyreMark.Unknown, 1, (short)lap, (short)lap, float.NaN, float.NaN, float.NaN, float.NaN, 0));
            sides.Add(new RunSide(new TestRun("", default, "", [], [.. laps], [], []), other));
        }
        var scale = Scale.Of(Measure.LapTime);
        return Build(RowsOf(sides, Measure.LapTime, FeelingPhase.Everywhere, 100), sides, scale, scale.Noise, season: 0).Model.Sharpness(noise, scale.RunNoise);
    }

    // ---- which laps, and what they say ----

    private static List<Row> RowsOf(IReadOnlyList<RunSide> sides, Measure about, FeelingPhase phase, double usual)
    {
        // Balance is compared with what is usual in the corner, so that a corner that could not be measured on one lap does not shift the lap.
        var balances = about != Measure.Balance ? [] : sides.SelectMany(side => side.Run.Passes).GroupBy(pass => pass.Corner)
            .ToDictionary(corner => corner.Key, corner => corner.Select(pass => BalanceIn(pass, phase)).Where(double.IsFinite).DefaultIfEmpty().Average());
        var rows = new List<Row>();
        for (var i = 0; i < sides.Count; i++)
        {
            var run = sides[i].Run;
            var passes = run.Passes.Where(pass => !pass.Traffic).ToLookup(pass => pass.Lap);
            var points = about != Measure.BrakePointSpread ? [] : run.Passes.GroupBy(pass => pass.Corner).ToDictionary(corner => corner.Key, corner => MiddleOf(corner.Select(pass => (double)pass.BrakePoint).Where(double.IsFinite)));
            foreach (var lap in Counted(run))
            {
                var value = about switch
                {
                    Measure.LapTime => (((lap.Time - Known(lap.TrafficCost)) / usual) - 1) * 100,
                    Measure.SlideSeconds => passes[lap.Number].Any() ? passes[lap.Number].Sum(pass => Known(pass.SlideSeconds)) : double.NaN,
                    Measure.Balance => MeanOf(passes[lap.Number], pass => BalanceIn(pass, phase) - balances[pass.Corner]),
                    _ => MeanOf(passes[lap.Number], pass => Math.Abs(pass.BrakePoint - points[pass.Corner])),
                };
                if (double.IsFinite(value)) rows.Add(new Row(i, 0, lap, value));
            }
        }
        return rows;
    }

    private static double BalanceIn(CornerPass pass, FeelingPhase phase) => phase switch
    {
        FeelingPhase.Braking or FeelingPhase.Entry => pass.BalanceEntry,
        FeelingPhase.Middle => pass.BalanceMiddle,
        FeelingPhase.Exit => pass.BalanceExit,
        _ => (pass.BalanceEntry + pass.BalanceMiddle + pass.BalanceExit) / 3,
    };

    /// <summary>Only laps on a track as wet as in most of them: a setup for the rain is another question.</summary>
    private static List<Row> InOneWeather(List<Row> rows, IReadOnlyList<RunSide> sides) =>
        rows.GroupBy(row => row.Lap.Wetness switch { < 3 => 0, < 5 => 1, _ => 2 }).OrderByDescending(group => Math.Min(group.Count(row => sides[row.Side].Other), group.Count(row => !sides[row.Side].Other)))
            .ThenByDescending(group => group.Count()).FirstOrDefault()?.ToList() ?? [];

    private static Doubt WhyUnfair(IEnumerable<Row> block, IReadOnlyList<RunSide> sides)
    {
        var (one, two) = (block.Where(row => !sides[row.Side].Other).ToList(), block.Where(row => sides[row.Side].Other).ToList());
        if (Math.Abs(MeanOf(one, FuelOf) - MeanOf(two, FuelOf)) > FuelApart) return Doubt.OtherFuel;
        return Math.Abs(MeanOf(one, row => row.Lap.TrackTemp) - MeanOf(two, row => row.Lap.TrackTemp)) > DegreesApart ? Doubt.OtherWeather : Doubt.None;
    }

    private static int Swaps(IEnumerable<Row> block, IReadOnlyList<RunSide> sides)
    {
        var order = block.Select(row => sides[row.Side]).Distinct().OrderBy(side => side.Run.At).ToList();
        return order.Zip(order.Skip(1)).Count(pair => pair.First.Other != pair.Second.Other);
    }

    /// <summary>Sessions that began four hours or more after the last one that counted: two in one evening are one opinion.</summary>
    private static int Evenings(IEnumerable<long> sessions)
    {
        var (count, last) = (0, 0L);
        foreach (var session in sessions.Distinct().Order())
        {
            if (count > 0 && session - last < HoursBetweenEvenings * 3600) continue;
            (count, last) = (count + 1, session);
        }
        return count;
    }

    // ---- the causes ----

    /// <returns>With the model: for every cause how much more of it was in the laps with the second setup, only for the driver's own learning.</returns>
    private static (LapModel Model, double[] Learned) Build(List<Row> rows, IReadOnlyList<RunSide> sides, Scale scale, double expected, int season)
    {
        var (blocks, sessions) = (rows.Max(row => row.Block) + 1, rows.Select(row => sides[row.Side].Run.Session).Distinct().ToList());
        // Learning and warming up are partly a habit of the driver, the same every evening (the first of these causes), partly different each time.
        int learning = 1 + blocks, warmUp = learning + sessions.Count + 1, fuel = warmUp + sessions.Count + 1, age = fuel + 1, wear = fuel + 2, heat = fuel + 3, old = fuel + 4;
        var model = new LapModel(old + 1);
        model.Expect(0, 0, expected);
        for (var i = 0; i <= sessions.Count; i++)
        {
            model.Expect(learning + i, 0, scale.Learning * (i == 0 ? 8 : 6));
            model.Expect(warmUp + i, i == 0 ? scale.WarmUp : 0, scale.WarmUpSpread * (i == 0 ? 1.4 : 0.7));
        }
        model.Expect(fuel, scale.PerLitre * 10, scale.PerLitreSpread * 10);
        model.Expect(age, 0, scale.PerTyreLap * 10);
        model.Expect(wear, 0, scale.PerTyreLap * 4);
        model.Expect(heat, scale.PerDegree * 10, scale.PerDegreeSpread * 10);
        // The setup may do something else since the game has changed its cars: what was found before is only half believed.
        model.Expect(old, 0, expected / 2);

        var (litres, degrees) = (MeanOf(rows, FuelOf), MeanOf(rows, row => row.Lap.TrackTemp));
        var learned = new double[old + 1];
        var others = rows.Count(row => sides[row.Side].Other);
        foreach (var row in rows)
        {
            var (side, lap) = (sides[row.Side], row.Lap);
            var session = 1 + sessions.IndexOf(side.Run.Session);
            var tyre = (lap.TyreLaps > 0 ? lap.TyreLaps : lap.StintLap) / 10.0;
            var causes = new double[old + 1];
            causes[0] = side.Other ? -1 : 0;
            causes[1 + row.Block] = 1;
            causes[learning] = causes[learning + session] = lap.Number / 10.0;
            causes[warmUp] = causes[warmUp + session] = Math.Exp(-(lap.Number - 1) / 4.0);
            causes[fuel] = Known(FuelOf(row) - litres) / 10;
            causes[age] = tyre;
            causes[wear] = tyre * tyre;
            causes[heat] = Known(lap.TrackTemp - degrees) / 10;
            causes[old] = side.Other && SeasonOf(side.Run.GameBuild) < season ? -1 : 0;
            model.Add(row.Value, row.Side, causes);
            for (var i = learning; i < fuel; i++) learned[i] += causes[i] * (side.Other ? -1.0 / others : 1.0 / (rows.Count - others));
        }
        return (model, learned);
    }

    /// <summary>
    /// Where on the lap the difference is: every corner with half of the straights around it. Among twelve corners one always
    /// looks large, so all are pulled towards zero, the more the less they really differ from each other.
    /// </summary>
    private static List<CornerGain> Corners(List<Row> rows, IReadOnlyList<RunSide> sides, Scale scale, double usual, int season)
    {
        var times = new Dictionary<(int Side, int Lap, int Corner), float>();
        foreach (var side in rows.Select(row => row.Side).Distinct())
            foreach (var pass in sides[side].Run.Passes)
                if (pass.Time > 0 && !pass.Traffic) times[(side, pass.Lap, pass.Corner)] = pass.Time;
        var found = new List<(int Corner, double Seen, double Variance)>();
        foreach (var corner in times.Keys.Select(key => key.Corner).Distinct().Order())
        {
            var here = rows.Where(row => times.ContainsKey((row.Side, row.Lap.Number, corner))).Select(row => row with { Value = times[(row.Side, row.Lap.Number, corner)] / usual * 100 }).ToList();
            if (here.Count(row => sides[row.Side].Other) < 2 || here.Count(row => !sides[row.Side].Other) < 2) continue;
            var middle = MiddleOf(here.Select(row => row.Value));
            var noise = 1.4826 * MiddleOf(here.GroupBy(row => row.Side).SelectMany(run => run.Select(row => Math.Abs(row.Value - MiddleOf(run.Select(other => other.Value))))));
            here = [.. here.Select(row => row with { Value = row.Value - middle })];
            var part = scale.Part(middle / 100, Math.Max(noise, 0.02));
            var (seen, variance) = Build(here, sides, part, expected: 1, season).Model.Plain(part.Noise, part.RunNoise);
            found.Add((corner, seen, variance));
        }
        if (found.Count == 0) return [];
        var real = Math.Max(0, found.Average(corner => (corner.Seen * corner.Seen) - corner.Variance));
        return [.. found.Select(corner => new CornerGain(corner.Corner, (float)(corner.Seen * real / (real + corner.Variance) * usual / 100), (float)(Math.Sqrt(corner.Variance * real / (real + corner.Variance)) * usual / 100)))];
    }

    /// <summary>Goes up when the game may have changed its cars: iRacing's four seasons ("2026.12.16.02"), otherwise the first two numbers of the version ("1.5.0.2").</summary>
    public static int SeasonOf(string build)
    {
        var parts = build.Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var one) || !int.TryParse(parts[1], out var two)) return 0;
        return one > 2000 ? ((one * 12) + two) / 3 : (one * 1000) + two;
    }

    private static double FuelOf(Row row) => row.Lap.FuelLeft + (row.Lap.FuelUsed / 2);

    /// <summary>Zero for what is not known: it then explains nothing.</summary>
    private static double Known(double value) => double.IsFinite(value) ? value : 0;

    private static double MeanOf<T>(IEnumerable<T> items, Func<T, double> number) => items.Select(number).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Average();
}
