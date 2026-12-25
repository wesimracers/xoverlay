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
        Assert.Equal(isRound ? size + 10 : size + 9, bottom);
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
