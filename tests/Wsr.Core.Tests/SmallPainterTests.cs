using Wsr.Core.Drawing;

namespace Wsr.Core.Tests;

/// <summary>Round shapes against a slow and simple reference that asks for every pixel how much of it the shape covers.</summary>
public sealed class SmallPainterTests
{
    private const int Margin = 2, Largest = 15;
    private static readonly float[] Radii = [0, 0.5f, 1, 2.5f, 3, 4.2f, 7, 30];
    private static readonly Rgba[] Inks = [new(0x14FFFFFF), new(0x80FF8040), new(0xFF3050C0)], Grounds = [Rgba.Transparent, Rgba.Rgb(0x1A1F27)];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void Every_pixel_of_a_round_shape_is_painted_once(int pen)
    {
        using var surface = new Surface(Largest + (2 * Margin), Largest + (2 * Margin));
        for (var width = 1; width <= Largest; width++)
            for (var height = 1; height <= Largest; height++)
                foreach (var radius in Radii)
                    foreach (var ink in Inks)
                        foreach (var ground in Grounds)
                        {
                            surface.Erase(surface.Bounds, ground);
                            var box = new Box(Margin, Margin, width, height);
                            if (pen == 0) surface.FillRound(box, radius, ink);
                            else surface.StrokeRound(box, radius, pen, ink);
                            Compare(surface, box, radius, pen, ink, ground);
                        }
    }

    private static void Compare(Surface surface, Box box, float radius, int pen, Rgba ink, Rgba ground)
    {
        const float rounding = 2;
        radius = Math.Min(radius, Math.Min(box.Width, box.Height) / 2f);
        for (var y = 0; y < surface.Height; y++)
        {
            var row = surface.Row(y);
            for (var x = 0; x < surface.Width; x++)
            {
                var share = Covered(x + 0.5f, y + 0.5f, box, radius) - (pen == 0 ? 0 : Covered(x + 0.5f, y + 0.5f, box.Inset(pen), Math.Max(0, radius - pen)));
                var cover = ink.A / 255f * share;
                for (var shift = 0; shift < 32; shift += 8)
                {
                    float Part(Rgba color) => shift == 24 ? 255 : (color.Value >> shift) & 0xFF;
                    var expected = (Part(ink) * cover) + (Part(ground) * ground.A / 255f * (1 - cover));
                    var painted = (row[x] >> shift) & 0xFF;
                    if (Math.Abs(painted - expected) > rounding) Assert.Fail($"{box.Width} x {box.Height}, radius {radius}, pen {pen}, {ink.Value:X8} on {ground.Value:X8}: pixel {x - Margin}, {y - Margin} has {painted} and not {expected:F1}");
                }
            }
        }
    }

    /// <summary>1 inside, 0 outside, and in between for a pixel whose middle is less than half a pixel away from the edge.</summary>
    private static float Covered(float x, float y, Box box, float radius)
    {
        if (box.IsEmpty) return 0;
        var across = Math.Abs(x - box.X - (box.Width / 2f)) - (box.Width / 2f) + radius;
        var down = Math.Abs(y - box.Y - (box.Height / 2f)) - (box.Height / 2f) + radius;
        var outside = MathF.Sqrt(MathF.Pow(Math.Max(across, 0), 2) + MathF.Pow(Math.Max(down, 0), 2)) + Math.Min(Math.Max(across, down), 0) - radius;
        return Math.Clamp(0.5f - outside, 0, 1);
    }
}
