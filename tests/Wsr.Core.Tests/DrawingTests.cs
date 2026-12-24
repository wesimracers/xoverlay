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

    private static DisplayList Picture(string time)
    {
        var list = new DisplayList();
        list.Begin(200, 40, Rgba.Black);
        list.Fill(new Box(0, 0, 80, 20), Rgba.White);
        list.Fill(new Box(100, 0, 80, 20), new Rgba(0xFF000000 | (uint)string.GetHashCode(time, StringComparison.Ordinal)));
        return list;
    }
}
