using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Setup;

/// <summary>What is worth testing with all that the lab knows now. The page and the engineer ask here.</summary>
internal static class Proposals
{
    /// <summary>A driver who is not known yet, in percent of the lap.</summary>
    private const double UsualNoise = 0.35;

    /// <summary>What everything is compared with when nobody says otherwise: the setup on the car, else the one of the results, else the newest.</summary>
    public static ShelfEntry? First(LabView view) => view.Entry(view.OnCar) ?? view.Entry(view.Reference) ?? (view.Setups.Count > 0 ? view.Setups[0] : null);

    public static Contender Whole(ShelfEntry entry) => new(entry.Title, entry.Setup.Sheet, [], "");

    /// <summary>His other setups. What looked good so far comes first, what is settled comes last.</summary>
    public static IReadOnlyList<Contender> Setups(LabView view, ShelfEntry first) => [.. view.Setups.Where(other => other != first).OrderByDescending(other => KnownOf(view, other.Setup.Print)?.Verdict switch
    {
        Verdict.LikelyBetter => 3,
        Verdict.LeaningBetter => 2,
        null or Verdict.TooEarly or Verdict.NotComparable or Verdict.LeaningWorse => 1,
        _ => 0,
    }).Select(Whole)];

    /// <summary>Changes against a complaint, or in the order that is worth trying when nothing bothers him.</summary>
    public static IReadOnlyList<Contender> Changes(LabView view, ShelfEntry first, Feeling complaint, FeelingPhase where, CornerSpeed? speed = null) => Recipes.Propose(first.Setup.Sheet, view.Facts, complaint, where, StepsOf(view), speed);

    /// <summary>One change of his own.</summary>
    /// <param name="up">Which way its number goes.</param>
    /// <param name="isAmount">It says instead whether there shall be more or less of it. Null where nobody knows which way that is.</param>
    public static Contender? Change(LabView view, SetupSheet first, string id, int up, bool isAmount = false) =>
        (isAmount ? Recipes.WayOf(first, id, view.Facts) * up : up) is not 0 and var way ? Recipes.Make(first, id, way, view.Facts, StepsOf(view)) : null;

    public static Route Plan(LabView view, Contender first, IReadOnlyList<Contender> others, int minutes, bool thorough) => TestPlanner.Plan(first, others, minutes, thorough, view.Lap, double.IsNaN(view.Noise) ? UsualNoise : view.Noise);

    /// <summary>What is known about a setup against the reference, null when nothing is.</summary>
    public static Evidence? KnownOf(LabView view, long print) => view.Results.FirstOrDefault(result => result.Setup.Print == print)?.Time;

    /// <summary>The smallest step of a setting as the setups of this car show it, NaN when unknown.</summary>
    public static Func<string, float> StepsOf(LabView view) => id => view.Steps.GetValueOrDefault(id, float.NaN);
}
