using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>The learned track against the track that the simulated cars really drive on.</summary>
public sealed class TrackTests
{
    private const float Metres = 5423;

    private static void AssertBends(TrackModel track)
    {
        var bends = DemoTrack.Default.Bends;
        Assert.Equal(bends.Count, track.Corners.Count);
        for (var i = 0; i < bends.Count; i++)
        {
            var (corner, bend) = (track.Corners[i], bends[i]);
            Assert.Equal((i + 1, i + 1, bend.Radius > 0), (corner.Number, corner.Official, corner.Left));
            Assert.InRange(corner.Entry * Metres, (bend.Start * Metres) - 30, (bend.Start * Metres) + 30);
            Assert.InRange(corner.Apex * Metres, bend.Start * Metres, (bend.Start * Metres) + bend.Length);
            Assert.InRange(corner.Exit, corner.Apex, corner.Apex + 0.03f);
            Assert.InRange(corner.BrakingStart, corner.Entry - 0.03f, corner.Apex);
        }
    }

    [Fact]
    public void Every_corner_is_found_where_it_is_and_the_first_lap_is_only_a_draft()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        var track = evening.Race.Track;
        evening.RunLaps(0.9);
        Assert.Empty(track.Corners);
        Assert.Equal(PlaceKind.Share, track.PlaceAt(0.3f).Kind);
        evening.RunLaps(1.2);
        Assert.False(track.Ready);
        Assert.Equal(11, track.Corners.Count);
        Assert.Equal(400, track.Outline.Count);
        // Nobody has confirmed the count yet: a number could still be wrong.
        Assert.Equal((PlaceKind.Share, 0), (track.PlaceAt(track.Corners[4].Apex).Kind, track.PlaceAt(track.Corners[4].Apex).Turn));
        Assert.False(float.IsNaN(track.SecondsToBraking));
        evening.RunLaps(3.1);
        Assert.True(track.Ready);
        AssertBends(track);
        var speed = DemoTrack.Default.SpeedOf(DemoScript.Gtp);
        // A full tank makes the car a little slower than the track allows.
        Assert.All(track.Corners, corner => Assert.InRange(corner.ApexSpeed / DemoTrack.Default.At(speed, corner.Apex), 0.96f, 1.01f));
    }

    [Fact]
    public void Corners_keep_their_numbers_from_evening_to_evening_and_from_car_to_car()
    {
        var shelf = new TrackShelf();
        var first = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        first.RunLaps(3.1);
        var learned = first.Race.Track.Corners;
        first.RunLaps(5.1);
        Assert.Equal(learned.Select(corner => (corner.Number, corner.Entry)), first.Race.Track.Corners.Select(corner => (corner.Number, corner.Entry)));
        first.Race.End();

        // The same car knows at once where it brakes; the other one knows the corners and learns its own braking points.
        var second = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        second.Run(20);
        Assert.True(second.Race.Track.Ready);
        AssertBends(second.Race.Track);
        Assert.True(second.Race.Track.SecondsToBraking > 0);
        Assert.Equal(400, second.Race.Track.Outline.Count);

        var other = new TrackEvening(TrackEvening.Alone(DemoScript.Gt3), shelf);
        other.Run(20);
        Assert.True(other.Race.Track.Ready);
        Assert.True(float.IsNaN(other.Race.Track.SecondsToBraking));
        var before = other.Race.Track.Corners;
        other.RunLaps(2.1);
        AssertBends(other.Race.Track);
        Assert.NotEqual(before[0].BrakingStart, other.Race.Track.Corners[0].BrakingStart);
        Assert.True(other.Race.Track.Corners[0].ApexSpeed < before[0].ApexSpeed);
    }

    [Fact]
    public void One_clean_lap_is_enough_for_the_next_session_and_an_unclean_one_is_not()
    {
        var shelf = new TrackShelf();
        var practice = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        practice.RunLaps(1.2);
        practice.Race.End();
        Assert.Null(shelf.Load(new KnowledgeKey("lap-dry", Sim.IRacing, "demo-park", DemoScript.Gtp.CarPath), TrackJson.Default.PaceDocument));
        var qualifying = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        qualifying.Run(20);
        // The shape of the way out of the pits is good enough for a map, its corners are not.
        Assert.Equal((false, 0, 400), (qualifying.Race.Track.Ready, qualifying.Race.Track.Corners.Count, qualifying.Race.Track.Outline.Count));
        qualifying.RunLaps(2.1);
        Assert.False(qualifying.Race.Track.Ready);
        qualifying.Race.End();
        var race = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        race.Run(20);
        Assert.True(race.Race.Track.Ready);
        AssertBends(race.Race.Track);
    }

    [Fact]
    public void A_track_that_was_rebuilt_is_learned_anew()
    {
        var shelf = new TrackShelf();
        var before = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Track = new DemoTrack("Demo Park", Metres, new Bend(0.1f, 90, 45), new Bend(0.3f, 90, 50), new Bend(0.6f, 100, -60), new Bend(0.8f, 80, 40)) }, shelf);
        before.RunLaps(3.1);
        Assert.Equal(4, before.Race.Track.Corners.Count);
        before.Race.End();
        var now = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        now.RunLaps(2.1);
        Assert.Equal(4, now.Race.Track.Corners.Count);
        now.RunLaps(3.1);
        AssertBends(now.Race.Track);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void The_outline_is_closed_and_has_the_true_shape(Sim sim)
    {
        var evening = new TrackEvening(DemoScript.Dry with { Sim = sim, Field = [(DemoScript.Gtp, 3)], Player = 1, Formation = 10 });
        evening.RunLaps(1.2);
        var (shape, truth) = (evening.Race.Track.Outline, evening.Truth);
        Assert.Equal(400, shape.Count);
        var start = truth.PointAt(0);
        for (var i = 0; i < shape.Count; i++)
        {
            var (x, y) = truth.PointAt(i / 400f);
            Assert.InRange(MathF.Sqrt(MathF.Pow(shape[i].X - (x - start.X), 2) + MathF.Pow(shape[i].Y - (y - start.Y), 2)), 0, 8);
        }
        Assert.InRange(MathF.Sqrt((shape[399].X * shape[399].X) + (shape[399].Y * shape[399].Y)), 5, 25);
        // The first straight leads north, the third corner of the lap is behind a long way to the east.
        Assert.Equal(0, MathF.Sin(evening.Race.Track.DirectionAt(0.02f)), 0.1f);
        Assert.Equal(1, MathF.Sin(evening.Race.Track.DirectionAt(0.12f)), 0.1f);
    }

    [Theory]
    [InlineData(Sim.IRacing, 20, 4)]
    [InlineData(Sim.IRacing, 2, 12)]
    [InlineData(Sim.LeMansUltimate, 20, 12)]
    public void The_pit_lane_begins_and_ends_where_the_cars_drive_in_and_out(Sim sim, double rate, double metres)
    {
        var evening = new TrackEvening(new DemoScript { Sim = sim, Track = new DemoTrack("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45)), Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 4)], Formation = 10, RaceSeconds = 260, FuelAtStart = 0.14f, Player = 1 }, perSecond: rate);
        evening.Run(20);
        Assert.True(float.IsNaN(evening.Race.Track.PitEntry));
        evening.Run(240);
        Assert.Equal(0.955 * 2200, evening.Race.Track.PitEntry * 2200, metres);
        Assert.Equal(0.035 * 2200, evening.Race.Track.PitExit * 2200, metres);
    }

    [Fact]
    public void A_towed_car_and_a_single_wrong_flag_move_no_pit_line()
    {
        var stage = new LapsStage(3);
        stage.Phase = SessionPhase.Racing;
        stage.Run(8);
        stage.Stop(0, 0);
        stage.Run(1);
        var (entry, exit) = (stage.Race.Track.PitEntry, stage.Race.Track.PitExit);
        Assert.Equal((0.95, 0.05), (entry, exit), Near);
        // Towed: it stands in its box from one moment to the next.
        (stage.Cars[1].Distance, stage.Cars[1].Spot, stage.Cars[1].OnPitRoad, stage.Cars[1].Stands) = (Math.Floor(stage.Cars[1].Distance) + 1.02, TrackSpot.PitStall, true, true);
        stage.Run(1);
        // Online the flag of a car can come at any place.
        stage.Cars[2].OnPitRoad = true;
        stage.Run(1);
        stage.Cars[2].OnPitRoad = false;
        stage.Run(1);
        Assert.Equal((entry, exit), (stage.Race.Track.PitEntry, stage.Race.Track.PitExit));
    }

    private static readonly IEqualityComparer<(double, double)> Near = EqualityComparer<(double, double)>.Create((a, b) => Math.Abs(a.Item1 - b.Item1) < 0.002 && Math.Abs(a.Item2 - b.Item2) < 0.002);

    [Fact]
    public void Official_numbers_come_from_the_list_of_the_circuit_or_not_at_all()
    {
        // The long and the short way round Watkins Glen, as real cars drive it: metres, degrees.
        (float At, float Degrees)[] driven = [(338, -93), (703, -58), (933, 29), (1212, -17), (2298, -146), (2753, 143), (3267, -171), (3961, -121), (4285, 129), (4709, 78), (4983, -90)];
        var bends = driven.Select(bend => new RoadBend((int)((bend.At - 40) / 5), (int)(bend.At / 5), (int)((bend.At + 40) / 5), bend.Degrees)).ToArray();
        var known = TrackTurns.Of(Sim.IRacing, new TrackInfo { Key = "iracing-435" });
        Assert.Equal(Enumerable.Range(1, 11), TrackTurns.Fit(known, bends, 5).Select(turn => turn!.Value.Number));
        // One long corner that stands for two turns gets the last one, and a small extra kink gets nothing.
        var (left, right) = (new KnownTurn(1, true, false, ""), new KnownTurn(2, false, false, ""));
        KnownTurn[] turns = [left, right, right with { Number = 3 }, left with { Number = 4, Easy = true }, right with { Number = 5 }];
        RoadBend[] four = [new(10, 15, 20, 90), new(40, 50, 70, -160), new(90, 92, 95, 9), new(200, 210, 220, -80)];
        Assert.Equal([1, 3, 4, 5], TrackTurns.Fit(turns, four, 5).Select(turn => turn?.Number));
        // Another track, or a corner that nobody has driven: no number rather than a wrong one.
        Assert.Empty(TrackTurns.Fit(turns, [four[0], four[3]], 5));
        Assert.Empty(TrackTurns.Fit(TrackTurns.Of(Sim.LeMansUltimate, new TrackInfo { Name = "Autodromo Nazionale Monza" }), bends, 5));
        Assert.Empty(TrackTurns.Of(Sim.IRacing, new TrackInfo { Key = "iracing-99999" }));
        Assert.Equal(19, TrackTurns.Of(Sim.LeMansUltimate, new TrackInfo { Name = "circuit de spa-francorchamps" }).Length);
    }

    [Fact]
    public void Without_a_certain_number_a_place_is_a_share_of_the_lap_or_has_the_drivers_name()
    {
        var shelf = new TrackShelf();
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        evening.Info = evening.Info with { Track = evening.Info.Track with { TurnCount = 12 } };
        evening.RunLaps(3.1);
        var track = evening.Race.Track;
        var corner = track.Corners[5];
        Assert.Equal((0, PlaceKind.Share, ""), (corner.Official, track.PlaceAt(corner.Apex).Kind, track.PlaceAt(corner.Apex).Name));
        track.Rename(6, "  the bus\n stop ");
        Assert.Equal(new Place(PlaceKind.Turn, 0, "the bus stop", corner.Apex), track.PlaceAt(corner.Apex));
        var behind = track.Corners[5].Exit + 0.01f;
        Assert.Equal(new Place(PlaceKind.StraightAfterTurn, 0, "the bus stop", behind), track.PlaceAt(behind));
        track.Rename(99, "nowhere");
        // The name is there next time, also when the PC was switched off in the middle of the session.
        var next = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        next.Run(20);
        Assert.Equal("the bus stop", next.Race.Track.Corners[5].Name);
        Assert.Equal(new Place(PlaceKind.Turn, 6, "the bus stop", corner.Apex), next.Race.Track.PlaceAt(corner.Apex));
        next.Race.Track.Rename(6, "");
        Assert.Equal(new Place(PlaceKind.Turn, 6, "", corner.Apex), next.Race.Track.PlaceAt(corner.Apex));
    }

    [Fact]
    public void A_place_belongs_to_its_corner_from_the_braking_point_and_a_loss_on_the_straight_to_the_corner_before()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        evening.RunLaps(3.1);
        var track = evening.Race.Track;
        var (first, last) = (track.Corners[0], track.Corners[^1]);
        Assert.Same(first, track.CornerAt(first.BrakingStart + 0.001f));
        Assert.Null(track.CornerAt(first.BrakingStart - 0.002f));
        // Across the line it is still the last corner that costs.
        Assert.Same(last, track.CornerBefore(0.01f));
        Assert.Same(first, track.CornerBefore(first.Exit + 0.02f));
        Assert.Equal((PlaceKind.StraightAfterTurn, 11), (track.PlaceAt(0.01f).Kind, track.PlaceAt(0.01f).Turn));
        Assert.Equal(PlaceKind.Unknown, track.PlaceAt(float.NaN).Kind);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_next_braking_and_the_calm_before_it_are_forecast_right(Sim sim)
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Sim = sim });
        var track = evening.Race.Track;
        evening.RunLaps(3.1);
        var asked = new List<(double At, float ToBraking, bool MayTalk)>();
        var (braking, checkedCalls, talked) = (false, 0, 0);
        evening.RunLaps(4.1, frame =>
        {
            var now = frame.Player.Brake > 0.1f;
            if (now && !braking)
            {
                foreach (var (at, forecast, mayTalk) in asked)
                {
                    // Two corners are flat out, and a corner taken without brakes is none of these.
                    Assert.Equal(frame.SessionTime - at, forecast, 0.3 + (0.02 * forecast));
                    if (mayTalk) Assert.True(frame.SessionTime - at > 3 + 1.2, $"a call of three seconds would have ended {frame.SessionTime - at - 3:F1} s before braking");
                    checkedCalls++;
                }
                asked.Clear();
            }
            if (now) Assert.Equal(0, track.SecondsToBraking);
            else if (track.Zone == TrackZone.Straight) asked.Add((frame.SessionTime, track.SecondsToBraking, track.NextQuiet(3).StartsIn == 0));
            braking = now;
            if (track.NextQuiet(3) is not { StartsIn: 0 } calm) return;
            talked++;
            Assert.False(track.Busy);
            Assert.True(calm.Seconds >= 3);
        });
        Assert.True(checkedCalls > 500 && talked > 200, $"{checkedCalls} forecasts, {talked} moments to talk");
        Assert.InRange(track.NextQuiet(4).StartsIn, 0, 60);
        Assert.Equal(QuietStretch.Unknown, track.NextQuiet(60));
    }

    [Fact]
    public void In_the_pit_lane_and_without_a_driver_nothing_is_promised()
    {
        var shelf = new TrackShelf();
        var first = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        first.RunLaps(3.1);
        first.Race.End();
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { FuelAtStart = 0.09f }, shelf);
        var (track, inLane) = (evening.Race.Track, 0);
        evening.RunLaps(2.5, frame =>
        {
            if (!frame.PlayerCar.OnPitRoad || track.Zone == TrackZone.Unknown) return;
            inLane++;
            Assert.Equal((TrackZone.PitLane, true, true), (track.Zone, float.IsNaN(track.SecondsToBraking), float.IsNaN(track.NextQuiet(2).StartsIn)));
        });
        Assert.True(inLane > 100);
        evening.Edit = frame => frame.Player.Driving = false;
        evening.Run(evening.Truth.Time + 1);
        Assert.Equal((TrackZone.Unknown, (byte)0, false, true, true), (track.Zone, track.Load, track.Busy, float.IsNaN(track.SecondsToBraking), float.IsNaN(track.SecondsSinceExit)));
        Assert.True(track.Ready);
    }

    [Fact]
    public void In_the_rain_the_lap_is_learned_again_and_the_dry_one_comes_back()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Weather = [new(0, 1, 0), new(230, 5, 0.5f)] });
        var track = evening.Race.Track;
        evening.Run(229);
        var (dry, corners) = (track.Pace!.Lap, track.Corners);
        evening.Run(232);
        // Nobody knows yet where he brakes in the rain. The dry lap still helps, with a second of caution.
        Assert.Null(track.Pace);
        Assert.InRange(track.SecondsToBraking, 0, 40);
        evening.Edit = frame => frame.Weather.Wetness = 1;
        evening.Run(evening.Truth.Time + 0.05);
        var asIfDry = track.SecondsToBraking;
        evening.Edit = null;
        evening.Run(evening.Truth.Time + 0.05);
        Assert.InRange(asIfDry - track.SecondsToBraking, 0.5f, 1.6f);
        evening.Run(500);
        Assert.InRange(track.Pace!.Lap / dry, 1.08f, 1.35f);
        Assert.Equal(corners.Select(corner => corner.Entry), track.Corners.Select(corner => corner.Entry));
        evening.Edit = frame => (frame.Weather.Wetness, frame.PlayerCar.Tyre) = (2, 'D');
        evening.Run(501);
        Assert.Equal(dry, track.Pace!.Lap);
    }

    [Fact]
    public void Holes_spins_and_laps_through_the_pits_teach_nothing()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        var track = evening.Race.Track;
        // The connection is gone for a second on every lap, once by the clock and once by the car itself.
        evening.Edit = frame => frame.Player.Driving = frame.PlayerCar.LapFraction is not (> 0.5f and < 0.52f);
        evening.RunLaps(3.1);
        Assert.Equal((false, 0, 0), (track.Ready, track.Corners.Count, track.Outline.Count));
        // In a spin the car turns where the road does not.
        evening.Edit = frame =>
        {
            if (frame.PlayerCar.LapFraction is > 0.3f and < 0.31f) (frame.Player.ForwardSpeed, frame.Player.SideSpeed, frame.Player.YawRate) = (10, frame.Player.Speed, 3);
        };
        evening.RunLaps(5.1);
        Assert.Equal((false, 0), (track.Ready, track.Corners.Count));
        evening.Edit = null;
        evening.RunLaps(8.1);
        AssertBends(track);
    }

    [Fact]
    public void Where_the_clock_starts_behind_the_line_the_car_seems_to_wait_and_the_lap_still_counts()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Sim = Sim.LeMansUltimate }, perSecond: 50);
        // For twenty metres behind the line LMU's reader leaves the player at the end of the lap. Elsewhere it moves him on between two measurements.
        evening.Edit = frame =>
        {
            var place = (float)(evening.Truth.Distance(0) - Math.Floor(evening.Truth.Distance(0)));
            (frame.PlayerCar.LapFraction, frame.PlayerCar.SeenAt) = (place < 20 / Metres ? MathF.BitDecrement(1) : place, frame.SessionTime);
        };
        evening.RunLaps(3.1);
        AssertBends(evening.Race.Track);
        Assert.Equal(evening.Race.Laps[0].All[^1].Time, evening.Race.Track.Pace!.Lap, 0.3f);
        Assert.InRange(evening.Race.Track.Pace.SpeedAt(0.001f), 60, 90);
    }

    [Fact]
    public void The_load_rises_at_once_and_falls_after_a_moment()
    {
        var stage = new LapsStage(1) { Step = 0.02 };
        stage.Phase = SessionPhase.Racing;
        var track = stage.Race.Track;
        void Drive(float throttle, float brake, float yaw, double seconds)
        {
            stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering) = (60, throttle, brake, yaw, 0);
            stage.Run(seconds);
        }
        Drive(1, 0, 0, 8);
        Assert.Equal(((byte)0, TrackZone.Straight, false), (track.Load, track.Zone, track.Busy));
        Assert.True(track.SecondsSinceExit > 1.5f);
        Drive(0.5f, 0, 0, 0.02);
        Assert.Equal((2, true, true), (track.Load, track.Busy, float.IsNaN(track.SecondsSinceExit)));
        Drive(0, 0.4f, 0, 0.02);
        Assert.Equal((3, TrackZone.Braking), (track.Load, track.Zone));
        Drive(1, 0, 0, 0.2);
        Assert.Equal(3, track.Load);
        Drive(1, 0, 0, 0.2);
        Assert.Equal(0, track.Load);
        // Since the driver had his foot down again, not since the load fell.
        Assert.Equal(0.4f, track.SecondsSinceExit, 0.05f);
        // A bend of half the hardest force is taken flat out without much work, a hard one is not.
        Drive(1, 0, 0.125f, 1);
        Assert.Equal(1, track.Load);
        Assert.False(track.Busy);
        Drive(1, 0, 0.25f, 1);
        Assert.Equal((2, TrackZone.Corner), (track.Load, track.Zone));
    }

    [Fact]
    public void On_the_grid_with_the_foot_on_the_brake_the_driver_has_time()
    {
        var stage = new LapsStage(1) { Step = 0.02 };
        stage.Cars[0].Stands = true;
        stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering, player.AbsActive) = (0, 0, 1, 0, 0, false);
        stage.Run(8);
        Assert.Equal(((byte)0, TrackZone.Straight, true), (stage.Race.Track.Load, stage.Race.Track.Zone, float.IsNaN(stage.Race.Track.SecondsToBraking)));
    }

    [Fact]
    public void Behind_the_safety_car_half_throttle_is_no_work()
    {
        var stage = new LapsStage(1) { Step = 0.02 };
        stage.Phase = SessionPhase.Racing;
        stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering) = (30, 0.4f, 0, 0, 0);
        stage.Run(8);
        Assert.True(stage.Race.Track.Busy);
        stage.Flags = TrackFlags.Caution;
        stage.Run(1);
        Assert.False(stage.Race.Track.Busy);
    }
}
