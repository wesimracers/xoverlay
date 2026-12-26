using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;
using Colors = Wsr.Core.Overlays.Theme;

namespace Wsr.Core.Tests;

/// <summary>The overlay Inputs while the driver has a target lap.</summary>
public sealed class TargetOverlayTests
{
    private const int Width = 606, Height = 106;
    private static readonly TargetLap Coach = TargetStage.Lap(TargetStage.AtTheLimit());
    private static readonly Rgba Edge = Colors.Standard.Brake.Mix(Rgba.White, 0.35f);
    /// <summary>The target's brake right and left of the line, and its throttle on the right.</summary>
    private static readonly Rgba Comes = Colors.Standard.Panel.Mix(Colors.Standard.Brake, 0.8f), IsOver = Colors.Standard.Panel.Mix(Colors.Standard.Brake, 0.4f), FootDown = Colors.Standard.Panel.Mix(Colors.Standard.Throttle, 0.2f);
    private readonly TargetStage _stage = new(perSecond: 30);
    private readonly InputsOverlay _overlay = new();
    private readonly OverlayContext _context;

    public TargetOverlayTests()
    {
        _context = new OverlayContext(_stage.Race);
        _stage.Race.Target.Choose(Coach);
        _stage.Drive(Coach);
    }

    private OverlayStyle Style(string ahead = "3", float seconds = 12) =>
        CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, Options = new() { ["ahead"] = ahead, ["seconds"] = $"{seconds}" } });

    private DrawCommand[] Draw(OverlayStyle style, DisplayList? list = null) => CockpitStage.Draw(_context, _overlay, style, list ?? new DisplayList()).Commands.ToArray();

    /// <summary>Drives the coach's lap until he is at this place, and lets somebody look.</summary>
    private void At(float metres, Action look, TargetLap? drives = null)
    {
        var done = false;
        _stage.Drive(drives ?? Coach, each: at =>
        {
            if (done || at < metres) return;
            done = true;
            look();
        });
        Assert.True(done);
    }

    private static int Line(DrawCommand[] list) => Assert.Single(list, command => command is { Kind: DrawKind.Fill, Box.Height: Height } && command.Color == Colors.Standard.Key).Box.X;

    [Fact]
    public void Without_a_target_and_with_zero_seconds_ahead_it_looks_as_if_there_had_never_been_one()
    {
        At(480, () =>
        {
            ulong[] off = [.. Draw(Style("0")).Select(command => command.Hash)];
            _stage.Race.Target.Choose(null);
            Assert.Equal(off, Draw(Style()).Select(command => command.Hash));
            Assert.Equal("", CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style(), new DisplayList())));
        });
    }

    [Theory]
    [InlineData(400)]
    [InlineData(455)]
    [InlineData(1200)]
    [InlineData(3300)]
    public void A_braking_point_stands_as_many_seconds_to_the_right_as_the_target_needs_to_get_there(float metres) => At(metres, () =>
    {
        var list = Draw(Style());
        var (now, here) = (Line(list), Coach.SecondsAt(_stage.Race.Track.Here));
        var next = TargetBraking.In(Coach).First(braking => braking.From * Coach.Length > metres);
        var mark = list.First(command => command.Kind == DrawKind.Fill && command.Color == Edge).Box.X;
        // Three seconds behind him and three ahead: the line stands in the middle.
        Assert.InRange(now, (Width / 2) - 2, (Width / 2) + 2);
        Assert.InRange(mark - now, ((Coach.SecondsAt(next.From) - here) * 100) - 2, ((Coach.SecondsAt(next.From) - here) * 100) + 2);
        // The number of the gear stands beside it, and the red area begins there.
        Assert.Equal($"{next.Gear}", CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style(), new DisplayList())));
        var red = list.Single(command => command.Kind == DrawKind.Trace && command.Color == Comes);
        Assert.InRange(red.Box.X - mark, -2, 2);
    });

    [Fact]
    public void The_gear_stays_until_the_slowest_point_because_only_then_he_is_in_it()
    {
        var braking = TargetBraking.In(Coach)[0];
        string Texts() => CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style("1"), new DisplayList()));
        At((braking.From * Coach.Length) + 60, () => Assert.Equal($"{braking.Gear}", Texts()));
        At((braking.Slowest * Coach.Length) + 6, () => Assert.Equal("", Texts()));
    }

    [Fact]
    public void Whoever_does_the_same_as_the_target_has_his_lines_on_the_edge_of_its_areas() => At(560, () =>
    {
        var (list, style) = (new DisplayList(), Style());
        var all = Draw(style, list);
        var his = all.Single(command => command.Kind == DrawKind.Trace && command.Color == Edge);
        var its = all.Single(command => command.Kind == DrawKind.Trace && command.Color == IsOver);
        Assert.InRange(his.Box.X - its.Box.X, -2, 2);
        Assert.InRange(his.Box.Right - its.Box.Right, -2, 2);
        // The area is filled by a line that goes up and down: every second column tells the height.
        var (line, area) = (list.ValuesOf(his).ToArray(), list.ValuesOf(its).ToArray());
        Assert.InRange(line.Average(value => value) - area.Where(value => value > 0).Average(value => value), -6, 6);
    });

    [Fact]
    public void Whoever_brakes_too_early_sees_his_line_begin_before_the_area()
    {
        var early = TargetStage.AtTheLimit();
        early[0] = early[0] with { Brakes = early[0].Brakes - 20 };
        At(560, () =>
        {
            var all = Draw(Style());
            var his = all.Single(command => command.Kind == DrawKind.Trace && command.Color == Edge);
            var its = all.Single(command => command.Kind == DrawKind.Trace && command.Color == IsOver);
            // Twenty metres at 75 m/s are 27 hundredths of a second, and a second is a hundred pixels wide.
            Assert.InRange(its.Box.X - his.Box.X, 22, 34);
        }, TargetStage.Lap(early));
    }

    [Fact]
    public void Everything_moves_to_the_left_as_time_goes_by_and_keeps_its_shape()
    {
        var (style, marks) = (Style(), new List<(double Clock, int X)>());
        _stage.Drive(Coach, each: metres =>
        {
            if (metres is < 330 or > 460) return;
            var list = Draw(style);
            marks.Add((_stage.Race.Now, list.First(command => command.Kind == DrawKind.Fill && command.Color == Edge).Box.X));
        });
        Assert.True(marks.Count > 30);
        for (var i = 1; i < marks.Count; i++) Assert.InRange(marks[i - 1].X - marks[i].X, 1, 6);
        Assert.InRange((marks[0].X - marks[^1].X) / (marks[^1].Clock - marks[0].Clock), 97, 103);
    }

    /// <summary>Le Mans Ultimate and rFactor 2 say five times per second where a car is.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Also_where_the_game_tells_the_place_rarely_a_braking_point_comes_closer_without_jumps(Sim game)
    {
        var (simulator, race, frame) = (new RaceSimulator(DemoScript.Dry with { Sim = game, Field = [(DemoScript.Gt3, 3)], Player = 1 }), new RaceState(NoKnowledge.Instance), new Frame());
        simulator.RunUntil(150, 1 / 10.0, frame, now => race.Update(now, simulator.Info));
        race.Target.Choose(simulator.Track.LapOf(DemoScript.Gt3));
        var (context, style, list) = (new OverlayContext(race), Style(), new DisplayList());
        var (steps, before) = (new List<int>(), -1);
        simulator.RunUntil(240, 1 / 30.0, frame, now =>
        {
            race.Update(now, simulator.Info);
            var mark = CockpitStage.Draw(context, _overlay, style, list).Commands.ToArray().FirstOrDefault(command => command.Kind == DrawKind.Fill && command.Color == Edge).Box.X;
            // From one picture to the next it is the same braking point, or it has reached the line and is gone.
            if (before > 0 && mark > 0 && mark < before + 40) steps.Add(before - mark);
            before = mark;
        });
        Assert.True(steps.Count > 600);
        // A second is a hundred pixels wide.
        Assert.InRange(steps.Average(), 2.9, 3.7);
        Assert.All(steps, step => Assert.InRange(step, 0, 9));
    }

    /// <summary>"Brake, throttle, steer": the third line of the graph, for both.</summary>
    [Fact]
    public void Where_the_target_turns_is_a_line_beside_his_own()
    {
        Assert.Empty(Turning(Style()));
        var turning = new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Turns = [.. Enumerable.Repeat((sbyte)64, Coach.Steps + 1)] };
        _stage.Race.Target.Choose(turning);
        // Behind him the target's and his own, ahead only the target's.
        Assert.Equal(3, Turning(Style()).Length);
        var off = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, Options = new() { ["turns"] = "off" } });
        Assert.Empty(Turning(off));

        DrawCommand[] Turning(OverlayStyle style)
        {
            DrawCommand[] found = [];
            At(480, () => found = [.. Draw(style).Where(command => command.Kind == DrawKind.Trace && (command.Color == Colors.Standard.Key || command.Color == Colors.Standard.Label || command.Color == Colors.Standard.Panel.Mix(Colors.Standard.Label, 0.6f)))]);
            return found;
        }
    }

    [Fact]
    public void In_the_pits_and_out_of_the_car_nothing_stays_red()
    {
        At(430, () => Assert.Contains(Draw(Style()), command => command.Color == Comes));
        _stage.Edit = frame => frame.PlayerCar.OnPitRoad = true;
        At(430, () => AssertCalm());
        _stage.Edit = frame =>
        {
            frame.Cars[0] = CarSample.Unknown;
            frame.Player.Clear();
        };
        _stage.Drive(Coach);
        AssertCalm();

        void AssertCalm()
        {
            var list = Draw(Style());
            Assert.DoesNotContain(list, command => command.Color == Comes || command.Color == Edge || command.Kind == DrawKind.Text);
            // The line stays where it is: nothing jumps when he gets out for a moment.
            Assert.InRange(Line(list), (Width / 2) - 2, (Width / 2) + 2);
        }
    }

    [Fact]
    public void A_bought_lap_is_not_for_viewers_but_his_own_best_is()
    {
        _context.ForViewers = true;
        At(430, () => Assert.Contains(Draw(Style()), command => command.Color == Comes));
        _stage.Race.Target.Choose(new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Bought = true });
        At(430, () =>
        {
            ulong[] shown = [.. Draw(Style()).Select(command => command.Hash)];
            Assert.Equal(Draw(Style("0")).Select(command => command.Hash), shown);
            _context.ForViewers = false;
            Assert.Contains(Draw(Style()), command => command.Color == Comes);
        });
    }

    [Fact]
    public void Through_a_glass_overlay_the_game_is_seen_behind_the_areas_too()
    {
        var style = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, SeeThrough = true });
        At(430, () => Assert.Contains(Draw(style), command => command.Color == Colors.Standard.Brake.WithAlpha(0.8f)));
    }

    [Fact]
    public void Drawing_it_leaves_no_garbage()
    {
        var (style, list) = (Style(), new DisplayList());
        for (var i = 0; i < 100; i++) CockpitStage.Draw(_context, _overlay, style, list);
        Garbage.AssertNone(() => Garbage.Of(() => CockpitStage.Draw(_context, _overlay, style, list)));
    }

    /// <summary>Seen in others: the first braking point behind the line comes from the lap that begins there.</summary>
    [Fact]
    public void Across_the_line_the_next_lap_is_seen_already() => At(TargetStage.Length - 40, () =>
    {
        var mark = Draw(Style("5")).FirstOrDefault(command => command.Kind == DrawKind.Trace && command.Color == FootDown);
        Assert.InRange(mark.Box.Width, (Width / 2) - 12, Width / 2);
    });
}
