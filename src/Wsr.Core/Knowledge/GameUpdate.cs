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

    /// <summary>The first version is from a later update than the second one. False when one of them is not known.</summary>
    public static bool IsLater(Sim sim, string version, string other) => EraOf(sim, other) is var (first, second) && first >= 0 && EraOf(sim, version).CompareTo((first, second)) > 0;

    /// <summary>iRacing's versions begin with the day they came out. Null for the numbers of other games.</summary>
    public static DateOnly? DayOf(string build) => build.Length >= 10 && DateOnly.TryParseExact(build.AsSpan(0, 10), "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static (int, int) EraOf(Sim sim, string build)
    {
        var numbers = build.Split('.');
        if (numbers.Length < 2 || !int.TryParse(numbers[0], NumberStyles.None, null, out var first) || !int.TryParse(numbers[1], NumberStyles.None, null, out var second)) return (-1, -1);
        // Seasons begin in December, March, June and September.
        return sim == Sim.IRacing ? (first + (second / 12), second % 12 / 3) : (first, second);
    }
}
