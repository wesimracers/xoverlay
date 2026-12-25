using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>Simulated evenings with a known truth: what the lab says must be honest in hundreds of them, not in one.</summary>
public sealed class SetupEvidenceTests
{
    private const double Expected = 0.3;

    private static Evidence Judged(List<RunSide> sides) => Judge.Compare(sides, Measure.LapTime, Expected);

    /// <summary>Share of the evenings in which something is true.</summary>
    private static double Share(int evenings, Func<Random, bool> isTrue) => Enumerable.Range(0, evenings).AsParallel().WithDegreeOfParallelism(4).Count(seed => isTrue(new Random((seed * 7919) + 13))) / (double)evenings;

    // ---- without a real difference ----

    [Theory]
    [InlineData("ABABA ABABA", 0.35, 0.02, 0.4)]
    [InlineData("ABA ABA ABA", 0.35, 0.05, 1.0)]      // learns quickly and needs time to get going
    [InlineData("AB AB AB", 0.35, 0.04, 1.2)]         // the first setup always first: learning looks like a better second one
    [InlineData("ABABA ABABA", 0.8, 0.02, 0.4)]       // a wild driver
    public void Without_a_real_difference_at_most_one_test_in_twenty_is_called_proven_even_when_one_looks_after_every_lap(string order, double noise, double learning, double warmUp)
    {
        var truth = new Truth(Noise: noise, Learning: learning, WarmUp: warmUp);
        Assert.InRange(Share(100, random => LookAfterEveryLap(Drive(random, order, truth)).Any(sides => Judged(sides).IsProven)), 0, 0.05);
    }

    [Fact]
    public void There_and_never_back_is_no_proof_however_large_the_gain_looks()
    {
        var found = Judged(Drive(new Random(1), "AB", new Truth(Gain: 2, Noise: 0.1), laps: 6));
        Assert.True(found.Verdict is Verdict.LeaningBetter && found.Doubt == Doubt.TooFewSwitches, $"{found.Verdict} {found.Doubt}");
    }

    [Fact]
    public void A_driver_who_gets_faster_all_evening_does_not_make_the_second_setup_better()
    {
        // Best against best, or mean against mean, would show the second setup 0.4 s faster.
        var sides = Drive(new Random(5), "ABBA", new Truth(Noise: 0.15, Learning: 0.08, WarmUp: 0));
        Assert.True(Mean(sides, true) < Mean(Drive(new Random(5), "AB", new Truth(Noise: 0.15, Learning: 0.08, WarmUp: 0)), false) - 0.3);
        Assert.InRange(Judged(sides).Gain, -0.2, 0.2);

        static double Mean(List<RunSide> sides, bool other) => sides.Where(side => side.Other == other).SelectMany(side => Judge.Counted(side.Run)).Average(lap => lap.Time);
    }

    // ---- with a real one ----

    /// <summary>Laps per setup as a fixed test needs them that knows nothing of runs that differ: 7, 18 and 19. "Likely" comes with those, a proof with two or three times as many.</summary>
    [Theory]
    [InlineData("ABABA", 0.35, 0.5, 0.35)]
    [InlineData("ABBABA ABBABA", 0.35, 0.3, 0.3)]
    [InlineData("ABBABA ABBABA", 0.6, 0.5, 0.25)]
    public void A_real_gain_is_found_with_the_laps_that_statistics_ask_for_and_proven_with_more(string order, double noise, double gain, double proven)
    {
        var truth = new Truth(gain, noise);
        var words = Enumerable.Range(0, 100).AsParallel().Select(seed => Judged(Drive(new Random((seed * 7919) + 13), order, truth)).Verdict).ToList();
        Assert.InRange(words.Count(word => word is Verdict.LikelyBetter or Verdict.ProvenBetter), 70, 100);
        Assert.InRange(words.Count(word => word is Verdict.LikelyWorse or Verdict.ProvenWorse or Verdict.LeaningWorse), 0, 3);
        Assert.InRange(Share(60, random => Judged(Drive(random, $"{order} {order} {order}", truth)).IsProven), proven, 1);
    }

    [Fact]
    public void The_words_are_right_as_often_as_they_claim_also_for_somebody_who_looks_after_every_run()
    {
        // Real differences as large as they are in life: mostly small, sometimes half a second.
        var said = Enumerable.Range(0, 150).AsParallel().SelectMany(seed =>
        {
            var random = new Random((seed * 15485863) + 3);
            var gain = 0.25 * Bell(random);
            var sides = Drive(random, "ABA ABBA", new Truth(gain));
            return Enumerable.Range(2, sides.Count - 1).Select(runs => Judged([.. sides.Take(runs)])).Select(found => (found.Verdict, Right: found.Gain > 0 == gain > 0, Inside: found.Low <= gain && gain <= found.High)).ToList();
        }).ToList();
        Assert.InRange(RightWhen(Verdict.LeaningBetter, Verdict.LeaningWorse), 0.7, 1);
        Assert.InRange(RightWhen(Verdict.LikelyBetter, Verdict.LikelyWorse), 0.9, 1);
        Assert.InRange(said.Count(word => word.Inside) / (double)said.Count, 0.86, 1);

        double RightWhen(Verdict one, Verdict two) => said.Where(word => word.Verdict == one || word.Verdict == two).Average(word => word.Right ? 1.0 : 0);
    }

    [Fact]
    public void The_laps_it_announces_are_about_the_laps_it_needs()
    {
        var ratios = Enumerable.Range(0, 60).AsParallel().Select(seed =>
        {
            var sides = Drive(new Random((seed * 31) + 5), string.Join(' ', Enumerable.Repeat("ABBABA", 8)), new Truth(Gain: 0.4, Noise: 0.3));
            var first = Judged([.. sides.Take(8)]);
            if (first.LapsMissing <= 0) return double.NaN;
            for (var runs = 9; runs <= sides.Count; runs++)
                if (Judged([.. sides.Take(runs)]) is { IsProven: true } proven) return (proven.Laps - first.Laps) / (double)first.LapsMissing;
            return 9;
        }).Where(double.IsFinite).Order().ToList();
        Assert.InRange(ratios[ratios.Count / 2], 0.3, 1.5);
    }

    [Fact]
    public void Two_equal_setups_end_with_no_real_difference_and_not_with_a_search_without_end()
    {
        var found = Enumerable.Range(0, 20).Select(seed => Judged(Drive(new Random(seed), string.Join(' ', Enumerable.Repeat("ABABA", 8)), new Truth(Noise: 0.15, RunNoise: 0.06)))).ToList();
        Assert.InRange(found.Count(evidence => evidence.Verdict == Verdict.NoRealDifference), 8, 20);
        // Nobody is sent out for hundreds of laps after a hundredth of a second.
        Assert.InRange(found.Count(evidence => evidence.LapsMissing == -1), 15, 20);
    }

    // ---- fair or not ----

    private static List<RunSide> Changed(List<RunSide> sides, bool other, Func<LapRecord, LapRecord> change) => [.. sides.Select(side => side.Other == other ? side with { Run = side.Run with { Laps = [.. side.Run.Laps.Select(change)] } } : side)];

    [Fact]
    public void Another_amount_of_fuel_is_no_fair_comparison_and_the_corrected_value_stays_an_estimate()
    {
        // The second setup is as good, but starts with 30 litres less: 0.8 s that are not its own.
        var sides = Changed(Drive(new Random(3), "ABABA", new Truth(Noise: 0.15)), true, lap => lap with { FuelLeft = lap.FuelLeft - 25, Time = lap.Time - (0.9f * 0.03f * 25) });
        var found = Judged(sides);
        Assert.Equal((Verdict.NotComparable, Doubt.OtherFuel), (found.Verdict, found.Doubt));
        Assert.InRange(found.Gain, -0.3, 0.3);
    }

    [Fact]
    public void Another_temperature_or_tyre_is_no_fair_comparison()
    {
        var sides = Drive(new Random(4), "ABABA", new Truth());
        Assert.Equal(Doubt.OtherWeather, Judged(Changed(sides, true, lap => lap with { TrackTemp = 38 })).Doubt);
        var tyres = Judged(Changed(sides, true, lap => lap with { Tyre = 'S' }));
        Assert.Equal((Verdict.NotComparable, Doubt.OtherTyres), (tyres.Verdict, tyres.Doubt));
        Assert.True(float.IsNaN(tyres.Gain));
    }

    [Fact]
    public void One_fair_evening_counts_and_the_unfair_one_is_left_out()
    {
        var sides = Drive(new Random(6), "ABABA ABABA", new Truth(Gain: 0.6, Noise: 0.2));
        var spoiled = sides.Select((side, i) => i >= 5 && side.Other ? side with { Run = side.Run with { Laps = [.. side.Run.Laps.Select(lap => lap with { TrackTemp = 45, Time = lap.Time + 3 })] } } : side).ToList();
        var found = Judged(spoiled);
        Assert.Equal((15, 1), (found.Laps, found.Sessions));
        Assert.InRange(found.Gain, 0.3, 0.9);
    }

    [Fact]
    public void Wet_laps_and_dry_laps_are_two_questions()
    {
        var sides = Drive(new Random(7), "ABABA", new Truth());
        var rain = sides.Select((side, i) => i > 2 ? side with { Run = side.Run with { Laps = [.. side.Run.Laps.Select(lap => lap with { Wetness = 5, Time = lap.Time + 9 })] } } : side).ToList();
        Assert.Equal(9, Judged(rain).Laps);
    }

    [Fact]
    public void Setups_that_were_never_driven_on_the_same_evening_cannot_be_told_apart()
    {
        var found = Judged([.. Drive(new Random(8), "AAA BBB", new Truth(Gain: 1))]);
        Assert.Equal((Verdict.TooEarly, Doubt.TooFewSwitches), (found.Verdict, found.Doubt));
    }

    [Fact]
    public void Laps_behind_others_out_laps_and_mistakes_are_left_out_and_said_so()
    {
        var sides = Changed(Drive(new Random(9), "ABA", new Truth()), true, lap => lap with { Marks = lap.Marks | LapMarks.Traffic });
        Assert.Equal(Doubt.Traffic, Judged(Changed(sides, false, lap => lap.StintLap > 3 ? lap with { Marks = lap.Marks | LapMarks.Traffic } : lap)).Doubt);
        Assert.Equal(3, Judge.Counted(Drive(new Random(9), "A", new Truth())[0].Run).Count);
    }

    [Fact]
    public void What_was_found_before_an_update_of_the_game_is_only_half_believed()
    {
        var sides = Drive(new Random(10), "ABABA ABABA", new Truth(Gain: 0.35, Noise: 0.2));
        var (now, later) = (Judge.Compare(sides, Measure.LapTime, Expected, season: Judge.SeasonOf("2026.12.16.02")), Judge.Compare(sides, Measure.LapTime, Expected, season: Judge.SeasonOf("2027.03.09.01")));
        Assert.True(now.IsProven);
        Assert.False(later.IsProven);
        Assert.Equal(Doubt.OlderGame, later.Doubt);
        Assert.True(later.Verdict is Verdict.LeaningBetter or Verdict.LikelyBetter && later.High - later.Low > (now.High - now.Low) * 1.3f);
        // A new evening says the opposite: it counts more than the two old ones together.
        var fresh = Drive(new Random(11), "ABABA", new Truth(Gain: -0.35, Noise: 0.2)).Select(side => side with { Run = side.Run with { GameBuild = "2027.03.09.01", Session = side.Run.Session + 90 * 86400, At = side.Run.At.AddDays(90) } });
        Assert.True(Judged([.. sides, .. fresh]).Gain < Judged([.. sides, .. fresh.Select(side => side with { Run = side.Run with { GameBuild = "2026.12.16.02" } })]).Gain - 0.05f);
    }

    // ---- where the time comes from ----

    [Fact]
    public void The_corner_that_really_changed_stands_out_and_the_others_are_pulled_to_nothing()
    {
        var random = new Random(11);
        var sides = Drive(random, "ABABA ABABA", new Truth(Gain: 0.4)).Select(side => side with
        {
            Run = side.Run with { Passes = [.. side.Run.Laps.SelectMany(lap => Enumerable.Range(1, 10).Select(corner => new CornerPass { Corner = corner, Lap = lap.Number, Time = (float)(9 + (0.09 * Bell(random)) - (side.Other && corner == 4 ? 0.4 : 0)) }))] },
        }).ToList();
        var corners = Judged(sides).Corners;
        Assert.Equal(10, corners.Count);
        Assert.InRange(corners[3].Gain, 0.3, 0.5);
        Assert.All(corners.Where(corner => corner.Corner != 4), corner => Assert.InRange(MathF.Abs(corner.Gain), 0, 0.08));
    }

    [Fact]
    public void A_change_of_balance_shows_with_a_few_laps_when_the_lap_time_still_says_nothing()
    {
        var random = new Random(12);
        var sides = Drive(random, "ABABA", new Truth(Gain: 0.1)).Select(side => side with
        {
            Run = side.Run with
            {
                Passes = [.. side.Run.Laps.SelectMany(lap => Enumerable.Range(1, 8).Select(corner => new CornerPass { Corner = corner, Lap = lap.Number, Time = 9, BalanceEntry = 0.5f, BalanceMiddle = (float)(corner + (0.3 * Bell(random)) - (side.Other ? 0.6 : 0)), BalanceExit = 0 }))],
            },
        }).ToList();
        var found = Judge.Compare(sides, Measure.Balance, Expected, phase: FeelingPhase.Middle);
        Assert.Equal(Verdict.ProvenBetter, found.Verdict);
        Assert.InRange(found.Gain, 0.4, 0.8);
        Assert.False(Judged(sides).IsProven);
    }

    [Fact]
    public void Slides_that_were_never_measured_are_unknown_and_not_none()
    {
        var run = Drive(new Random(13), "A", new Truth())[0].Run;
        run = run with { Passes = [.. run.Laps.Select(lap => new CornerPass { Corner = 3, Lap = lap.Number, Time = 9, SlideSeconds = float.NaN })] };
        Assert.True(double.IsNaN(Judge.MeanOf([run], Wsr.Core.Setup.Measure.SlideSeconds, FeelingPhase.Exit)));
        // So nobody tells the driver that the numbers see no oversteer.
        var book = new FeelingBook(new MemoryKnowledge());
        Assert.Null(book.Check(new FeelingNote(default, 3, FeelingPhase.Exit, Feeling.Oversteer, 2, 3, "loose"), run, [run], count: true).Agrees);
        Assert.Empty(book.Scores);
    }

    // ---- over a race ----

    [Fact]
    public void The_quick_but_nervous_setup_wins_the_test_and_loses_the_race()
    {
        // 0.3 s faster, but it spins on every seventh lap and loses six seconds.
        var evenings = Enumerable.Range(0, 40).Select(seed => Drive(new Random(seed), "ABABA ABABA ABABA", new Truth(Gain: 0.3, Noise: 0.25, Spins: 0.01, OtherSpins: 0.15))).Select(sides => (Time: Judged(sides), Race: RaceWorth.Of(sides, Judged(sides)))).ToList();
        Assert.InRange(evenings.Count(evening => evening.Time.Gain > 0), 36, 40);
        Assert.InRange(evenings.Count(evening => evening.Race.Second.Total > evening.Race.First.Total), 32, 40);
        Assert.InRange(evenings.Count(evening => evening.Race.Second.Verdict is Verdict.LeaningBetter or Verdict.LikelyBetter or Verdict.ProvenBetter), 0, 5);
    }

    [Fact]
    public void Under_six_laps_a_race_lap_only_leans() =>
        Assert.True(Enumerable.Range(0, 20).All(seed => Drive(new Random(seed), "ABA", new Truth(Gain: 1.5, Noise: 0.1), laps: 4) is var sides && RaceWorth.Of(sides, Judged(sides)).Second.Verdict is Verdict.LeaningBetter));
}
