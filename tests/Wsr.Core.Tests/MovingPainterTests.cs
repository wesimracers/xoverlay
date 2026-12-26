using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Things that glide over a ground that stands still: painted alone they look exactly as if the whole picture had been painted.</summary>
public sealed class MovingPainterTests
{
    private const int Width = 160, Height = 110;
    private static readonly FontSet Fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
    private static readonly SizedFont Font = Fonts.Get(BuiltInFonts.Family, 600, 13);

    /// <summary>Something of every kind that glides, some of it see-through, at places that come from its number and the time.</summary>
    private static DisplayList Picture(int time, int ground, int things, Rgba background)
    {
        var (list, random) = (new DisplayList(), new Random(ground));
        list.Begin(Width, Height, background);
        list.Fill(new Box(10, 10, 60, 30), Rgba.Rgb(0x304050), 6);
        list.Text(new Box(4, 60, 90, 20), $"Ground {ground}", Font, Rgba.White);
        list.Path([.. Enumerable.Range(0, 24).Select(_ => random.NextSingle() * 100)], 5, new Rgba(0x90FFFFFF));
        list.StandStill();
        for (var i = 0; i < things; i++)
        {
            var (x, y) = (30 + (i * 11 % 100) + (time * (i % 5) * 0.25f), 20 + (i * 17 % 60) + (time * (i % 3) * 0.25f));
            list.Shift = (x - MathF.Floor(x), y - MathF.Floor(y));
            var box = new Box((int)x, (int)y, 9 + (i % 4), 9 + (i % 3));
            var color = new Rgba((i % 2 == 0 ? 0xFF000000 : 0x80000000) | (uint)(0x40F0A0 * (i + 1) & 0xFFFFFF));
            if (i % 6 == 0) list.Clip = new Box(0, 0, Width / 2, Height);
            switch (i % 4)
            {
                case 0: list.Shape(box, MapOverlay.Disc, color); break;
                case 1: list.Fill(box, color); break;
                case 2: list.Text(box with { Width = 20 }, $"{i}", Font, color, TextAlign.Center); break;
                default: list.Line(x, y, x + 14, y + 3, 4, color); break;
            }
            list.Clip = new Box(0, 0, Width, Height);
        }
        return list;
    }

    [Theory]
    [InlineData(0xFF101317)]
    [InlineData(0x00000000)]
    public void What_moves_is_painted_alone_and_looks_as_if_all_had_been(uint background)
    {
        using var window = new Surface(Width, Height);
        using var screen = new Surface(Width, Height);
        using var whole = new Surface(Width, Height);
        using var backdrop = new Backdrop();
        var dirty = new DirtyRegion();
        DisplayList? before = null;
        var alone = 0;
        for (var time = 0; time < 120; time++)
        {
            // Now and then the ground changes, and some come and go.
            var now = Picture(time, time / 40, 12 + (time / 7 % 5), new Rgba(background));
            if (before is null) dirty.Add(new Box(0, 0, Width, Height));
            else dirty.Compare(before, now);
            if (before is not null && now.StandsOnSame(before))
            {
                Painter.PaintMoving(window, before, now, Fonts, backdrop);
                alone++;
            }
            else Painter.Paint(window, now, Fonts, dirty.Boxes, backdrop);
            Painter.PaintAll(whole, now, Fonts);
            AssertSame(whole, window, $"painted at {time}");
            // What Windows shows gets only the pieces that are handed over.
            foreach (var piece in dirty.Joined(500)) screen.Copy(window, piece);
            AssertSame(whole, screen, $"on the screen at {time}");
            before = now;
        }
        Assert.Equal(117, alone);
    }

    private static void AssertSame(Surface expected, Surface surface, string when)
    {
        for (var y = 0; y < expected.Height; y++)
        {
            var one = expected.Row(y);
            var other = surface.Row(y);
            if (one.SequenceEqual(other)) continue;
            for (var x = 0; x < expected.Width; x++)
                if (one[x] != other[x]) Assert.Fail($"{when}: pixel {x}, {y} is {other[x]:X8} and not {one[x]:X8}");
        }
    }

    [Fact]
    public void An_equal_picture_that_can_move_needs_no_repaint()
    {
        var dirty = new DirtyRegion();
        dirty.Compare(Picture(3, 1, 12, Rgba.Black), Picture(3, 1, 12, Rgba.Black));
        Assert.True(dirty.IsEmpty);
        dirty.Compare(Picture(3, 1, 12, Rgba.Black), Picture(4, 1, 12, Rgba.Black));
        Assert.InRange(dirty.Area, 1, Width * Height);
        dirty.Compare(Picture(3, 1, 12, Rgba.Black), Picture(3, 2, 12, Rgba.Black));
        Assert.InRange(dirty.Area, 1, Width * Height);
    }

    /// <summary>For Windows a few larger pieces cost less than many small ones.</summary>
    [Fact]
    public void Joined_pieces_are_fewer_and_cover_the_same()
    {
        var (random, dirty) = (new Random(5), new DirtyRegion());
        for (var round = 0; round < 300; round++)
        {
            dirty.Clear();
            for (var i = 0; i < 9; i++) dirty.Add(new Box(random.Next(700), random.Next(500), 1 + random.Next(80), 1 + random.Next(60)));
            var boxes = dirty.Boxes.ToArray();
            foreach (var fewer in new[] { 0, 5_000, 28_000, 10_000_000 })
            {
                var joined = dirty.Joined(fewer).ToArray();
                Assert.All(boxes, box => Assert.Contains(joined, piece => piece.Intersect(box) == box));
                Assert.True(Cost(joined) <= Cost(boxes), "joining costs more than it saves");
                if (fewer > 1_000_000) Assert.Single(joined);

                long Cost(Box[] pieces) => pieces.Sum(piece => piece.Area + (long)fewer);
            }
        }
    }

    // ---- a part of a pixel ----

    /// <summary>A quarter of a pixel is no pixel: the picture gets neither heavier nor lighter, only its middle moves.</summary>
    [Theory]
    [InlineData(DrawKind.Fill)]
    [InlineData(DrawKind.Shape)]
    [InlineData(DrawKind.Text)]
    public void Something_that_glides_moves_by_parts_of_a_pixel(DrawKind kind)
    {
        using var surface = new Surface(40, 40);
        var ((weight, startX, startY), last) = (Look(0, 0), 0f);
        foreach (var part in new[] { 0.25f, 0.5f, 0.75f })
        {
            var (right, x, y) = Look(part, 0);
            Assert.InRange(right / weight, 0.97f, 1.03f);
            Assert.InRange(x - startX, part - 0.06f, part + 0.06f);
            Assert.InRange(y - startY, -0.03f, 0.03f);
            Assert.True(x > last);
            last = x;
            var (down, sideX, below) = Look(0, part);
            // Letters are made a little stronger where they cover a pixel only in part.
            Assert.InRange(down / weight, 0.97f, kind == DrawKind.Text ? 1.08f : 1.03f);
            Assert.InRange(below - startY, part - 0.06f, part + 0.06f);
            Assert.InRange(sideX - startX, -0.03f, 0.03f);
        }

        (float Weight, float X, float Y) Look(float x, float y)
        {
            var list = new DisplayList();
            list.Begin(40, 40, Rgba.Transparent);
            list.Shift = (x, y);
            var box = new Box(10, 12, 15, 14);
            if (kind == DrawKind.Fill) list.Fill(box, Rgba.White);
            else if (kind == DrawKind.Shape) list.Shape(box, MapOverlay.Disc, Rgba.White);
            else list.Text(box, "8", Font, Rgba.White, TextAlign.Center);
            Painter.PaintAll(surface, list, Fonts);
            float sum = 0, sumX = 0, sumY = 0;
            for (var row = 0; row < 40; row++)
                for (var column = 0; column < 40; column++)
                {
                    float cover = surface.Row(row)[column] >> 24;
                    (sum, sumX, sumY) = (sum + cover, sumX + (cover * column), sumY + (cover * row));
                }
            return (sum, sumX / sum, sumY / sum);
        }
    }

    // ---- a line through many points ----

    /// <summary>
    /// A curve is made of many short pieces. Painted one after the other every joint got darker and the soft edges were painted over each other, so the road of the map looked frayed:
    /// here every pixel is as strong as the road covers it, and never more.
    /// </summary>
    [Fact]
    public void A_line_through_many_points_covers_every_pixel_once()
    {
        const float thickness = 6;
        var color = new Rgba(0x80FFFFFF);
        float[] points = [.. Enumerable.Range(0, 60).SelectMany(i => new[] { 60 + (40 * MathF.Cos(i / 59f * MathF.Tau)), 50 + (30 * MathF.Sin(i / 59f * MathF.Tau)) })];
        var list = new DisplayList();
        list.Begin(120, 100, Rgba.Transparent);
        list.Path(points, thickness, color);
        using var surface = new Surface(120, 100);
        Painter.PaintAll(surface, list, Fonts);
        var strongest = 0u;
        for (var y = 0; y < 100; y++)
            for (var x = 0; x < 120; x++)
            {
                var nearest = float.MaxValue;
                for (var i = 2; i < points.Length; i += 2) nearest = Math.Min(nearest, Surface.Distance(x + 0.5f, y + 0.5f, points[i - 2], points[i - 1], points[i], points[i + 1]));
                var alpha = surface.Row(y)[x] >> 24;
                strongest = Math.Max(strongest, alpha);
                Assert.InRange(alpha, (Math.Clamp((thickness / 2) + 0.5f - nearest, 0, 1) * 128) - 2, (Math.Clamp((thickness / 2) + 0.5f - nearest, 0, 1) * 128) + 2);
            }
        Assert.Equal(128u, strongest);
        Assert.Equal(new Box(16, 16, 88, 68), list.Commands[0].Box);
    }

    /// <summary>A map in a picture of several overlays, as the page with all of them shows it.</summary>
    [Fact]
    public void A_picture_in_a_picture_keeps_its_parts_of_a_pixel()
    {
        var inner = Picture(5, 1, 12, Rgba.Rgb(0x101317));
        var outer = new DisplayList();
        outer.Begin(Width + 40, Height + 30, Rgba.Black);
        outer.Include(inner, 25, 20);
        using var one = new Surface(Width, Height);
        using var other = new Surface(Width + 40, Height + 30);
        Painter.PaintAll(one, inner, Fonts);
        Painter.PaintAll(other, outer, Fonts);
        for (var y = 0; y < Height; y++) Assert.True(one.Row(y).SequenceEqual(other.Row(y + 20).Slice(25, Width)), $"row {y}");
    }

    [Fact]
    public void Painting_what_moves_leaves_nothing_behind()
    {
        using var window = new Surface(Width, Height);
        using var backdrop = new Backdrop();
        DisplayList[] pictures = [.. Enumerable.Range(0, 40).Select(time => Picture(time, 1, 14, Rgba.Black))];
        var dirty = new DirtyRegion();
        Painter.Paint(window, pictures[0], Fonts, [window.Bounds], backdrop);
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < pictures.Length; i++)
            {
                var (before, now) = (pictures[i], pictures[(i + 1) % pictures.Length]);
                dirty.Compare(before, now);
                Painter.PaintMoving(window, before, now, Fonts, backdrop);
                dirty.Joined(5000);
            }
        }));
    }
}
