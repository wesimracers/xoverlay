namespace Wsr.Core.Games.IRacing;

/// <summary>A number that stands for some facts and is the same tomorrow and on every PC. Never 0.</summary>
internal static class StableHash
{
    public static long Of(long number, string text, params ReadOnlySpan<int> more)
    {
        const ulong prime = 1099511628211;
        var hash = (14695981039346656037 ^ (ulong)number) * prime;
        hash ^= hash >> 32;
        foreach (var letter in text) hash = (hash ^ letter) * prime;
        foreach (var item in more) hash = (hash ^ (uint)item) * prime;
        hash = (hash ^ (hash >> 29)) * prime;
        return Math.Max(1, (long)(hash >> 1));
    }
}
