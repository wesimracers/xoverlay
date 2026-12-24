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

    public static long Of(Action work)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        work();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
