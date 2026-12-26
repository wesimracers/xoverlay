using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// The weather LMU has planned for one part of the weekend, at five points: its start, its quarters and its end. A plan,
/// never a promise. The chance is no true probability either: every recorded session with 70% and more had rain, so did the
/// only one with 30%.
/// </summary>
/// <param name="Skies">0 clear to 4 overcast, 5 drizzle, 6 and 7 light rain, 8 rain, 9 heavy rain, 10 storm.</param>
internal sealed record WeatherPlan(float[] Chances, byte[] Skies)
{
    public const int Points = 5;
    private const double LeadShare = 0.3, LongestLead = 1500;

    /// <summary>
    /// The plan in session time, without gaps. Its points are not the moments at which rain begins: the weather changes half
    /// way between two of them, and ahead of that by 30% of the session, but at most 25 minutes. Rain placed this way came 0
    /// to 150 seconds later than it says here in 9 of 10 recorded sessions, never earlier. Checked up to three hours.
    /// </summary>
    /// <param name="start">Practice and qualifying: 0. A race counts from the green flag.</param>
    public IReadOnlyList<RainPoint> At(double start, double seconds)
    {
        var lead = Math.Min(LeadShare * seconds, LongestLead);
        var pieces = new List<RainPoint>(Points);
        var from = 0.0;
        for (var i = 0; i < Points; i++)
        {
            var to = i == Points - 1 ? seconds : Math.Max(from, ((i + 0.5) / (Points - 1) * seconds) - lead);
            if (to == from) continue;
            var piece = new RainPoint(start + from, start + to, Chances[i], RainOf(i), FromDriver: false);
            if (pieces is [.., var last] && last.Chance == piece.Chance && last.Rain.Equals(piece.Rain)) pieces[^1] = last with { To = piece.To };
            else pieces.Add(piece);
            from = to;
        }
        return pieces;
    }

    /// <summary>The step of <see cref="WeatherSample.Rain"/> that was seen under such a sky.</summary>
    private float RainOf(int point) => Skies[point] switch { 5 => 0.05f, 6 or 7 => 0.15f, 8 => 0.3f, 9 => 0.5f, 10 => 1, _ => Chances[point] > 0 ? float.NaN : 0 };
}
