using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Tests;

namespace Wsr.Core.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Undisturbed
{
    public const string Name = "Undisturbed";
}

/// <summary>
/// Whatever is thrown away makes the garbage collector stop the race for a moment. Measured alone: the first quick translation of
/// a method puts every number into a box, and the good one, as in the real app, comes only when nothing else is being translated.
/// </summary>
[Collection(Undisturbed.Name)]
public sealed class CockpitMemoryTests
{
    [Fact]
    public void Drawing_costs_no_memory()
    {
        var guilty = new List<string>();
        foreach (var (title, overlay, stage, settings) in CockpitPictureTests.All())
        {
            var (list, style) = (new DisplayList(), CockpitStage.Dress(overlay, stage.Info, 15, settings));
            if (BytesOf(() => stage.Draw(overlay, style, list)) is > 0 and var bytes) guilty.Add($"{title}: {bytes}");
        }
        Assert.Equal([], guilty);
    }

    /// <summary>In ten pictures, once nothing is new any more.</summary>
    private static long BytesOf(Action draw)
    {
        var least = long.MaxValue;
        for (var round = 0; round < 100 && least > 0; round++)
        {
            if (round > 2) Thread.Sleep(20);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10; i++) draw();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }
}
