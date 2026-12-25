namespace Wsr.Core.Shops;

/// <summary>iRacing's weeks begin on Tuesday at 00:00 UTC, all year.</summary>
public static class RaceWeek
{
    /// <summary>First Tuesday of a season we are sure of: the fourth of 2026. Every season has twelve weeks and a thirteenth to rest.</summary>
    private static readonly DateOnly Known = new(2026, 9, 15);
    private const int WeeksInSeason = 13;

    /// <summary>The Tuesday on which the present week began.</summary>
    public static DateOnly Of(DateTimeOffset now) => Tuesday(DateOnly.FromDateTime(now.UtcDateTime));

    /// <summary>The week a driver fetches setups for: on Monday that is already the next one.</summary>
    public static DateOnly ToPrepare(DateTimeOffset now) => Tuesday(DateOnly.FromDateTime(now.UtcDateTime).AddDays(1));

    /// <summary>
    /// The Tuesday of "26S4 week 7". Null when it lies far from the day of the download: a year can have a week more, and a
    /// date that is wrong is worse than none.
    /// </summary>
    public static DateOnly? Of(int year, int season, int week, DateOnly downloaded)
    {
        const int longBefore = 380, soonAfter = 14;
        if (season is < 1 or > 4 || week is < 1 or > WeeksInSeason) return null;
        var tuesday = Known.AddDays(7 * ((((((year - 2026) * 4) + season - 4) * WeeksInSeason) + week) - 1));
        return tuesday.DayNumber - downloaded.DayNumber is > -longBefore and <= soonAfter ? tuesday : null;
    }

    /// <summary>Every season begins with a new version of the game: the first one in December of the year before, then in March, June and September.</summary>
    public static string VersionOf(int year, int season) => season == 1 ? $"{year - 1}.12" : $"{year}.{(season - 1) * 3:00}";

    private static DateOnly Tuesday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 5) % 7));
}
