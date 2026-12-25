using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What the driver calls a corner. It belongs to a piece of road and not to our own count: that may be another one when the corners are found anew.</summary>
/// <param name="At">Lap fractions. The slowest point when he gave the name.</param>
/// <param name="From">Where he brakes for it, where the straight behind it begins, and where he brakes for the next one.</param>
internal sealed record CornerName(string Name, float At, float From, float Exit, float Until)
{
    /// <summary>The place lies between the braking for this corner and that for the next one. The only corner of a track has all of it.</summary>
    public bool Holds(float place) => From == Until || TrackCorners.Ahead(From, place) < TrackCorners.Ahead(From, Until);
}

/// <param name="Length">Metres of a lap when he gave the names.</param>
internal sealed record CornerNamesDocument(float Length) : KnowledgeDocument
{
    public IReadOnlyList<CornerName> Names { get; init; } = [];
}

/// <summary>The names are kept beside everything else that is known about the track, and go when that is erased.</summary>
internal static class CornerNames
{
    private static KnowledgeKey KeyOf(Sim sim, string track) => new("corner-names", sim, track);

    /// <summary>Null when none are kept.</summary>
    /// <param name="length">Metres of a lap, NaN when only the track is known. A version of it that is a little longer keeps the names, another road under the same name does not.</param>
    public static IReadOnlyList<CornerName>? Load(IKnowledge knowledge, Sim sim, string track, float length = float.NaN) =>
        knowledge.Load(KeyOf(sim, track), TrackJson.Default.CornerNamesDocument) is not { } kept ? null : MathF.Abs(kept.Length - length) > 0.03f * length ? [] : kept.Names;

    public static void Save(IKnowledge knowledge, Sim sim, string track, float length, IReadOnlyList<CornerName> names) => knowledge.Save(KeyOf(sim, track), new CornerNamesDocument(length) { Names = names }, TrackJson.Default.CornerNamesDocument);

    /// <summary>A place of a race that is over, as he calls it today.</summary>
    public static Place Today(Place place, IReadOnlyList<CornerName> names)
    {
        foreach (var name in names)
        {
            if (!name.Holds(place.Fraction)) continue;
            var turn = Util.OwnText.TurnIn(name.Name);
            if (turn > 0 && place.Turn > 0) return place;
            return place with { Kind = TrackCorners.Ahead(name.From, place.Fraction) <= TrackCorners.Ahead(name.From, name.Exit) ? PlaceKind.Turn : PlaceKind.StraightAfterTurn, Turn = turn > 0 ? turn : place.Turn, Name = turn > 0 ? "" : name.Name };
        }
        return place;
    }
}
