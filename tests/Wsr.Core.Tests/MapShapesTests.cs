using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>"Map should have corners numbers", also where the road comes close to itself or crosses itself, is very short or very long. All of these are invented.</summary>
public sealed class MapShapesTests
{
    private static readonly (int Width, int Height)[] Windows = [(384, 272), (800, 560), (200, 300), (900, 200), (240, 170)];

    private readonly record struct Road(TrackPoint[] Shape, float Metres, Corner[] Corners);

    /// <summary>A smooth road through these places in metres, at 400 equal steps from the first one on.</summary>
    private static Road Through(params (float X, float Y)[] places)
    {
        const int fine = 60;
        var count = places.Length;
        var way = new List<(double At, float X, float Y)>();
        for (var i = 0; i <= count * fine; i++)
        {
            var (from, part) = (i / fine, i % fine / (float)fine);
            (float X, float Y) Place(int k) => places[(from + k + count) % count];
            var (x, y) = (TrackOutline.Between(Place(-1).X, Place(0).X, Place(1).X, Place(2).X, part), TrackOutline.Between(Place(-1).Y, Place(0).Y, Place(1).Y, Place(2).Y, part));
            way.Add((i == 0 ? 0 : way[^1].At + Math.Sqrt(Math.Pow(x - way[^1].X, 2) + Math.Pow(y - way[^1].Y, 2)), x, y));
        }
        var metres = (float)way[^1].At;
        TrackPoint[] shape = [.. Enumerable.Range(0, TrackOutline.Points).Select(i =>
        {
            var next = way.FindIndex(1, place => place.At > i * way[^1].At / TrackOutline.Points);
            var (a, b) = (way[next - 1], way[next]);
            var part = (float)(((i * way[^1].At / TrackOutline.Points) - a.At) / (b.At - a.At));
            return new TrackPoint(a.X + ((b.X - a.X) * part), a.Y + ((b.Y - a.Y) * part));
        })];
        var bends = TrackCorners.Corners(TrackCorners.CurveOf(shape, metres), metres / TrackLap.StepsFor(metres), [], 0, normal: null);
        return new Road(shape, metres, [.. TrackCorners.Shown(bends, TrackLap.StepsFor(metres)).Select((corner, i) => corner with { Official = i + 1 })]);
    }

    private static Road RoadOf(string name) => name switch
    {
        // Three hairpins side by side, eighty metres apart, and a straight close to the last one.
        "folded" => Through((0, 0), (0, 400), (0, 800), (40, 860), (80, 800), (80, 450), (120, 390), (160, 450), (160, 800), (200, 860), (240, 800), (240, 450), (280, 390), (320, 450), (320, 850), (400, 930), (480, 850), (480, 0), (240, -110)),
        "crossing" => Through((0, 0), (250, -160), (480, -260), (560, -180), (500, -90), (330, -60), (200, -130), (60, -200), (-150, -320), (-420, -340), (-520, -250), (-420, -160), (-200, -110)),
        "a hairpin beside the straight" => Through((0, 0), (500, 0), (1000, 0), (1050, 22), (1000, 45), (500, 45), (300, 60), (220, 160), (100, 190), (-30, 120)),
        "kart" => Through((0, 0), (40, 0), (55, 15), (40, 30), (20, 30), (12, 42), (24, 54), (60, 54), (72, 66), (60, 80), (0, 80), (-15, 40)),
        "very long" => Through([.. Enumerable.Range(0, 90).Select(i => (i, Far: 3000f + (i % 2 == 0 ? 170 : -170) + (400 * MathF.Sin(i * 0.41f)))).Select(place => (place.Far * MathF.Sin(place.i * MathF.Tau / 90), 0.7f * place.Far * MathF.Cos(place.i * MathF.Tau / 90)))]),
        _ => Infield(int.Parse(name.AsSpan(name.LastIndexOf(' ') + 1))),
    };

    /// <summary>An infield by chance: legs with bends in them that lead up and down beside each other, and the way back below them.</summary>
    private static Road Infield(int seed)
    {
        var random = new Random(seed);
        var (places, x, legs) = (new List<(float X, float Y)>(), 0f, 2 * random.Next(2, 5));
        for (var leg = 0; leg < legs; leg++, x += 110 + (90 * random.NextSingle()))
        {
            var (low, high, bent) = (250 * random.NextSingle(), 500 + (250 * random.NextSingle()), (random.NextSingle() - 0.5f) * 110);
            (float, float)[] way = [(x, low), (x + bent, low + ((high - low) * 0.4f)), (x - (bent / 3), low + ((high - low) * 0.75f)), (x, high)];
            places.AddRange(leg % 2 == 0 ? way : way.Reverse());
        }
        return Through([.. places, (x, -60), (x - 80, -160), (x / 2, -130 - (40 * random.NextSingle())), (20, -170), (-60, -80)]);
    }

    private readonly MapOverlay _map = new();
    private readonly FontSet _fonts = new([new BuiltInFonts()], BuiltInFonts.Family);

    private DisplayList Draw(Road road, int width, int height)
    {
        var context = new OverlayContext(new RaceState(Knowledge.NoKnowledge.Instance));
        var style = new OverlayStyle(_map.Spec, new OverlaySettings { Width = width, Height = height, Options = { ["turned"] = "0" } }, new LookSettings(), RaceInfo.Empty, _fonts, 15);
        var list = new DisplayList();
        list.Begin(width, height, style.Background);
        _map.Draw(new TrackView { Outline = road.Shape, Corners = road.Corners }, context, style, list);
        return list;
    }

    /// <summary>
    /// He looks from a number to the road and has to find its turn there. At the start size twelve numbers were missing on the 37 tracks of LMU, because the inside of a hairpin was too narrow for them and the
    /// other side was taken; others stood across the next piece of road, beside another turn.
    /// </summary>
    [Theory]
    [InlineData("infield 4")]
    [InlineData("infield 17")]
    [InlineData("infield 34")]
    [InlineData("infield 27")]
    [InlineData("infield 40")]
    [InlineData("infield 46")]
    [InlineData("folded")]
    [InlineData("crossing")]
    [InlineData("a hairpin beside the straight")]
    [InlineData("kart")]
    [InlineData("very long")]
    public void Every_number_stands_beside_its_own_piece_of_road(string name)
    {
        var road = RoadOf(name);
        foreach (var (width, height) in Windows)
        {
            var list = Draw(road, width, height);
            var commands = list.Commands.ToArray();
            var (paths, where) = (commands.Where(command => command.Kind == DrawKind.Path).ToArray(), $"{name} {width} x {height}");
            var line = list.PointsOf(paths[1]).ToArray();
            var every = MapRoad.Every(road.Corners);
            var numbers = commands.Where(command => command.Kind == DrawKind.Text).Select(command => (Turn: int.Parse(list.TextOf(command)), command.Box, Wide: _fonts.ById(command.Resource).Measure(list.TextOf(command)), High: _fonts.ById(command.Resource).CapHeight)).ToArray();
            var wanted = road.Corners.Where(corner => corner.Official % every == 0).Select(corner => corner.Official).ToArray();
            // On the smallest one there is not always room for all of them.
            if (width > 240) Assert.True(wanted.SequenceEqual(numbers.Select(number => number.Turn).Order()), $"{where}: {string.Join(" ", wanted.Except(numbers.Select(number => number.Turn)))} missing");
            Assert.InRange(numbers.Length, wanted.Length * 9 / 10, wanted.Length);
            var places = Places(road.Shape, line);
            foreach (var (turn, box, wide, high) in numbers)
            {
                var (x, y) = (box.X + (box.Width / 2f), box.Y + (box.Height / 2f));
                Assert.True(x - (wide / 2) >= 0 && x + (wide / 2) <= width && y - (high / 2f) >= 0 && y + (high / 2f) <= height, $"{where}: {turn} is cut off");
                foreach (var other in numbers)
                    if (other.Turn > turn) Assert.False(Math.Abs(x - other.Box.X - (other.Box.Width / 2f)) < ((wide + other.Wide) / 2) + 1 && Math.Abs(y - other.Box.Y - (other.Box.Height / 2f)) < ((high + other.High) / 2f) + 1, $"{where}: {turn} over {other.Turn}");
                // Its own piece of road, and what lies between it and the number.
                var corner = road.Corners[turn - 1];
                var (own, least) = (corner.Apex, float.MaxValue);
                for (var i = 0; i < places.Length; i++)
                {
                    var place = i / (float)places.Length;
                    var (dx, dy) = (Math.Max(0, Math.Abs(places[i].X - x) - (wide / 2)), Math.Max(0, Math.Abs(places[i].Y - y) - (high / 2f)));
                    var far = MathF.Sqrt((dx * dx) + (dy * dy));
                    Assert.True(far > paths[0].Size / 2, $"{where}: {turn} on the road");
                    var isOwn = LapPlace.Apart(place, corner.Apex) < 0.004f || LapPlace.Ahead(corner.Entry, place) <= LapPlace.Ahead(corner.Entry, corner.Exit);
                    if (isOwn && far < least) (own, least) = (place, far);
                }
                var foot = places[(int)(own * places.Length)];
                for (var i = 0; i < places.Length; i++)
                    if (LapPlace.Apart(i / (float)places.Length, own) > 0.03f && Surface.Distance(foot.X, foot.Y, places[i].X, places[i].Y, places[i].X, places[i].Y) > 4)
                        Assert.False(Surface.Distance(places[i].X, places[i].Y, x, y, foot.X, foot.Y) < 1, $"{where}: another road between {turn} and its turn");
            }
        }
    }

    /// <summary>The places of the lap in the window, north up, five for every point.</summary>
    private static (float X, float Y)[] Places(TrackPoint[] shape, float[] line)
    {
        var (left, right, top, bottom) = (line.Where((_, i) => i % 2 == 0).Min(), line.Where((_, i) => i % 2 == 0).Max(), line.Where((_, i) => i % 2 == 1).Min(), line.Where((_, i) => i % 2 == 1).Max());
        var (west, east, south, north) = (shape.Min(point => point.X), shape.Max(point => point.X), shape.Min(point => point.Y), shape.Max(point => point.Y));
        var scale = Math.Min((right - left) / (east - west), (bottom - top) / (north - south));
        return [.. Enumerable.Range(0, shape.Length * 5).Select(i =>
        {
            var (a, b, part) = (shape[i / 5], shape[((i / 5) + 1) % shape.Length], i % 5 / 5f);
            return (left + ((a.X + ((b.X - a.X) * part) - west) * scale), top + ((north - a.Y - ((b.Y - a.Y) * part)) * scale));
        })];
    }

    /// <summary>The Nordschleife has more than a hundred bends. All their numbers were one grey cloud around the road, and a quarter of them had no room.</summary>
    [Fact]
    public void Of_a_hundred_turns_every_fifth_has_its_number()
    {
        var road = RoadOf("very long");
        Assert.InRange(road.Corners.Length, 60, 120);
        var list = Draw(road, 384, 272);
        Assert.Equal(Enumerable.Range(1, road.Corners.Length / 5).Select(i => i * 5), list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => int.Parse(list.TextOf(command))).Order());
        Assert.Equal(1, MapRoad.Every(RoadOf("folded").Corners));
    }

    /// <summary>The 4 of one turn stood right on the 6 of another one, as if somebody had written them there together, although there was room on the other side of the road.</summary>
    [Theory]
    [InlineData("infield 2")]
    [InlineData("infield 11")]
    [InlineData("infield 27")]
    [InlineData("infield 48")]
    [InlineData("infield 54")]
    public void Where_there_is_room_no_two_numbers_form_a_column(string name)
    {
        var list = Draw(RoadOf(name), 800, 560);
        var numbers = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).ToArray();
        Assert.True(numbers.Length > 10);
        for (var i = 0; i < numbers.Length; i++)
        {
            for (var other = i + 1; other < numbers.Length; other++)
            {
                var (a, b, high) = (numbers[i].Box, numbers[other].Box, _fonts.ById(numbers[i].Resource).CapHeight);
                var across = Math.Abs(a.X - b.X + ((a.Width - b.Width) / 2f)) - ((Wide(numbers[i]) + Wide(numbers[other])) / 2f);
                var down = Math.Abs(a.Y - b.Y + ((a.Height - b.Height) / 2f)) - high;
                Assert.False(across < high && down < high, $"{list.TextOf(numbers[i])} and {list.TextOf(numbers[other])}");
            }
        }

        float Wide(in DrawCommand command) => _fonts.ById(command.Resource).Measure(list.TextOf(command));
    }
}
