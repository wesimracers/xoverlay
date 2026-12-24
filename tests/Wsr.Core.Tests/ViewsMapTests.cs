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
    private readonly MapOverlay _overlay = new();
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
        var settings = new OverlaySettings();
        foreach (var (option, value) in options) settings.Options[option] = value;
        return _stage.Style(_overlay, settings: settings);
    }

    /// <summary>The ring of the driver: the largest white disc. It comes last, so nothing hides it.</summary>
    private static Box Me(DisplayList list) => list.Commands[^3] is { Kind: DrawKind.Fill } ring && ring.Color == Theme.Standard.Key ? ring.Box : throw new InvalidOperationException("The driver is not on top.");

    private static (int X, int Y) Middle(Box box) => (box.X + (box.Width / 2), box.Y + (box.Height / 2));

    [Fact]
    public void Until_the_shape_is_known_the_same_window_holds_a_strip()
    {
        var none = Map(new TrackView { Outline = [], Corners = [] });
        Assert.Contains("The map comes after one lap", ViewsStage.Texts(none));
        var known = Map(new TrackView { Outline = Circle, Corners = [] });
        Assert.DoesNotContain("The map comes after one lap", ViewsStage.Texts(known));
        Assert.Contains(known.Commands.ToArray(), command => command.Kind == DrawKind.Line);
        Assert.Equal((240, 170), (none.Width, none.Height));
        Assert.Equal((240, 170), (known.Width, known.Height));
        // Who wants the strip gets a flat one, and it says nothing about a map.
        var strip = Map(new TrackView { Outline = [], Corners = [] }, ("shape", "strip"));
        Assert.Equal((440, 62), (strip.Width, strip.Height));
        Assert.DoesNotContain("The map comes after one lap", ViewsStage.Texts(strip));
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
        var radius = (170 / 2) - 24;
        Assert.InRange(x, 120 + (right * radius) - 2, 120 + (right * radius) + 2);
        Assert.InRange(y, 85 + (down * radius) - 2, 85 + (down * radius) + 2);
    }

    [Fact]
    public void A_long_track_is_turned_to_fill_the_window_unless_north_shall_be_up()
    {
        TrackPoint[] tall = [.. Circle.Select(point => new TrackPoint(point.X * 0.3f, point.Y))];
        int Width(string turned) => Map(new TrackView { Outline = tall, Corners = [] }, ("turned", turned)).Commands.ToArray().Where(command => command.Kind == DrawKind.Line).Aggregate(default(Box), (all, line) => all.Union(line.Box)).Width;
        Assert.True(Width("fit") > Width("0") * 2);
    }

    [Fact]
    public void Who_stands_in_his_box_or_has_left_is_not_in_the_way()
    {
        var before = Map(new TrackView { Outline = Circle, Corners = [] }).Count;
        var others = Enumerable.Range(0, _stage.Frame.CarCount).Where(car => !_stage.Race.SameClass(car, _stage.Race.Me)).ToArray();
        _stage.Frame.Cars[others[0]].Spot = TrackSpot.PitStall;
        _stage.Frame.Cars[others[1]].Spot = TrackSpot.NotInWorld;
        Assert.Equal(before - 4, Map(new TrackView { Outline = Circle, Corners = [] }).Count);
    }

    [Fact]
    public void A_car_in_trouble_is_a_warning_sign_and_the_driver_still_finds_himself()
    {
        var other = Enumerable.Range(0, _stage.Frame.CarCount).First(car => !_stage.Race.SameClass(car, _stage.Race.Me));
        var (me, stands) = (_stage.Race.Me, _stage.Frame.Cars[other].LapFraction);
        _stage.Edit = frame => (frame.Cars[other].LapFraction, frame.Cars[other].Spot, frame.Cars[me].Spot) = (stands, TrackSpot.OffTrack, TrackSpot.OffTrack);
        _stage.Run(_stage.Frame.SessionTime + 10);
        Assert.Contains(_stage.Race.Status[other], new[] { CarStatus.Stopped, CarStatus.OffTrack });
        Assert.Equal(CarStatus.OffTrack, _stage.Race.Status[me]);
        foreach (var shape in new[] { "map", "strip" })
        {
            var list = Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape));
            Assert.Contains(list.Commands.ToArray(), command => command.Kind == DrawKind.Shape && command.Resource == Shapes.TriangleUp && command.Color == Theme.Standard.Caution);
            Assert.NotEqual(default, Me(list));
        }
    }

    [Fact]
    public void The_strip_reads_from_left_to_right_with_a_lane_for_every_class()
    {
        for (var car = 0; car < _stage.Frame.CarCount; car++) _stage.Frame.Cars[car].LapFraction = car / (float)_stage.Frame.CarCount;
        var list = Map(new TrackView { Outline = [], Corners = [] }, ("shape", "strip"), ("rivals", "off"));
        var plates = _stage.Race.Info.Drivers.Where(driver => driver is not null).Select(driver => ClassPlates.For(driver!, PlateStyle.RealPlates, 1).Plate).Distinct().ToArray();
        Assert.Equal(3, plates.Length);
        foreach (var plate in plates)
        {
            var ticks = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Color == plate && command.Box.Width < 6).ToArray();
            Assert.True(ticks.Length >= 4);
            Assert.Equal(ticks.Select(tick => tick.Box.X).Order(), ticks.Select(tick => tick.Box.X));
        }
        var here = 9 + (_stage.Race.Me / (float)_stage.Frame.CarCount * (440 - 18));
        Assert.InRange(Middle(Me(list)).X, here - 2, here + 2);
    }

    [Fact]
    public void What_is_wet_or_slippery_across_the_line_is_drawn_at_both_ends()
    {
        var track = new TrackView { Outline = [], Corners = [], Damp = (1UL << 39) | 1, Slippery = new SlipperyStretch[] { new(0.95f, 0.05f, 0.1f, 5, 0) } };
        var list = Map(track, ("shape", "strip"));
        foreach (var color in new[] { Theme.Standard.Wet, Theme.Standard.Caution })
        {
            var parts = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Color == color).Select(command => command.Box).ToArray();
            Assert.Equal(2, parts.Length);
            Assert.Contains(parts, part => part.X == 9);
            Assert.Contains(parts, part => part.Right == 440 - 9);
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
            Track = new DemoTrack("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45)),
            Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 5)], Formation = 10, RaceSeconds = 1000, Player = 1, Seed = 31, Weather = [new(0, 5, 0.3f), new(200, 4, 0.1f), new(420, 3, 0), new(900, 2, 0)],
            Plants = [.. Enumerable.Range(2, 5).Select(car => new Plant(PlantKind.ChangesTyres, 440, 5000, car)), new(PlantKind.SlowPlace, 0, 5000, Place: 0.5f, Length: 0.1f, Strength: 0.15f)],
        }, perSecond: 10);
        var strip = stage.Draw(_overlay, Style(("shape", "strip"))).Commands.ToArray();
        var blue = Assert.Single(strip, command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Wet).Box;
        Assert.InRange(blue.X, 9 + (0.5 * 422) - 2, 9 + (0.5 * 422) + 2);
        Assert.InRange(blue.Right, 9 + (0.6 * 422) - 2, 9 + (0.6 * 422) + 2);
        var map = stage.Draw(_overlay, Style()).Commands.ToArray();
        Assert.Contains(map, command => command.Kind == DrawKind.Line && command.Color == Theme.Standard.Wet);
        Assert.Single(map, command => command.Kind == DrawKind.Shape && command.Resource == Shapes.Drop && command.Color == Theme.Standard.Wet);
    }

    [Fact]
    public void The_leader_and_the_neighbours_carry_their_place_and_the_car_he_talks_about_a_ring()
    {
        var texts = ViewsStage.Texts(Map(new TrackView { Outline = Circle, Corners = [] }));
        var mine = _stage.Frame.PlayerCar.ClassPosition;
        Assert.Equal(new[] { 1, mine - 1, mine + 1 }.Where(place => place is > 0 and < 6 && place != mine).Distinct().Order(), texts.Select(int.Parse).Order());
        Assert.Empty(ViewsStage.Texts(Map(new TrackView { Outline = Circle, Corners = [] }, ("rivals", "off"))));

        var other = Enumerable.Range(0, _stage.Frame.CarCount).First(car => !_stage.Race.SameClass(car, _stage.Race.Me));
        var plain = Map(new TrackView { Outline = Circle, Corners = [] }).Count;
        _stage.Context.Pointed = new PointedCar(other, _stage.Race.Now + 3);
        Assert.Equal(plain + 1, Map(new TrackView { Outline = Circle, Corners = [] }).Count);
        _stage.Context.Pointed = new PointedCar(other, _stage.Race.Now - 0.1);
        Assert.Equal(plain, Map(new TrackView { Outline = Circle, Corners = [] }).Count);
    }

    [Fact]
    public void The_open_ring_is_as_far_behind_as_a_stop_costs()
    {
        var stage = new ViewsStage(420);
        var race = stage.Race;
        foreach (var (place, loss) in new[] { (0.8f, 35f), (0.1f, 35f), (0.5f, 135f) })
        {
            stage.Frame.PlayerCar.LapFraction = place;
            var overlay = new MapOverlay();
            var list = stage.Draw(overlay, stage.Style(overlay, settings: new OverlaySettings { Options = { ["shape"] = "strip" } }), (style, into) => overlay.Draw(new TrackView { Outline = [], Corners = [], StopLoss = loss }, stage.Context, style, into));
            var ring = list.Commands.ToArray().Last(command => command.Kind == DrawKind.Stroke && command.Color == Theme.Standard.Key).Box;
            var lap = race.Curves.Seconds(race.Me, place, place - 0.0001f < 0 ? 0.9999f : place - 0.0001f).Value;
            var back = (Middle(ring).X - 9) / (440f - 18);
            Assert.InRange(race.Curves.Seconds(race.Me, back, place).Value, (loss % lap) - 1.5f, (loss % lap) + 1.5f);
        }
        // Nobody knows the price yet, or he does not want to see it.
        Assert.DoesNotContain(Map(new TrackView { Outline = [], Corners = [] }).Commands.ToArray(), command => command.Kind == DrawKind.Stroke);
        Assert.DoesNotContain(Map(new TrackView { Outline = [], Corners = [], StopLoss = 35 }, ("stop", "off")).Commands.ToArray(), command => command.Kind == DrawKind.Stroke);
        // Viewers may be rivals: what a stop would cost him is none of their business.
        _stage.Context.HidesPlans = true;
        foreach (var outline in new[] { Circle, [] })
            Assert.DoesNotContain(Map(new TrackView { Outline = outline, Corners = [], StopLoss = 35 }).Commands.ToArray(), command => command.Kind == DrawKind.Stroke);
    }

    /// <summary>Between two pictures only the cars move. The strip changes much less of the screen than the map.</summary>
    [Fact]
    public void Between_two_pictures_only_the_cars_move()
    {
        var dirty = new DirtyRegion();
        long Changed(params (string, string)[] options)
        {
            var before = Map(new TrackView { Outline = Circle, Corners = [] }, options);
            _stage.Run(_stage.Frame.SessionTime + 0.5);
            var after = Map(new TrackView { Outline = Circle, Corners = [] }, options);
            Assert.Equal(before.Commands.ToArray().Where(command => command.Kind == DrawKind.Line).Select(command => command.Hash), after.Commands.ToArray().Where(command => command.Kind == DrawKind.Line).Select(command => command.Hash));
            dirty.Compare(before, after);
            return dirty.Area;
        }
        var map = Changed();
        var strip = Changed(("shape", "strip"));
        Assert.InRange(map, 1, 240 * 170 * 3 / 4);
        Assert.InRange(strip, 1, 440 * 62 / 3);
    }

    [Theory]
    [InlineData("map")]
    [InlineData("strip")]
    public void Nobody_known_and_everybody_known_both_fit_and_leave_no_garbage(string shape)
    {
        var style = Style(("shape", shape));
        _stage.AssertNoGarbage(_overlay, (chosen, list) => _overlay.Draw(new TrackView { Outline = Circle, Corners = [] }, _stage.Context, chosen, list), style);
        Assert.Empty(_stage.Faults(Map(new TrackView { Outline = Circle, Corners = [] }, ("shape", shape))));
        var empty = new ViewsStage(0) { Context = { Example = false } };
        Assert.NotEmpty(empty.Draw(_overlay, empty.Style(_overlay)).Commands.ToArray());
    }

    [Fact]
    public void Six_classes_fit_into_a_low_window()
    {
        DemoClass Other(int id) => DemoScript.Gt3 with { Name = $"Class {id}", Id = id, TopSpeed = 70 - id };
        var stage = new ViewsStage(100, DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 3), (Other(4), 3), (Other(5), 3), (Other(6), 3)], Player = 10, Formation = 10 });
        var settings = new OverlaySettings { Options = { ["shape"] = "strip" }, Height = 48 };
        var list = stage.Draw(_overlay, stage.Style(_overlay, settings: settings));
        Assert.Equal(48, list.Height);
        Assert.Empty(stage.Faults(list));
    }
}
