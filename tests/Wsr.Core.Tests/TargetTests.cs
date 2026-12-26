using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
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
    [InlineData("lifts earlier", 0, TargetCause.LiftsLater)]
    [InlineData("lifts earlier", 6, TargetCause.LiftsLater)]
    public void The_one_corner_where_he_does_something_else_is_named_with_its_reason_and_what_it_costs(string fault, int turn, TargetCause cause)
    {
        var driver = fault switch
        {
            "brakes earlier" => TargetStage.BrakesEarlierAsHard(Limit, turn), "slower inside" => TargetStage.SlowerInside(Limit, turn), "throttle later" => TargetStage.ThrottleLater(Limit, turn), "lifts earlier" => TargetStage.LiftsEarlier(Limit, turn), _ => TargetStage.LowerGear(Limit, turn),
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
        if (cause == TargetCause.LiftsLater) Assert.Equal(60, corner.LiftsLater, 4f);
    }

    // ---- the newest lap ----

    private static TargetLosses Losses(IEnumerable<TargetLap> others, params IEnumerable<TargetDrive> drives) => TargetReview.Losses(others, [.. drives], Known.Value.Corners, Known.Value.Cuts);

    /// <summary>He has driven well once, and now he does one thing differently: two laps are enough to see where, what and how much.</summary>
    [Theory]
    [InlineData("brakes earlier", 2, TargetCause.BrakesLater)]
    [InlineData("slower inside", 6, TargetCause.CarriesSpeed)]
    [InlineData("throttle later", 8, TargetCause.ThrottleEarlier)]
    [InlineData("lifts earlier", 0, TargetCause.LiftsLater)]
    public void After_one_lap_the_corner_that_has_cost_the_time_is_known(string fault, int turn, TargetCause cause)
    {
        var driver = fault switch
        {
            "brakes earlier" => TargetStage.BrakesEarlierAsHard(Limit, turn), "slower inside" => TargetStage.SlowerInside(Limit, turn), "throttle later" => TargetStage.ThrottleLater(Limit, turn), _ => TargetStage.LiftsEarlier(Limit, turn),
        };
        var lap = TargetStage.Lap(driver);
        var found = Losses([], Driven(Coach), Driven(lap));
        var worst = found.Corners.MaxBy(loss => loss.Now)!;
        Assert.Equal((turn + 1, cause), (worst.Corner.Corner.Number, worst.Corner.Cause));
        Assert.True(Math.Abs(lap.Time - Coach.Time - worst.Now) < 0.03f, string.Join(", ", found.Corners.Select(loss => $"{loss.Corner.Corner.Number}: {loss.Now:0.000} from {loss.Corner.From * Coach.Length:0}")));
        Assert.All(found.Corners, loss => Assert.Same(Coach, loss.Against));
        Assert.Equal(lap.Time - Coach.Time, found.Corners.Sum(loss => loss.Now), 0.01f);
        if (cause == TargetCause.BrakesLater) Assert.Equal(15, worst.Corner.BrakesLater, 2f);
        if (cause == TargetCause.LiftsLater) Assert.Equal(60, worst.Corner.LiftsLater, 3f);
    }

    /// <summary>Every corner has its own quickest pass, so there is something to find in the best lap of the evening too.</summary>
    [Fact]
    public void His_best_lap_is_compared_with_better_passes_of_other_laps()
    {
        var (best, other) = (TargetStage.Lap(TargetStage.SlowerInside(Limit, 6)), TargetStage.Lap(TargetStage.SlowerInside(TargetStage.ThrottleLater(Limit, 1), 3, 4)));
        var found = Losses([best], Driven(other), Driven(best));
        var worst = found.Corners.MaxBy(loss => loss.Now)!;
        Assert.Equal((7, TargetCause.CarriesSpeed), (worst.Corner.Corner.Number, worst.Corner.Cause));
        Assert.All(found.Corners, loss => Assert.Same(other, loss.Against));
        Assert.True(found.Corners[1].Now < 0 && found.Corners[3].Now < 0, "there his best lap was quicker");
    }

    [Fact]
    public void One_slip_among_good_laps_costs_the_newest_lap_but_is_not_how_he_drives()
    {
        var found = Losses([], Driven(TargetStage.Lap(Limit)), Driven(TargetStage.Lap(Limit)), Driven(TargetStage.Lap(Limit)), Driven(TargetStage.Lap(TargetStage.BrakesEarlierAsHard(Limit, 2, 30))));
        var corner = found.Corners[2];
        Assert.True(corner.Now > 0.15f && corner.Corner.Lost < 0.02f, $"{corner.Now} {corner.Corner.Lost} {corner.Corner.Passes}");
        // Right behind another car nobody shows how he drives, and what it costs beside the road is no way to take a corner.
        var pass = found.Corners[2].Corner;
        Assert.DoesNotContain(Losses([], Driven(Coach), Driven(TargetStage.Lap(TargetStage.SlowerInside(Limit, 2)), TraceMarks.HeldUp, pass.From, pass.Until)).Corners, loss => loss.Corner.Corner.Number == 3);
        Assert.True(Losses([], Driven(Coach), Driven(TargetStage.Lap(TargetStage.SlowerInside(Limit, 2)), TraceMarks.OffTrack, pass.From, pass.Until)).Corners[2].Spoiled);
    }

    [Fact]
    public void Alone_there_is_nothing_to_compare_with() => Assert.Empty(Losses([Coach], Driven(Coach)).Corners);

    /// <summary>What he does in the rain is compared with what he did in the rain, although his target was driven in the dry.</summary>
    [Fact]
    public void On_a_wet_road_only_laps_in_the_wet_count()
    {
        var stage = new TargetStage(perSecond: 20);
        for (var lap = 0; lap < 3; lap++) stage.Drive(Coach);
        stage.Race.Target.Choose(Coach);
        stage.Edit = frame => frame.Weather.Wetness = 5;
        var careful = TargetStage.AtTheLimit(1.5f);
        stage.Drive(TargetStage.Lap(careful, 1.5f));
        stage.Drive(TargetStage.Lap(careful, 1.5f));
        Assert.Empty(stage.Race.Target.Newest.Corners);
        stage.Drive(TargetStage.Lap(TargetStage.SlowerInside(careful, 6), 1.5f));
        stage.Drive(Coach);
        Assert.Equal(7, stage.Race.Target.Newest.Corners.MaxBy(loss => loss.Now)!.Corner.Corner.Number);
        Assert.Equal(Coach.Time, stage.Race.Target.Own!.Time, 0.01f);
        Assert.Empty(stage.Race.Target.Corners);
    }

    /// <summary>"I should be able to select own best lap of the session, own optimum lap of the session": the optimum is his best sectors, in one lap that can be drawn like any other.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_best_lap_and_the_optimum_are_those_of_this_session(bool tellsSectors)
    {
        float[] starts = tellsSectors ? [0, 0.31f, 0.72f] : [0, 1 / 3f, 2 / 3f];
        var stage = new TargetStage(perSecond: 60, change: info => info with { Track = info.Track with { SectorStarts = tellsSectors ? [0, 0.31f, 0.72f] : [] } });
        Assert.Null(stage.Race.Target.SessionBest ?? stage.Race.Target.Optimum);
        // One is slow at the beginning of the lap, the other one at its end.
        var (first, second) = (TargetStage.Lap(TargetStage.SlowerInside(TargetStage.AtTheLimit(), 0)), TargetStage.Lap(TargetStage.SlowerInside(TargetStage.AtTheLimit(), 8, 12 / 3.6f)));
        for (var lap = 0; lap < 2; lap++) stage.Drive(first);
        for (var lap = 0; lap < 2; lap++) stage.Drive(second);
        stage.Drive(first);
        var (best, optimum) = (stage.Race.Target.SessionBest!, stage.Race.Target.Optimum!);
        Assert.Equal(Math.Min(first.Time, second.Time), best.Time, 0.02f);
        var sectors = starts.Select((from, i) => Math.Min(In(first, from, i), In(second, from, i))).ToArray();
        Assert.True(optimum.Time < best.Time - 0.1f, $"{optimum.Time} {best.Time}");
        Assert.Equal(sectors.Sum(), optimum.Time, 0.03f);
        // It is one lap that can be drawn: time never goes back, and each part is that of the quicker one.
        for (var step = 1; step <= optimum.Steps; step++) Assert.True(optimum.Seconds[step] >= optimum.Seconds[step - 1]);
        Assert.Equal((optimum.Steps + 1, optimum.Steps + 1), (optimum.Speed.Length, optimum.Wheel.Length));
        Assert.Equal(second.SecondsAt(0.2f), optimum.SecondsAt(0.2f), 0.03f);
        Assert.Equal(first.Time - first.SecondsAt(0.95f), optimum.Time - optimum.SecondsAt(0.95f), 0.03f);
        // The road gets wet: a dry lap means nothing then. And another session begins without one.
        stage.Edit = frame => frame.Weather.Wetness = 5;
        stage.Drive(first);
        Assert.Null(stage.Race.Target.SessionBest ?? stage.Race.Target.Optimum);

        float In(TargetLap lap, float from, int sector) => (sector == 2 ? lap.Time : lap.SecondsAt(starts[sector + 1])) - lap.SecondsAt(from);
    }

    /// <summary>Judged after every lap, as in a practice: with every lap there is another chance to be wrong.</summary>
    [Fact]
    public void Whoever_drives_like_the_target_is_told_nothing_all_evening()
    {
        for (var evening = 0; evening < 12; evening++)
        {
            var drives = new List<TargetDrive>();
            foreach (var drive in Laps(Limit, laps: 14, seed: 11 + evening))
            {
                drives.Add(drive);
                Assert.DoesNotContain(Compare(drives.TakeLast(12)).Corners, corner => corner.Clear);
            }
        }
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

    /// <summary>
    /// A lap file has a row every two metres, but not where our own steps are, and the foot comes down within a few of them. Neither the
    /// graph nor the sound may move with that: a metre is a hundredth of a second and a half at the end of a straight.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(16)]
    public void The_braking_place_of_a_lap_file_is_right_wherever_its_rows_lie(float ramp)
    {
        const int perMetre = 10, full = 230;
        var errors = new List<float>();
        for (var shift = 0f; shift < 2; shift += 0.25f)
        {
            var (steps, begins) = ((int)TargetStage.Length * perMetre, Limit[0].Brakes + shift);
            var (seconds, throttle, brake, gear) = (new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);
            for (var step = 0; step <= steps; step++)
            {
                var (place, metres) = (step / (float)steps, step / (float)perMetre);
                (seconds[step], (throttle[step], brake[step], gear[step])) = (Coach.SecondsAt(place), Coach.PedalsAt(place));
                if (metres > begins - 30 && metres < begins + 40) brake[step] = (byte)Math.Clamp(full * (metres - begins) / ramp, 0, full);
            }
            var lap = BlapFile.Read(BlapMaker.Write(new TargetLap(TargetStage.Length, seconds, throttle, brake, gear) { Speed = [.. Enumerable.Range(0, steps + 1).Select(step => Coach.SpeedAt(step / (float)steps))] }))!.Value.Lap;
            var truth = begins + (TargetBraking.On * ramp / full);
            var corner = Known.Value.Corners[0];
            errors.Add((TargetBraking.In(lap)[0].From * TargetStage.Length) - truth);
            errors.Add((corner.Entry * TargetStage.Length) - TargetReview.PassesOf(lap, null, Known.Value.Corners, Known.Value.Cuts)[0]!.BrakePoint - truth);
        }
        Assert.All(errors, metres => Assert.InRange(metres, -0.7f, 0.7f));
    }

    /// <summary>He touches the pedal lightly before he steps on it, or comes down at once: values as they stand in real files, and how far before the third one 5 % was passed.</summary>
    [Theory]
    [InlineData(0, 35, 175, 22 / 140f)]
    [InlineData(12, 19, 40, 6 / 7f)]
    // At once as hard as he can: more does not come.
    [InlineData(0, 250, 250, 237 / 250f)]
    public void Where_a_foot_came_onto_the_pedal_depends_on_how_it_came(float before, float now, float next, float share) => Assert.Equal(share, TargetBraking.Since(before, now, next, TargetBraking.On), 0.001f);

    /// <summary>Seen at Road Atlanta: in the middle of a braking the pedal is up for two metres. If the braking began anew behind it, the sound would come too late and once too often.</summary>
    [Theory]
    [InlineData(50)]
    // First he only rests on it.
    [InlineData(20)]
    public void Whoever_is_off_the_brake_for_a_blink_has_braked_once(byte before)
    {
        var brake = Coach.Brake.ToArray();
        // A few metres behind every braking point, before he brakes hardest.
        foreach (var turn in Limit)
            for (var (step, first) = ((int)(turn.Brakes / TargetLap.Step) + 1, (int)(turn.Brakes / TargetLap.Step) + 1); step < first + 6; step++) brake[step] = step == first + 4 ? (byte)0 : before;
        var lap = new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), brake, Coach.Gear.ToArray()) { Speed = Coach.Speed };
        Assert.Equal(TargetBraking.In(Coach).Select(braking => (int)(braking.From * Coach.Steps)), TargetBraking.In(lap).Select(braking => (int)(braking.From * Coach.Steps)));
        var (once, blinked) = (TargetReview.PassesOf(Coach, null, Known.Value.Corners, Known.Value.Cuts), TargetReview.PassesOf(lap, null, Known.Value.Corners, Known.Value.Cuts));
        foreach (var (one, other) in once.Zip(blinked)) Assert.Equal(one!.BrakePoint, other!.BrakePoint, 2.1f);
    }

    /// <summary>For the seventh corner he brakes twice, first softly and then hard, with the foot down in between: seen at the Algarve, where two bends are one corner to us.</summary>
    private static TargetTurn[] Twice(float earlier = 0) => [.. Limit.Take(6), new TargetTurn(56, 3190 - earlier, 3275 - earlier, 3285, 5), Limit[6] with { Brakes = 3470 }, .. Limit.Skip(7)];

    [Fact]
    public void What_is_lost_at_the_first_of_two_brakings_is_not_blamed_on_the_corner_before()
    {
        var (coach, luck) = (TargetStage.Lap(Twice()), new Random(2));
        var found = TargetReview.Compare(coach, [.. Enumerable.Range(0, 12).Select(_ => Driven(TargetStage.Lap(TargetStage.Human(Twice(earlier: 25), luck, 0.5f))))], Known.Value.Corners, Known.Value.Cuts);
        Assert.Equal(7, found.Worst[0].Corner.Number);
        Assert.InRange(found.Worst[0].Worth, 0.06f, 0.3f);
        Assert.InRange(found.Corners[5].Worth, -0.05f, 0.05f);
    }

    /// <summary>The game says 5.20 km, the lap file 5193.7 m: both count the same road from line to line.</summary>
    [Fact]
    public void A_lap_file_that_knows_the_length_of_the_track_better_than_the_game_is_compared_place_by_place()
    {
        TargetDrive[] laps = [.. Laps(TargetStage.SlowerInside(Limit, 6), laps: 12, seed: 3)];
        var (found, other) = (Compare(laps), TargetReview.Compare(Coach.InSteps(Coach.Steps - 4), laps, Known.Value.Corners, Known.Value.Cuts));
        Assert.Equal(9, other.Corners.Count);
        foreach (var (one, two) in found.Corners.Zip(other.Corners))
        {
            Assert.Equal((one.Corner.Number, one.Cause, one.Clear), (two.Corner.Number, two.Cause, two.Clear));
            Assert.Equal(one.Lost, two.Lost, 0.01f);
        }
        Assert.Equal(found.Corners.Sum(corner => corner.Lost), other.Corners.Sum(corner => corner.Lost), 0.002f);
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
        Assert.Null(target.Lap);
        stage.Edit = null;
        stage.Drive(Coach);
        Assert.Same(Coach, target.Lap);
    }

    /// <summary>What he lost in the dry says nothing about corners that are wet now. Whoever asks then must not get it, least of all as if it were true at this moment.</summary>
    [Fact]
    public void While_the_road_is_wet_the_comparison_of_the_dry_road_is_put_away()
    {
        var stage = LikeTheCoach(new RaceSettings(), TargetStage.ThrottleLater(Limit, 7));
        var target = stage.Race.Target;
        var dry = target.Corners;
        Assert.Equal((9, 8), (dry.Count, target.Worst[0].Corner.Number));
        stage.Edit = frame => frame.Weather.Wetness = 4;
        stage.Drive(Coach);
        Assert.Equal((0, 0, 0f, true), (target.Corners.Count, target.Worst.Count, target.Everywhere, target.IsTooWet));
        stage.Edit = null;
        stage.Drive(Coach);
        Assert.Equal((9, 8), (target.Corners.Count, target.Worst[0].Corner.Number));
    }

    /// <summary>The game takes a picture in the very moment in which he crosses the line. What is rounded away on the way there must not cost him the lap.</summary>
    [Fact]
    public void A_lap_whose_last_picture_lies_exactly_on_the_line_counts()
    {
        const int pictures = 400;
        const float length = 1000, time = 20;
        for (var seed = 0; seed < 50; seed++)
        {
            var luck = new Random(seed);
            double[] ways = [0, .. Enumerable.Range(0, pictures).Select(_ => 0.5 + luck.NextDouble())];
            for (var i = 1; i < ways.Length; i++) ways[i] += ways[i - 1];
            TraceSample[] samples = [new() { Time = 99.95, Place = 0.9975f, Speed = 50, Gear = 3 }, .. ways.Select((way, i) => new TraceSample { Time = 100 + (time * way / ways[^1]), Place = i == pictures ? 0 : (float)(way / ways[^1]), Speed = 50, Gear = 3 })];
            Assert.True(TargetLap.From(samples, length, time, null, out _) is { Steps: 500, Time: time }, $"seed {seed}");
        }
    }

    [Fact]
    // public void What_the_target_did_lies_exactly_under_what_the_driver_does_at_the_same_place()  // 261226-134130 CLA
    // removed  261226-134130 CLA
    public void Where_he_was_at_every_moment_of_the_last_minute_is_known_to_the_metre()
    {
        var stage = new TargetStage(perSecond: 60);
        var target = stage.Race.Target;
        target.Choose(Coach);
        var slow = TargetStage.Lap(TargetStage.AtTheLimit(1.08f), 1.08f);
        var seen = 0;
        stage.Drive(slow, each: metres =>
        {
            if (metres is < 400 or > 1500 || float.IsNaN(stage.Race.Track.Here)) return;
            // var then = target.Then(0);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // Assert.Contains(Enumerable.Range(0, 25), back => Coach.PedalsAt((metres - (back * 0.1f)) / TargetStage.Length) is var at && Math.Abs(at.Throttle - then.Throttle) + Math.Abs(at.Brake - then.Brake) < 20);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // if (then.Brake > 100) seen++;  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // The newest sample is up to a sixtieth of a second old, and the one before it another one.
            var (race, speed) = (stage.Race, stage.Race.Frame.Player.Speed);
            var age = race.Now - race.Pedals.NextAt + (1.0 / PedalTrace.PerSecond);
            Assert.Equal(metres - (age * speed), target.PlaceThen(0) * TargetStage.Length, 0.3);
            Assert.Equal(metres - ((age + (5.0 / PedalTrace.PerSecond)) * speed), target.PlaceThen(5) * TargetStage.Length, 0.8);
            seen++;
        });
        Assert.True(seen > 60);
        // Assert.Equal(default, target.Then(-1));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.Equal(default, target.Then(PedalTrace.Length));  // 261226-134130 CLA
        Assert.Equal((float.NaN, float.NaN), (target.PlaceThen(-1), target.PlaceThen(PedalTrace.Length)));  // 261226-140050 CLA
    }

    /// <summary>The game says at uneven moments what the feet do. A curve through that would tremble, so between two pictures it is worked out what was true exactly then.</summary>
    [Fact]
    public void Samples_are_taken_at_even_moments_whatever_the_moments_at_which_the_game_speaks()
    {
        var (race, frame, luck) = (new RaceState(NoKnowledge.Instance), new Frame(), new Random(8));
        var info = new TargetStage().Info;
        double Foot(double clock) => Math.Clamp(0.5 + (0.6 * Math.Sin(clock * 4)), 0, 1);
        for (var clock = 100.0; clock < 130; clock += 0.0167 + (0.008 * (luck.NextDouble() - 0.5)))
        {
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.Phase, frame.PlayerIndex, frame.CarCount, frame.SessionTime, frame.Clock) = (Sim.IRacing, 1, SessionPhase.Racing, 0, 1, clock, clock);
            (frame.Player.Driving, frame.Player.Throttle, frame.Player.Brake, frame.Player.Steering) = (true, (float)Foot(clock), 0, (float)(1 - Foot(clock)));
            race.Update(frame, info);
        }
        var pedals = race.Pedals;
        for (var back = 0; back < 600; back++)
        {
            var truth = Foot(pedals.NextAt - ((back + 1.0) / PedalTrace.PerSecond));
            // Only where the foot has just reached the floor there is a corner between two pictures.
            Assert.Equal(truth, pedals.At(back).Throttle, 0.01);
            Assert.Equal(float.RadiansToDegrees((float)(1 - truth)), pedals.At(back).Wheel, 0.6f);
        }
        Assert.Equal((0, 0, false), (pedals.At(-1).Throttle, pedals.At(PedalTrace.Length).Brake, pedals.At(5).Abs));
        Assert.True(float.IsNaN(pedals.At(-1).Wheel));
    }

    /// <summary>The road is known every two metres. In a slow corner that is many pixels on the screen, and straight lines between them would be seen.</summary>
    [Fact]
    public void Between_two_steps_a_pedal_is_a_smooth_curve_that_never_goes_too_far()
    {
        float[] pedal = [1, 1, 0, 0, 0, 0.4f, 0.8f, 1, 1, 1, 0.15f, 0, 0];
        for (var place = 0f; place <= 12; place += 0.01f)
        {
            var (smooth, step) = (SmoothCurve.At(pedal, place), Math.Min((int)place, 11));
            Assert.InRange(smooth, Math.Min(pedal[step], pedal[step + 1]), Math.Max(pedal[step], pedal[step + 1]));
            Assert.Equal(pedal[step] + ((place - step) * (pedal[step + 1] - pedal[step])), smooth, 0.12f);
        }
        Assert.All(Enumerable.Range(0, pedal.Length), step => Assert.Equal(pedal[step], SmoothCurve.At(pedal, step), 0.0001f));
        // Beside both ends it goes on straight.
        Assert.Equal((1, 0, 0.5f), (SmoothCurve.At(pedal, -3), SmoothCurve.At(pedal, 40), SmoothCurve.At([0.5f], 0.7f)));
    }

    // ---- his own best lap ----

    [Fact]
    public void His_best_clean_lap_is_there_again_on_the_next_evening()
    {
        var shelf = new KeptKnowledge();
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
        var shelf = new KeptKnowledge();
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

    /// <summary>Metres from the line where the brake cues of the next lap fall, by the number of the corner. He drives his lap whatever he hears.</summary>
    private static Dictionary<int, float> Cues(TargetStage stage, TargetLap lap, float fuel = 40, CueKind kind = CueKind.Brake)
    {
        var (places, before) = (new Dictionary<int, float>(), TargetCue.None);
        stage.Drive(lap, fuel, metres =>
        {
            var cue = stage.Race.Target.Next;
            if (cue.IsAnother(before) && before.Kind == kind) places.TryAdd(before.Corner, metres);
            before = cue;
        });
        return places;
    }

    /// <summary>He drives like the coach, so he can do what the coach can.</summary>
    private static TargetStage LikeTheCoach(RaceSettings settings, TargetTurn[]? driver = null)
    {
        var (stage, luck) = (new TargetStage(perSecond: 30), new Random(1));
        stage.Race.Settings = settings;
        stage.Race.Target.Choose(Coach);
        for (var lap = 0; lap < 6; lap++) stage.Drive(TargetStage.Lap(TargetStage.Human(driver ?? Limit, luck, 0.1f)));
        return stage;
    }

    [Fact]
    public void At_once_like_the_target_means_its_place_and_earlier_when_the_car_needs_more_road_today()
    {
        var stage = LikeTheCoach(With(CuePace.LikeTheTarget));
        var normal = Cues(stage, Coach);
        Assert.Equal(Enumerable.Range(1, 9), normal.Keys.Order());
        // The next picture comes up to two metres later. He can only be told to brake too early, never too late.
        foreach (var (corner, place) in normal) Assert.InRange(Limit[corner - 1].Brakes - place, -2.6f, 6);
        // Seventy litres more in the tank than in the laps that he knows. For the shortest braking it is less than from one picture to the next.
        var heavy = Cues(stage, Coach, fuel: 110);
        foreach (var (corner, place) in heavy) Assert.InRange(normal[corner] - place, 0, 9);
        Assert.InRange(heavy.Average(cue => normal[cue.Key] - cue.Value), 1.5f, 6);
        // In a tow he comes three per cent faster to the first corner: six per cent more road.
        var speeds = Coach.Speed.Select((speed, step) => step * TargetLap.Step < Limit[0].Brakes ? speed * 1.03f : speed).ToArray();
        var seconds = new float[speeds.Length];
        for (var step = 1; step < seconds.Length; step++) seconds[step] = seconds[step - 1] + ((Coach.Seconds[step] - Coach.Seconds[step - 1]) * Coach.Speed[step] / speeds[step]);
        var tow = new TargetLap(Coach.Length, seconds, Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = speeds };
        Assert.InRange(normal[1] - Cues(stage, tow)[1], 5, 14);
    }

    /// <summary>The first drops, or a road that is still drying: nobody calls it wet, and it holds less than in the laps that are known.</summary>
    [Theory]
    [InlineData(CuePace.LikeTheTarget)]
    [InlineData(CuePace.StepByStep)]
    public void On_a_damp_road_the_sound_comes_earlier(CuePace pace)
    {
        var stage = LikeTheCoach(With(pace));
        var dry = Cues(stage, Coach);
        stage.Edit = frame => frame.Weather.Wetness = 2;
        foreach (var (corner, place) in Cues(stage, Coach)) Assert.InRange(dry[corner] - place, 1.5f, 20);
    }

    /// <summary>
    /// On every real track the target brakes with half the force somewhere, and there everybody does the same. That says nothing about
    /// the end of a long straight: whoever can do less there needs more road, from the first tick on.
    /// </summary>
    [Theory]
    [InlineData(CuePace.LikeTheTarget, 0.75f)]
    [InlineData(CuePace.LikeTheTarget, 0.85f)]
    // A beginner who does not dare to step on it.
    [InlineData(CuePace.LikeTheTarget, 0.5f)]
    [InlineData(CuePace.StepByStep, 0.75f)]
    [InlineData(CuePace.StepByStep, 0.5f)]
    public void Whoever_cannot_brake_as_hard_as_the_target_is_not_sent_too_deep_into_a_corner(CuePace pace, float ability)
    {
        var soft = Limit;
        foreach (var turn in new[] { 1, 5 }) soft = TargetStage.BrakesEarlier(soft, turn, 0.8f * (Limit[turn].Rolls - Limit[turn].Brakes));
        // Without a sound he brakes as early as his feet need it, and some metres more.
        TargetTurn[] own = [.. soft.Zip(Limit, (turn, limit) => turn with { Brakes = Math.Min(turn.Brakes, limit.Rolls - ((limit.Rolls - limit.Brakes) / ability)) - 6 })];
        var (stage, luck, wide) = (new TargetStage(perSecond: 30), new Random(3), new List<int>());
        stage.Race.Settings = With(pace);
        stage.Race.Target.Choose(TargetStage.Lap(soft));
        for (var lap = 0; lap < 14; lap++) wide.Add(stage.DriveByEar(TargetStage.Human(own, luck, 0.3f), () => 0.02f * luck.NextSingle(), ability: ability).Count(turn => float.IsPositiveInfinity(turn.Rolls)));
        // Step by step he comes to the place where it just does not work any more, and goes back from there.
        Assert.True(wide.Sum() <= (pace == CuePace.StepByStep ? 3 : 1), string.Join(" ", wide));
    }

    /// <summary>
    /// He brakes when it ticks, and only as hard as he needs to from there. Measured is then less than he can do, and if the next tick
    /// came earlier for it, he would need even less: it would creep away from the target lap by lap.
    /// </summary>
    [Fact]
    public void Whoever_brakes_no_harder_than_he_has_to_does_not_hear_the_ticks_earlier_and_earlier()
    {
        var stage = new TargetStage(perSecond: 30);
        stage.Race.Settings = With(CuePace.LikeTheTarget);
        stage.Race.Target.Choose(Coach);
        var early = new List<float>();
        for (var lap = 0; lap < 30; lap++) early.Add(stage.DriveByEar(Limit, () => 0).Zip(Limit, (own, his) => his.Brakes - own.Brakes).Max());
        Assert.All(early, metres => Assert.InRange(metres, -1, 4));
    }

    /// <summary>Whoever has the ticks everywhere waits for them everywhere.</summary>
    [Theory]
    [InlineData(CuePace.LikeTheTarget)]
    [InlineData(CuePace.StepByStep)]
    public void Every_braking_of_the_target_has_its_sound_also_two_in_one_corner(CuePace pace)
    {
        var coach = TargetStage.Lap(Twice());
        var (stage, luck) = (new TargetStage(perSecond: 30), new Random(1));
        stage.Race.Settings = With(pace);
        stage.Race.Target.Choose(coach);
        for (var lap = 0; lap < 5; lap++) stage.Drive(TargetStage.Lap(TargetStage.Human(Twice(), luck, 0.1f)));
        var places = Cues(stage, coach).Values.Order().ToList();
        var brakings = TargetBraking.In(coach);
        Assert.Equal(10, brakings.Length);
        Assert.Equal(brakings.Length, places.Count);
        foreach (var (braking, place) in brakings.Zip(places)) Assert.InRange((braking.From * TargetStage.Length) - place, -3, 12);
    }

    /// <summary>The time is lost at the first braking, and the second one is the corner's own.</summary>
    [Fact]
    public void A_corner_with_two_brakings_that_is_worth_it_has_both_sounds()
    {
        var (stage, luck) = (new TargetStage(perSecond: 30), new Random(1));
        stage.Race.Settings = With(everywhere: false);
        stage.Race.Target.Choose(TargetStage.Lap(Twice()));
        for (var lap = 0; lap < 8; lap++) stage.Drive(TargetStage.Lap(TargetStage.Human(Twice(earlier: 30), luck, 0.1f)));
        Assert.Equal([7], stage.Race.Target.Worst.Select(corner => corner.Corner.Number));
        var places = Cues(stage, TargetStage.Lap(Twice(earlier: 30)));
        Assert.Equal(2, places.Count);
        // The first one leads him from his place to that of the target, the second one he does like the target already.
        Assert.InRange(places.Values.Min(), Twice(earlier: 30)[6].Brakes - 6, Twice()[6].Brakes);
        Assert.InRange(places[7], 3470 - 8, 3470 + 3);
    }

    [Fact]
    public void Whoever_brakes_softly_in_one_corner_is_led_to_the_place_of_the_target_because_he_can_do_it_elsewhere()
    {
        var driver = TargetStage.BrakesEarlier(Limit, 2);
        var place = Cues(LikeTheCoach(With(CuePace.LikeTheTarget), driver), TargetStage.Lap(driver))[3];
        Assert.InRange(Limit[2].Brakes - place, -2.6f, 6);
        // Step by step he is asked for a little more than he does, and no further as long as he does not follow.
        Assert.InRange(Limit[2].Brakes - Cues(LikeTheCoach(With(), driver), TargetStage.Lap(driver))[3], 5, 12);
    }

    [Fact]
    public void Step_by_step_the_sound_leads_him_to_the_place_of_the_target_and_never_past_it()
    {
        var (stage, luck) = (new TargetStage(perSecond: 20), new Random(1));
        stage.Race.Settings = With();
        stage.Race.Target.Choose(Coach);
        var early = new List<float>();
        for (var lap = 0; lap < 18; lap++)
        {
            var driven = stage.DriveByEar(TargetStage.Human(TargetStage.BrakesEarlier(Limit, 2), luck, 0.4f), () => 0);
            early.Add(Limit[2].Brakes - driven[2].Brakes);
        }
        Assert.All(early.Take(4), metres => Assert.InRange(metres, 9, 21));
        Assert.All(early.TakeLast(5), metres => Assert.InRange(metres, -1.5f, 8));
        // Never by a leap that he would have to be afraid of.
        for (var lap = 5; lap < early.Count; lap++) Assert.InRange(early[lap - 1] - early[lap], -12, 9);
    }

    [Fact]
    public void Only_the_corners_that_cost_most_have_a_sound_when_he_wants_it_so()
    {
        var stage = LikeTheCoach(With(everywhere: false), TargetStage.SlowerInside(TargetStage.ThrottleLater(Limit, 7), 4));
        Assert.Equal([5, 8], stage.Race.Target.Worst.Select(corner => corner.Corner.Number).Order());
        Assert.Equal([5, 8], Cues(stage, Coach).Keys.Order());
        stage.Race.Settings = new RaceSettings();
        stage.Drive(Coach);
        Assert.Equal(TargetCue.None, stage.Race.Target.Next);
    }

    /// <summary>He learns to wait for the ticks. If they came in one lap and not in the next, he would wait for them and brake too late.</summary>
    [Fact]
    public void A_corner_that_has_a_sound_keeps_it_as_long_as_there_is_something_to_find()
    {
        var (lost, changes) = (0, new List<string>());
        for (var evening = 0; evening < 4; evening++)
        {
            var (stage, luck, before) = (new TargetStage(perSecond: 20), new Random(evening), Array.Empty<int>());
            stage.Race.Settings = With(everywhere: false);
            stage.Race.Target.Choose(Coach);
            // Two faults that are not large, and no lap like the other.
            var driver = TargetStage.ThrottleLater(TargetStage.SlowerInside(Limit, evening, 1.2f), evening + 4, 10);
            for (var lap = 0; lap < 16; lap++)
            {
                int[] now = [.. Cues(stage, TargetStage.Lap(TargetStage.Human(driver, luck))).Keys.Order()];
                // Three, and one that has just made room for another behind the line.
                Assert.InRange(now.Length, 0, 4);
                lost += before.Except(now).Count();
                before = now;
                changes.Add($"{evening}/{lap}: {string.Join(',', now)}");
            }
            // The faults themselves are among them.
            Assert.Contains(evening + 1, before);
        }
        Assert.True(lost <= 4, $"{lost} times a corner has lost its sound: {string.Join(" | ", changes)}");
    }

    [Fact]
    public void A_tone_for_the_throttle_does_not_fall_into_the_ticks_of_the_next_corner()
    {
        var places = Cues(LikeTheCoach(With(CuePace.LikeTheTarget, throttle: true)), Coach, kind: CueKind.Throttle);
        // Between the two corners of the chicane there is no time for both.
        Assert.Equal([1, 2, 3, 5, 6, 7, 8, 9], places.Keys.Order());
        foreach (var (corner, place) in places) Assert.InRange(place - Limit[corner - 1].Throttle, -2, 9);
    }
}
