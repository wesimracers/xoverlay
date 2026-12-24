using System.Globalization;
using Wsr.Core.Model;

namespace Wsr.Core.Knowledge;

/// <summary>
/// Learned numbers carry the version of the game they were made with. They hold until the next big update: a new season in
/// iRacing ("2026.12.16.02", four per year), a new second number in LMU ("1.5.0.2"). The small patches in between change
/// single cars and faults, not what a field of cars does on a track.
/// </summary>
public static class GameUpdate
{
    /// <summary>True when what was learned with one version should start again with the other. Two unknown versions count as the same.</summary>
    public static bool Between(Sim sim, string learned, string now) => learned != now && EraOf(sim, learned) != EraOf(sim, now);

    private static (int, int) EraOf(Sim sim, string build)
    {
        var dot = build.IndexOf('.');
        var end = dot < 0 ? -1 : build.IndexOf('.', dot + 1);
        if (end < 0) end = build.Length;
        if (dot < 0 || !int.TryParse(build.AsSpan(0, dot), NumberStyles.None, null, out var first) || !int.TryParse(build.AsSpan(dot + 1, end - dot - 1), NumberStyles.None, null, out var second)) return (-1, -1);
        // Seasons begin in December, March, June and September.
        return sim == Sim.IRacing ? (first + (second / 12), second % 12 / 3) : (first, second);
    }
}
