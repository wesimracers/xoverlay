namespace Wsr.Core.Tests;

/// <summary>Does work that is done on every frame leave garbage behind?</summary>
internal static class Garbage
{
    /// <summary>
    /// When another test causes a collection, the runtime counts the unused rest of this thread's buffer (up to 8 KB) as
    /// allocated. That hits one round or another; what the work itself allocates comes in every round.
    /// </summary>
    /// <param name="round">The same work every time. Gives back the bytes that it has allocated.</param>
    public static void AssertNone(Func<long> round)
    {
        List<long> rounds = [round()];
        while (rounds[^1] != 0 && rounds.Count < 4) rounds.Add(round());
        Assert.True(rounds[^1] == 0, $"{string.Join(", ", rounds)} bytes");
    }

    /// <summary>
    /// Of ten times the same work, once nothing is new any more. After a whole evening of tests the translator has a long list
    /// to work through first. Only for tests that run alone, see <see cref="Undisturbed"/>.
    /// </summary>
    public static long OnceTranslated(Action work)
    {
        var least = long.MaxValue;
        for (var round = 0; round < 1500 && least > 0; round++)
        {
            if (round > 2) Thread.Sleep(20);
            least = Math.Min(least, Of(() =>
            {
                for (var i = 0; i < 10; i++) work();
            }));
        }
        return least;
    }

    public static long Of(Action work)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        work();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
