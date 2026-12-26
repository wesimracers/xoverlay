using Wsr.Core.Race;

namespace Wsr.Core.Web;

/// <summary>
/// Decides whether viewers may see the game picture. Covers at once, opens a moment later, and covers when nobody can
/// tell what is on the screen: a setup that was seen once is seen for ever.
/// </summary>
public sealed class GarageGuard
{
    /// <summary>Data older than this says nothing about the screen any more.</summary>
    private const double Fresh = 2;
    private const double StaysFor = 1.5;
    private double _until = double.NegativeInfinity;

    /// <summary>Asked on the race thread.</summary>
    /// <param name="gameRuns">The program of the game runs, whether it gives data or not.</param>
    /// <param name="clock">The same clock as <see cref="RaceState.Now"/>.</param>
    public bool Covers(RaceState race, bool gameRuns, double clock)
    {
        var player = race.Frame.Player;
        var sure = race.Live && clock - race.Now < Fresh;
        if (sure ? player.InGarage || player.GarageScreenVisible : gameRuns) _until = clock + StaysFor;
        return clock < _until;
    }

    /// <summary>Covers for a while, to arrange the scene in OBS without a game.</summary>
    public void CoverFor(double seconds, double clock) => _until = Math.Max(_until, clock + seconds);
}
