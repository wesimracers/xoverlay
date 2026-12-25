using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>What keeps the app light: the driver's limit for the processor, and small things that are done some hundred times a second.</summary>
public sealed class LightnessTests
{
    private static void Seconds(Slowdown slowdown, int count, float percent, float limit = 5, bool mayGrow = true)
    {
        for (var i = 0; i < count; i++) slowdown.Take(percent, limit, mayGrow);
    }

    [Fact]
    public void Above_the_limit_overlays_are_painted_less_and_less_often_and_a_calm_minute_makes_them_quicker_again()
    {
        var slowdown = new Slowdown();
        Seconds(slowdown, 30, 1);
        Assert.Equal((1, 1f), (slowdown.Times, slowdown.Percent));
        Seconds(slowdown, 10, 9);
        Assert.Equal(2, slowdown.Times);
        Seconds(slowdown, 60, 9);
        Assert.Equal(8, slowdown.Times);
        Seconds(slowdown, 60, 1);
        Assert.Equal(8, slowdown.Times);
        Seconds(slowdown, 15, 1);
        Assert.Equal(4, slowdown.Times);
        Seconds(slowdown, 130, 1);
        Assert.Equal(1, slowdown.Times);
    }

    [Fact]
    public void A_burst_that_is_over_slows_nothing_down()
    {
        var slowdown = new Slowdown();
        Seconds(slowdown, 14, 1);
        Seconds(slowdown, 5, 25);
        Seconds(slowdown, 1, 1);        // the look after twenty seconds: the average is still far above the limit
        Assert.True(slowdown.Percent > 5);
        Assert.Equal(1, slowdown.Times);
    }

    /// <summary>After a restart in a race the first hour is played again as fast as it goes. The overlays had no part in that, and he needs them now.</summary>
    [Fact]
    public void Catching_up_after_a_restart_is_no_reason_for_slow_overlays()
    {
        var slowdown = new Slowdown();
        Seconds(slowdown, 20, 25, mayGrow: false);
        Seconds(slowdown, 60, 1);
        Assert.Equal(1, slowdown.Times);
    }

    [Fact]
    public void Another_limit_counts_at_once()
    {
        var slowdown = new Slowdown();
        Seconds(slowdown, 40, 1.4f, limit: 1);
        Assert.Equal(8, slowdown.Times);
        Seconds(slowdown, 1, 1.4f, limit: 2);
        Assert.Equal(1, slowdown.Times);
    }

    [Fact]
    public void Numbers_are_sorted_as_by_dotnet_with_the_unknown_ones_first()
    {
        var random = new Random(5);
        for (var length = 0; length < 400; length += random.Next(1, 9))
        {
            var ours = new float[length];
            for (var i = 0; i < length; i++) ours[i] = random.Next(12) == 0 ? float.NaN : random.Next(3) == 0 ? random.Next(9) : (random.NextSingle() - 0.5f) * 1e4f;
            var theirs = ours.ToArray();
            ours.AsSpan().Sort();
            Array.Sort(theirs);
            Assert.Equal(theirs, ours);
        }
    }

    /// <summary>The whole pixels of a line are filled in one go. That must not be seen: compared with every pixel by itself.</summary>
    [Fact]
    public unsafe void A_thick_line_has_no_holes_and_the_same_edges_everywhere()
    {
        var (random, ground, ink) = (new Random(3), Rgba.Rgb(0x203040), Rgba.Rgb(0xFF8040));
        for (var i = 0; i < 300; i++)
        {
            using var surface = new Surface(60, 50);
            surface.Erase(surface.Bounds, ground);
            float x0 = Any(60), y0 = Any(50), x1 = Any(60), y1 = i % 5 == 0 ? y0 : Any(50), thickness = 0.5f + (random.NextSingle() * 14);
            surface.Clip = new Box(random.Next(10), random.Next(10), 30 + random.Next(20), 25 + random.Next(20));
            surface.Line(x0, y0, x1, y1, thickness, ink);
            for (var y = 0; y < surface.Height; y++)
            {
                for (var x = 0; x < surface.Width; x++)
                {
                    var share = surface.Clip.Contains(x, y) ? Math.Clamp((thickness / 2) + 0.5f - Surface.Distance(x + 0.5f, y + 0.5f, x0, y0, x1, y1), 0, 1) : 0;
                    Assert.Equal(0x20 + ((0xFF - 0x20) * share), surface.Row(y)[x] >> 16 & 0xFF, 1.0);
                }
            }
        }

        float Any(int size) => (random.NextSingle() * (size + 20)) - 10;
    }
}
