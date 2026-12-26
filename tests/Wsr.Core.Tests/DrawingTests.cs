using Wsr.Core.Drawing;

namespace Wsr.Core.Tests;

public sealed class DrawingTests
{
    [Fact]
    public void An_equal_picture_needs_no_repaint()
    {
        var region = new DirtyRegion();
        region.Compare(Picture("1:42.318"), Picture("1:42.318"));
        Assert.True(region.IsEmpty);
    }

    [Fact]
    public void Only_the_changed_cell_is_repainted()
    {
        var region = new DirtyRegion();
        region.Compare(Picture("1:42.318"), Picture("1:42.319"));
        Assert.Equal([new Box(100, 0, 80, 20)], region.Boxes.ToArray());
    }

    [Fact]
    public void A_removed_command_repaints_the_place_it_had()
    {
        var after = new DisplayList();
        after.Begin(200, 40, Rgba.Black);
        after.Fill(new Box(0, 0, 80, 20), Rgba.White);
        var region = new DirtyRegion();
        region.Compare(Picture("x"), after);
        Assert.Contains(new Box(100, 0, 80, 20), region.Boxes.ToArray());
    }

    /// <summary>In small text the curve below the line would only be a grey row. In large text an 8 without it looks as if somebody had cut it off.</summary>
    [Theory]
    [InlineData(15, false)]
    [InlineData(24, false)]
    [InlineData(33, true)]
    [InlineData(72, true)]
    public void Round_digits_stand_on_the_line_when_small_and_are_round_when_large(int size, bool isRound)
    {
        var font = new FontSet([new BuiltInFonts()], BuiltInFonts.Family).Get(BuiltInFonts.Family, 600, size);
        using var surface = new Surface(size, size * 2);
        font.Draw(surface, 1, size + 10, "8", Rgba.White);
        var rows = Enumerable.Range(0, surface.Height).Select(row => surface.Row(row).ToArray().Sum(pixel => (pixel >> 24) / 255f)).ToArray();
        var bottom = Array.FindLastIndex(rows, ink => ink > 0);
        Assert.Equal(isRound, bottom >= size + 10);
        if (isRound) Assert.InRange(rows[bottom] / rows.Max(), 0, 0.5f);
    }

    [Fact]
    public void A_filled_half_pixel_gives_half_coverage()
    {
        var rasterizer = new Rasterizer();
        rasterizer.Begin(4, 2);
        rasterizer.MoveTo(1, 0);
        rasterizer.LineTo(2.5f, 0);
        rasterizer.LineTo(2.5f, 2);
        rasterizer.LineTo(1, 2);
        var coverage = new byte[8];
        rasterizer.End(coverage);
        Assert.Equal([0, 255, 128, 0, 0, 255, 128, 0], coverage);
    }

    [Fact]
    public void Transparent_drawing_keeps_colour_and_alpha_apart()
    {
        using var surface = new Surface(1, 1);
        surface.Fill(surface.Bounds, new Rgba(0x80FF0000));
        Assert.Equal(0x80800000u, surface.Row(0)[0]);
        surface.Fill(surface.Bounds, Rgba.Rgb(0x00FF00));
        Assert.Equal(0xFF00FF00u, surface.Row(0)[0]);
    }

    [Fact]
    public void A_line_leaves_out_only_pixels_it_does_not_touch()
    {
        var random = new Random(3);
        using var surface = new Surface(60, 40);
        for (var i = 0; i < 200; i++)
        {
            float x0 = random.Next(-20, 80), y0 = random.Next(-20, 60), x1 = i % 9 == 0 ? x0 : random.NextSingle() * 60, y1 = i % 7 == 0 ? y0 : random.NextSingle() * 40, thickness = 0.5f + (random.NextSingle() * 9);
            surface.Erase(surface.Bounds, Rgba.Transparent);
            surface.Line(x0, y0, x1, y1, thickness, Rgba.White);
            for (var y = 0; y < surface.Height; y++)
                for (var x = 0; x < surface.Width; x++)
                    Assert.Equal(Surface.Coverage((thickness / 2) + 0.5f - Surface.Distance(x + 0.5f, y + 0.5f, x0, y0, x1, y1)), surface.Row(y)[x] >> 24);
        }
    }

    /// <summary>One height for each pixel column, and level beside them.</summary>
    private static CurvePoint[] Curve(ushort[] heights) => [new(-9, heights[0] / 65535f), .. heights.Select((height, x) => new CurvePoint(x + 0.5f, height / 65535f)), new(heights.Length + 9, heights[^1] / 65535f)];

    /// <summary>A short press of the throttle, as it is seen in Inputs. While it glides it keeps its height, its width and its weight: with one value for each pixel column it was another one in every picture.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void A_curve_that_glides_by_parts_of_a_pixel_stays_as_it_is(float thickness)
    {
        var looks = new List<(double Ink, double Top, double Middle)>();
        for (var shift = 0f; shift < 2; shift += 1 / 15f)
        {
            // Up and down again within four samples, each seven tenths of a pixel wide, then level.
            var curve = ((float X, float Y)[])[(-9, 0), (30, 0), (30.7f, 0.4f), (31.4f, 0.8f), (32.1f, 0.8f), (32.8f, 0.4f), (33.5f, 0), (50, 0), (56, 0.5f), (99, 0.5f)];
            using var surface = new Surface(80, 90);
            surface.Trace(surface.Bounds, [.. curve.Select(point => new CurvePoint(point.X - shift, point.Y))], thickness, Rgba.White);
            var rows = Enumerable.Range(0, 80).Select(y => surface.Row(y)[20..45].ToArray().Select(pixel => (pixel >> 24) / 255.0).ToArray()).ToArray();
            var ink = rows.Sum(row => row.Sum());
            looks.Add((ink, rows.TakeWhile(row => row.Sum() < 0.5).Count(), rows.Sum(row => row.Select((share, x) => share * (x + shift)).Sum()) / ink));
        }
        Assert.InRange(looks.Max(look => look.Ink) / looks.Min(look => look.Ink), 1, 1.015);
        Assert.InRange(looks.Max(look => look.Top) - looks.Min(look => look.Top), 0, 1);
        // And it goes as far as the time does.
        Assert.InRange(looks.Max(look => look.Middle) - looks.Min(look => look.Middle), 0, 0.04);
    }

    /// <summary>He makes the graph of his pedals twice as large: its flat parts were four pixels thick then, and where he had pressed or let go there was a line as thin as a hair.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1.8f, 3)]
    [InlineData(3, 12)]
    [InlineData(5, 20)]
    [InlineData(5, 400)]
    [InlineData(14, 60)]
    public void A_curve_is_as_thick_where_it_is_steep_as_where_it_is_flat(float thickness, int columns)
    {
        const int flat = 40, height = 220;
        // Along the ground, up to the top within so many columns, and on.
        // byte[] values = [.. new byte[flat], .. Enumerable.Range(1, columns - 1).Select(i => (byte)(255 * i / columns)), .. Enumerable.Repeat((byte)255, flat)];  // 261226-134130 CLA
        ushort[] values = [.. new ushort[flat], .. Enumerable.Range(1, columns - 1).Select(i => (ushort)(ushort.MaxValue * (long)i / columns)), .. Enumerable.Repeat(ushort.MaxValue, flat)];  // 261226-134130 CLA
        using var surface = new Surface(values.Length, height);
        // surface.Trace(surface.Bounds, values, thickness, Rgba.White);  // 261226-153942 CLA
        surface.Trace(surface.Bounds, Curve(values), thickness, Rgba.White);  // 261226-153942 CLA
        Assert.Equal(thickness, Column(flat / 2), 0.05f);
        Assert.Equal(thickness, Column(values.Length - (flat / 2)), 0.05f);
        // Halfway up, across the line and not along the row.
        var slope = (height - thickness) / columns;
        var across = surface.Row(height / 2).ToArray().Sum(pixel => (pixel >> 24) / 255f) * slope / MathF.Sqrt(1 + (slope * slope));
        Assert.InRange(across, thickness * 0.85f, (thickness * 1.15f) + 0.2f);

        float Column(int x) => Enumerable.Range(0, height).Sum(y => (surface.Row(y)[x] >> 24) / 255f);
    }

    /// <summary>What the target did is an area behind his own lines. It is see-through, so a pixel that is painted twice would be seen.</summary>
    [Fact]
    public void Everything_below_a_curve_is_filled_once_and_nothing_above_it()
    {
        // byte[] values = [0, 0, 40, 160, 255, 255, 90, 90, 91, 0, 0];  // 261226-134130 CLA
        ushort[] values = [0, 0, 10280, 41120, 65535, 65535, 23130, 23130, 23387, 0, 0];  // 261226-134130 CLA
        using var surface = new Surface(values.Length + 4, 64);
        // surface.Trace(new Box(2, 0, values.Length, 64), values, 0, new Rgba(0x80FFFFFF));  // 261226-153942 CLA
        surface.Trace(new Box(2, 0, values.Length, 64), Curve(values), 0, new Rgba(0x80FFFFFF));  // 261226-153942 CLA
        for (var x = 0; x < surface.Width; x++)
        {
            var share = Enumerable.Range(0, surface.Height).Select(y => surface.Row(y)[x] >> 24).ToArray();
            Assert.All(share, alpha => Assert.InRange(alpha, 0u, 0x80u));
            Assert.Equal(share.Order(), share);
            var i = x - 2;
            // At the borders of a column the curve is halfway to the next one, and in its middle where it says.
            // float Height(int at) => values[Math.Clamp(at, 0, values.Length - 1)] * 64 / 255f;  // 261226-134130 CLA
            float Height(int at) => values[Math.Clamp(at, 0, values.Length - 1)] * 64f / ushort.MaxValue;  // 261226-134130 CLA
            // var filled = i < 0 || i >= values.Length ? 0 : ((Height(i - 1) + Height(i)) / 4) + ((Height(i) + Height(i + 1)) / 4);  // 261226-153942 CLA
            var filled = i < 0 || i >= values.Length ? 0 : (Height(i - 1) + (6 * Height(i)) + Height(i + 1)) / 8;  // 261226-153942 CLA
            Assert.Equal(filled, share.Sum(alpha => (float)alpha) / 0x80, 0.3f);
        }
    }

    /// <summary>The window repaints only what has changed, and long flat parts are painted another way than slopes.</summary>
    [Fact]
    public void A_curve_that_is_painted_in_pieces_is_the_same_as_in_one_go()
    {
        var random = new Random(4);
        using var whole = new Surface(180, 60);
        using var pieces = new Surface(180, 60);
        for (var i = 0; i < 300; i++)
        {
            // var (values, thickness, color) = (new byte[random.Next(1, 170)], i % 4 == 0 ? 0 : 1 + (random.NextSingle() * 8), new Rgba(i % 3 == 0 ? 0x70FF8040u : 0xFF40C0FFu));  // 261226-134130 CLA
            var (values, thickness, color) = (new ushort[random.Next(1, 170)], i % 4 == 0 ? 0 : 1 + (random.NextSingle() * 8), new Rgba(i % 3 == 0 ? 0x70FF8040u : 0xFF40C0FFu));  // 261226-134130 CLA
            // Flat for a while, a jump, a slope.
            // for (var (x, now, step) = (0, random.Next(256), 0); x < values.Length; x++)  // 261226-134130 CLA
            for (var (x, now, step) = (0, random.Next(ushort.MaxValue + 1), 0); x < values.Length; x++)  // 261226-134130 CLA
            {
                // if (random.Next(12) == 0) (now, step) = (random.Next(3) == 0 ? random.Next(256) : now, random.Next(3) == 0 ? 0 : random.Next(-9, 10));  // 261226-134130 CLA
                if (random.Next(12) == 0) (now, step) = (random.Next(3) == 0 ? random.Next(ushort.MaxValue + 1) : now, random.Next(3) == 0 ? 0 : random.Next(-2300, 2300));  // 261226-134130 CLA
                // values[x] = (byte)(now = Math.Clamp(now + step, 0, 255));  // 261226-134130 CLA
                values[x] = (ushort)(now = Math.Clamp(now + step, 0, ushort.MaxValue));  // 261226-134130 CLA
            }
            var box = new Box(5, 3, values.Length, 50);
            foreach (var surface in (Surface[])[whole, pieces]) surface.Erase(surface.Bounds, Rgba.Rgb(0x203040));
            var curve = Curve(values);
            // whole.Trace(box, values, thickness, color);  // 261226-153942 CLA
            whole.Trace(box, curve, thickness, color);  // 261226-153942 CLA
            for (var x = 0; x < pieces.Width;)
            {
                var wide = random.Next(1, 60);
                foreach (var half in (Box[])[new(x, 0, wide, 31), new(x, 31, wide, 29)])
                {
                    pieces.Clip = half;
                    // pieces.Trace(box, values, thickness, color);  // 261226-153942 CLA
                    pieces.Trace(box, curve, thickness, color);  // 261226-153942 CLA
                }
                x += wide;
            }
            pieces.Clip = pieces.Bounds;
            for (var y = 0; y < whole.Height; y++) Assert.True(whole.Row(y).SequenceEqual(pieces.Row(y)), $"curve {i}, {thickness} thick, row {y}");
        }
    }

    private static DisplayList Picture(string time)
    {
        var list = new DisplayList();
        list.Begin(200, 40, Rgba.Black);
        list.Fill(new Box(0, 0, 80, 20), Rgba.White);
        list.Fill(new Box(100, 0, 80, 20), new Rgba(0xFF000000 | (uint)string.GetHashCode(time, StringComparison.Ordinal)));
        return list;
    }

    [Fact]
    public void One_more_word_in_a_table_repaints_only_itself()
    {
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var font = fonts.Get(BuiltInFonts.Family, 500, 14);
        DisplayList Table(bool marked)
        {
            var list = new DisplayList();
            list.Begin(400, 500, Rgba.Black);
            for (var row = 0; row < 25; row++)
            {
                if (row == 1 && marked) list.Text(new Box(0, 20, 20, 20), "!", font, Rgba.White);
                for (var column = 1; column < 10; column++) list.Text(new Box(column * 40, row * 20, 40, 20), $"{row}{column}", font, Rgba.White);
            }
            return list;
        }
        var changed = new DirtyRegion();
        changed.Compare(Table(false), Table(true));
        Assert.InRange(changed.Area, 1, 400);
        changed.Compare(Table(true), Table(false));
        Assert.InRange(changed.Area, 1, 400);
    }
}
