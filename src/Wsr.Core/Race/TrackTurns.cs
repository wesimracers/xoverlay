using System.Globalization;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>A turn as the circuit counts it.</summary>
/// <param name="Number">0 where the circuit gives none.</param>
/// <param name="Name">Empty when there is none, or none that is certain.</param>
/// <param name="Easy">Flat out or easily missed: it may not be among the corners we found.</param>
/// <param name="Order">Its place in the list of its circuit.</param>
internal readonly record struct KnownTurn(int Number, bool Left, bool Easy, string Name, int Order = 0);

/// <summary>
/// Official turn numbers. A circuit counts bends that nobody notices, and one long corner as two or three turns, so our own
/// count is almost never the official one. For known tracks the list of turns is laid along the corners we found, in driving
/// order and by left and right. The track itself comes from the game: the order of turns alone would name the wrong circuit
/// in one of four cases.
/// </summary>
internal static class TrackTurns
{
    /// <summary>Cost per important turn up to which the list fits. Real laps on the right track stay below 0.06.</summary>
    private const float Fits = 0.1f;
    /// <summary>Turns that one corner can stand for, and the other way round; and metres between the parts of one turn.</summary>
    private const int MostInOne = 4;
    private const float FarthestParts = 450;
    /// <summary>Degrees. A bend that turns less is hardly two turns. / Banking is so long and even that it falls apart into many pieces, none of which turns more than this.</summary>
    private const float Long = 120, Mild = 40;
    private static (string Tracks, string Names, KnownTurn[] Turns)[]? _known;

    /// <summary>The turns of this track, empty when we have no list.</summary>
    public static KnownTurn[] Of(Sim sim, TrackInfo track)
    {
        _known ??= Read();
        var id = track.Key[(track.Key.LastIndexOf('-') + 1)..];
        foreach (var (ids, names, turns) in _known)
            if (sim == Sim.IRacing ? Has(ids, id, ',') : sim is Sim.LeMansUltimate or Sim.RFactor2 && Has(names, track.Name, ';')) return turns;
        return [];

        static bool Has(string list, string wanted, char between)
        {
            foreach (var part in list.AsSpan().Split(between))
                if (wanted.Length > 0 && list.AsSpan(part).Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    private static (string, string, KnownTurn[])[] Read()
    {
        using var stream = typeof(TrackTurns).Assembly.GetManifestResourceStream("TrackTurns.txt")!;
        using var text = new StreamReader(stream);
        var known = new List<(string, string, KnownTurn[])>();
        while (text.ReadLine() is { } line)
            if (!line.StartsWith('#') && line.Split('|') is [var ids, var names, var turns]) known.Add((ids, names, Counted([.. turns.Split(", ").Select((turn, i) => One(turn.Trim()) with { Order = i })])));
        return [.. known];
    }

    /// <summary>Where the circuit numbers none of its turns, as Le Mans, they are counted in driving order. Where it only leaves some out, those stay without: a number of our own would shift all others.</summary>
    private static KnownTurn[] Counted(KnownTurn[] turns) => turns.Any(turn => turn.Number > 0) ? turns : [.. turns.Select((turn, i) => turn with { Number = i + 1 })];

    /// <summary>For example "9L~ Fangio" or "-R Arnage".</summary>
    private static KnownTurn One(string text)
    {
        var side = text.IndexOfAny(['L', 'R']);
        var easy = text.Length > side + 1 && text[side + 1] == '~';
        _ = int.TryParse(text.AsSpan(0, side), NumberStyles.None, null, out var number);
        return new KnownTurn(number, text[side] == 'L', easy, text[(side + (easy ? 2 : 1))..].Trim());
    }

    /// <summary>
    /// The turn every bend stands for, null for a bend that is on no list. An empty answer when the list does not fit: then the
    /// track was rebuilt, or the bends are wrong. Where one bend stands for several turns it gets the first important one.
    /// </summary>
    public static KnownTurn?[] Fit(KnownTurn[] turns, IReadOnlyList<RoadBend> bends, float metres)
    {
        if (turns.Length == 0 || bends.Count == 0) return [];
        // The cheapest way to pair the first i turns with the first j bends, and the last step of it.
        var cost = new float[turns.Length + 1, bends.Count + 1];
        var step = new (int Turns, int Bends)[turns.Length + 1, bends.Count + 1];
        for (var i = 0; i <= turns.Length; i++)
            for (var j = 0; j <= bends.Count; j++)
            {
                if (i + j == 0) continue;
                (cost[i, j], step[i, j]) = (float.MaxValue, default);
                if (i > 0) Try(1, 0, turns[i - 1].Easy ? 0.12f : 1);
                if (j > 0) Try(0, 1, Math.Clamp((MathF.Abs(bends[j - 1].Degrees) - 8) / 45, 0.05f, 1.5f));
                if (i == 0 || j == 0 || turns[i - 1].Left != bends[j - 1].Left) continue;
                var joined = 0f;
                for (var more = 0; more < MostInOne && i - more > 0 && turns[i - 1 - more].Left == bends[j - 1].Left; more++)
                {
                    // Two turns that everybody knows as two are seldom one bend. It is likelier that a kink was not seen, and the turn after it is the next bend.
                    joined += turns[i - 1 - more].Easy ? 0.08f : MathF.Abs(bends[j - 1].Degrees) < Long ? 0.25f : 0.15f;
                    Try(more + 1, 1, more > 0 ? joined - 0.08f : Alike(turns[i - 1], bends[j - 1]));
                }
                var isMild = MathF.Abs(bends[j - 1].Degrees) < Mild;
                for (var more = 1; j - more > 0 && bends[j - 1 - more].Left == turns[i - 1].Left; more++)
                {
                    var (part, next) = (bends[j - 1 - more], bends[j - more]);
                    isMild &= MathF.Abs(part.Degrees) < Mild;
                    var isNear = more < MostInOne && (bends[j - 1].Tightest - part.Tightest) * metres < FarthestParts;
                    if (!isNear && !(isMild && (next.Tightest - part.Tightest) * metres < FarthestParts)) break;
                    Try(1, more + 1, 0.1f * Math.Min(more, MostInOne - 1));
                }

                void Try(int ofTurns, int ofBends, float price)
                {
                    var sum = cost[i - ofTurns, j - ofBends] + price;
                    if (sum < cost[i, j]) (cost[i, j], step[i, j]) = (sum, (ofTurns, ofBends));
                }
            }
        if (cost[turns.Length, bends.Count] > Fits * turns.Count(turn => !turn.Easy)) return [];
        var (found, missed) = (new KnownTurn?[bends.Count], new List<KnownTurn>());
        for (var (i, j) = (turns.Length, bends.Count); i + j > 0;)
        {
            var (ofTurns, ofBends) = step[i, j];
            if (ofBends == 0 && !turns[i - 1].Easy) return [];
            if (ofBends == 0) missed.Add(turns[i - 1]);
            else if (ofTurns > 0) Array.Fill(found, turns[(i - ofTurns)..i].FirstOrDefault(turn => !turn.Easy, turns[i - 1]), j - ofBends, ofBends);
            (i, j) = (i - ofTurns, j - ofBends);
        }
        // Two bends have the number of one turn, and the next one to the same side has none: then the second of them is that one.
        foreach (var turn in missed)
        {
            var last = Array.FindLastIndex(found, known => known?.Order == turn.Order - 1);
            if (turn.Number > 0 && last > 0 && found[last - 1]?.Order == turn.Order - 1 && bends[last].Left == turn.Left) found[last] = turn;
        }
        return found;
    }

    /// <summary>A turn that is easily missed should not be a hairpin, and an important one not a kink.</summary>
    private static float Alike(in KnownTurn turn, in RoadBend bend) => turn.Easy ? MathF.Abs(bend.Degrees) > 75 ? 0.25f : 0 : Math.Max(0, 40 - MathF.Abs(bend.Degrees)) / 100;
}
