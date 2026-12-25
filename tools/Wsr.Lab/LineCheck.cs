using Wsr.Core.Drawing;

namespace Wsr.Lab;

/// <summary>Is the quick line the same as the slow one, pixel by pixel?</summary>
internal static class LineCheck
{
    public static unsafe int Run()
    {
        var random = new Random(3);
        long wrong = 0, all = 0, opaque = 0, most = 0;
        for (var i = 0; i < 20000; i++)
        {
            using var one = new Surface(90, 70);
            using var two = new Surface(90, 70);
            one.Erase(one.Bounds, Rgba.Rgb(0x203040));
            two.Erase(two.Bounds, Rgba.Rgb(0x203040));
            float x0 = (random.NextSingle() * 110) - 10, y0 = (random.NextSingle() * 90) - 10, x1 = (random.NextSingle() * 110) - 10, y1 = i % 5 == 0 ? y0 : (random.NextSingle() * 90) - 10, thickness = 0.5f + (random.NextSingle() * 14);
            var color = i % 3 == 0 ? new Rgba(0x80FF8040) : Rgba.Rgb(0xFF8040);
            var clip = new Box(random.Next(20), random.Next(20), 30 + random.Next(60), 30 + random.Next(40));
            (one.Clip, two.Clip) = (clip, clip);
            one.Line(x0, y0, x1, y1, thickness, color);
            Slow(two, x0, y0, x1, y1, thickness, color);
            for (var p = 0; p < 90 * 70; p++)
            {
                all++;
                if (one.Pixels[p] == two.Pixels[p]) continue;
                wrong++;
                if (i % 3 != 0) opaque++;
                for (var shift = 0; shift < 32; shift += 8) most = Math.Max(most, Math.Abs((int)(one.Pixels[p] >> shift & 255) - (int)(two.Pixels[p] >> shift & 255)));
            }
        }
        Console.WriteLine($"{wrong} of {all} pixels differ, {opaque} of them in opaque lines, at most by {most} of 255");
        return 0;
    }

    private static void Slow(Surface surface, float x0, float y0, float x1, float y1, float thickness, Rgba color)
    {
        var half = thickness * 0.5f;
        var area = Box.FromEdges((int)MathF.Floor(Math.Min(x0, x1) - half - 1), (int)MathF.Floor(Math.Min(y0, y1) - half - 1), (int)MathF.Ceiling(Math.Max(x0, x1) + half + 1), (int)MathF.Ceiling(Math.Max(y0, y1) + half + 1)).Intersect(surface.Clip);
        var (dx, dy) = (x1 - x0, y1 - y0);
        var reach = (half + 1) * MathF.Sqrt((dx * dx) + (dy * dy)) / MathF.Abs(dy);
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var (from, to) = (area.X, area.Right);
            if (MathF.Abs(dy) > 0.01f)
            {
                var middle = x0 + ((y + 0.5f - y0) * dx / dy);
                (from, to) = ((int)Math.Max(from, middle - reach - 1), (int)Math.Min(to, middle + reach + 1));
            }
            for (var x = from; x < to; x++)
            {
                var coverage = Surface.Coverage(half + 0.5f - Surface.Distance(x + 0.5f, y + 0.5f, x0, y0, x1, y1));
                if (coverage != 0) surface.BlendMask(x, y, [(byte)coverage], 1, 1, 1, color, null);
            }
        }
    }
}
