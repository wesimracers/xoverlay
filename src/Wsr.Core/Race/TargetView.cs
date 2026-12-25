using Wsr.Core.History;

namespace Wsr.Core.Race;

/// <summary>A piece of road that belongs to one corner, as the page lists it.</summary>
/// <param name="Name">"Turn 5", "Eau Rouge", or "At 1420 m" where nobody knows the corners yet.</param>
/// <param name="From">Lap fractions, from just before the braking to just before the next one. It may go over the line.</param>
/// <param name="Target">How the target slows down there, null when it only lifts.</param>
/// <param name="Compared">Null = the driver has too few clean passes.</param>
public sealed record TargetRow(string Name, float From, float Until, TargetBraking? Target, TargetCorner? Compared);

/// <summary>What the page shows of the target lap. Complete, and never changed: made on the race thread and read by the window.</summary>
/// <param name="Car">Empty before the driver sat in one.</param>
/// <param name="Lap">What the rows speak of. Null = nothing to drive against.</param>
/// <param name="IsWet">A lap in the dry says nothing now.</param>
/// <param name="Rows">In driving order.</param>
public sealed record TargetView(string Car, string Track, TargetLap? Lap, bool IsWet, IReadOnlyList<TargetRow> Rows, IReadOnlyList<TargetCorner> Worst)
{
    public static readonly TargetView Empty = new("", "", null, false, [], []);

    /// <summary>He has driven enough for a comparison.</summary>
    public bool IsCompared => Rows is [{ Compared: not null }, ..];
}

/// <summary>Keeps the view up to date, on the race thread after every frame. It costs some comparisons; only a new lap, another target or another car makes a new view.</summary>
public sealed class TargetWatch
{
    private volatile TargetView _now = TargetView.Empty;
    private (string Car, string Track, bool IsWet) _of;
    private TargetLap? _lap;
    private IReadOnlyList<TargetCorner>? _corners;
    private IReadOnlyList<Corner>? _bends;

    public TargetView Now => _now;

    public void Follow(RaceState race)
    {
        var (info, target) = (race.Info, race.Target);
        if (race.Me < 0 || info.PlayerCar.Path.Length == 0 || info.Track.Key.Length == 0) return;
        var of = (info.PlayerCar.Path, info.Track.Key, race.Track.IsWet);
        if (of == _of && ReferenceEquals(target.Lap, _lap) && ReferenceEquals(target.Corners, _corners) && ReferenceEquals(race.Track.Corners, _bends)) return;
        var isSamePlace = (_of.Car, _of.Track) == (of.Path, of.Key);
        (_of, _lap, _corners, _bends) = (of, target.Lap, target.Corners, race.Track.Corners);
        // A new session of the evening, or rain, begins without a comparison. The one from before is still worth a look.
        if (isSamePlace && _now.IsCompared && target.Corners.Count == 0 && (target.Lap is null || target.Lap.Time == _now.Lap!.Time)) _now = _now with { IsWet = of.IsWet };
        else _now = new TargetView(info.PlayerCar.Name, SessionNotes.TrackName(info.Track), target.Lap, of.IsWet, target.Lap is { } lap ? Rows(race, lap) : [], target.Worst);
    }

    private static TargetRow[] Rows(RaceState race, TargetLap lap)
    {
        // Metres before the braking where a corner begins, as in the comparison.
        const float before = 15;
        var brakings = TargetBraking.In(lap);
        if (race.Target.Corners.Count > 0) return [.. race.Target.Corners.Select(corner => new TargetRow(NameOf(race, corner.Corner.Apex, lap), corner.From, corner.Until, In(corner.From, corner.Until), corner))];
        return [.. brakings.Select((braking, i) => new TargetRow(NameOf(race, braking.Slowest, lap), Begins(braking), Begins(brakings[(i + 1) % brakings.Length]), braking, null))];

        float Begins(TargetBraking braking) => braking.From - (before / lap.Length) is var place && place < 0 ? place + 1 : place;

        TargetBraking? In(float from, float until)
        {
            foreach (var braking in brakings)
                if (TrackCorners.Ahead(from, braking.From) < TrackCorners.Ahead(from, until)) return braking;
            return null;
        }
    }

    private static string NameOf(RaceState race, float place, TargetLap lap) =>
        SessionNumbers.WordsFor(race.Track.PlaceAt(place)) is { Length: > 0 } words ? char.ToUpperInvariant(words[0]) + words[1..] : $"At {MathF.Round(place * lap.Length / 10) * 10:F0} m";
}
