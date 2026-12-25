using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The braking points of a lap, and what the page gets to see of a comparison.</summary>
public sealed class TargetViewTests
{
    private static readonly TargetTurn[] Turns = TargetStage.AtTheLimit();
    private static readonly TargetLap Coach = TargetStage.Lap(Turns);

    /// <summary>The same lap with the line somewhere else.</summary>
    private static TargetLap Moved(TargetLap lap, int by)
    {
        var steps = lap.Steps;
        var (seconds, speed) = (new float[steps + 1], new float[steps + 1]);
        var (throttle, brake, gear) = (new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);
        for (var step = 0; step <= steps; step++)
        {
            var from = (step + by) % steps;
            (speed[step], throttle[step], brake[step], gear[step]) = (lap.Speed[from], lap.Throttle[from], lap.Brake[from], lap.Gear[from]);
            if (step < steps) seconds[step + 1] = seconds[step] + lap.Seconds[from + 1] - lap.Seconds[from];
        }
        return new TargetLap(lap.Length, seconds, throttle, brake, gear) { Speed = speed };
    }

    [Fact]
    public void Every_braking_point_is_found_where_the_foot_comes_down_with_the_slowest_point_and_its_gear()
    {
        var found = TargetBraking.In(Coach);
        Assert.Equal(Turns.Length, found.Length);
        foreach (var (braking, turn) in found.Zip(Turns))
        {
            Assert.InRange(braking.From * Coach.Length, turn.Brakes - TargetLap.Step, turn.Brakes + TargetLap.Step);
            Assert.InRange(braking.Slowest * Coach.Length, turn.Rolls - 6, turn.Throttle + 6);
            Assert.Equal(turn.Gear, braking.Gear);
            Assert.InRange(braking.Peak, 60, 255);
        }
    }

    /// <summary>Seen in four of nineteen corners of real laps: whoever comes off the brake slowly trembles around the five per cent from which on it counts. And some blip the throttle with the heel while they brake.</summary>
    [Fact]
    public void Neither_a_trembling_foot_nor_a_blip_of_the_throttle_ends_a_braking_before_the_corner()
    {
        var (brake, throttle) = (Coach.Brake.ToArray(), Coach.Throttle.ToArray());
        foreach (var turn in Turns)
        {
            var (from, slowest) = ((int)(turn.Brakes / TargetLap.Step) + 1, (int)(turn.Rolls / TargetLap.Step));
            for (var step = Math.Max(from + 4, slowest - 12); step < slowest; step++) brake[step] = (byte)(step % 3 == 0 ? 26 : 9);
            for (var step = from + 3; step < from + 5; step++) throttle[step] = 255;
        }
        var found = TargetBraking.In(new TargetLap(Coach.Length, Coach.Seconds.ToArray(), throttle, brake, Coach.Gear.ToArray()) { Speed = Coach.Speed });
        Assert.Equal(TargetBraking.In(Coach).Select(braking => (braking.From, braking.Slowest, braking.Gear)), found.Select(braking => (braking.From, braking.Slowest, braking.Gear)));
    }

    [Fact]
    public void A_tap_to_calm_the_car_and_a_foot_that_only_rests_are_no_braking_points()
    {
        var brake = Coach.Brake.ToArray();
        // Behind the first corner, flat out: ten metres with a tenth of the pedal, later ten metres with a third of it that take off nothing.
        for (var step = (int)(760 / TargetLap.Step); step < 770 / TargetLap.Step; step++) brake[step] = 26;
        for (var step = (int)(820 / TargetLap.Step); step < 830 / TargetLap.Step; step++) brake[step] = 85;
        Assert.Equal(TargetBraking.In(Coach), TargetBraking.In(new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), brake, Coach.Gear.ToArray()) { Speed = Coach.Speed }));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(-10)]
    public void A_braking_point_near_the_line_is_found_once_on_whichever_side_it_begins(int metresBehindIt)
    {
        var line = (int)((Turns[2].Brakes + metresBehindIt) / TargetLap.Step);
        var found = TargetBraking.In(Moved(Coach, line));
        Assert.Equal(Turns.Length, found.Length);
        var places = found.Select(braking => ((braking.From * Coach.Length) + (line * TargetLap.Step)) % Coach.Length).Order();
        Assert.All(places.Zip(Turns), pair => Assert.InRange(pair.First, pair.Second.Brakes - TargetLap.Step, pair.Second.Brakes + TargetLap.Step));
        // The slowest point is behind the line in both cases.
        Assert.Single(found, braking => braking.Slowest * Coach.Length is > 0 and < 150 && braking.Gear == Turns[2].Gear);
    }

    [Fact]
    public void The_page_gets_a_new_view_only_when_something_is_new()
    {
        var (stage, watch, views) = (new TargetStage(perSecond: 20), new TargetWatch(), new List<TargetView>());
        stage.Race.Target.Choose(Coach);
        for (var lap = 0; lap < 6; lap++)
            stage.Drive(Coach, each: _ =>
            {
                watch.Follow(stage.Race);
                if (views.Count == 0 || !ReferenceEquals(views[^1], watch.Now)) views.Add(watch.Now);
            });
        // After a lap the corners of the track and the comparison may both be new.
        Assert.InRange(views.Count, 2, 12);
        Assert.False(views[0].IsCompared);
        Assert.True(views[^1].IsCompared);
        Assert.Equal(("Test Car", "Invented Ring GP"), (views[^1].Car, views[^1].Track));
        Garbage.AssertNone(() => Garbage.Of(() => watch.Follow(stage.Race)));
    }

    /// <summary>In the evening, with the game closed, he looks at the page and takes another lap. No frame comes any more that would do the work.</summary>
    [Fact]
    public void Another_lap_is_compared_when_the_game_is_closed_too()
    {
        var (stage, watch) = (new TargetStage(perSecond: 20), new TargetWatch());
        stage.Race.Target.Choose(Coach);
        for (var lap = 0; lap < 6; lap++) stage.Drive(Coach);
        watch.Follow(stage.Race);
        var slower = TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f);
        stage.Race.Target.Choose(slower);
        stage.Race.TakeResults();
        watch.Follow(stage.Race);
        Assert.Same(slower, watch.Now.Lap);
        Assert.True(watch.Now.IsCompared);
    }

    [Fact]
    public void The_next_session_of_the_evening_and_rain_leave_the_comparison_on_the_page()
    {
        var (stage, watch) = (new TargetStage(perSecond: 20), new TargetWatch());
        stage.Race.Target.Choose(Coach);
        for (var lap = 0; lap < 6; lap++) stage.Drive(Coach);
        watch.Follow(stage.Race);
        var before = watch.Now;
        Assert.True(before.IsCompared);

        // The race: everything begins from nothing, and the shelf chooses the same lap again some frames later.
        stage.Info = stage.Info with { SessionId = 2, Version = 2 };
        stage.Drive(Coach, each: metres =>
        {
            if (metres > 100) stage.Race.Target.Choose(Coach);
            watch.Follow(stage.Race);
            Assert.Same(before.Rows, watch.Now.Rows);
        });
        Assert.False(watch.Now.IsWet);

        stage.Edit = frame =>
        {
            frame.Weather = frame.Weather with { Wetness = 5, DeclaredWet = true };
            frame.Cars[0].Tyre = 'W';
        };
        for (var lap = 0; lap < 2; lap++) stage.Drive(Coach, each: _ => watch.Follow(stage.Race));
        Assert.Null(stage.Race.Target.Lap);
        Assert.True(watch.Now.IsWet);
        Assert.Same(before.Rows, watch.Now.Rows);

        // Another lap to drive against has nothing to do with it any more.
        stage.Edit = null;
        stage.Race.Target.Choose(TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f));
        for (var lap = 0; lap < 2; lap++) stage.Drive(Coach, each: _ => watch.Follow(stage.Race));
        Assert.NotSame(before.Rows, watch.Now.Rows);
        Assert.False(watch.Now.IsWet);
    }
}
