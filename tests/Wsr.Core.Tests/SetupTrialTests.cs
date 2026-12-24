using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;

namespace Wsr.Core.Tests;

public sealed class SetupTrialTests
{
    private static readonly TrialPlan Gears = new(5, TrialKind.Gear, First: 2, Second: 3);

    private static CornerPass Pass(int lap, float time, int gear, bool traffic = false, int corner = 5) => new() { Corner = corner, Lap = lap, Time = time, Gear = (sbyte)gear, Traffic = traffic };

    /// <summary>A corner of twelve seconds that varies by 0.15 s from lap to lap, now and then with a mistake, as in recorded races.</summary>
    private static CornerTrial Drive(int seed, double gain, int rounds, Action<CornerTrial>? afterEveryLap = null)
    {
        var (random, trial) = (new Random(seed), new CornerTrial(Gears));
        var drift = (random.NextDouble() - 0.5) * 0.02;
        for (var lap = 1; trial.Done < rounds * CornerTrial.Round; lap++)
        {
            var time = 12 - (trial.WantsSecond ? gain : 0) + (0.15 * SetupStage.Bell(random)) + (drift * lap) + (random.NextDouble() < 0.06 ? 0.5 + random.NextDouble() : 0);
            Assert.True(trial.Take(Pass(lap, (float)time, trial.WantsSecond ? 3 : 2)));
            afterEveryLap?.Invoke(trial);
        }
        return trial;
    }

    [Fact]
    public void Two_laps_the_old_way_four_the_new_way_two_the_old_way_and_again()
    {
        var wanted = new List<bool>();
        var trial = new CornerTrial(Gears);
        for (var lap = 1; lap <= 10; lap++)
        {
            wanted.Add(trial.WantsSecond);
            trial.Take(Pass(lap, 12, trial.WantsSecond ? 3 : 2));
        }
        Assert.Equal([false, false, true, true, true, true, false, false, false, false], wanted);
    }

    [Fact]
    public void When_nothing_is_different_at_most_one_in_twenty_is_called_proven_however_often_one_looks()
    {
        var proven = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var ever = false;
            Drive(seed, gain: 0, rounds: 3, trial => ever |= trial.Done % 2 == 0 && trial.Result.Verdict is Verdict.ProvenBetter or Verdict.ProvenWorse);
            if (ever) proven++;
        }
        Assert.InRange(proven, 0, 10);
    }

    [Fact]
    public void Two_tenths_in_a_corner_are_pointed_out_after_eight_laps()
    {
        var results = Enumerable.Range(0, 200).Select(seed => Drive(seed, gain: 0.2, rounds: 1).Result.Verdict).ToList();
        Assert.InRange(results.Count(word => word is Verdict.LeaningBetter or Verdict.LikelyBetter or Verdict.ProvenBetter), 140, 200);
        Assert.InRange(results.Count(word => word is Verdict.LeaningWorse or Verdict.LikelyWorse or Verdict.ProvenWorse), 0, 10);
        Assert.InRange(Enumerable.Range(0, 60).Count(seed => Drive(seed, gain: 0.2, rounds: 5).Result is { Verdict: Verdict.ProvenBetter, LapsMissing: 0 }), 36, 60);
    }

    [Fact]
    public void Passes_in_traffic_and_laps_on_which_he_did_something_else_do_not_count()
    {
        var trial = new CornerTrial(Gears);
        Assert.False(trial.Take(Pass(1, 12, 2, traffic: true)));
        Assert.False(trial.Take(Pass(2, 12, 3)));             // third gear when second was asked for
        Assert.False(trial.Take(Pass(3, 12, 2, corner: 4)));
        Assert.False(trial.Take(Pass(4, float.NaN, 2)));
        Assert.Equal(0, trial.Done);
        Assert.True(trial.Take(Pass(5, 12, 2)));
        Assert.Equal(1, trial.Done);
    }

    [Fact]
    public void A_braking_point_counts_when_it_was_nearer_to_the_one_asked_for()
    {
        var trial = new CornerTrial(new TrialPlan(5, TrialKind.BrakePoint, First: 100, Second: 90));
        Assert.True(trial.Take(new CornerPass { Corner = 5, Lap = 1, Time = 12, BrakePoint = 103 }));
        Assert.False(trial.Take(new CornerPass { Corner = 5, Lap = 2, Time = 12, BrakePoint = 94 }));
    }

    [Fact]
    public void Mistakes_are_counted_and_not_averaged()
    {
        var trial = new CornerTrial(Gears);
        for (var lap = 1; lap <= 8; lap++) trial.Take(Pass(lap, trial.WantsSecond ? lap == 4 ? 15 : 11.9f + (lap * 0.01f) : 12 + (lap * 0.01f), trial.WantsSecond ? 3 : 2));
        var result = trial.Result;
        Assert.Equal((4, 3, 0, 1), (result.First, result.Second, result.FirstMistakes, result.SecondMistakes));
        Assert.True(result.Gain > 0, result.ToString());
    }

    // ---- did that click help? ----

    private static LapRecord Lap(int number, float time, LapMarks marks = LapMarks.None) => new(number, time, marks, number * 90, 'D', 1, (short)number, (short)number, 3, 40, float.NaN, 30, 0);

    [Fact]
    public void A_click_that_helped_is_seen_and_what_the_whole_class_gained_is_not_its_merit()
    {
        var random = new Random(2);
        var (alone, withClass) = (new ClickBook(), new ClickBook());
        for (var lap = 1; lap <= 20; lap++)
        {
            if (lap == 10) alone.Click(InCarControl.TractionControl, 4, 3, lap);
            if (lap == 10) withClass.Click(InCarControl.TractionControl, 4, 3, lap);
            // Half a second faster from lap 11 on, but the track has dried a little: the class is half a second faster too.
            var time = (float)(90 - (lap > 10 ? 0.5 : 0) + (0.15 * SetupStage.Bell(random)));
            alone.Take(Lap(lap, time), others: float.NaN);
            withClass.Take(Lap(lap, time), others: lap > 10 ? 90 : 90.5f);
        }
        var effect = Assert.Single(alone.Effects);
        Assert.Equal((InCarControl.TractionControl, 4f, 3f, 10), (effect.Control, effect.From, effect.To, effect.Lap));
        Assert.Equal(Verdict.LeaningBetter, effect.Verdict);
        Assert.InRange(effect.Gain, 0.2f, 0.6f);
        Assert.InRange(withClass.Effects[0].Gain, -0.2f, 0.2f);
    }

    [Fact]
    public void When_the_others_are_only_known_from_some_lap_on_they_are_left_out_of_it()
    {
        var clicks = new ClickBook();
        for (var lap = 1; lap <= 16; lap++)
        {
            if (lap == 8) clicks.Click(InCarControl.TractionControl, 4, 3, lap);
            clicks.Take(Lap(lap, 90 + (0.1f * (lap % 3))), others: lap < 8 ? float.NaN : 91);
        }
        Assert.InRange(Assert.Single(clicks.Effects).Gain, -0.2f, 0.2f);
    }

    [Fact]
    public void A_knob_counts_when_it_stands_nearer_to_what_was_asked_for()
    {
        var trial = new CornerTrial(new TrialPlan(3, TrialKind.Control, 53.25f, 52.75f, InCarControl.BrakeBias));
        var pass = new CornerPass { Corner = 3, Lap = 1, Time = 7 };
        Assert.False(trial.Take(pass, 52.75f));
        Assert.False(trial.Take(pass, float.NaN));
        Assert.True(trial.Take(pass, 53.3f) && trial.Take(pass, 53.2f));
        Assert.True(trial.WantsSecond);
        Assert.False(trial.Take(pass, 53.25f));
        Assert.True(trial.Take(pass, 52.8f));
    }

    [Fact]
    public void Four_clicks_without_effect_are_enough_and_two_turns_of_one_knob_are_one_click()
    {
        var (random, clicks) = (new Random(4), new ClickBook());
        for (var lap = 1; lap <= 42; lap++)
        {
            if (lap % 8 == 0 && lap <= 32) clicks.Click(InCarControl.BrakeBias, 50 + (lap / 8), 50.5f + (lap / 8), lap);
            if (lap % 8 == 1 && lap is > 8 and <= 33) clicks.Click(InCarControl.BrakeBias, 50.5f + (lap / 8), 51 + (lap / 8), lap);
            Assert.False(ClickBook.NothingHelps(clicks.Effects) && lap < 32);
            clicks.Take(Lap(lap, (float)(90 + (0.05 * lap) + (0.1 * SetupStage.Bell(random)))), float.NaN);
        }
        Assert.Equal(4, clicks.Effects.Count);
        Assert.Equal((51f, 52f), (clicks.Effects[0].From, clicks.Effects[0].To));
        Assert.True(ClickBook.NothingHelps(clicks.Effects));
    }
}
