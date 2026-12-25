using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What the driving analysis says about simulated laps, and about single moments made by hand, against what really happened.</summary>
public sealed class DrivingTests
{
    /// <summary>The simulated cars steer 13 to 1, are 3.1 m long between the axles and have their centre 1.5 m before the rear one.</summary>
    private const float Wheelbase = 3.1f, ToRear = 1.5f, Steering = 13 * Wheelbase;

    /// <summary>One simulated car that has been measured on an earlier evening.</summary>
    private static TrackEvening Measured(DemoScript script, double perSecond = 20, TrackShelf? shelf = null, DrivingTyreCurve? tyre = null)
    {
        shelf ??= new TrackShelf();
        var turn = new SlowTurn(ToRear, Steering, 60);
        shelf.Save(new KnowledgeKey("slip", script.Sim, Car: script.Field[0].Class.CarPath), new SlipDocument([turn, turn], "12.0", [], tyre?.Count ?? [], tyre?.Force ?? [], [], []), DrivingJson.Default.SlipDocument);
        var evening = new TrackEvening(script, shelf, perSecond);
        evening.Info = evening.Info with { PlayerCar = evening.Info.PlayerCar with { Wheelbase = Wheelbase } };
        return evening;
    }

    // ---- laps ----

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_sections_of_the_corners_add_up_to_the_lap(Sim sim)
    {
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp) with { Sim = sim });
        evening.RunLaps(5.2);
        var driving = evening.Race.Driving;
        var lap = evening.Race.Laps[0].All[^1];
        Assert.Equal(lap.Number, driving.LastLap!.Lap);
        Assert.Equal(Enumerable.Range(1, 11), driving.LastPasses.Select(pass => pass.Corner));
        Assert.All(driving.LastPasses, pass => Assert.Equal(lap.Number, pass.Lap));
        Assert.Equal(lap.Time, driving.LastPasses.Sum(pass => pass.Time), 0.06f);
        // Every lap once, after the lap itself is complete. We came just behind the line of the first one.
        var told = evening.Events.Where(happened => happened.Kind == RaceEventKind.LapAnalysed).ToArray();
        Assert.Equal([2, 3, 4, 5], told.Select(happened => happened.Lap));
        Assert.All(told, happened => Assert.True(happened.Number > evening.Events.First(other => other.Kind == RaceEventKind.LapCompleted && other.Lap == happened.Lap).Number));
    }

    [Fact]
    public void Braking_slowest_point_and_throttle_are_where_the_car_did_it()
    {
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp), perSecond: 30);
        evening.RunLaps(1.9);
        // The truth, read from the pedals of the third lap on the way to the first corner.
        var (brakes, slowest, speed, gear, opens) = (float.NaN, 0f, float.MaxValue, (sbyte)0, float.NaN);
        evening.RunLaps(3.2, frame =>
        {
            var place = frame.PlayerCar.LapFraction;
            if (frame.PlayerCar.LapsCompleted != 2 || place > 0.1f) return;
            if (float.IsNaN(brakes) && frame.Player.Brake > 0.05f) brakes = place;
            if (frame.Player.Speed < speed) (speed, slowest, gear) = (frame.Player.Speed, place, frame.Player.Gear);
            if (float.IsNaN(opens) && !float.IsNaN(brakes) && frame.Player.Throttle > 0.1f) opens = place;
        });
        var pass = evening.Race.Driving.LastPasses[0];
        var entry = evening.Race.Track.Corners[0].Entry;
        Assert.Equal((entry - brakes) * 5423, pass.BrakePoint, 3.0);
        Assert.Equal(speed, pass.ApexSpeed, 0.01f);
        Assert.Equal(gear, pass.Gear);
        Assert.Equal((opens - slowest) * 5423, pass.ThrottlePoint, 3.0);
        Assert.InRange(pass.PeakBrake, 0.9f, 1);
        Assert.False(pass.Traffic);
        // A corner that is taken flat out has no braking point.
        Assert.Equal((true, 0f), (float.IsNaN(evening.Race.Driving.LastPasses[1].BrakePoint), evening.Race.Driving.LastPasses[1].PeakBrake));
    }

    [Fact]
    public void Lost_time_is_found_in_the_corner_where_it_was_lost_and_only_there()
    {
        // From the fifth lap on the driver is 6% slower round the hairpin.
        var plant = new Plant(PlantKind.SlowPlace, 460, 9999, 0, 0.47f, 0.02f, 0.06f);
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp, plant));
        evening.RunLaps(3.2);
        Assert.All(evening.Race.Driving.LastPasses, pass => Assert.True(float.IsNaN(pass.Lost) || pass.Lost < 0.03f));
        evening.RunLaps(6.2);
        var (passes, truth) = (evening.Race.Driving.LastPasses, evening.Truth.PerLap(0, plant).Seconds);
        Assert.InRange(truth, 0.1f, 0.6f);
        Assert.Equal(truth, passes[5].Lost, 0.04f);
        Assert.All(passes.Where(pass => pass.Corner != 6), pass => Assert.InRange(pass.Lost, 0, 0.04f));
        var summary = evening.Race.Driving.Corners[5];
        // The corners are known since the third lap.
        Assert.Equal((6, 4, 0), (summary.Corner, summary.Passes, summary.Slides));
        Assert.Equal(passes[5].Lost, passes[5].Time - summary.BestTime, 0.001f);
        Assert.InRange(summary.TypicalLoss, 0, passes[5].Lost);
        Assert.InRange(summary.BrakePointSpread, 0, 3);
    }

    [Fact]
    public void A_car_ahead_other_weather_and_a_full_tank_are_not_compared_with_the_best_pass()
    {
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp));
        evening.RunLaps(4.2);
        var best = evening.Race.Driving.Corners[0].BestTime;
        // Somebody drives fifty metres ahead: whatever is quicker now is not the driver's own doing.
        evening.Edit = frame =>
        {
            frame.Cars[1] = frame.Cars[0] with { LapFraction = (frame.Cars[0].LapFraction + 0.009f) % 1 };
            frame.CarCount = 2;
        };
        evening.RunLaps(6.2);
        Assert.All(evening.Race.Driving.LastPasses, pass => Assert.True(pass.Traffic));
        Assert.Equal(best, evening.Race.Driving.Corners[0].BestTime, 0.02f);
        evening.Edit = frame => frame.Weather.Wetness = 4;
        evening.RunLaps(8.2);
        Assert.All(evening.Race.Driving.LastPasses, pass => Assert.True(float.IsNaN(pass.Lost)));
        Assert.Equal(2, evening.Race.Driving.Corners[0].Passes);
        // Dry again, but with a tank fuller than ever today.
        evening.Edit = frame => frame.Player.FuelLitres += 40;
        evening.RunLaps(10.2);
        Assert.All(evening.Race.Driving.LastPasses, pass => Assert.True(float.IsNaN(pass.Lost)));
    }

    [Fact]
    public void Laps_behind_the_safety_car_do_not_change_what_is_normal_in_a_corner()
    {
        // Five quick laps, then four at two thirds of the speed.
        var plant = new Plant(PlantKind.SlowPlace, 510, 9999, 0, 0, 1, 0.5f);
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp with { FuelPerLap = 0.1f }, plant), perSecond: 10);
        evening.RunLaps(5.2);
        var normal = evening.Race.Driving.Corners[5];
        Assert.InRange(normal.TypicalLoss, 0, 0.05f);
        evening.Edit = frame => frame.Flags = frame.SessionTime > 510 ? TrackFlags.Caution : frame.Flags;
        evening.RunLaps(9.2);
        Assert.True(evening.Race.Driving.LastPasses[5].Time > normal.TypicalTime * 1.4f);
        // Nobody loses time there, and everybody drives.
        Assert.All(evening.Race.Driving.LastPasses, pass => Assert.True(float.IsNaN(pass.Lost)));
        Assert.Equal(normal.TypicalTime, evening.Race.Driving.Corners[5].TypicalTime, 0.05f);
        Assert.InRange(evening.Race.Driving.Corners[5].TypicalLoss, 0, 0.05f);
    }

    [Fact]
    public void What_the_game_does_not_tell_stays_unknown()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        evening.RunLaps(3.2);
        var driving = evening.Race.Driving;
        var (lap, pass) = (driving.LastLap!, driving.LastPasses[0]);
        Assert.False(driving.Calibrated);
        Assert.All((float[])[driving.RearSlip, driving.FrontSlip, lap.Balance, lap.FrontOverSlip], value => Assert.True(float.IsNaN(value)));
        Assert.All((float[])[lap.AbsSeconds, lap.TractionControlSeconds, lap.KerbSeconds], value => Assert.True(float.IsNaN(value)));
        Assert.All((float[])[pass.BalanceMiddle, pass.AbsSeconds, pass.TractionControlSeconds, pass.KerbSeconds], value => Assert.True(float.IsNaN(value)));
        Assert.Equal((Trust.Unknown, Trust.Unknown, CarCheck.Unknown), (driving.Balance(CornerSpeed.Slow).Trust, driving.BestFrontSlip(CornerSpeed.Fast).Trust, driving.Health));
        // The same laps in a game that tells it. The simulated car brakes with ABS at full pedal.
        evening.Edit = frame =>
        {
            frame.Known |= KnownFacts.Abs | KnownFacts.TractionControl;
            Array.Fill(frame.Player.Ground, frame.PlayerCar.LapFraction is > 0.08f and < 0.085f ? GroundKind.Kerb : GroundKind.Road);
        };
        evening.RunLaps(5.2);
        (lap, pass) = (driving.LastLap!, driving.LastPasses[0]);
        Assert.True(lap.AbsSeconds > 3 && pass.AbsSeconds > 0.5f);
        Assert.Equal(0, lap.TractionControlSeconds);
        Assert.InRange(pass.KerbSeconds, 0.3f, 1.2f);
        Assert.Equal(pass.KerbSeconds, lap.KerbSeconds, 0.06f);
        Assert.InRange(lap.FullThrottle, 0.4f, 0.8f);
        Assert.InRange(lap.Braking, 0.08f, 0.25f);
        Assert.InRange(lap.Coasting, 0, 0.02f);
        Assert.InRange(lap.FuelUsed, 2.4f, 3);
    }

    [Fact]
    public void The_loss_against_the_class_is_where_the_car_is_slow()
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 5)], Player = 2, Noise = 0, Formation = 10, Plants = [new(PlantKind.SlowPlace, 0, 9999, 2, 0.4f, 0.1f, 0.05f)] };
        var evening = new TrackEvening(script);
        Assert.Empty(evening.Race.Driving.LossBySection());
        evening.RunLaps(3.2);
        var lost = evening.Race.Driving.LossBySection();
        Assert.Equal(20, lost.Count);
        Assert.Equal([8, 9], lost.Index().OrderByDescending(section => section.Item).Take(2).Select(section => section.Index).Order());
        Assert.InRange(lost[8] + lost[9], 0.3f, 1);
        // Car 0 is the quickest: against it the driver loses everywhere.
        Assert.True(evening.Race.Driving.LossBySection(0).Sum() > lost.Sum());
        Assert.Empty(evening.Race.Driving.LossBySection(99));
    }

    // ---- angles ----

    [Fact]
    public void Slip_angles_and_balance_are_those_of_the_car()
    {
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp), perSecond: 30);
        var checkedAt = 0;
        evening.RunLaps(2.3, frame =>
        {
            // In the middle of the first corner force and steering are steady.
            if (frame.PlayerCar.LapFraction is not (> 0.076f and < 0.081f) || !evening.Race.Driving.Calibrated || evening.Race.Session.Settling) return;
            var g = MathF.Abs(frame.Player.LatAccel) / 9.81f;
            Assert.Equal(float.RadiansToDegrees(0.018f * g), evening.Race.Driving.RearSlip, 0.15f);
            Assert.Equal(float.RadiansToDegrees(0.022f * g), evening.Race.Driving.FrontSlip, 0.15f);
            checkedAt++;
        });
        Assert.True(checkedAt > 15);
        evening.RunLaps(4.2);
        // The simulated car understeers by 0.23 degrees per g, in a left turn as in a right one, and corners with about 2 g.
        foreach (var pass in evening.Race.Driving.LastPasses.Where(pass => pass.Corner is 1 or 5)) Assert.InRange(pass.BalanceExit, 0.3f, 0.6f);
        var balance = evening.Race.Driving.Balance(CornerSpeed.Slow);
        Assert.Equal(Trust.Measured, balance.Trust);
        Assert.InRange(balance.Value, 0.25f, 0.55f);
    }

    /// <summary>A slow turn as a car makes it that rolls without slip.</summary>
    private static void Turn(DrivingCalibration calibration, ref double time, float speed, float yaw, int readings, float slip = 0, bool slipped = false)
    {
        var turning = new TraceSample { Speed = speed, Forward = speed, Side = (ToRear * yaw) - (slip * speed), Yaw = yaw, Steering = Steering * yaw / speed };
        for (var i = 0; i < readings; i++) calibration.Take(turning with { Time = time += 1 / 60.0 }, speed * yaw, slipped);
        for (var i = 0; i < 30; i++) calibration.Take(new TraceSample { Time = time += 1 / 60.0, Speed = 20, Forward = 20 }, 0, false);
    }

    [Fact]
    public void Two_slow_turns_measure_the_car_and_one_is_not_enough()
    {
        var calibration = new DrivingCalibration();
        var time = 0.0;
        Turn(calibration, ref time, 4, 0.5f, 70);
        Assert.False(calibration.IsDone);
        // Faster than 12 m/s, or while the car slides, the tyres slip: such turns say nothing.
        Turn(calibration, ref time, 14, 0.25f, 200, slip: 0.05f);
        Turn(calibration, ref time, 8, 0.4f, 200, slip: 0.3f, slipped: true);
        Assert.False(calibration.IsDone);
        Turn(calibration, ref time, 5, -0.4f, 60);
        Assert.True(calibration.IsDone);
        Assert.Equal(ToRear, calibration.Result.ToRear, 0.03f);
        Assert.Equal(Steering, calibration.Result.Steering, 0.8f);
        // A single wrong one among them changes nothing.
        Turn(calibration, ref time, 9, 0.4f, 40, slip: 0.03f);
        Assert.Equal(Steering, calibration.Result.Steering, 0.8f);
        Assert.Equal(ToRear, calibration.Result.ToRear, 0.03f);
    }

    [Fact]
    public void Another_steering_ratio_in_the_setup_is_measured_again()
    {
        static SetupSheet Setup(string ratio) => new("demogtp", "race", 1, new Dictionary<string, string> { ["Chassis/Front/SteeringRatio"] = ratio, ["Chassis/Front/ArbSize"] = "11.0" });
        // Measured on an earlier evening with a ratio of 12.
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp));
        evening.Run(10);
        Assert.True(evening.Race.Driving.Calibrated);
        evening.Info = evening.Info with { Setup = Setup("12.0") };
        evening.Run(12);
        Assert.True(evening.Race.Driving.Calibrated);
        evening.Info = evening.Info with { Setup = Setup("11.0") };
        evening.Run(14);
        Assert.False(evening.Race.Driving.Calibrated);
        Assert.True(float.IsNaN(evening.Race.Driving.FrontSlip));
    }

    // ---- the floor ----

    [Fact]
    public void A_ride_over_the_kerbs_does_not_make_us_deaf_for_the_floor()
    {
        var stage = new LapsStage(1) { Step = 0.02, Phase = SessionPhase.Racing };
        var driving = stage.Race.Driving;
        bool Hits(float pressed, float push, GroundKind ground, double seconds)
        {
            stage.Cockpit = player =>
            {
                (player.Speed, player.VertAccel) = (60, push);
                Array.Fill(player.ShockDeflection, pressed);
                Array.Fill(player.Ground, ground);
            };
            var hits = false;
            stage.Run(seconds, () => hits |= driving.Bottoming);
            return hits | driving.Bottoming;
        }
        // As a prototype really does it: 38 mm on the road, 48 mm when it lands behind the kerb.
        Assert.False(Hits(0.030f, 9.8f, GroundKind.Road, 10));
        Assert.False(Hits(0.048f, 32, GroundKind.Kerb, 0.1));
        Assert.False(Hits(0.047f, 30, GroundKind.Road, 0.1));
        Assert.False(Hits(0.030f, 9.8f, GroundKind.Road, 2));
        // A bump while the springs have room left is only a bump.
        Assert.False(Hits(0.020f, 28, GroundKind.Road, 0.04));
        Assert.False(Hits(0.030f, 9.8f, GroundKind.Road, 2));
        Assert.True(Hits(0.038f, 28, GroundKind.Road, 0.04));
    }

    // ---- slides ----

    private static List<(double From, double Until, float Place, float Peak, SlideCause Cause, bool Spin)> Slides(
        params (double Seconds, float Rear, float Steering, float Throttle, float Brake, bool Kerb)[] moments)
    {
        var watch = new DrivingSlides();
        watch.Reset();
        var normal = new int[3 * DrivingReview.SlipSteps];
        // On normal laps the rear slips 2 degrees, now and then 3: from about 4.5 on it slides.
        for (var speed = 0; speed < 3; speed++) (normal[(speed * DrivingReview.SlipSteps) + 8], normal[(speed * DrivingReview.SlipSteps) + 11]) = (900, 100);
        watch.Learn(normal);
        var (time, slides) = (0.0, new List<(double, double, float, float, SlideCause, bool)>());
        foreach (var (seconds, rear, steering, throttle, brake, kerb) in moments)
        {
            var sample = new TraceSample { Speed = 40, Throttle = throttle, Brake = brake, Marks = kerb ? TraceMarks.Kerb : 0 };
            for (var i = 0; i < seconds * 60; i++)
                if (watch.Take(sample with { Time = time += 1 / 60.0 }, rear, steering, 0.4f, out var slide)) slides.Add(slide);
        }
        return slides;
    }

    [Theory]
    [InlineData(1, 0, false, SlideCause.Power)]
    [InlineData(0, 0.5f, false, SlideCause.Braking)]
    [InlineData(0, 0, false, SlideCause.LiftOff)]
    [InlineData(1, 0, true, SlideCause.Kerb)]
    public void A_slide_is_told_with_the_reason_at_its_beginning(float throttle, float brake, bool kerb, SlideCause cause)
    {
        // Whatever the driver does to catch it, the reason is what he did when it began.
        var slide = Assert.Single(Slides((1, 2, 0.5f, throttle, brake, false), (0.1, 2, 0.5f, throttle, brake, kerb),
            (0.3, 7, 0.1f, throttle, brake, kerb), (0.2, 5, -0.2f, 0.2f, 0, false), (1, 2, 0.5f, 1, 0, false)));
        Assert.Equal((cause, 7, false), (slide.Cause, slide.Peak, slide.Spin));
        Assert.Equal(0.5, slide.Until - slide.From, 0.04);
    }

    [Fact]
    public void A_quick_change_of_direction_a_twitch_and_hard_cornering_are_no_slides_but_a_spin_is_one()
    {
        // The hands are already in the next bend while the car still turns: rear slip is small.
        Assert.Empty(Slides((1, 2, 0.5f, 1, 0, false), (0.7, 0.7f, -0.6f, 1, 0, false), (1, 2, 0.5f, 1, 0, false)));
        Assert.Empty(Slides((1, 2, 0.5f, 1, 0, false), (0.05, 6, 0.5f, 1, 0, false), (1, 2, 0.5f, 1, 0, false)));
        // Hard cornering up to the normal limit is no slide, steering against it at the same angle is.
        Assert.Empty(Slides((3, 3.8f, 0.5f, 1, 0, false), (1, 2, 0.5f, 1, 0, false)));
        Assert.Single(Slides((1, 3.8f, 0.5f, 1, 0, false), (0.4, 3.8f, -0.1f, 1, 0, false), (1, 2, 0.5f, 1, 0, false)));
        Assert.True(Assert.Single(Slides((1, 2, 0.5f, 1, 0, false), (0.5, 12, -0.4f, 1, 0, false), (1.5, 45, -1, 0, 1, false), (1, 1, 0, 1, 0, false))).Spin);
    }

    [Fact]
    public void A_slide_on_the_track_reaches_the_corner_the_lap_and_the_overlays()
    {
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp), perSecond: 30);
        evening.RunLaps(3.2);
        Assert.Empty(evening.Race.Driving.Slides);
        var busy = false;
        evening.Edit = frame =>
        {
            // The rear comes round by six degrees at the exit of the hairpin.
            if (frame.PlayerCar.LapFraction is > 0.486f and < 0.489f) frame.Player.SideSpeed += 0.1f * frame.Player.Speed;
        };
        evening.RunLaps(4.2, frame => busy |= frame.PlayerCar.LapFraction is > 0.487f and < 0.49f && evening.Race.Track.Load == 3);
        var slide = Assert.Single(evening.Race.Driving.Slides);
        Assert.Equal((4, 6, false), (slide.Lap, slide.Corner, slide.Spin));
        Assert.Equal(0.486f, slide.Fraction, 0.001f);
        Assert.InRange(slide.PeakAngle, 6, 9);
        Assert.True(busy);
        Assert.InRange(slide.Seconds, 0.3f, 1);
        Assert.Equal(1, evening.Race.Driving.LastLap!.Slides);
        Assert.Equal(slide.Seconds, evening.Race.Driving.LastLap.SlideSeconds, 0.05f);
        Assert.Equal(slide.Seconds, evening.Race.Driving.LastPasses[5].SlideSeconds, 0.05f);
        Assert.Equal(1, evening.Race.Driving.Corners[5].Slides);
        Assert.Equal(0, evening.Race.Driving.LastPasses[3].SlideSeconds);
    }

    // ---- too much wheel ----

    /// <summary>Readings of a tyre that grips best at an angle, at many speeds, as a car with wings has them.</summary>
    private static DrivingTyreCurve Tyre(float best, float farthest, float fall)
    {
        var (curve, random) = (new DrivingTyreCurve(), new Random(5));
        for (var i = 0; i < 6000; i++)
        {
            var (speed, angle) = (31 + (15 * random.NextSingle()), farthest * MathF.Sqrt(random.NextSingle()));
            // At high slip the car is slower: without comparing equal speeds that alone would look like a fall.
            speed -= angle;
            var grip = angle < best ? 1 - MathF.Pow((best - angle) / best, 2) : 1 - (fall * (angle - best));
            curve.Note(speed, angle, grip * (12 + (0.004f * speed * speed)) * (1 + (0.06f * (random.NextSingle() - 0.5f))));
        }
        var known = new DrivingTyreCurve();
        known.Add(curve);
        return known;
    }

    [Fact]
    public void The_best_front_angle_is_found_when_the_force_falls_behind_it()
    {
        Assert.Equal(4, Tyre(4, 7.5f, 0.04f).Best(CornerSpeed.Medium), 0.5f);
        Assert.Equal(3, Tyre(3, 6, 0.06f).Best(CornerSpeed.Medium), 0.5f);
        // No fall, or never seen beyond the best angle: nobody knows.
        Assert.True(float.IsNaN(Tyre(4, 7.5f, 0).Best(CornerSpeed.Medium)));
        Assert.True(float.IsNaN(Tyre(4, 4.3f, 0.04f).Best(CornerSpeed.Medium)));
        Assert.True(float.IsNaN(Tyre(4, 7.5f, 0.04f).Best(CornerSpeed.Fast)));
        // Before the car has been measured there are no angles: they are not zero.
        var unmeasured = new DrivingTyreCurve();
        unmeasured.Note(40, float.NaN, 20);
        Assert.Equal(0, unmeasured.Count.Sum());
    }

    [Fact]
    public void Too_much_wheel_in_a_corner_is_told_with_how_long_and_how_far()
    {
        const float more = 5;
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp), perSecond: 30, tyre: Tyre(4, 7.5f, 0.04f));
        evening.RunLaps(3.2);
        var (before, best) = (evening.Race.Driving.LastPasses[3], evening.Race.Driving.BestFrontSlip(CornerSpeed.Medium).Value);
        Assert.Equal((0, true), (before.FrontOverSlip, float.IsNaN(before.FrontOverAngle)));
        // On the way out of the fourth corner he turns the front wheels five degrees further than the corner needs.
        var (time, seconds, past) = (0.0, 0.0, new List<float>());
        evening.Edit = frame =>
        {
            if (frame.PlayerCar.LapFraction is > 0.34f and < 0.345f && frame.PlayerCar.LapsCompleted == 3)
            {
                frame.Player.Steering += MathF.Sign(frame.Player.Steering) * 13 * float.DegreesToRadians(more);
                seconds += frame.SessionTime - time;
                past.Add(float.RadiansToDegrees(0.022f * MathF.Abs(frame.Player.LatAccel) / 9.81f) + more - best);
            }
            time = frame.SessionTime;
        };
        evening.RunLaps(4.2);
        var pass = evening.Race.Driving.LastPasses[3];
        Assert.True(seconds > 0.4);
        Assert.Equal(seconds, pass.FrontOverSlip, 0.07);
        Assert.Equal(past.Average(), pass.FrontOverAngle, 0.4f);
        Assert.All(evening.Race.Driving.LastPasses.Where(other => other.Corner != 4), other => Assert.True(float.IsNaN(other.FrontOverAngle)));
    }

    [Theory]
    [InlineData("2026.12.23.01", Trust.Estimated)]
    [InlineData("2027.03.10.02", Trust.Unknown)]
    public void What_is_known_about_a_tyre_holds_through_patches_but_not_through_a_new_season(string now, Trust trust)
    {
        var (shelf, tyre) = (new TrackShelf(), Tyre(4, 7.5f, 0.04f));
        var known = new SlipDocument([], "", [], tyre.Count, tyre.Force, [], []) { GameBuild = "2026.12.16.02" };
        shelf.Save(new KnowledgeKey("slip", Sim.IRacing, Car: DemoScript.Gtp.CarPath), known, DrivingJson.Default.SlipDocument);
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        evening.Info = evening.Info with { GameBuild = now };
        evening.Run(12);
        Assert.Equal(trust, evening.Race.Driving.BestFrontSlip(CornerSpeed.Medium).Trust);
    }

    [Fact]
    public void Dry_tyres_in_the_rain_teach_nothing_about_dry_grip()
    {
        // At the same angle a wet road gives less: mixed with dry laps that would look like a tyre that gives up.
        var shelf = new TrackShelf();
        var evening = Measured(TrackEvening.Alone(DemoScript.Gtp) with { Weather = [new(0, 3, 0.2f)] }, shelf: shelf);
        evening.RunLaps(2.2);
        Assert.Equal('D', evening.Race.Laps[0].All[^1].Tyre);
        evening.Race.End();
        var known = shelf.Load(new KnowledgeKey("slip", Sim.IRacing, Car: DemoScript.Gtp.CarPath), DrivingJson.Default.SlipDocument)!;
        Assert.Equal(0, known.DryCount.Sum());
        Assert.True(known.WetCount.Sum() > 100);
    }

    // ---- damage ----

    [Theory]
    [InlineData(1, true)]
    [InlineData(0.3f, false)]
    public void Lost_top_speed_is_measured_after_a_contact_and_small_differences_are_not_claimed(float lost, bool claimed)
    {
        // The track is known from the evening before. The simulated cars gain far more speed from an empty tank than real ones: this one hardly drinks.
        var (shelf, thrifty) = (new TrackShelf(), DemoScript.Gtp with { FuelPerLap = 0.1f });
        var before = new TrackEvening(TrackEvening.Alone(thrifty), shelf);
        before.RunLaps(3.2);
        before.Race.End();
        var plant = new Plant(PlantKind.LostTopSpeed, 420, 9999, 0, Strength: lost);
        var evening = new TrackEvening(TrackEvening.Alone(thrifty, plant), shelf);
        evening.RunLaps(4);
        Assert.Equal(CarCheck.Unknown, evening.Race.Driving.Health);
        evening.Run(420);
        evening.Edit = frame => frame.Report(new GameReport(GameReportKind.Contact, 0, -1));
        evening.Run(evening.Truth.Time + 0.01);
        evening.Edit = null;
        var health = evening.Race.Driving.Health;
        Assert.Equal((5, 0, Trust.Unknown), (health.SinceLap, health.Laps, health.Trust));
        evening.RunLaps(8.2);
        health = evening.Race.Driving.Health;
        Assert.Equal((5, 3, Trust.Measured), (health.SinceLap, health.Laps, health.Trust));
        Assert.Equal(lost, health.TopSpeedLoss, 0.2f);
        Assert.Equal(claimed, health.TopSpeedLoss >= 0.6f);
        Assert.Equal(0, health.Pull, 0.2f);
        // The planted damage is there from the first metre of every straight, a dent works slowly: it costs less.
        if (claimed) Assert.InRange(health.SecondsPerLap / evening.Truth.PerLap(0, plant).Seconds, 0.3f, 1);
        else Assert.Equal(0, health.SecondsPerLap);
    }

    private static LapRecord LapOf(int number, LapMarks marks = 0, byte wetness = 1, float fuel = 50) => new(number, 100, marks, 0, 'D', wetness, 5, 5, 3, fuel, float.NaN, 30, 0);

    private static void Lap(DrivingHealth health, int number, float speed, float wind = 0, float fuel = 50, byte wetness = 1, int power = 0, LapMarks marks = 0, bool isFree = true) =>
        health.Take(LapOf(number, marks, wetness, fuel), [new(speed, 0.2f, 0, isFree), new(speed - 3, 0, 0, isFree), default], [wind, wind, wind], power, [0.5f, 0.5f, 0.5f]);

    [Fact]
    public void Whatever_else_makes_a_car_slower_does_not_count_as_damage()
    {
        var health = new DrivingHealth();
        health.Reset();
        for (var lap = 1; lap < 8; lap++) Lap(health, lap, 80 + (lap % 2 * 0.2f));
        health.Contact(9);
        // This one ended before the contact and is only looked at now.
        Lap(health, 8, 80);
        for (var lap = 10; lap < 14; lap++)
        {
            Lap(health, lap, 78, isFree: false);
            Lap(health, lap, 78, wind: 4);
            Lap(health, lap, 78, fuel: 88);
            Lap(health, lap, 78, wetness: 4);
            Lap(health, lap, 78, marks: LapMarks.First);
            Lap(health, lap, 78, marks: LapMarks.OffTrack);
        }
        for (var lap = 14; lap < 18; lap++) Lap(health, lap, 78, power: 1);
        Assert.Equal((9, 0, Trust.Unknown), (health.Check.SinceLap, health.Check.Laps, health.Check.Trust));
        // Back to the old setting: this lap was driven with both.
        Lap(health, 18, 78);
        Lap(health, 19, 78);
        Lap(health, 20, 78);
        Assert.Equal((2, Trust.Unknown), (health.Check.Laps, health.Check.Trust));
        Lap(health, 21, 78);
        Assert.Equal((Trust.Measured, 2.1f, 1.05f), (health.Check.Trust, health.Check.TopSpeedLoss, health.Check.SecondsPerLap), Nearly);
        // A second contact: the car was already slow, and that is not forgotten.
        health.Contact(23);
        for (var lap = 24; lap < 27; lap++) Lap(health, lap, 77);
        Assert.Equal((23, 3, Trust.Measured), (health.Check.SinceLap, health.Check.Laps, health.Check.Trust));
        Assert.Equal(3.1f, health.Check.TopSpeedLoss, 0.11f);
        // After a stop it may have been repaired: measured again.
        health.Stopped();
        Assert.Equal((23, 0, Trust.Unknown), (health.Check.SinceLap, health.Check.Laps, health.Check.Trust));
        for (var lap = 28; lap < 31; lap++) Lap(health, lap, 80.1f);
        Assert.Equal((Trust.Measured, 0f, 0f), (health.Check.Trust, health.Check.TopSpeedLoss, health.Check.SecondsPerLap), Nearly);
    }

    [Fact]
    public void The_longest_straight_decides_and_only_a_real_straight_shows_a_bent_car()
    {
        var health = new DrivingHealth();
        health.Reset();
        // The longest one ends in a bend. How fast the car is on the other one also depends on the corner before it.
        void Drive(int lap, float shorter, float steering) => health.Take(LapOf(lap), [new(80, float.NaN, 0, true), new(shorter, steering, 0, true), default], [0, 0, 0], 0, [0.5f, 0.5f, 0.5f]);
        for (var lap = 1; lap < 6; lap++) Drive(lap, 70, 1);
        health.Contact(6);
        for (var lap = 7; lap < 10; lap++) Drive(lap, 68, 4);
        Assert.Equal((Trust.Measured, 0f, 3f), (health.Check.Trust, health.Check.TopSpeedLoss, health.Check.Pull), Nearly);
        // A car that pulls to one side is no measure for the next contact.
        health.Contact(10);
        for (var lap = 11; lap < 14; lap++) Drive(lap, 68, 4);
        Assert.Equal((Trust.Measured, 0f, 3f), (health.Check.Trust, health.Check.TopSpeedLoss, health.Check.Pull), Nearly);
    }

    [Fact]
    public void A_harmless_contact_is_no_damage_hours_later_when_the_air_has_changed()
    {
        var health = new DrivingHealth();
        health.Reset();
        for (var lap = 1; lap < 9; lap++) Lap(health, lap, 80);
        health.Contact(9);
        for (var lap = 10; lap < 100; lap++)
        {
            Lap(health, lap, 80 - (lap * 0.02f));
            if (lap % 30 == 0) health.Stopped();
        }
        Assert.Equal((9, Trust.Measured, 0f), (health.Check.SinceLap, health.Check.Trust, health.Check.SecondsPerLap));
        // The next one is measured against the laps just before it.
        health.Contact(100);
        for (var lap = 101; lap < 105; lap++) Lap(health, lap, 77);
        Assert.Equal((Trust.Measured, 1.1f, 0.55f), (health.Check.Trust, health.Check.TopSpeedLoss, health.Check.SecondsPerLap), Nearly);
    }

    private static readonly IEqualityComparer<(Trust, float, float)> Nearly =
        EqualityComparer<(Trust, float, float)>.Create((a, b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) < 0.11f && Math.Abs(a.Item3 - b.Item3) < 0.11f);

    // ---- the race thread ----

    [Fact]
    public void On_ordinary_frames_nothing_is_allocated_and_whole_laps_are_left_to_the_background()
    {
        // The false bytes that Garbage.AssertNone tells about come at any moment, those of the code at the same one of every
        // evening: like this even one allocation per lap is found.
        var moments = MomentsWithGarbage();
        if (moments.Count > 0) moments.IntersectWith(MomentsWithGarbage());
        Assert.Empty(moments);
    }

    private static HashSet<double> MomentsWithGarbage()
    {
        var moments = new HashSet<double>();
        var jobs = new Queue<Action>();
        var race = new RaceState(NoKnowledge.Instance, new Later(jobs));
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 12)], Player = 3, Formation = 10 });
        var (ordinary, seen, quiet) = (0, 0L, 0);
        simulator.RunUntil(420, 1 / 20.0, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            // A lap that ends somewhere is no ordinary moment, and what it started may arrive in the next one.
            quiet = race.Events.LastNumber != seen || jobs.Count > 0 ? 0 : quiet + 1;
            seen = race.Events.LastNumber;
            while (jobs.TryDequeue(out var job)) job();
            if (quiet < 3 || simulator.Time < 120) return;
            // The same car a moment later, now for these two alone.
            ref var me = ref frame.PlayerCar;
            frame.SessionTime += 0.02;
            (me.SeenAt, me.LapFraction) = (frame.SessionTime, (me.LapFraction + (0.02f * me.Speed / race.Track.Length)) % 1);
            var before = GC.GetAllocatedBytesForCurrentThread();
            race.Track.Update();
            race.Driving.Update();
            if (GC.GetAllocatedBytesForCurrentThread() != before) moments.Add(simulator.Time);
            ordinary++;
        });
        Assert.True(ordinary > 5000 && race.Track.Ready && race.Driving.LastPasses.Count == 11);
        return moments;
    }

    private sealed class Later(Queue<Action> jobs) : Util.IWorker
    {
        public void Run(Action job) => jobs.Enqueue(job);
    }

    // ---- the games ----

    /// <summary>The same drive straight from the simulator and through the memory of the game: a wrong sign, unit or clock on the way would move the corners or spoil the measuring of the car.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Through_the_real_reader_the_track_and_the_car_are_learned_as_well(Sim sim)
    {
        const double step = 1 / 20.0;
        // On the first lap he creeps round two tight bends, as in a pit lane: there the car is measured.
        var script = TrackEvening.Alone(DemoScript.Gtp, new(PlantKind.SlowPlace, 0, 130, 0, 0.475f, 0.008f, 6), new(PlantKind.SlowPlace, 0, 130, 0, 0.641f, 0.008f, 6)) with { Sim = sim };
        var direct = new TrackEvening(script, perSecond: 1 / step);
        var (iRacing, engine) = sim == Sim.IRacing ? (new IRacingEvening(script, new FakeIRacing(8)), null) : ((IRacingEvening?)null, new FakeGame(sim));
        var (simulator, truth, read) = (new RaceSimulator(script), new Frame(), iRacing?.Race ?? new RaceState(NoKnowledge.Instance));
        var (compared, farthest) = (0, 0f);
        for (var i = 0; direct.Truth.Distance(0) < 3.2; i++)
        {
            direct.Run(direct.Truth.Time + (step / 2));
            if (engine is null) iRacing!.Step(step);
            else ThroughTheEngine(i);
            var (a, b) = (direct.Race.Driving, read.Driving);
            if (float.IsNaN(a.RearSlip) || float.IsNaN(b.RearSlip) || float.IsNaN(a.FrontSlip)) continue;
            compared++;
            farthest = Math.Max(farthest, Math.Max(MathF.Abs(a.RearSlip - b.RearSlip), MathF.Abs(a.FrontSlip - b.FrontSlip)));
        }
        Assert.True(read.Driving.Calibrated && compared > 4000, $"{compared}");
        Assert.InRange(farthest, 0, 0.05f);
        Assert.Equal((true, 11, 400), (read.Track.Ready, read.Track.Corners.Count, read.Track.Outline.Count));
        foreach (var (one, other) in direct.Race.Track.Corners.Zip(read.Track.Corners))
        {
            Assert.Equal((one.Left, one.Slows), (other.Left, other.Slows));
            Assert.Equal((one.BrakingStart, one.Entry, one.Exit), (other.BrakingStart, other.Entry, other.Exit), Close);
        }
        foreach (var (one, other) in direct.Race.Driving.LastPasses.Zip(read.Driving.LastPasses, (one, other) => (one, other)))
        {
            Assert.Equal((one.Corner, one.Lap, one.Gear), (other.Corner, other.Lap, other.Gear));
            Assert.Equal(one.Time, other.Time, 0.1f);
            Assert.Equal(one.BrakePoint, other.BrakePoint, 8f);
        }
        var (lap, own) = (direct.Race.Driving.LastLap!, read.Driving.LastLap!);
        Assert.Equal((lap.FullThrottle, lap.Braking, lap.Coasting), (own.FullThrottle, own.Braking, own.Coasting), Close);
        Assert.Equal(lap.FuelUsed, own.FuelUsed, 0.01f);
        // rFactor 2 does not tell when the ABS works.
        Assert.Equal(sim == Sim.RFactor2, float.IsNaN(own.AbsSeconds));

        void ThroughTheEngine(int i)
        {
            simulator.Step(step, truth);
            engine.Show(simulator, truth);
            engine.Now += step;
            if (i % 4 == 0) engine.WriteTiming();
            engine.WriteInstruments();
            if (engine.Reader.Read(engine.Frame) != Games.ReadResult.Fresh) return;
            engine.Frame.Clock = engine.Now;
            read.Update(engine.Frame, engine.Reader.Info);
        }
    }

    private static readonly IEqualityComparer<(float, float, float)> Close =
        EqualityComparer<(float, float, float)>.Create((a, b) => Math.Abs(a.Item1 - b.Item1) < 0.002f && Math.Abs(a.Item2 - b.Item2) < 0.002f && Math.Abs(a.Item3 - b.Item3) < 0.002f);

    // ---- kept for next time ----

    [Fact]
    public void A_car_that_was_measured_once_is_known_next_time_on_any_track()
    {
        var shelf = new TrackShelf();
        var first = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        var slow = 0;
        // Leaves its box twice, round a tight turn at walking pace.
        first.Edit = frame =>
        {
            if (frame.PlayerCar.LapFraction is not (> 0.2f and < 0.22f)) return;
            slow++;
            var player = frame.Player;
            (player.Speed, player.ForwardSpeed, player.YawRate, player.SideSpeed, player.Steering, player.LatAccel) = (5, 5, 0.4f, ToRear * 0.4f, Steering * 0.08f, 2);
        };
        first.RunLaps(3.2);
        Assert.True(slow > 60 && first.Race.Driving.Calibrated);
        first.Race.End();
        var other = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Track = TrackTests.Small }, shelf);
        other.Info = other.Info with { Track = other.Info.Track with { Key = "small-park" } };
        other.Run(12);
        Assert.True(other.Race.Driving.Calibrated);
        Assert.False(other.Race.Track.Ready);
    }
}
