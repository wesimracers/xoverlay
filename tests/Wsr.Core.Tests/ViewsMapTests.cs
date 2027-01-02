using System.Text.RegularExpressions;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class ViewsMapTests
{
    /// <summary>A round track of a kilometre: the lap begins in the west and goes north first, clockwise as seen from above.</summary>
    private static readonly TrackPoint[] Circle = [.. Enumerable.Range(0, 400).Select(i => new TrackPoint(159 - (159 * MathF.Cos(i * MathF.Tau / 400)), 159 * MathF.Sin(i * MathF.Tau / 400)))];
    private MapOverlay _overlay = new();
    private readonly ViewsStage _stage = new(150);

    private DisplayList Map(TrackView track, params (string Option, string Value)[] options)
    {
        var style = Style(options);
        var (width, height) = _overlay.Measure(_stage.Context, style);
        var list = new DisplayList();
        list.Begin(width, height, style.Background);
        _overlay.Draw(track, _stage.Context, style, list);
        return list;
    }

    private OverlayStyle Style(params (string Option, string Value)[] options)
    {
        // The size it starts with.
        // var settings = new OverlaySettings { TextSize = _overlay.Spec.HundredPercent };  // 261231-193552 CLA
        var settings = new OverlaySettings { TextSize = _overlay.Spec.HundredPercent, Options = { ["cars"] = "class" } };  // 261231-193552 CLA
        foreach (var (option, value) in options) settings.Options[option] = value;
        return _stage.Style(_overlay, settings: settings);
    }

    /// <summary>The ring of the driver: the largest white disc. It comes last, so nothing hides it.</summary>
    // private static DrawCommand Me(DisplayList list) => list.Commands[^3] is { Kind: DrawKind.Shape } ring && ring.Resource == MapOverlay.Disc && ring.Color == Theme.Standard.Key ? ring : throw new InvalidOperationException("The driver is not on top.");  // 261231-193552 CLA
    private static DrawCommand Me(DisplayList list) => list.Commands[^1] is { Kind: DrawKind.Text } && list.Commands[^3] is { Kind: DrawKind.Shape or DrawKind.Fill } around && around.Color == Theme.Standard.Key ? around : list.Commands[^3] is { Kind: DrawKind.Shape } ring && ring.Resource == MapOverlay.Disc && ring.Color == Theme.Standard.Key ? ring : throw new InvalidOperationException("The driver is not on top.");  // 261231-201156 CLA

    /// <summary>To the part of a pixel by which it is moved.</summary>
    private static (float X, float Y) Middle(in DrawCommand command) => (command.Box.X + (command.IsShifted ? command.X0 : 0) + (command.Box.Width / 2f), command.Box.Y + (command.IsShifted ? command.Y0 : 0) + (command.Box.Height / 2f));

    private static DrawCommand[] Lines(DisplayList list) => [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Path)];

    /// <summary>What moves: everything that is written over the road and what stands beside it.</summary>
    private static DrawCommand[] Moving(DisplayList list) => list.Commands[list.Still..].ToArray();

    /// <summary>How far a place in the window is from the middle of the road.</summary>
    private static float FromRoad(DisplayList list, float x, float y)
    {
        var points = list.PointsOf(Lines(list)[0]);
        var least = float.MaxValue;
        for (var i = 2; i < points.Length; i += 2) least = Math.Min(least, Surface.Distance(x, y, points[i - 2], points[i - 1], points[i], points[i + 1]));
        return least;
    }

    [Fact]
    public void Until_the_shape_is_known_the_same_window_holds_a_strip()
    {
        var none = Map(new TrackView { Outline = [], Corners = [] });
        Assert.Contains("The map comes after one lap", ViewsStage.Texts(none));
        var known = Map(new TrackView { Outline = Circle, Corners = [] });
        Assert.DoesNotContain("The map comes after one lap", ViewsStage.Texts(known));
        Assert.Equal(2, Lines(known).Length);
        Assert.Equal((384, 272), (none.Width, none.Height));
        Assert.Equal((384, 272), (known.Width, known.Height));
        // Who wants the strip gets a flat one, and it says nothing about a map.
        var strip = Map(new TrackView { Outline = [], Corners = [] }, ("shape", "strip"));
        Assert.Equal((700, 100), (strip.Width, strip.Height));
        Assert.DoesNotContain("The map comes after one lap", ViewsStage.Texts(strip));
    }

    /// <summary>He starts the race anew. For six seconds the race state knows nothing, and the map turned into a strip that said "The map comes after one lap", and back.</summary>
    [Fact]
    public void After_a_restart_the_road_stays_where_it_is()
    {
        var script = ViewsStage.Script with { Sim = Sim.LeMansUltimate };
        var (stage, clock, last) = (new ViewsStage(180, script), 180.0, 0.0);
        var before = stage.Draw(_overlay, Style());
        Assert.Equal(2, Lines(before).Length);
        var again = new RaceSimulator(script with { Seed = script.Seed + 1 });
        foreach (var other in new[] { false, true })
        {
            var info = other ? again.Info with { Version = 2, Track = again.Info.Track with { Key = "lmu-another", Name = "Another Ring" } } : again.Info;
            again.RunUntil(again.Time + 3, 0.25, stage.Frame, frame =>
            {
                (frame.SessionId, frame.Clock, last) = (other ? 77 : frame.SessionId, clock + frame.SessionTime, frame.SessionTime);
                stage.Race.Update(frame, other ? info with { SessionId = 77 } : info);
            });
            Assert.True(stage.Race.Session.Settling);
            var now = stage.Draw(_overlay, Style());
            // On another track there is nothing to show yet.
            Assert.Equal(other, ViewsStage.Texts(now).Contains("The map comes after one lap"));
            if (!other) Assert.Equal(before.StillHash, now.StillHash);
        }
    }

    /// <summary>"Call this corner turn fifteen": the road is the same one, and the numbers beside it are others in the next picture.</summary>
    [Fact]
    public void The_number_that_he_gives_a_turn_stands_on_the_map_at_once()
    {
        // A track that is on no list: there his number counts more than ours.
        var stage = new ViewsStage(1);
        stage.Others = stage.Info with { Version = stage.Info.Version + 1, Track = stage.Info.Track with { Key = "another-ring", Path = "another ring", Name = "Another Ring" } };
        stage.Run(200);
        var track = stage.Race.Track;
        var (road, before) = (track.Outline, Numbers());
        Assert.True(before.Length > 3);
        Assert.DoesNotContain("15", before);
        track.Call(track.Turns.Last(corner => corner.Official > 0).Apex, "15");
        Assert.Same(road, track.Outline);
        Assert.Contains("15", Numbers());
        Assert.Equal(before.Length, Numbers().Length);

        // Only what stands still: the cars carry their places.
        string[] Numbers() => stage.Draw(_overlay, Style()) is var list ? [.. list.Commands[..list.Still].ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => list.TextOf(command).ToString())] : [];
    }

    [Theory]
    [InlineData(0.00f, "0", -1, 0)]
    [InlineData(0.25f, "0", 0, -1)]
    [InlineData(0.50f, "0", 1, 0)]
    [InlineData(0.75f, "0", 0, 1)]
    [InlineData(0.00f, "90", 0, -1)]
    [InlineData(0.00f, "180", 1, 0)]
    [InlineData(0.00f, "270", 0, 1)]
    public void North_is_up_and_turning_goes_clockwise(float place, string turned, int right, int down)
    {
        _stage.Frame.PlayerCar.LapFraction = place;
        var list = Map(new TrackView { Outline = Circle, Corners = [] }, ("turned", turned));
        var (x, y) = Middle(Me(list));
        // The circle is as high as the window, but for the room of the numbers.
        var radius = (Lines(list)[1].Box.Height - 5) / 2f;
        Assert.InRange(radius, 100, 120);
        Assert.InRange(x, 192 + (right * radius) - 1, 192 + (right * radius) + 1);
        Assert.InRange(y, 136 + (down * radius) - 1, 136 + (down * radius) + 1);
    }

    [Fact]
    public void A_long_track_is_turned_to_fill_the_window_unless_north_shall_be_up()
    {
        TrackPoint[] tall = [.. Circle.Select(point => new TrackPoint(point.X * 0.3f, point.Y))];
        int Width(string turned) => Map(new TrackView { Outline = tall, Corners = [] }, ("turned", turned)) is var list ? Lines(list)[0].Box.Width : 0;
        Assert.True(Width("fit") > Width("0") * 2);
    }

    // ---- sharp at every size ----

    /// <summary>"The widget map distorce when 200%": the road was made of straight pieces that nobody saw at half the size, and drawn over each other they frayed at the edges.</summary>
    [Theory]
    [InlineData(160, 120)]
    [InlineData(240, 170)]
    [InlineData(384, 272)]
    [InlineData(600, 200)]
    [InlineData(200, 400)]
    [InlineData(800, 560)]
    [InlineData(1900, 1300)]
    public void The_road_is_a_smooth_curve_and_a_circle_stays_a_circle_in_every_window(int width, int height)
    {
        // A lap with few points in it: every one is a corner of the figure, and none may be one in the picture.
        TrackPoint[] few = [.. Circle.Where((_, i) => i % 10 == 0)];
        var list = Sized(new TrackView { Outline = few, Corners = [] }, width, height);
        var road = Lines(list)[1];
        var points = list.PointsOf(road);
        Assert.InRange(road.Box.Width - road.Box.Height, -1, 1);
        Assert.InRange(road.Box.Height, Math.Min(width, height) * 0.6f, Math.Min(width, height));
        Assert.Equal((points[0], points[1]), (points[^2], points[^1]));
        var (middle, radius) = ((X: width / 2f, Y: height / 2f), (road.Box.Width - road.Size - 3) / 2);
        for (var i = 2; i < points.Length; i += 2)
        {
            // Neither a point nor the middle of a piece is beside the circle by more than anybody can see.
            foreach (var (x, y) in new[] { (points[i], points[i + 1]), ((points[i] + points[i - 2]) / 2, (points[i + 1] + points[i - 1]) / 2) })
                Assert.InRange(MathF.Sqrt(MathF.Pow(x - middle.X, 2) + MathF.Pow(y - middle.Y, 2)), radius - 1, radius + 1);
            if (i < 4) continue;
            var (before, now) = (MathF.Atan2(points[i - 1] - points[i - 3], points[i - 2] - points[i - 4]), MathF.Atan2(points[i + 1] - points[i - 1], points[i] - points[i - 2]));
            Assert.True(MathF.Abs(MathF.IEEERemainder(now - before, MathF.Tau)) < 0.25f, $"a corner of {float.RadiansToDegrees(now - before):F0} degrees at {points[i - 2]:F0}, {points[i - 1]:F0}");
        }
    }

    /// <summary>A large map does not need giant cars, and on a small one they must still be seen.</summary>
    [Fact]
    public void Everything_grows_with_the_window_and_less_than_it_does()
    {
        var track = new TrackView { Outline = Circle, Corners = [new Corner { Official = 1, Apex = 0.1f, Turn = 90 }] };
        (float, float, float, float)? before = null;
        foreach (var (width, height) in new[] { (240, 170), (384, 272), (800, 560) })
        {
            var list = Sized(track, width, height, "rivals");
            var number = list.Commands.ToArray().Single(command => command.Kind == DrawKind.Text);
            var dot = Moving(list).First(command => command.Color != Theme.Standard.Panel);
            (float, float, float, float) now = (Me(list).Box.Width, dot.Box.Width, Lines(list)[1].Size, _stage.Fonts.ById(number.Resource).Size);
            Assert.True(now.Item1 >= 11 && now.Item2 >= 6 && now.Item3 > 2 && now.Item4 >= 9, $"{width}: {now}");
            if (before is { } small)
                foreach (var (larger, smaller) in new[] { (now.Item1, small.Item1), (now.Item2, small.Item2), (now.Item3, small.Item3), (now.Item4, small.Item4) }) Assert.InRange(larger / smaller, 1.1f, 1.7f);
            before = now;
        }
        // Assert.Equal(15, Me(Sized(track, 384, 272)).Box.Width);  // 261231-193552 CLA
        Assert.Equal(15, Me(Sized(track, 384, 272, "rivals")).Box.Width);  // 261231-201156 CLA
        // With his place in it he is the largest of all.
        Assert.True(Me(Sized(track, 384, 272)).Box.Width >= 21);
    }

    /// <summary>The start size, or any other.</summary>
    private DisplayList Sized(TrackView track, int width, int height, string off = "", string turned = "fit") => _stage.Draw(_overlay = new MapOverlay(),
        _stage.Style(_overlay, settings: new OverlaySettings { TextSize = _overlay.Spec.HundredPercent, Width = width, Height = height, Options = { ["turned"] = turned, [off] = "off" } }), new Drawing(track).Draw(_overlay, _stage.Context));

    /// <summary>A lambda cannot hold a view.</summary>
    private sealed class Drawing(TrackView track)
    {
        private readonly IReadOnlyList<TrackPoint> _outline = track.Outline;
        private readonly IReadOnlyList<Corner> _corners = track.Corners;

        public Action<OverlayStyle, DisplayList> Draw(MapOverlay overlay, OverlayContext context) => (style, list) => overlay.Draw(new TrackView { Outline = _outline, Corners = _corners }, context, style, list);
    }

    // ---- numbers of the turns ----

    /// <summary>The lap of the simulator with its eleven corners, as metres and as corners.</summary>
    private static (TrackPoint[] Shape, Corner[] Corners) Park()
    {
        var truth = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gt3, 1)], Player = 0 });
        return ([.. Enumerable.Range(0, 400).Select(i => truth.PointAt(i / 400f)).Select(point => new TrackPoint(point.X, point.Y))],
            [.. DemoTrack.Default.Bends.Select((bend, i) => new Corner
            {
                Official = i + 1, Entry = bend.Start, Apex = bend.Start + (bend.Length / 2 / DemoTrack.Default.Length), Exit = bend.Start + (bend.Length / DemoTrack.Default.Length), Left = bend.Radius > 0, Turn = 60,
            })]);
    }

    /// <summary>Where the places of a lap are in a picture: found from the road that was drawn, whichever way up it is.</summary>
    private static Func<float, (float X, float Y)> PlacesIn(DisplayList list, TrackPoint[] shape)
    {
        var points = list.PointsOf(Lines(list)[0]).ToArray();
        var ((left, right), (top, bottom)) = (Edges(points.Where((_, i) => i % 2 == 0)), Edges(points.Where((_, i) => i % 2 == 1)));
        foreach (var turn in new Func<TrackPoint, (float X, float Y)>[] { point => (point.X, -point.Y), point => (point.Y, point.X), point => (-point.X, point.Y), point => (-point.Y, -point.X) })
        {
            var turned = shape.Select(turn).ToArray();
            var ((west, east), (north, south)) = (Edges(turned.Select(point => point.X)), Edges(turned.Select(point => point.Y)));
            (float X, float Y)[] fitted = [.. turned.Select(point => (left + ((point.X - west) * (right - left) / (east - west)), top + ((point.Y - north) * (bottom - top) / (south - north))))];
            if (fitted.All(point => FromRoad(list, point.X, point.Y) < 1)) return place => fitted[(int)MathF.Round((place + 1) * shape.Length) % shape.Length];
        }
        throw new InvalidOperationException("The road has another shape.");

        static (float Least, float Most) Edges(IEnumerable<float> values) => (values.Min(), values.Max());
    }

    /// <summary>"Map should have corners numbers". They stand on the outside, turn with the map, and no car that drives past covers one: not even one that carries its place.</summary>
    [Theory]
    [InlineData(240, 170, "fit")]
    [InlineData(384, 272, "fit")]
    [InlineData(384, 272, "90")]
    [InlineData(384, 272, "180")]
    [InlineData(384, 272, "270")]
    [InlineData(300, 420, "fit")]
    [InlineData(800, 560, "0")]
    public void Every_corner_has_its_number_beside_the_road_where_nothing_covers_it(int width, int height, string turned)
    {
        var (shape, corners) = Park();
        var list = Sized(new TrackView { Outline = shape, Corners = corners }, width, height, "rivals", turned);
        var numbers = list.Commands[..list.Still].ToArray().Where(command => command.Kind == DrawKind.Text).ToArray();
        Assert.Equal(Enumerable.Range(1, 11), numbers.Select(number => int.Parse(list.TextOf(number))).Order());
        var where = PlacesIn(list, shape);
        var plate = Me(list).Box.Width * 17 / 15f;
        var outside = 0;
        foreach (var number in numbers)
        {
            var (x, y) = Middle(number);
            var corner = corners[int.Parse(list.TextOf(number)) - 1];
            Assert.True(number.Box.Intersect(new Box(0, 0, width, height).Inset(1)) == number.Box, $"{number.Box} at the edge");
            Assert.True(FromRoad(list, x, y) > (plate / 2) + (number.Box.Height / 2f) - 1, $"{corner.Official}: a plate covers it");
            Assert.Single(numbers, other => other.Box.Overlaps(number.Box));
            // It belongs to its corner: no other one is nearer.
            Assert.Equal(corner.Official, corners.MinBy(other => Far(where(other.Apex), x, y))!.Official);
            var (from, apex, to) = (where(corner.Apex - 0.006f), where(corner.Apex), where(corner.Apex + 0.006f));
            if (((x - apex.X) * (from.Y - to.Y)) + ((y - apex.Y) * (to.X - from.X)) > 0 == corner.Left) outside++;
        }
        Assert.InRange(outside, 9, 11);

        static float Far((float X, float Y) one, float x, float y) => MathF.Sqrt(MathF.Pow(one.X - x, 2) + MathF.Pow(one.Y - y, 2));
    }

    /// <summary>With every lap the corners and the road are measured anew, and nobody wants to see numbers walk. When a number belongs to another corner it goes there, once.</summary>
    [Fact]
    public void Numbers_stay_where_they_are_until_they_are_wrong()
    {
        var (shape, corners) = Park();
        var before = Texts(shape, corners);
        Assert.Equal(11, before.Length);
        Assert.Equal(before, Texts(shape, [.. corners.Select((corner, i) => corner with { Apex = corner.Apex + (i % 2 == 0 ? 0.008f : -0.008f), BrakingStart = 0.5f, ApexSpeed = 30 })]));
        // The slowest place of the long third turn is at its end.
        Assert.Equal(before, Texts(shape, [.. corners.Select((corner, i) => i == 2 ? corner with { Apex = corner.Exit } : corner)]));
        // Two metres farther out everywhere is less than a pixel.
        Assert.Equal(before, Texts([.. shape.Select(point => new TrackPoint(point.X + 2, point.Y - 2))], corners));
        // Now the road is a little wider than everybody thought: every number goes along with it, and none hops over it.
        foreach (var (one, other) in before.Zip(Texts([.. shape.Select(point => point with { X = point.X * 1.03f })], corners)))
            Assert.True(one.Text == other.Text && Math.Abs(one.Box.X - other.Box.X) < 9 && Math.Abs(one.Box.Y - other.Box.Y) < 9, $"{one} and {other}");
        before = Texts(shape, corners);
        // One that nobody knew yet: the others stay.
        var all = Texts(shape, [.. corners[..4], .. corners[5..]]);
        Assert.Equal(["5"], before.Except(all).Select(number => number.Text));
        Assert.Equal(before, Texts(shape, corners).OrderBy(number => int.Parse(number.Text)));
        // The first bend was none: every other counts one less.
        var now = Texts(shape, [.. corners[1..].Select(corner => corner with { Official = corner.Official - 1 })]);
        Assert.Equal(before[..^1].Select(number => number.Text), now.Select(number => number.Text));
        foreach (var (one, other) in before[1..].Zip(now)) Assert.True(Math.Abs((one.Box.X + one.Box.Right - other.Box.X - other.Box.Right) / 2) < 15 && Math.Abs(one.Box.Y - other.Box.Y) < 15, $"{one} and {other}");
        // On the next track nothing of this one is left: they stand as on a map that has just been opened.
        TrackPoint[] next = [.. shape.Select(point => new TrackPoint(point.Y * 0.8f, point.X))];
        var there = Texts(next, corners);
        _overlay = new MapOverlay();
        Assert.Equal(Texts(next, corners), there);

        (string Text, Box Box)[] Texts(TrackPoint[] road, Corner[] turns)
        {
            var list = Map(new TrackView { Outline = road, Corners = turns }, ("rivals", "off"));
            return [.. list.Commands[..list.Still].ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => (list.TextOf(command).ToString(), command.Box))];
        }
    }

    [Fact]
    public void Who_stands_in_his_box_or_has_left_is_not_in_the_way()
    {
        var before = Map(new TrackView { Outline = Circle, Corners = [] }, ("rivals", "off")).Count;
        var others = Enumerable.Range(0, _stage.Frame.CarCount).Where(car => !_stage.Race.SameClass(car, _stage.Race.Me)).ToArray();
        _stage.Frame.Cars[others[0]].Spot = TrackSpot.PitStall;
        _stage.Frame.Cars[others[1]].Spot = TrackSpot.NotInWorld;
        // A dark edge and a coloured middle for each of them.
        Assert.Equal(before - 4, Map(new TrackView { Outline = Circle, Corners = [] }, ("rivals", "off")).Count);
    }

    private static bool IsWarning(DrawCommand command) => command.Kind == DrawKind.Shape && command.Resource == Shapes.TriangleUp && command.Color == Theme.Standard.Caution;

    [Fact]
    public void A_car_in_trouble_is_a_warning_sign_and_the_driver_still_finds_himself()
    {
        var other = Other();
        var (me, stands) = (_stage.Race.Me, _stage.Frame.Cars[other].LapFraction);
        _stage.Edit = frame => (frame.Cars[other].LapFraction, frame.Cars[other].Spot, frame.Cars[me].Spot) = (stands, TrackSpot.OffTrack, TrackSpot.OffTrack);
        _stage.Run(_stage.Frame.SessionTime + 10);
        Assert.Equal(CarStatus.OffTrack, _stage.Race.Status[me]);
        foreach (var shape in new[] { "map", "strip" })
        {
            var list = Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape));
            Assert.Single(list.Commands.ToArray(), IsWarning);
            Assert.False(Me(list).Box.IsEmpty);
        }
    }

    /// <summary>Who has crashed gets the repair flag, and that is his state then. He still stands there, and those who drive past must not hide him.</summary>
    [Fact]
    public void A_wreck_with_a_repair_flag_is_a_warning_that_nobody_covers()
    {
        var (wreck, mate) = (Other(), _stage.CarAt(5));
        var stands = _stage.Frame.Cars[wreck].LapFraction;
        _stage.Edit = frame => (frame.Cars[wreck].LapFraction, frame.Cars[wreck].Flags) = (stands, CarFlags.Repair);
        _stage.Run(_stage.Frame.SessionTime + 10);
        Assert.Equal(CarStatus.MustRepair, _stage.Race.Status[wreck]);
        _stage.Frame.Cars[mate].LapFraction = stands;
        foreach (var shape in new[] { "map", "strip" })
        {
            var commands = Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape), ("rivals", "off")).Commands.ToArray();
            var sign = Array.FindIndex(commands, IsWarning);
            Assert.True(sign > 0);
            // After it only the driver himself is drawn.
            Assert.Equal(commands.Length - 5, sign);
        }
    }

    /// <summary>
    /// "Safety car is counting for stop-car alert = should not": two of them led him to the start under the sign for a car that stands. In two recorded races it stood in the pit
    /// lane for a third and for half of the time, a little behind the start line.
    /// </summary>
    [Fact]
    public void The_safety_car_has_its_name_on_the_track_and_is_never_a_warning()
    {
        var pace = _stage.Frame.CarCount;
        _stage.Others = _stage.Info with { Version = 99, Drivers = [.. _stage.Info.Drivers, new DriverEntry { CarIndex = pace, EntryId = 77, Name = "Pace Car", CarNumber = "0", IsPaceCar = true, ClassId = 11 }] };
        foreach (var waits in new[] { true, false })
        {
            _stage.Edit = frame =>
            {
                frame.CarCount = pace + 1;
                frame.Cars[pace] = CarSample.Unknown with { Spot = waits ? TrackSpot.PitLane : TrackSpot.OnTrack, OnPitRoad = waits, LapFraction = 0.05f, SeenAt = frame.SessionTime, Lap = 1, LapsCompleted = 0 };
            };
            _stage.Run(_stage.Frame.SessionTime + 5);
            foreach (var shape in new[] { "map", "strip" })
            {
                var list = Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape));
                Assert.Equal(waits ? 0 : 1, ViewsStage.Texts(list).Count(text => text == "SC"));
                Assert.DoesNotContain(list.Commands.ToArray(), IsWarning);
            }
        }
    }

    /// <summary>A car of another class.</summary>
    private int Other() => Enumerable.Range(0, _stage.Frame.CarCount).First(car => !_stage.Race.SameClass(car, _stage.Race.Me));

    /// <summary>Our own laps find three bends where everybody counts one turn: the largest one has the number.</summary>
    [Fact]
    public void Every_turn_has_its_number_once()
    {
        Corner Bend(int official, float apex, float degrees = 40) => new() { Official = official, Apex = apex, Turn = degrees };
        Corner[] corners = [Bend(3, 0.12f), Bend(3, 0.18f, 90), Bend(3, 0.22f), Bend(0, 0.4f), Bend(4, 0.62f)];
        foreach (var shape in new[] { "map", "strip" })
        {
            var list = Map(new TrackView { Outline = Circle, Corners = corners }, ("shape", shape), ("rivals", "off"));
            Assert.Equal(["3", "4"], ViewsStage.Texts(list));
            if (shape == "strip") Assert.Equal(OnStrip(0.18f), Middle(list.Commands.ToArray().First(command => command.Kind == DrawKind.Text)).X, 2f);
        }
    }

    [Fact]
    public void Signs_and_numbers_stand_beside_the_road_and_cover_nothing()
    {
        Corner[] corners = [.. Enumerable.Range(1, 10).Select(turn => new Corner { Official = turn, Apex = turn / 11f, Left = turn % 2 == 0 })];
        var track = new TrackView
        {
            Outline = Circle, Corners = corners, Damp = 0b111 | (0b11UL << 30), Slippery = new SlipperyStretch[] { new(3 / 11f, 0.4f, 0.1f, 5, 0) },
            Traps = new TrapPlace[] { new(5 / 11f, 5, 5), new(5.5f / 11, 5, 5), new(0.94f, 5, 5) },
        };
        for (var again = 0; again < 2; again++)
        {
            var list = Map(track, ("rivals", "off"));
            var commands = list.Commands.ToArray();
            // Every sign has a dark edge below it.
            var signs = commands.Where(command => command.Kind == DrawKind.Text || (command.Kind == DrawKind.Shape && command.Color != Theme.Standard.Panel && (command.Resource == Shapes.Drop || (command.Resource == Shapes.TriangleUp && command.Box.Width == 13))))
                .Select(command => (Middle(command).X, Middle(command).Y, command.Box)).ToArray();
            Assert.Equal(10 + 6, signs.Length);
            foreach (var (x, y, box) in signs)
            {
                Assert.True(FromRoad(list, x, y) > (box.Height / 2f) + 3, $"{x}, {y} on the road");
                Assert.Single(signs, other => Math.Abs(other.X - x) < (other.Box.Width + box.Width) / 2f && Math.Abs(other.Y - y) < (other.Box.Height + box.Height) / 2f);
            }
        }
    }

    [Fact]
    public void The_strip_reads_from_left_to_right_with_a_lane_for_every_class()
    {
        for (var car = 0; car < _stage.Frame.CarCount; car++) _stage.Frame.Cars[car].LapFraction = car / (float)_stage.Frame.CarCount;
        var list = Map(new TrackView { Outline = [], Corners = [] }, ("shape", "strip"), ("rivals", "off"));
        var plates = _stage.Race.Info.Drivers.Where(driver => driver is not null).Select(driver => ClassPlates.For(driver!, PlateStyle.RealPlates, 1).Plate).Distinct().ToArray();
        Assert.Equal(3, plates.Length);
        for (var car = 0; car < _stage.Frame.CarCount; car++)
        {
            if (car == _stage.Race.Me) continue;
            var (plate, x) = (ClassPlates.For(_stage.Race.Info.Driver(car)!, PlateStyle.RealPlates, 1).Plate, OnStrip(car / (float)_stage.Frame.CarCount));
            Assert.Contains(list.Commands.ToArray(), command => command.Kind == DrawKind.Fill && command.Color == plate && command.Box.Width < 6 && Math.Abs(Middle(command).X - x) < 0.3f);
        }
        Assert.Equal(OnStrip(_stage.Race.Me / (float)_stage.Frame.CarCount), Middle(Me(list)).X, 0.3f);
    }

    /// <summary>Where a place of the lap is on a strip of the start size.</summary>
    private static float OnStrip(float place) => 13 + (place * (700 - 26));

    [Fact]
    public void What_is_wet_or_slippery_across_the_line_is_drawn_at_both_ends()
    {
        var track = new TrackView { Outline = [], Corners = [], Damp = (1UL << 39) | 1, Slippery = new SlipperyStretch[] { new(0.95f, 0.05f, 0.1f, 5, 0) } };
        var list = Map(track, ("shape", "strip"));
        foreach (var color in new[] { Theme.Standard.Wet, Theme.Standard.Caution })
        {
            var parts = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Color == color).Select(command => command.Box).ToArray();
            Assert.Equal(2, parts.Length);
            Assert.Contains(parts, part => part.X == 13);
            Assert.Contains(parts, part => part.Right == 700 - 13);
        }
        // On the map it is one piece of road, and every one has a sign beside its colour.
        var map = Map(track with { Outline = Circle });
        Assert.Contains(map.Commands.ToArray(), command => command.Kind == DrawKind.Shape && command.Color == Theme.Standard.Wet);
        Assert.Contains(map.Commands.ToArray(), command => command.Kind == DrawKind.Shape && command.Color == Theme.Standard.Caution);
    }

    /// <summary>The whole way: five cars on their first dry tyres lose time in one place, and that place is blue on the map that the driver's own laps have drawn.</summary>
    [Fact]
    public void A_corner_that_stays_wet_is_blue()
    {
        var stage = new ViewsStage(639, new DemoScript
        {
            Track = SmallTracks.SmallPark(2200),
            Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 5)], Formation = 10, RaceSeconds = 1000, Player = 1, Seed = 31, Weather = [new(0, 5, 0.3f), new(200, 4, 0.1f), new(420, 3, 0), new(900, 2, 0)],
            Plants = [.. Enumerable.Range(2, 5).Select(car => new Plant(PlantKind.ChangesTyres, 440, 5000, car)), new(PlantKind.SlowPlace, 0, 5000, Place: 0.5f, Length: 0.1f, Strength: 0.15f)],
        }, perSecond: 10);
        var strip = stage.Draw(_overlay, Style(("shape", "strip"))).Commands.ToArray();
        var blue = Assert.Single(strip, command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Wet).Box;
        Assert.InRange(blue.X, OnStrip(0.5f) - 2, OnStrip(0.5f) + 2);
        Assert.InRange(blue.Right, OnStrip(0.6f) - 2, OnStrip(0.6f) + 2);
        var map = stage.Draw(_overlay, Style()).Commands.ToArray();
        Assert.Contains(map, command => command.Kind == DrawKind.Path && command.Color == Theme.Standard.Wet);
        Assert.Single(map, command => command.Kind == DrawKind.Shape && command.Resource == Shapes.Drop && command.Color == Theme.Standard.Wet);
    }

    [Fact]
    // public void The_leader_and_the_neighbours_carry_their_place_and_the_car_he_talks_about_a_ring()  // 261231-193552 CLA
    public void He_and_his_neighbours_carry_their_place_and_the_car_he_talks_about_a_ring()  // 261231-193552 CLA
    {
        var (me, mine) = (_stage.Race.Me, _stage.Frame.PlayerCar.ClassPosition);
        // int[] places = [.. new[] { 1, mine - 1, mine + 1 }.Where(place => place is > 0 and < 6 && place != mine).Distinct().Order()];  // 261231-193552 CLA
        int[] places = [.. new[] { mine - 1, mine, mine + 1 }.Where(place => place is > 0 and < 6)];  // 261231-193552 CLA
        // Far apart from each other and from him.
        // for (var i = 0; i < places.Length; i++) _stage.Frame.Cars[_stage.CarAt(places[i])].LapFraction = (_stage.Frame.Cars[me].LapFraction + (0.2f * (i + 1))) % 1;  // 261231-193552 CLA
        for (var i = 0; i < places.Length; i++)  // 261231-193552 CLA
            if (places[i] != mine) _stage.Frame.Cars[_stage.CarAt(places[i])].LapFraction = (_stage.Frame.Cars[me].LapFraction + (0.2f * (i + 1))) % 1;
        foreach (var shape in new[] { "map", "strip" })
        {
            Assert.Equal(places, ViewsStage.Texts(Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape))).Select(int.Parse).Order());
            Assert.Empty(ViewsStage.Texts(Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape), ("rivals", "off"))));
        }

        var other = Other();
        foreach (var shape in new[] { "map", "strip" })
        {
            int Rings(double until)
            {
                _stage.Context.Pointed = new PointedCar(other, until);
                return Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape), ("rivals", "off")).Commands.ToArray().Count(command => command.Color == Theme.Standard.Key && command.Kind is DrawKind.Fill or DrawKind.Shape);
            }
            Assert.Equal(1, Rings(_stage.Race.Now + 3) - Rings(_stage.Race.Now - 0.1));
        }
    }

    /// <summary>His words: "the cars must show in yellow-shine", and he can choose the colours of the classes instead.</summary>
    [Fact]
    public void The_cars_are_bright_yellow_until_he_wants_the_colours_of_the_classes()
    {
        int Yellow(string cars) => Map(new TrackView { Outline = Circle, Corners = [] }, ("cars", cars)).Commands.ToArray().Count(command => command.Color == Rgba.Rgb(0xFFF000));
        Assert.True(Yellow("bright") >= 5);
        Assert.Equal(0, Yellow("class"));
        Assert.Equal("bright", Assert.IsType<ChoiceOption>(_overlay.Spec.Options.Single(option => option.Id == "cars")).Default);
    }

    /// <summary>In a fight the next car is right behind the driver's own sign: half of a number would be left.</summary>
    [Fact]
    public void A_place_is_readable_or_not_there()
    {
        var (me, mine) = (_stage.Race.Me, _stage.Frame.PlayerCar.ClassPosition);
        var random = new Random(8);
        for (var i = 0; i < 100; i++)
        {
            foreach (var place in new[] { 1, mine - 1, mine + 1 })
                if (place is > 0 and < 6 && place != mine) _stage.Frame.Cars[_stage.CarAt(place)].LapFraction = (_stage.Frame.Cars[me].LapFraction + 1 + ((random.NextSingle() - 0.5f) * 0.1f)) % 1;
            // Whoever has not looked before sees them at once where they are now.
            _overlay = new MapOverlay();
            foreach (var shape in new[] { "map", "strip" })
            {
                // The ring of a stop that would cost him two seconds is right among them.
                var commands = Map(new TrackView { Outline = Circle, Corners = [], StopLoss = random.Next(2) == 0 ? null : 2 }, ("shape", shape)).Commands.ToArray();
                for (var one = 0; one < commands.Length; one++)
                {
                    if (commands[one].Kind != DrawKind.Text) continue;
                    foreach (var later in commands[(one + 1)..]) Assert.False(later.Box.Overlaps(commands[one].Box.Inset(4)), $"{shape}: {later.Box} covers {commands[one].Box}");
                }
            }
        }
    }

    /// <summary>His words: "I could only see the 11, so no car position for ahead and behind". All three were on one spot of the map.</summary>
    [Theory]
    [InlineData("map"), InlineData("strip")]
    public void In_a_fight_all_three_places_are_there(string shape)
    {
        var (me, mine) = (_stage.Race.Me, _stage.Frame.PlayerCar.ClassPosition);
        int[] places = [.. new[] { mine - 1, mine, mine + 1 }.Where(place => place is > 0 and < 6)];
        Assert.True(places.Length > 1);
        foreach (var here in Enumerable.Range(0, 40).Select(step => step / 40f))
            foreach (var apart in new[] { 0, 0.002f, 0.01f, 0.03f })
            {
                // At the very ends of a strip there is no room beside him.
                if (shape == "strip" && here is < 0.1f or > 0.9f) continue;
                _stage.Frame.Cars[me].LapFraction = here;
                foreach (var place in places) _stage.Frame.Cars[_stage.CarAt(place)].LapFraction = LapPlace.Within(here + ((mine - place) * apart));
                _overlay = new MapOverlay();
                Assert.Equal(places, ViewsStage.Texts(Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape))).Select(int.Parse).Order());
            }
    }

    [Fact]
    public void The_small_ring_is_as_far_behind_as_a_stop_costs()
    {
        var stage = new ViewsStage(420);
        var race = stage.Race;
        foreach (var (place, loss) in new[] { (0.8f, 35f), (0.1f, 35f), (0.5f, 135f) })
        {
            stage.Frame.PlayerCar.LapFraction = place;
            var overlay = new MapOverlay();
            var list = stage.Draw(overlay, stage.Style(overlay, settings: new OverlaySettings { TextSize = overlay.Spec.HundredPercent, Options = { ["shape"] = "strip" } }), (style, into) => overlay.Draw(new TrackView { Outline = [], Corners = [], StopLoss = loss }, stage.Context, style, into));
            var ring = list.Commands.ToArray().Last(command => command.Kind == DrawKind.Shape && command.Resource == MapOverlay.Ring && command.Color == Theme.Standard.Key);
            var lap = race.Curves.Seconds(race.Me, place, place - 0.0001f < 0 ? 0.9999f : place - 0.0001f).Value;
            var back = (Middle(ring).X - OnStrip(0)) / (OnStrip(1) - OnStrip(0));
            Assert.InRange(race.Curves.Seconds(race.Me, back, place).Value, (loss % lap) - 1.5f, (loss % lap) + 1.5f);
        }
        // Nobody knows the price yet, or he does not want to see it.
        Assert.DoesNotContain(Map(new TrackView { Outline = [], Corners = [] }).Commands.ToArray(), IsRing);
        Assert.DoesNotContain(Map(new TrackView { Outline = [], Corners = [], StopLoss = 35 }, ("stop", "off")).Commands.ToArray(), IsRing);

        static bool IsRing(DrawCommand command) => command.Kind == DrawKind.Shape && command.Resource == MapOverlay.Ring;
    }

    /// <summary>What a stop would cost him and that it is near is none of their business.</summary>
    [Fact]
    public async Task Viewers_who_may_be_rivals_do_not_see_the_small_ring()
    {
        var race = _stage.Race;
        ViewsStage.Put(race.Strategy, nameof(StrategyDesk.PitLoss), Reading.Estimated(35));
        ViewsStage.Put(race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [new(_stage.Frame.PlayerCar.Lap + 1, 62, float.NaN, 'M')] });
        foreach (var hide in new[] { true, false })
        {
            var page = new OutputSettings { On = true, Overlays = { ["map"] = new OverlaySettings { On = true, ShowInGarage = true } } };
            using var stage = new WebStage(new StreamSettings { HideStrategy = hide, Page = page }, _stage.Context, new MapOverlay()) { Still = true };
            Assert.Equal(hide ? 0 : 2, Regex.Count(await stage.LetterFor(stage.Open("/overlay/map")), Regex.Escape($"\"{Shapes.ById(MapOverlay.Ring).Path}\"")));
        }
    }

    [Theory]
    [InlineData(8, 6, 10, false)]
    [InlineData(8, 5, 10, true)]
    [InlineData(5, -1, -1, true)]
    [InlineData(6, -1, -1, false)]
    [InlineData(2, 2, 2, true)]
    public void The_small_ring_comes_shortly_before_the_stop(int stop, int first, int last, bool near)
    {
        var (race, lap) = (_stage.Race, _stage.Frame.PlayerCar.Lap - 2);
        ViewsStage.Put(race.Strategy, nameof(StrategyDesk.PitLoss), Reading.Estimated(35));
        ViewsStage.Put(race.Strategy, nameof(StrategyDesk.Window), first < 0 ? (-1, -1) : (lap + first, lap + last));
        Assert.Null(TrackView.Of(race).StopLoss);
        ViewsStage.Put(race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [new(lap + stop, 62, float.NaN, 'M')] });
        Assert.Equal(near ? 35 : null, TrackView.Of(race).StopLoss);
        ViewsStage.Put(race.Strategy, nameof(StrategyDesk.Plan), new StopOption());
        Assert.Null(TrackView.Of(race).StopLoss);
    }

    /// <summary>Between two pictures only the cars move. The strip changes much less of the screen than the map.</summary>
    [Fact]
    public void Between_two_pictures_only_the_cars_move()
    {
        var dirty = new DirtyRegion();
        long Changed(params (string, string)[] options)
        {
            _stage.Context.Late = 0;
            Map(new TrackView { Outline = Circle, Corners = [] }, options);
            _stage.Run(_stage.Frame.SessionTime + 0.5);
            var before = Map(new TrackView { Outline = Circle, Corners = [] }, options);
            _stage.Context.Late = 0.2;
            var after = Map(new TrackView { Outline = Circle, Corners = [] }, options);
            Assert.True(after.Still > 0 && after.StandsOnSame(before));
            dirty.Compare(before, after);
            return dirty.Area;
        }
        var map = Changed();
        var strip = Changed(("shape", "strip"));
        Assert.InRange(map, 1, 384 * 272 / 2);
        Assert.InRange(strip, 1, 700 * 100 / 3);
    }

    [Theory]
    [InlineData("map")]
    [InlineData("strip")]
    public void Nobody_known_and_everybody_known_both_fit_and_leave_no_garbage(string shape)
    {
        var style = Style(("shape", shape));
        Corner[] corners = [new() { Official = 1, Apex = 0.1f }, new() { Official = 2, Apex = 0.5f }];
        SlipperyStretch[] slippery = [new(0.2f, 0.3f, 0.1f, 5, 0)];
        TrapPlace[] traps = [new(0.7f, 5, 5)];
        _stage.Context.Pointed = new PointedCar(Other(), double.PositiveInfinity);
        _stage.AssertNoGarbage(_overlay, (chosen, list) => _overlay.Draw(new TrackView { Outline = Circle, Corners = corners, Slippery = slippery, Traps = traps, Damp = 0b111, StopLoss = 35 }, _stage.Context, chosen, list), style);
        _stage.AssertNoGarbage(_overlay, style: style);
        Assert.Empty(_stage.Faults(Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape))));
        var empty = new ViewsStage(0) { Context = { Example = false } };
        Assert.NotEmpty(empty.Draw(_overlay, empty.Style(_overlay)).Commands.ToArray());
    }

    [Theory]
    [InlineData(6)]
    [InlineData(20)]
    public void Many_classes_fit_into_a_low_window(int classes)
    {
        DemoClass Class(int id) => DemoScript.Gt3 with { Name = $"Class {id}", Id = id, TopSpeed = 90 - id };
        var stage = new ViewsStage(60, DemoScript.Dry with { Field = [.. Enumerable.Range(1, classes).Select(id => (Class(id), 2))], Player = (classes * 2) - 1, Formation = 10 });
        Assert.Equal(classes, stage.Race.Standings.Classes.Length);
        var settings = new OverlaySettings { TextSize = _overlay.Spec.HundredPercent, Options = { ["shape"] = "strip" }, Height = 48 };
        var list = stage.Draw(_overlay, stage.Style(_overlay, settings: settings));
        Assert.Equal(48, list.Height);
        Assert.Empty(stage.Faults(list));
        Assert.False(Me(list).Box.IsEmpty);
    }
}
