using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The driver against a target lap: invented drivers whose faults are known to the metre, against a coach who drives at the limit of the car.</summary>
public sealed class TargetTests
{
    private static readonly TargetTurn[] Limit = TargetStage.AtTheLimit();
    private static readonly TargetLap Coach = TargetStage.Lap(Limit);
    /// <summary>The corners of the invented circuit as the app has found them.</summary>
    private static readonly Lazy<(IReadOnlyList<Corner> Corners, float[] Cuts)> Known = new(() =>
    {
        var stage = new TargetStage(perSecond: 20);
        for (var lap = 0; lap < 3; lap++) stage.Drive(Coach);
        return (stage.Race.Track.Corners, stage.Race.Track.Cuts());
    });

    private static TargetDrive Driven(TargetLap lap, TraceMarks marks = TraceMarks.None, float from = 0, float until = 0)
    {
        var all = new TraceMarks[lap.Steps + 1];
        for (var step = (int)(from * lap.Steps); step < until * lap.Steps; step++) all[step] = marks;
        return new TargetDrive(lap, new LapRecord(5, lap.Time, LapMarks.None, 500, 'D', 1, 4, 4, 3, 40, float.NaN, 30, 0), all, TargetReview.PassesOf(lap, all, Known.Value.Corners, Known.Value.Cuts), 1);
    }

    private static TargetComparison Compare(params IEnumerable<TargetDrive> drives) => TargetReview.Compare(Coach, [.. drives], Known.Value.Corners, Known.Value.Cuts);

    /// <summary>As a person drives: never twice the same.</summary>
    private static IEnumerable<TargetDrive> Laps(TargetTurn[] driver, int laps, int seed, float weight = 1)
    {
        var luck = new Random(seed);
        for (var lap = 0; lap < laps; lap++) yield return Driven(TargetStage.Lap(TargetStage.Human(driver, luck), weight));
    }

    // ---- what costs time, and why ----

    [Theory]
    [InlineData("brakes earlier", 2, TargetCause.BrakesLater)]
    [InlineData("brakes earlier", 8, TargetCause.BrakesLater)]
    [InlineData("slower inside", 6, TargetCause.CarriesSpeed)]
    [InlineData("slower inside", 0, TargetCause.CarriesSpeed)]
    [InlineData("throttle later", 8, TargetCause.ThrottleEarlier)]
    [InlineData("throttle later", 3, TargetCause.ThrottleEarlier)]
    [InlineData("lower gear", 7, TargetCause.OtherGear)]
    public void The_one_corner_where_he_does_something_else_is_named_with_its_reason_and_what_it_costs(string fault, int turn, TargetCause cause)
    {
        var driver = fault switch
        {
            "brakes earlier" => TargetStage.BrakesEarlierAsHard(Limit, turn), "slower inside" => TargetStage.SlowerInside(Limit, turn), "throttle later" => TargetStage.ThrottleLater(Limit, turn), _ => TargetStage.LowerGear(Limit, turn),
        };
        var truth = Compare(Enumerable.Repeat(Driven(TargetStage.Lap(driver)), 3)).Corners[turn];
        var found = Compare(Laps(driver, laps: 20, seed: turn));
        var corner = Assert.Single(found.Corners, corner => corner.Clear);
        Assert.Equal((turn + 1, cause, 20), (corner.Corner.Number, corner.Cause, corner.Passes));
        Assert.Same(corner, found.Worst[0]);
        Assert.Equal(truth.Lost, corner.Lost, 0.1f);
        Assert.InRange(found.Everywhere, 0, 0.002f);
        // What the target does differently, in the units of a driver.
        if (cause == TargetCause.BrakesLater) Assert.Equal(15, corner.BrakesLater, 3f);
        if (cause == TargetCause.CarriesSpeed) Assert.Equal(8 / 3.6f, corner.SlowestFaster, 0.5f);
        if (cause == TargetCause.ThrottleEarlier) Assert.Equal(20, corner.ThrottleEarlier, 3f);
        if (cause == TargetCause.OtherGear) Assert.Equal((2, 3), ((int)corner.Gear, (int)corner.HisGear));
    }

    [Fact]
    public void Whoever_drives_like_the_target_is_told_nothing()
    {
        for (var seed = 0; seed < 15; seed++) Assert.DoesNotContain(Compare(Laps(Limit, laps: 12, seed)).Corners, corner => corner.Clear);
    }

    [Fact]
    public void All_corners_together_are_the_difference_of_the_two_laps()
    {
        var luck = new Random(3);
        for (var i = 0; i < 5; i++)
        {
            var lap = TargetStage.Lap(TargetStage.Human(TargetStage.AtTheLimit(1.03f), luck, 2), 1.03f);
            var found = Compare(Enumerable.Repeat(Driven(lap), 3));
            Assert.Equal(9, found.Corners.Count);
            Assert.Equal(lap.Time - Coach.Time, found.Corners.Sum(corner => corner.Lost), 0.002f);
            // Every piece of the road belongs to one of them.
            foreach (var (one, next) in found.Corners.Zip([.. found.Corners.Skip(1), found.Corners[0]])) Assert.Equal(one.Until, next.From, 0.0001f);
        }
    }

    /// <summary>A heavy car is slower in every corner and on every straight. That is said once, and no corner gets the blame.</summary>
    [Fact]
    public void What_a_full_tank_costs_is_lost_everywhere_and_no_fault_of_a_corner()
    {
        var heavy = TargetStage.AtTheLimit(1.05f);
        var full = Compare(Laps(heavy, laps: 12, seed: 1, weight: 1.05f));
        Assert.InRange(full.Everywhere, 0.004f, 0.012f);
        Assert.DoesNotContain(full.Corners, corner => corner.Clear);
        // The fault is still found on top of it, with the right reason: what the weight costs there is not counted.
        var both = Compare(Laps(TargetStage.BrakesEarlierAsHard(heavy, 2), laps: 12, seed: 2, weight: 1.05f));
        Assert.Equal((3, TargetCause.BrakesLater, true), (both.Worst[0].Corner.Number, both.Worst[0].Cause, both.Worst[0].Clear));
        Assert.InRange(both.Worst[0].Lost - both.Worst[0].Worth, 0.05f, 0.2f);
    }

    [Fact]
    public void In_a_chicane_the_corner_that_costs_the_time_is_named_and_not_the_one_where_it_is_missing()
    {
        // He gets away late from the first one and comes slowly to the second.
        var found = Compare(Enumerable.Repeat(Driven(TargetStage.Lap(TargetStage.ThrottleLater(Limit, 3))), 3));
        Assert.Equal(4, found.Worst[0].Corner.Number);
        Assert.InRange(found.Corners[4].Lost, -0.02f, 0.04f);
    }

    [Fact]
    public void A_pass_beside_another_car_or_in_a_slide_is_not_typical()
    {
        var slow = TargetStage.Lap(TargetStage.SlowerInside(Limit, 2, 5));
        var third = Known.Value.Corners[2].Apex;
        TargetDrive[] clean = [.. Enumerable.Repeat(Driven(Coach), 3)];
        // Four laps in which he was held up in the third corner, and three free ones.
        foreach (var mark in (TraceMarks[])[TraceMarks.Traffic, TraceMarks.OffTrack])
        {
            var found = Compare([.. Enumerable.Repeat(Driven(slow, mark, third - 0.02f, third + 0.01f), 4), .. clean]);
            Assert.Equal((3, 7), (found.Corners[2].Passes, found.Corners[4].Passes));
            Assert.Equal(0, found.Corners[2].Lost, 0.02f);
        }
        // Two free ones are not enough to say anything about it.
        Assert.Equal([1, 2, 4, 5, 6, 7, 8, 9], Compare([.. Enumerable.Repeat(Driven(slow, TraceMarks.Traffic, third - 0.02f, third + 0.01f), 4), .. clean.Take(2)]).Corners.Select(corner => corner.Corner.Number));
    }

    // ---- from the game to the comparison ----

    [Fact]
    public void Laps_driven_in_the_game_are_compared_as_they_end()
    {
        var (stage, luck) = (new TargetStage(perSecond: 20), new Random(4));
        var target = stage.Race.Target;
        target.Choose(Coach);
        var driver = TargetStage.ThrottleLater(Limit, 8);
        for (var lap = 0; lap < 10; lap++)
        {
            if (lap == 3) Assert.Empty(target.Corners);
            stage.Drive(TargetStage.Lap(TargetStage.Human(driver, luck, 0.5f)), fuel: 60 - (2.5f * lap));
        }
        Assert.Equal((9, TargetCause.ThrottleEarlier, true), (target.Worst[0].Corner.Number, target.Worst[0].Cause, target.Worst[0].Clear));
        Assert.Equal(9, target.Corners.Count);
        Assert.InRange(target.Worst[0].Mine!.Time, 96, 100);
        // Another target: everything is worked out anew, at once.
        target.Choose(TargetStage.Lap(driver));
        Assert.DoesNotContain(target.Corners, corner => corner.Clear);
        target.Choose(null);
        Assert.Empty(target.Corners);
    }

    [Fact]
    public void On_a_wet_road_a_dry_lap_is_no_target()
    {
        var stage = new TargetStage(perSecond: 20);
        var target = stage.Race.Target;
        target.Choose(Coach);
        stage.Drive(Coach);
        Assert.Same(Coach, target.Lap);
        stage.Edit = frame => frame.Weather.Wetness = 4;
        stage.Drive(Coach);
        Assert.Equal((null, default), (target.Lap, target.At(0)));
        stage.Edit = null;
        stage.Drive(Coach);
        Assert.Same(Coach, target.Lap);
    }

    [Fact]
    public void What_the_target_did_lies_exactly_under_what_the_driver_does_at_the_same_place()
    {
        var stage = new TargetStage(perSecond: 60);
        var target = stage.Race.Target;
        target.Choose(Coach);
        var slow = TargetStage.Lap(TargetStage.AtTheLimit(1.08f), 1.08f);
        var seen = 0;
        stage.Drive(slow, each: metres =>
        {
            if (metres is < 400 or > 1500 || float.IsNaN(stage.Race.Track.Here)) return;
            // The samples are taken 30 times a second, the pictures come twice as often: the newest may be from two metres before.
            var (now, then) = (Coach.PedalsAt(metres / TargetStage.Length), target.Then(0));
            Assert.Contains(Enumerable.Range(0, 25), back => Coach.PedalsAt((metres - (back * 0.1f)) / TargetStage.Length) is var at && Math.Abs(at.Throttle - then.Throttle) + Math.Abs(at.Brake - then.Brake) < 20);
            Assert.Equal(target.At(0), now);
            Assert.Equal(target.At(1), Coach.PedalsAt(Coach.PlaceAt(Coach.SecondsAt(metres / TargetStage.Length) + 1)));
            if (then.Brake > 100) seen++;
        });
        Assert.True(seen > 60);
        Assert.Equal(default, target.Then(-1));
        Assert.Equal(default, target.Then(PedalTrace.Length));
    }

    // ---- his own best lap ----

    [Fact]
    public void His_best_clean_lap_is_there_again_on_the_next_evening()
    {
        var shelf = new TrackShelf();
        var evening = new TargetStage(perSecond: 60, shelf);
        evening.Drive(TargetStage.Lap(TargetStage.AtTheLimit(1.02f), 1.02f));
        evening.Drive(Coach);
        // Faster, but he has cut a corner: that is no lap to drive against.
        evening.Edit = frame => frame.Player.LapInvalid = true;
        evening.Drive(TargetStage.Lap(TargetStage.AtTheLimit(0.97f), 0.97f));
        evening.Edit = null;
        evening.Drive(Coach);
        var own = evening.Race.Target.Own!;
        Assert.Equal(Coach.Time, own.Time, 0.001f);
        evening.Race.End();

        // Before he has driven a metre.
        var kept = new TargetStage(perSecond: 20, shelf).Race.Target.Own!;
        Assert.Equal((TargetSource.OwnBest, false, new DateOnly(2026, 12, 16)), (kept.Source, kept.Bought, kept.Build));
        for (var place = 0f; place <= 1; place += 0.0037f)
        {
            Assert.Equal(own.SecondsAt(place), kept.SecondsAt(place), 0.0002f);
            Assert.Equal(Coach.SecondsAt(place), kept.SecondsAt(place), 0.01f);
            Assert.Equal(Coach.SpeedAt(place), kept.SpeedAt(place), 0.4f);
            Assert.Equal(own.PedalsAt(place), kept.PedalsAt(place));
        }
    }

    [Fact]
    public void In_a_new_season_the_first_clean_lap_is_the_measure_even_when_it_is_slower()
    {
        var shelf = new TrackShelf();
        var evening = new TargetStage(perSecond: 20, shelf);
        for (var lap = 0; lap < 3; lap++) evening.Drive(Coach);
        evening.Race.End();
        var spring = new TargetStage(perSecond: 20, shelf, change: info => info with { GameBuild = "2027.03.10.01" });
        Assert.Equal(Coach.Time, spring.Race.Target.Own!.Time, 0.01f);
        var slower = TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f);
        for (var lap = 0; lap < 3; lap++) spring.Drive(slower);
        Assert.Equal((slower.Time, new DateOnly(2027, 3, 10)), (spring.Race.Target.Own!.Time, spring.Race.Target.Own.Build), (one, two) => MathF.Abs(one.Time - two.Time) < 0.01f && one.Item2 == two.Item2);
    }

    // ---- when he should brake ----

    private static RaceSettings With(CuePace pace = CuePace.StepByStep, bool everywhere = true, bool throttle = false) =>
        new() { Target = new TargetSettings { Sound = true, OnlyTheWorst = !everywhere, Pace = pace, ThrottleSound = throttle } };

    /// <summary>What was announced four tenths of a second before is what happens, at every speed and while the car still gets faster.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(20)]
    public void The_moment_of_a_cue_is_known_to_a_hundredth_before_it_comes(int perSecond)
    {
        var stage = new TargetStage(perSecond);
        stage.Race.Settings = With();
        stage.Race.Target.Choose(Coach);
        var (said, errors, before) = (new List<(double Now, double At)>(), new List<double>(), TargetCue.None);
        for (var lap = 0; lap < 8; lap++)
        {
            // He brakes a moment behind the sound: until then nothing disturbs it.
            stage.DriveByEar(Limit, () => 0.06f);
        }
        stage.DriveByEar(Limit, () => 0.06f, each: () =>
        {
            var cue = stage.Race.Target.Next;
            if (cue.Corner != before.Corner)
            {
                var soon = said.FindIndex(one => said[^1].At - one.Now <= 0.4);
                if (soon > 0) errors.Add(Math.Abs(said[soon].At - said[^1].At));
                said.Clear();
            }
            said.Add((stage.Race.Now, cue.At));
            before = cue;
        });
        Assert.InRange(errors.Count, 7, 9);
        Assert.All(errors, error => Assert.InRange(error, 0, 0.012));
    }
}
