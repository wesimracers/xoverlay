namespace Wsr.Core.Race;

/// <summary>
/// Points are a budget like fuel. Incidents come by chance, so many per hour, and each costs a few points: both start from
/// what is normal and follow the driver's own incidents. From that comes the exact chance that the rest is used up in time.
/// </summary>
internal static class IncidentBudget
{
    /// <summary>One incident costs at most this many points.</summary>
    public const int MostPoints = 8;
    /// <summary>What is normal weighs as much as one hour of racing, for the mix of points as much as three incidents.</summary>
    private const double UsualHours = 1, UsualIncidents = 3;

    /// <param name="left">Points until the penalty.</param>
    /// <param name="counts">How many incidents have cost 1, 2, 3 ... points so far, index 0 unused.</param>
    /// <param name="usual">The normal share of each, the same order.</param>
    /// <param name="perHour">The normal number of incidents per hour.</param>
    public static double Chance(int left, double hoursGone, double hoursToGo, ReadOnlySpan<int> counts, ReadOnlySpan<float> usual, double perHour)
    {
        if (left <= 0) return 1;
        if (!(hoursToGo > 0) || left > 500) return 0;
        var incidents = 0;
        foreach (var count in counts) incidents += count;
        Span<double> share = stackalloc double[MostPoints + 1];
        for (var points = 1; points <= MostPoints; points++) share[points] = ((usual[points] * UsualIncidents) + counts[points]) / (UsualIncidents + incidents);
        // Incidents to come: negative binomial. The points they cost together, one number after the other (Panjer's recursion).
        var (shape, more) = ((perHour * UsualHours) + incidents, hoursToGo / (UsualHours + hoursGone));
        var a = more / (1 + more);
        Span<double> sum = stackalloc double[left];
        sum[0] = Math.Pow(1 + more, -shape);
        var enough = sum[0];
        for (var total = 1; total < left; total++)
        {
            for (var points = 1; points <= Math.Min(total, MostPoints); points++) sum[total] += a * (1 + ((shape - 1) * points / total)) * share[points] * sum[total - points];
            enough += sum[total];
        }
        return Math.Clamp(1 - enough, 0, 1);
    }

    /// <summary>Hours after which the budget is as likely gone as not.</summary>
    public static double HoursLeft(int left, double hoursGone, ReadOnlySpan<int> counts, ReadOnlySpan<float> usual, double perHour)
    {
        var (low, high) = (0.0, 1.0);
        while (high < 100 && Chance(left, hoursGone, high, counts, usual, perHour) < 0.5) (low, high) = (high, high * 2);
        for (var i = 0; i < 12; i++)
        {
            var middle = (low + high) / 2;
            if (Chance(left, hoursGone, middle, counts, usual, perHour) < 0.5) low = middle;
            else high = middle;
        }
        return high;
    }
}
