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

/// <summary>The overlay Inputs while the driver has another lap to compare with.</summary>
public sealed class TargetOverlayTests
{
    // private const int Width = 606, Height = 106;  // 261226-134130 CLA
    private const int Width = 806, Height = 106;  // 261226-134130 CLA
    private const float Behind = 6, Ahead = 3;
    private static readonly TargetLap Coach = TargetStage.Lap(TargetStage.AtTheLimit());
    // private static readonly Rgba Edge = Colors.Standard.Brake.Mix(Rgba.White, 0.35f);  // 261226-134130 CLA
    private static readonly Colors Ink = Colors.Standard;  // 261226-134130 CLA
    // private static readonly Rgba Comes = Colors.Standard.Panel.Mix(Colors.Standard.Brake, 0.8f), IsOver = Colors.Standard.Panel.Mix(Colors.Standard.Brake, 0.4f), FootDown = Colors.Standard.Panel.Mix(Colors.Standard.Throttle, 0.2f);  // 261226-134130 CLA
    // removed  261226-134130 CLA
    /// <summary>The line of a braking point, the red below the brake that comes, and the other lap's lines behind and ahead of the driver.</summary>
    private static readonly Rgba Point = Quiet(Ink.Brake.Mix(Rgba.White, 0.35f), 0.9f), Zone = Quiet(Ink.Brake, 0.3f), Over = Quiet(Ink.Brake, 0.5f), Comes = Quiet(Ink.Brake, 0.85f), Foot = Quiet(Ink.Throttle, 0.85f), Turns = Quiet(Ink.Key, 0.55f), Turned = Quiet(Ink.Key, 0.35f);
    // private readonly TargetStage _stage = new(perSecond: 30);  // 261226-134130 CLA
    private readonly TargetStage _stage = new(perSecond: 60);  // 261226-134130 CLA
    private readonly InputsOverlay _overlay = new();
    private readonly OverlayContext _context;

    public TargetOverlayTests()
    {
        _context = new OverlayContext(_stage.Race);
        _stage.Race.Target.Choose(Coach);
        _stage.Drive(Coach);
    }

    private static Rgba Quiet(Rgba color, float share) => Ink.Panel.Mix(color, share);

    // private OverlayStyle Style(string ahead = "3", float seconds = 12) =>  // 261226-134130 CLA
    private OverlayStyle Style(params (string Option, string Value)[] options) =>  // 261226-134130 CLA
        // CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, Options = new() { ["ahead"] = ahead, ["seconds"] = $"{seconds}" } });  // 261226-134130 CLA
        CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, Options = options.ToDictionary(option => option.Option, option => option.Value) });  // 261226-134130 CLA

    private DrawCommand[] Draw(OverlayStyle style, DisplayList? list = null) => CockpitStage.Draw(_context, _overlay, style, list ?? new DisplayList()).Commands.ToArray();

    /// <summary>The corners of the graph, where "now" is, and how many pixels a second has.</summary>
    private static (Box Graph, int Now, float Second) Frame(OverlayStyle style, float behind = Behind, float ahead = Ahead)
    {
        var graph = InputsOverlay.PartsOf(style, Width, Height).Graph;
        var now = (int)MathF.Round(graph.Width * behind / (behind + ahead));
        return (graph, graph.X + now, now / behind);
    }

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

    // private static int Line(DrawCommand[] list) => Assert.Single(list, command => command is { Kind: DrawKind.Fill, Box.Height: Height } && command.Color == Colors.Standard.Key).Box.X;  // 261226-134130 CLA
    private static DrawCommand[] Curves(IEnumerable<DrawCommand> list, Rgba color) => [.. list.Where(command => command.Kind == DrawKind.Trace && command.Color == color)];  // 261226-134130 CLA

    /// <summary>To a part of a pixel.</summary>
    private static float Left(in DrawCommand command) => command.Box.X + command.X0;

    [Fact]
    // public void Without_a_target_and_with_zero_seconds_ahead_it_looks_as_if_there_had_never_been_one()  // 261226-134130 CLA
    // removed  261226-134130 CLA
    public void Without_another_lap_the_whole_graph_is_his_own()
    {
        At(480, () =>
        {
            // ulong[] off = [.. Draw(Style("0")).Select(command => command.Hash)];  // 261226-134130 CLA
            ulong[] off = [.. Draw(Style(("compare", "none"))).Select(command => command.Hash)];  // 261226-134130 CLA
            Assert.NotEqual(off, Draw(Style()).Select(command => command.Hash));
            Assert.Equal(off, Draw(Style(("its-lines", ""))).Select(command => command.Hash));
            _stage.Race.Target.Choose(null);
            Assert.Equal(off, Draw(Style()).Select(command => command.Hash));
            // Assert.Equal("", CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style(), new DisplayList())));  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // From the edge to the box of the gear, and nothing of anybody else.
            var (list, graph) = (Draw(Style()), Frame(Style()).Graph);
            var foot = Assert.Single(Curves(list, Ink.Throttle));
            Assert.Equal((graph.X, graph.Width), (foot.Box.X, foot.Box.Width));
            Assert.DoesNotContain(list, command => command.Color == Point || command.Color == Zone || command.Color == Foot || command.Color == Turns);
        });
    }

    [Theory]
    [InlineData(400)]
    [InlineData(455)]
    [InlineData(1200)]
    [InlineData(3300)]
    // public void A_braking_point_stands_as_many_seconds_to_the_right_as_the_target_needs_to_get_there(float metres) => At(metres, () =>  // 261226-134130 CLA
    public void A_braking_point_stands_as_many_seconds_to_the_right_as_the_other_lap_needs_to_get_there(float metres) => At(metres, () =>  // 261226-134130 CLA
    {
        // var list = Draw(Style());  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var (now, here) = (Line(list), Coach.SecondsAt(_stage.Race.Track.Here));  // 261226-134130 CLA
        var (list, (_, now, second), here) = (Draw(Style()), Frame(Style()), Coach.SecondsAt(_stage.Race.Track.Here));  // 261226-134130 CLA
        var next = TargetBraking.In(Coach).First(braking => braking.From * Coach.Length > metres);
        // var mark = list.First(command => command.Kind == DrawKind.Fill && command.Color == Edge).Box.X;  // 261226-134130 CLA
        var mark = list.First(command => command.Kind == DrawKind.Fill && command.Color == Point);  // 261226-134130 CLA
        // Assert.InRange(now, (Width / 2) - 2, (Width / 2) + 2);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // The picture is a sixtieth of a second old.
        // Assert.InRange(mark - now, ((Coach.SecondsAt(next.From) - here) * 100) - 2, ((Coach.SecondsAt(next.From) - here) * 100) + 2);  // 261226-134130 CLA
        Assert.Equal((Coach.SecondsAt(next.From) - here) * second, Left(mark) - now, 1.6f);  // 261226-134130 CLA
        // The number of the gear stands beside it, and the red begins there.
        // Assert.Equal($"{next.Gear}", CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style(), new DisplayList())));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var red = list.Single(command => command.Kind == DrawKind.Trace && command.Color == Comes);  // 261226-134130 CLA
        Assert.Contains(list, command => command.Kind == DrawKind.Text && command.Box.X >= mark.Box.X && command.Box.X < mark.Box.X + 12);  // 261226-134130 CLA
        // Assert.InRange(red.Box.X - mark, -2, 2);  // 261226-134130 CLA
        Assert.InRange(Curves(list, Zone)[0].Box.X - mark.Box.X, -3, 3);  // 261226-134130 CLA
    });

    [Fact]
    public void The_gear_stays_until_the_slowest_point_because_only_then_he_is_in_it()
    {
        var braking = TargetBraking.In(Coach)[0];
        // string Texts() => CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style("1"), new DisplayList()));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        int Gears() => Draw(Style(("gear", "off"), ("ahead", "1"))).Count(command => command.Kind == DrawKind.Text);
        // At((braking.From * Coach.Length) + 60, () => Assert.Equal($"{braking.Gear}", Texts()));  // 261226-134130 CLA
        At((braking.From * Coach.Length) + 60, () => Assert.Equal(1, Gears()));  // 261226-134130 CLA
        // At((braking.Slowest * Coach.Length) + 6, () => Assert.Equal("", Texts()));  // 261226-134130 CLA
        At((braking.Slowest * Coach.Length) + 6, () => Assert.Equal(0, Gears()));  // 261226-134130 CLA
    }

    [Fact]
    // public void Whoever_does_the_same_as_the_target_has_his_lines_on_the_edge_of_its_areas() => At(560, () =>  // 261226-134130 CLA
    public void Whoever_does_the_same_as_the_other_lap_has_his_lines_exactly_on_its_lines() => At(600, () =>  // 261226-134130 CLA
    {
        // var (list, style) = (new DisplayList(), Style());  // 261226-134130 CLA
        var list = new DisplayList();  // 261226-134130 CLA
        // var all = Draw(style, list);  // 261226-134130 CLA
        var all = Draw(Style(("line", "2")), list);  // 261226-134130 CLA
        // var his = all.Single(command => command.Kind == DrawKind.Trace && command.Color == Edge);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var its = all.Single(command => command.Kind == DrawKind.Trace && command.Color == IsOver);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        foreach (var (mine, its) in new[] { (Ink.Brake, Over), (Ink.Throttle, Quiet(Ink.Throttle, 0.5f)) })
        {
            var (his, other) = (Curves(all, mine)[0], Curves(all, its)[0]);
        // Assert.InRange(his.Box.X - its.Box.X, -2, 2);  // 261226-134130 CLA
            Assert.InRange(his.Box.X - other.Box.X, -1, 1);  // 261226-134130 CLA
        // Assert.InRange(his.Box.Right - its.Box.Right, -2, 2);  // 261226-134130 CLA
            Assert.InRange(his.Box.Right - other.Box.Right, -1, 1);  // 261226-134130 CLA
        // var (line, area) = (list.ValuesOf(his).ToArray(), list.ValuesOf(its).ToArray());  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.InRange(line.Average(value => value) - area.Where(value => value > 0).Average(value => value), -6, 6);  // 261226-134130 CLA
        // removed  261226-134130 CLA
            var (line, under) = (CockpitStage.Columns(list, his), CockpitStage.Columns(list, other));
            Assert.InRange(line.Zip(under).Average(pair => Math.Abs(pair.First - pair.Second)) / ushort.MaxValue, 0, 0.02);
        }
    });

    [Fact]
    // public void Whoever_brakes_too_early_sees_his_line_begin_before_the_area()  // 261226-134130 CLA
    public void Whoever_brakes_too_early_sees_his_line_begin_before_the_other_one()  // 261226-134130 CLA
    {
        var early = TargetStage.AtTheLimit();
        early[0] = early[0] with { Brakes = early[0].Brakes - 20 };
        // At(560, () =>  // 261226-134130 CLA
        At(600, () =>  // 261226-134130 CLA
        {
            var (list, second) = (new DisplayList(), Frame(Style()).Second);
            // var all = Draw(Style());  // 261226-134130 CLA
            var all = Draw(Style(), list);  // 261226-205238 CLA
            // var his = all.Single(command => command.Kind == DrawKind.Trace && command.Color == Edge);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // var its = all.Single(command => command.Kind == DrawKind.Trace && command.Color == IsOver);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // Twenty metres at 75 m/s are 27 hundredths of a second.
            // Assert.InRange(its.Box.X - his.Box.X, 22, 34);  // 261226-134130 CLA
            Assert.InRange((Rises(Over) - Rises(Ink.Brake)) / second, 0.22f, 0.32f);  // 261226-205238 CLA

            // Where the line leaves the ground.
            float Rises(Rgba color) => Curves(all, color)[0] is var curve ? curve.Box.X + Array.FindIndex(CockpitStage.Columns(list, curve), static height => height > ushort.MaxValue * 0.05f) : 0;
        }, TargetStage.Lap(early));
    }

    // [Fact]  // 261226-134130 CLA
    // removed  261226-134130 CLA
    // public void Everything_moves_to_the_left_as_time_goes_by_and_keeps_its_shape()  // 261226-134130 CLA
    // removed  261226-134130 CLA
    /// <summary>The valves of the ABS work in pulses. One that was shorter than a column came and went while it moved to the left, and a whole braking was a row of dots.</summary>
    [Theory]
    [InlineData(1, 40, 6)]
    [InlineData(1, 40, 20)]
    [InlineData(3, 60, 40)]
    [InlineData(1, 4, 6)]
    [InlineData(3, 2, 6)]
    [InlineData(3, 2, 40)]
    public void The_edge_for_the_abs_goes_with_its_line_and_never_flickers(int on, int off, int seconds)
    {
        var (style, tick, pictures) = (Style(("seconds", $"{seconds}"), ("compare", "none")), 0, new List<Box[]>());
        _stage.Edit = frame => (frame.Player.Throttle, frame.Player.Brake, frame.Player.AbsActive) = (0, 0.8f, tick++ % (on + off) < on);
        _stage.Drive(Coach, each: _ =>
        {
            if (tick > (seconds + 1) * 60 && pictures.Count < 200) pictures.Add([.. Draw(style).Where(command => command.Kind == DrawKind.Trace && command.Color == Ink.Caution).Select(command => command.Box)]);
        });
        Assert.Equal(200, pictures.Count);
        var graph = InputsOverlay.PartsOf(style, style.Size.Width, style.Size.Height).Graph;
        if (off <= 4)
        {
            // A braking with ABS is one, and only at the "now" nobody knows yet whether it has ended.
            Assert.All(pictures, edges => Assert.Equal((graph.X, 1), (edges[0].X, edges.Length)));
            Assert.All(pictures, edges => Assert.InRange(graph.Right - edges[0].Right, 0, (off * graph.Width / (seconds * 60f)) + 1));
            return;
        }
        var expected = seconds * 60f / (on + off);
        Assert.All(pictures, edges => Assert.InRange(edges.Length, (int)expected - 1, (int)expected + 2));
        // Of those that are whole in the picture none gets longer or shorter by more than the column that it leaves or enters.
        var widths = pictures.SelectMany(edges => edges.Where(edge => edge.X > graph.X && edge.Right < graph.Right)).Select(edge => edge.Width).ToArray();
        Assert.InRange(widths.Max() - widths.Min(), 0, 2);
    }

    /// <summary>What he watches with one eye must not tremble: every picture brings it closer by the same way, to a tenth of a pixel, and never by whole pixels.</summary>
    [Fact]
    public void Everything_moves_to_the_left_as_evenly_as_time_goes_by()
    {
        // var (style, marks) = (Style(), new List<(double Clock, int X)>());  // 261226-134130 CLA
        var (style, marks) = (Style(), new List<(double Clock, float X)>());  // 261226-134130 CLA
        var second = Frame(style).Second;
        _stage.Drive(Coach, each: metres =>
        {
            if (metres is < 330 or > 460) return;
            // var list = Draw(style);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // marks.Add((_stage.Race.Now, list.First(command => command.Kind == DrawKind.Fill && command.Color == Edge).Box.X));  // 261226-134130 CLA
            marks.Add((_stage.Race.Now, Left(Draw(style).First(command => command.Kind == DrawKind.Fill && command.Color == Point))));  // 261226-134130 CLA
        });
        // Assert.True(marks.Count > 30);  // 261226-134130 CLA
        Assert.True(marks.Count > 60);  // 261226-134130 CLA
        // for (var i = 1; i < marks.Count; i++) Assert.InRange(marks[i - 1].X - marks[i].X, 1, 6);  // 261226-134130 CLA
        for (var i = 1; i < marks.Count; i++) Assert.Equal((marks[i].Clock - marks[i - 1].Clock) * second, marks[i - 1].X - marks[i].X, 0.1);  // 261226-134130 CLA
        // Assert.InRange((marks[0].X - marks[^1].X) / (marks[^1].Clock - marks[0].Clock), 97, 103);  // 261226-134130 CLA
        // removed  261226-134130 CLA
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
        // var (steps, before) = (new List<int>(), -1);  // 261226-134130 CLA
        var (steps, before, second) = (new List<float>(), -1f, Frame(style).Second);  // 261226-134130 CLA
        // simulator.RunUntil(240, 1 / 30.0, frame, now =>  // 261226-134130 CLA
        simulator.RunUntil(240, 1 / 60.0, frame, now =>  // 261226-134130 CLA
        {
            race.Update(now, simulator.Info);
            // var mark = CockpitStage.Draw(context, _overlay, style, list).Commands.ToArray().FirstOrDefault(command => command.Kind == DrawKind.Fill && command.Color == Edge).Box.X;  // 261226-134130 CLA
            var mark = Left(CockpitStage.Draw(context, _overlay, style, list).Commands.ToArray().FirstOrDefault(command => command.Kind == DrawKind.Fill && command.Color == Point));  // 261226-134130 CLA
            // From one picture to the next it is the same braking point, or it has reached the line and is gone.
            if (before > 0 && mark > 0 && mark < before + 40) steps.Add(before - mark);
            before = mark;
        });
        // Assert.True(steps.Count > 600);  // 261226-134130 CLA
        Assert.True(steps.Count > 1200);  // 261226-134130 CLA
        // Assert.InRange(steps.Average(), 2.9, 3.7);  // 261226-134130 CLA
        Assert.InRange(steps.Average(), second / 60 * 0.9f, second / 60 * 1.15f);  // 261226-134130 CLA
        // Assert.All(steps, step => Assert.InRange(step, 0, 9));  // 261226-134130 CLA
        Assert.All(steps, step => Assert.InRange(step, -0.3f, second / 60 * 4));  // 261226-134130 CLA
    }

    // [Fact]  // 261226-134130 CLA
    // removed  261226-134130 CLA
    // public void Where_the_target_turns_is_a_line_beside_his_own()  // 261226-134130 CLA
    // removed  261226-134130 CLA
    // {  // 261226-134130 CLA
    // removed  261226-134130 CLA
        // Assert.Empty(Turning(Style()));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var turning = new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Turns = [.. Enumerable.Repeat((sbyte)64, Coach.Steps + 1)] };  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // _stage.Race.Target.Choose(turning);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.Equal(3, Turning(Style()).Length);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var off = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, Options = new() { ["turns"] = "off" } });  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.Empty(Turning(off));  // 261226-134130 CLA
        // removed  261226-134130 CLA
    // ---- which lines, and which lap ----

        // DrawCommand[] Turning(OverlayStyle style)  // 261226-134130 CLA
        // removed  261226-134130 CLA
    /// <summary>"Let user select what want to show, on both live and best lap".</summary>
    [Theory]
    [InlineData("throttle,brake,steering", "throttle,brake,steering")]
    [InlineData("brake", "throttle,brake")]
    [InlineData("throttle", "steering")]
    [InlineData("", "brake")]
    public void Of_his_own_lap_and_of_the_other_one_only_those_lines_are_there_that_he_wants(string yours, string its) => At(1435, () =>
    {
        // In the middle of a corner, and three seconds later on the throttle again.
        var list = Draw(Style(("lines", yours), ("its-lines", its)));
        foreach (var (line, his, other) in new[] { ("throttle", Ink.Throttle, Foot), ("brake", Ink.Brake, Over), ("steering", Ink.Key, Turns) })
        {
            // DrawCommand[] found = [];  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // At(480, () => found = [.. Draw(style).Where(command => command.Kind == DrawKind.Trace && (command.Color == Colors.Standard.Key || command.Color == Colors.Standard.Label || command.Color == Colors.Standard.Panel.Mix(Colors.Standard.Label, 0.6f)))]);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            // return found;  // 261226-134130 CLA
            // removed  261226-134130 CLA
            Assert.Equal(yours.Contains(line), Curves(list, his).Length > 0);
            Assert.Equal(its.Contains(line), Curves(list, other).Length > 0);
        }
    });

    /// <summary>A lap file holds no steering wheel. Where the car turns as in the file, the line lies where his own would be.</summary>
    [Fact]
    public void The_steering_line_of_a_lap_file_comes_from_how_the_car_turns()
    {
        Assert.Empty(Coach.Wheel);
        At(660, () =>
        {
            var list = new DisplayList();
            var all = Draw(Style(), list);
            var (his, its) = (CockpitStage.Columns(list, Curves(all, Ink.Key)[0]), CockpitStage.Columns(list, Curves(all, Turned)[0]));
            Assert.True(his.Min() < ushort.MaxValue * 0.3, "the corner goes to the right");
            Assert.InRange(his.Zip(its).Max(pair => Math.Abs(pair.First - pair.Second)) / (float)ushort.MaxValue, 0, 0.05f);
        });
        // Nobody knows how the car turned: then there is no line, and not one straight ahead.
        _stage.Race.Target.Choose(new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed });
        At(660, () => Assert.Empty(Curves(Draw(Style()), Turned)));
        // His own best lap knows it: 39 is the ratio of this car times its wheelbase.
        var own = new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Wheel = [.. Coach.Yaw.Select((yaw, step) => float.RadiansToDegrees(39 * yaw / Coach.Speed[step]))] };
        _stage.Race.Target.Choose(own);
        At(660, () => Assert.NotEmpty(Curves(Draw(Style()), Turned)));
    }

    /// <summary>"Best lap and-or the *.blap": he names the lap himself, whatever he drives against.</summary>
    [Fact]
    public void He_names_the_lap_himself()
    {
        var early = TargetStage.AtTheLimit();
        early[0] = early[0] with { Brakes = early[0].Brakes - 30 };
        var (target, best, area) = (_stage.Race.Target, TargetStage.Lap(early), (Behind: Quiet(Ink.Brake, 0.25f), Ahead: Quiet(Ink.Brake, 0.4f)));
        Assert.False(target.IsAsked);
        At(430, () =>
        {
            var chosen = Points("target");
            Assert.False(target.IsAsked);
            // Nobody has looked for them yet, and that he has asked is known now. His own best one of today is there without a search.
            target.Name(null, null);
            Assert.Equal((0, true), (Points("file").Count, target.IsAsked));
            target.Name(best, Coach);
            Assert.Equal(chosen, Points("file"));
            Assert.Equal(chosen[0] - (30 / 75f * Frame(Style()).Second), Points("own")[0], 6f);
            // Both: the lap file with its lines and points, and his best one as an area behind them.
            Assert.Equal(chosen, Points("both"));
            Assert.NotEmpty(Curves(Draw(Style(("compare", "both"))), area.Ahead));
            Assert.Empty(Curves(Draw(Style(("compare", "file"))), area.Ahead));
            // Without a lap file his best lap has the lines.
            target.Name(best, null);
            Assert.Equal(Points("own"), Points("both"));
            Assert.Empty(Curves(Draw(Style(("compare", "both"))), area.Ahead));
            Assert.Empty(Points("none"));
        });

        List<float> Points(string compare) => [.. Draw(Style(("compare", compare))).Where(command => command.Kind == DrawKind.Fill && command.Color == Point).Select(command => Left(command))];
    }

    // ---- looks ----

    /// <summary>"Input line thickness is important".</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5.5f)]
    public void His_lines_are_as_thick_as_he_has_set_them(float thickness) => At(600, () =>
    {
        Assert.All(Curves(Draw(Style(("its-line", "1.5"), ("line", $"{thickness}"))), Comes), curve => Assert.Equal(1.5f, curve.Size));
        var (style, list) = (Style(("line", $"{thickness}"), ("compare", "none")), new DisplayList());
        var all = Draw(style, list);
        Assert.All((Rgba[])[Ink.Brake, Ink.Throttle], color => Assert.All(Curves(all, color), curve => Assert.Equal(thickness, curve.Size)));
        // On the glass: a column of the full throttle, half a second after a line of the grid.
        using var surface = new Surface(Width, Height);
        Painter.PaintAll(surface, list, CockpitStage.Fonts);
        var (graph, now, second) = Frame(style, ahead: 0);
        var column = Enumerable.Range(graph.Y, graph.Height / 3).Select(y => new Rgba(surface.Row(y)[(int)(now - (5.5f * second))])).ToArray();
        // As green as the ground is not.
        float ground = column[^1].G;
        Assert.Equal(thickness, column.Sum(pixel => (pixel.G - ground) / (Ink.Throttle.G - ground)), 0.1f);
    });

    [Theory]
    [InlineData(420, 76)]
    [InlineData(606, 106)]
    [InlineData(1180, 200)]
    [InlineData(210, 38)]
    [InlineData(210, 152)]
    [InlineData(840, 38)]
    [InlineData(420, 300)]
    [InlineData(3440, 60)]
    [InlineData(40, 10)]
    public void Whatever_size_he_pulls_it_to_the_graph_has_at_least_half_and_nothing_lies_over_something_else(int width, int height)
    {
        foreach (var (gear, wheel) in new[] { ("on", "on"), ("off", "on"), ("on", "off"), ("off", "off") })
        {
            var style = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = width, Height = height, Options = new() { ["gear"] = gear, ["wheel"] = wheel } });
            var parts = InputsOverlay.PartsOf(style, width, height);
            // The gear and the speed below it take one column.
            if (!parts.Speed.IsEmpty)
            {
                Assert.Equal((parts.Speed.X, parts.Speed.Width), (parts.Gear.X, parts.Gear.Width));
                Assert.True(parts.Speed.Y >= parts.Gear.Bottom + Math.Max(3, parts.Edge) && parts.Gear.Height >= parts.Speed.Height, $"{parts.Gear} and {parts.Speed}");
            }
            Box[] boxes = [.. new[] { parts.Graph, parts.Gear, parts.Wheel }.Where(box => !box.IsEmpty)];
            var whole = new Box(0, 0, width, height);
            Assert.All([.. boxes, parts.Speed], box => Assert.Equal(box, box.Intersect(whole)));
            for (var i = 1; i < boxes.Length; i++) Assert.True(boxes[i].X >= boxes[i - 1].Right + parts.Edge, $"{boxes[i - 1]} and {boxes[i]}");
            Assert.True(parts.Graph.Width + (2 * parts.Edge) >= width / 2);
            // What he has switched off is not there, and the wheel is round.
            Assert.True(gear == "on" || (parts.Gear.IsEmpty && parts.Speed.IsEmpty));
            Assert.True((wheel == "on" || parts.Wheel.IsEmpty) && parts.Wheel.Width == parts.Wheel.Height);
            var list = CockpitStage.Draw(_context, _overlay, style, new DisplayList());
            Assert.All(list.Commands.ToArray(), command => Assert.Equal(command.Box, command.Kind is DrawKind.Shape or DrawKind.Text ? command.Box : command.Box.Intersect(whole)));
            Assert.Empty(CockpitStage.CutOff(list));
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, -90)]
    [InlineData(-35.2f, 35)]
    [InlineData(-450, 450)]
    public void The_wheel_turns_as_his_own_does(float degrees, float clockwise)
    {
        _stage.Edit = frame => frame.Player.Steering = float.DegreesToRadians(degrees);
        At(480, () => Assert.Equal(clockwise, float.RadiansToDegrees(Assert.Single(Draw(Style()), command => command.Kind == DrawKind.Shape && command.Color == Ink.Key && command.Box.Width > 40).Size), 0.01f));
        // A game that does not say where the wheel is: it is grey and straight, and there is no line for it.
        _stage.Edit = frame => frame.Player.Steering = float.NaN;
        _stage.Drive(Coach);
        At(480, () =>
        {
            var list = Draw(Style());
            Assert.Equal(0, Assert.Single(list, command => command.Kind == DrawKind.Shape && command.Color == Ink.Off).Size);
            Assert.Empty(Curves(list, Ink.Key));
        });
    }

    /// <summary>His own size: side by side they took a tenth of its width from the graph.</summary>
    [Fact]
    public void With_the_gear_above_the_speed_the_graph_is_as_wide_as_with_the_speed_alone()
    {
        var style = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = 850, Height = 101 });
        var parts = InputsOverlay.PartsOf(style, 850, 101);
        Assert.Equal(850 - (4 * parts.Edge) - parts.Speed.Width - parts.Wheel.Width, parts.Graph.Width);
        Assert.Contains("km/h", CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, style, new DisplayList())));
    }

    [Fact]
    public void Gear_and_speed_stand_beside_the_graph()
    {
        At(300, () =>
        {
            var player = _stage.Race.Frame.Player;
            Assert.Equal([$"{player.Gear}", $"{MathF.Round(player.Speed * 3.6f)}", "km/h"], Texts());
            player.Gear = -1;
            Assert.Contains("R", Texts());
            player.Gear = 0;
            Assert.Contains("N", Texts());
        });

        string[] Texts() => CockpitStage.TextsOf(CockpitStage.Draw(_context, _overlay, Style(("compare", "none")), new DisplayList())).Split(" | ");
    }

    /// <summary>Like the one of the game: round corners, and at the end a half circle around the wheel. Solid as all the others, unless he wants to see through it.</summary>
    [Fact]
    public void Its_panel_is_round_and_what_lies_beside_the_corners_is_clear()
    {
        foreach (var clear in (bool[])[false, true])
        {
            var style = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, SeeThrough = clear });
            using var surface = new Surface(Width, Height);
            Painter.PaintAll(surface, CockpitStage.Draw(_context, _overlay, style, new DisplayList()), CockpitStage.Fonts);
            uint Alpha(int x, int y) => surface.Row(y)[x] >> 24;
            Assert.Equal((0u, 0u, 0u), (Alpha(0, 0), Alpha(Width - 1, 0), Alpha(Width - 20, 2)));
            Assert.Equal(clear ? 0xB0u : 0xFFu, Alpha(Width / 2, 1));
            // Where both halves of the panel meet nothing is painted twice.
            Assert.Equal(Alpha((Width / 2) - 1, 1), Alpha(Width / 2, 1));
        }
    }

    [Fact]
    public void In_the_pits_and_out_of_the_car_nothing_stays_red()
    {
        // At(430, () => Assert.Contains(Draw(Style()), command => command.Color == Comes));  // 261226-134130 CLA
        At(430, () => Assert.NotEmpty(Curves(Draw(Style()), Zone)));  // 261226-134130 CLA
        _stage.Edit = frame => frame.PlayerCar.OnPitRoad = true;
        // At(430, () => AssertCalm());  // 261226-134130 CLA
        At(430, AssertCalm);  // 261226-134130 CLA
        _stage.Edit = frame =>
        {
            frame.Cars[0] = CarSample.Unknown;
            frame.Player.Clear();
        };
        _stage.Drive(Coach);
        AssertCalm();

        void AssertCalm()
        {
            // var list = Draw(Style());  // 261226-134130 CLA
            var (list, (graph, now, _)) = (Draw(Style()), Frame(Style()));  // 261226-134130 CLA
            // Assert.DoesNotContain(list, command => command.Color == Comes || command.Color == Edge || command.Kind == DrawKind.Text);  // 261226-134130 CLA
            Assert.DoesNotContain(list, command => command.Color == Zone || command.Color == Comes || command.Color == Point || command.Color == Foot);  // 261226-134130 CLA
            // The line stays where it is: nothing jumps when he gets out for a moment.
            // Assert.InRange(Line(list), (Width / 2) - 2, (Width / 2) + 2);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            Assert.Contains(list, command => command.Kind == DrawKind.Fill && command.Color == Quiet(Ink.Key, 0.6f) && command.Box.Height == graph.Height && Math.Abs(command.Box.X - now) <= 1);
        }
    }

    [Fact]
    public void A_bought_lap_is_not_for_viewers_but_his_own_best_is()
    {
        var bought = new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Bought = true };
        _context.ForViewers = true;
        // At(430, () => Assert.Contains(Draw(Style()), command => command.Color == Comes));  // 261226-134130 CLA
        At(430, () => Assert.NotEmpty(Curves(Draw(Style()), Zone)));  // 261226-134130 CLA
        // _stage.Race.Target.Choose(new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Bought = true });  // 261226-134130 CLA
        _stage.Race.Target.Choose(bought);  // 261226-134130 CLA
        _stage.Race.Target.Name(Coach, bought);
        At(430, () =>
        {
            // ulong[] shown = [.. Draw(Style()).Select(command => command.Hash)];  // 261226-134130 CLA
            ulong[] nothing = [.. Draw(Style(("compare", "none"))).Select(command => command.Hash)], own = [.. Draw(Style(("compare", "own"))).Select(command => command.Hash)];  // 261226-134130 CLA
            Assert.All((string[])["target", "file"], compare => Assert.Equal(nothing, Draw(Style(("compare", compare))).Select(command => command.Hash)));
            Assert.NotEqual(nothing, own);
            // Assert.Equal(Draw(Style("0")).Select(command => command.Hash), shown);  // 261226-134130 CLA
            Assert.Equal(own, Draw(Style(("compare", "both"))).Select(command => command.Hash));  // 261226-134130 CLA
            _context.ForViewers = false;
            // Assert.Contains(Draw(Style()), command => command.Color == Comes);  // 261226-134130 CLA
            // removed  261226-134130 CLA
            Assert.NotEmpty(Curves(Draw(Style()), Zone));
        });
    }

    [Fact]
    public void Through_a_glass_overlay_the_game_is_seen_behind_the_areas_too()
    {
        var style = CockpitStage.Dress(_overlay, _stage.Info, 15, new OverlaySettings { Width = Width, Height = Height, SeeThrough = true });
        // At(430, () => Assert.Contains(Draw(style), command => command.Color == Colors.Standard.Brake.WithAlpha(0.8f)));  // 261226-134130 CLA
        At(430, () => Assert.NotEmpty(Curves(Draw(style), Ink.Brake.WithAlpha(0.3f))));  // 261226-134130 CLA
    }

    // [Fact]  // 261226-134130 CLA
    // removed  261226-134130 CLA
    [Theory]
    [InlineData("target")]
    [InlineData("both")]
    // public void Drawing_it_leaves_no_garbage()  // 261226-134130 CLA
    public void Drawing_it_leaves_no_garbage(string compare)  // 261226-134130 CLA
    {
        _stage.Race.Target.Name(Coach, TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f));
        // var (style, list) = (Style(), new DisplayList());  // 261226-134130 CLA
        var (style, list) = (Style(("compare", compare)), new DisplayList());  // 261226-134130 CLA
        for (var i = 0; i < 100; i++) CockpitStage.Draw(_context, _overlay, style, list);
        Garbage.AssertNone(() => Garbage.Of(() => CockpitStage.Draw(_context, _overlay, style, list)));
    }

    /// <summary>What was kept to draw the round ends of the lines quickly grew with every picture: twenty megabytes in an hour of driving.</summary>
    [Theory]
    [InlineData("target")]
    [InlineData("both")]
    public void Painting_it_for_laps_needs_no_more_memory_than_for_one(string compare)
    {
        _stage.Race.Target.Name(Coach, TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f));
        var style = Style(("compare", compare));
        var (now, before, dirty) = (new DisplayList(), new DisplayList(), new DirtyRegion());
        using var backdrop = new Backdrop();
        using var surface = new Surface(style.Size.Width, style.Size.Height);
        var pictures = 0;
        void Paint(float _)
        {
            // As the window of the overlay does it.
            (now, before) = (before, now);
            now.Begin(surface.Width, surface.Height, style.Background);
            _overlay.Compose(_context, style, now);
            dirty.Clear();
            if (pictures++ == 0) dirty.Add(surface.Bounds);
            else dirty.Compare(before, now);
            if (dirty.IsEmpty) return;
            if (pictures > 1 && now.StandsOnSame(before)) Painter.PaintMoving(surface, before, now, CockpitStage.Fonts, backdrop);
            else Painter.Paint(surface, now, CockpitStage.Fonts, dirty.Boxes, backdrop);
        }
        for (var lap = 0; lap < 2; lap++) _stage.Drive(Coach, each: Paint);
        pictures = 1;
        var needed = new List<long>();
        _stage.Drive(Coach, each: metres =>
        {
            if (Garbage.Of(() => Paint(metres)) is not 0 and var bytes) needed.Add(bytes);
        });
        // What grows needs a little in hundreds of them. Beside other tests the runtime counts the rest of this thread's buffer now and then, up to 8 KB, see Garbage: that hits a handful.
        Assert.True(pictures > 3000 && needed.Count < 40 && needed.TrueForAll(static bytes => bytes <= 8192), $"{needed.Count} of {pictures} pictures needed {needed.Sum()} bytes, one of them {needed.DefaultIfEmpty().Max()}");
    }

    /// <summary>Seen in others: the first braking point behind the line comes from the lap that begins there.</summary>
    [Fact]
    public void Across_the_line_the_next_lap_is_seen_already() => At(TargetStage.Length - 40, () =>
    {
        // var mark = Draw(Style("5")).FirstOrDefault(command => command.Kind == DrawKind.Trace && command.Color == FootDown);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.InRange(mark.Box.Width, (Width / 2) - 12, Width / 2);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        var (graph, now, _) = Frame(Style(("ahead", "5")), ahead: 5);
        var foot = Curves(Draw(Style(("ahead", "5"))), Foot);
        Assert.Equal((now, graph.Right), (foot[0].Box.X, foot[^1].Box.Right));
    });

    /// <summary>In his box and in the garage the graph is a flat line: nobody has to work it out sixty times a second. As soon as something moves it is there again.</summary>
    [Fact]
    public void While_the_car_and_his_feet_stand_still_nothing_moves_in_it()
    {
        var (style, stands, foot, gear) = (Style(), false, 0f, (sbyte)0);
        _stage.Edit = frame =>
        {
            if (stands) (frame.Player.Speed, frame.Player.ForwardSpeed, frame.Player.Throttle, frame.Player.Brake, frame.Player.Steering, frame.Player.Gear) = (0, 0, foot, 0, 0.1f, gear);
        };
        var (stood, moves) = (0.0, new List<(double Since, bool Moves)>());
        _stage.Drive(Coach, each: metres =>
        {
            if (!stands && metres > 1000) (stands, stood) = (true, _stage.Race.Now);
            if (metres > 3000) foot = 0.3f;
            if (metres > 4600) gear = 1;
            moves.Add((stands ? _stage.Race.Now - stood : -1, _overlay.Moves(_context, style)));
        });
        Assert.All(moves.Where(at => at.Since < Behind), at => Assert.True(at.Moves));
        // All that he has done before has left the graph.
        var still = moves.Where(at => at.Since > Behind + 1.1).ToArray();
        Assert.True(still.Length > 300 && !still[0].Moves);
        // Then he puts his foot down, and it is seen until it has gone through.
        var again = Array.FindIndex(still, at => at.Moves);
        Assert.True(again > 300);
        Assert.InRange(still.Skip(again).TakeWhile(at => at.Moves).Count() / 60.0, Behind + 0.8, Behind + 1.2);
        // On the grid he puts in the first gear, and that is seen at once too.
        var rest = still.Skip(again).SkipWhile(at => at.Moves).ToArray();
        Assert.True(rest.TakeWhile(at => !at.Moves).Count() is > 60 and var waits && waits < rest.Length);
    }

    // ---- how his wheel belongs to the way the car turns ----

    /// <summary>The ratio of his car and what its front tyres need are found while he drives, and what he did in a slide is left out.</summary>
    [Fact]
    public void From_the_bends_that_he_drives_the_app_learns_how_far_his_wheel_is_turned_in_them()
    {
        const float ratio = 36, slip = 0.0035f;
        var (ruler, luck) = (new WheelRuler(), new Random(3));
        // Before the first bend it is what is usual, and that is not far away.
        Assert.InRange(ruler.DegreesFor(0.5f, 35), 30, 45);
        for (var i = 0; i < 60 * 90; i++)
        {
            var (yaw, speed) = (((float)luck.NextDouble() - 0.5f) * 1.4f, 15 + (60 * (float)luck.NextDouble()));
            var wheel = (ratio * yaw / speed) + (slip * yaw * speed) + (0.05f * ((float)luck.NextDouble() - 0.5f));
            // One moment of ten he catches the car.
            ruler.Take(speed, yaw, i % 10 == 0 ? -2 * wheel : wheel);
        }
        foreach (var (yaw, speed) in new[] { (0.7f, 18f), (-0.4f, 40), (0.2f, 72) }) Assert.Equal(float.RadiansToDegrees((ratio * yaw / speed) + (slip * yaw * speed)), ruler.DegreesFor(yaw, speed), 1.5f);
        Assert.Equal((0f, float.NaN), (ruler.DegreesFor(0.5f, 0.5f), ruler.DegreesFor(float.NaN, 40)));
        // A standing car, a straight and a spin teach nothing.
        var known = ruler.DegreesFor(0.5f, 35);
        ruler.Take(2, 0.5f, 5);
        ruler.Take(60, 0.01f, 1);
        ruler.Take(20, 0.7f, 7);
        ruler.Take(float.NaN, float.NaN, float.NaN);
        Assert.Equal(known, ruler.DegreesFor(0.5f, 35));
    }
}
