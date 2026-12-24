using Wsr.Core.Util;

namespace Wsr.Core.Doctor;

/// <summary>One thing that is not as it should be before a race.</summary>
/// <param name="Serious">It can spoil the race. False = good to know.</param>
/// <param name="Title">A few words, short enough for an overlay on the grid.</param>
/// <param name="Text">What it means and what to do.</param>
/// <param name="Help">Where to put it right: the title of one of our pages, or an address of Windows' settings ("ms-settings:display"). Empty = nowhere.</param>
public sealed record Finding(bool Serious, string Title, string Text, string Help = "");

/// <summary>The answer to "am I ready to race?".</summary>
/// <param name="Findings">Serious ones first.</param>
public sealed record CheckUp(IReadOnlyList<Finding> Findings)
{
    public static readonly CheckUp Fine = new([]);

    public bool Ready => Findings.Count == 0 || !Findings[0].Serious;

    /// <summary>One line: all is well, or the first thing that is not and what to do about it.</summary>
    public string Line => Ready ? AllIsWell : $"{Findings[0].Title}. {Findings[0].Text}{More}";

    /// <summary>The same in a few words, for a small place.</summary>
    public string Short => Ready ? AllIsWell : $"{Findings[0].Title}.{More}";

    private const string AllIsWell = "All is well.";

    private string More => Findings.Count(finding => finding.Serious) is > 1 and var serious ? $" And {serious - 1} more." : "";

    /// <summary>A check that fails says nothing: a false alarm before a race is worse than silence. What two checks have found counts once.</summary>
    public static CheckUp Of(IEnumerable<Func<IEnumerable<Finding?>>> checks)
    {
        var findings = new List<Finding>();
        foreach (var check in checks)
        {
            try
            {
                findings.AddRange(check().OfType<Finding>());
            }
            catch (Exception error)
            {
                Log.Error("a check before the race", error);
            }
        }
        return new CheckUp([.. findings.Distinct().OrderBy(finding => !finding.Serious)]);
    }
}
