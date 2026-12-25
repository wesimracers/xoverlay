using Wsr.Core.History;

namespace Wsr.Core.Race;

/// <summary>A piece of road that belongs to one corner, as the page lists it.</summary>
/// <param name="Words">For the middle of a sentence: "turn 5", "Eau Rouge", "left-hander at 1420 m", or "at 1420 m" where nobody knows the corners yet.</param>
/// <param name="Own">The name that the driver has given it, exactly as he has written it. Empty when he has given none.</param>
/// <param name="From">Lap fractions, from just before the braking to just before the next one. It may go over the line.</param>
/// <param name="Target">How the target slows down there, null when it only lifts.</param>
/// <param name="Compared">Null = the driver has too few clean passes.</param>
public sealed record TargetRow(string Words, string Own, float From, float Until, TargetBraking? Target, TargetCorner? Compared)
{
    /// <summary>The same as a title.</summary>
    public string Name => char.ToUpperInvariant(Words[0]) + Words[1..];

    /// <summary>Its slowest point, as a lap fraction.</summary>
    public float At => Compared?.Corner.Apex ?? Target?.Slowest ?? From;
}

/// <summary>What the page shows of the target lap. Complete, and never changed: made on the race thread and read by the window.</summary>
/// <param name="Car">Empty before the driver sat in one.</param>
/// <param name="Lap">What the rows speak of. Null = nothing to drive against.</param>
/// <param name="IsWet">A lap in the dry says nothing now.</param>
/// <param name="Rows">In driving order.</param>
public sealed record TargetView(string Car, string Track, TargetLap? Lap, bool IsWet, IReadOnlyList<TargetRow> Rows, IReadOnlyList<TargetCorner> Worst)
{
    public static readonly TargetView Empty = new("", "", null, false, [], []);

    /// <summary>The corners are known from his own laps: before that nothing can get a name.</summary>
    public bool HasCorners { get; init; }

    /// <summary>He has driven enough for a comparison.</summary>
    public bool IsCompared => Rows is [{ Compared: not null }, ..];
}

/// <summary>Keeps the view up to date, on the race thread after every frame. It costs some comparisons; only a new lap, another target or another car makes a new view.</summary>
/// <param name="onRaceThread">Runs something there soon.</param>
public sealed class TargetWatch(Action<Action<RaceState>>? onRaceThread = null)
{
    private volatile TargetView _now = TargetView.Empty;
    private (string Car, string Track, bool IsWet) _of;
    private TargetLap? _lap;
    private IReadOnlyList<TargetCorner>? _corners;
    private IReadOnlyList<Corner>? _bends;

    public TargetView Now => _now;

    /// <summary>The driver gives a corner of the page a name of his own, empty = none. Any thread. The view with it follows a moment later.</summary>
    public void Call(TargetRow row, string name)
    {
        var track = _now.Track;
        onRaceThread?.Invoke(race =>
        {
            // He may sit on another track by now.
            if (SessionNotes.TrackName(race.Info.Track) != track) return;
            race.Track.Call(row.At, name);
            Follow(race);
        });
    }

    /// <summary>What was kept has been erased: nothing is called by his names any more.</summary>
    public void Forget() => onRaceThread?.Invoke(race =>
    {
        race.Track.Rename();
        Follow(race);
    });

    public void Follow(RaceState race)
    {
        var (info, target) = (race.Info, race.Target);
        if (race.Me < 0 || info.PlayerCar.Path.Length == 0 || info.Track.Key.Length == 0) return;
        var of = (info.PlayerCar.Path, info.Track.Key, race.Track.IsWet);
        if (of == _of && ReferenceEquals(target.Lap, _lap) && ReferenceEquals(target.Corners, _corners) && ReferenceEquals(race.Track.Corners, _bends)) return;
        var isSamePlace = (_of.Car, _of.Track) == (of.Path, of.Key);
        (_of, _lap, _corners, _bends) = (of, target.Lap, target.Corners, race.Track.Corners);
        // A new session of the evening, or rain, begins without a comparison. The one from before is still worth a look.
        if (isSamePlace && _now.IsCompared && target.Corners.Count == 0 && (target.Lap is null || target.Lap.Time == _now.Lap!.Time)) _now = _now with { IsWet = of.IsWet, Rows = Renamed(race, _now), HasCorners = race.Track.Corners.Count > 0 };
        else _now = new TargetView(info.PlayerCar.Name, SessionNotes.TrackName(info.Track), target.Lap, of.IsWet, target.Lap is { } lap ? Rows(race, lap) : [], target.Worst) { HasCorners = race.Track.Corners.Count > 0 };
    }

    private static TargetRow[] Rows(RaceState race, TargetLap lap)
    {
        // Metres before the braking where a corner begins, as in the comparison.
        const float before = 15;
        var brakings = TargetBraking.In(lap);
        if (race.Target.Corners.Count > 0) return [.. race.Target.Corners.Select(corner => Row(corner.Corner.Apex, corner.From, corner.Until, In(corner.From, corner.Until), corner))];
        return [.. brakings.Select((braking, i) => Row(braking.Slowest, Begins(braking), Begins(brakings[(i + 1) % brakings.Length]), braking, null))];

        TargetRow Row(float place, float from, float until, TargetBraking? target, TargetCorner? compared)
        {
            var (words, own) = NameOf(race, place, lap);
            return new TargetRow(words, own, from, until, target, compared);
        }

        float Begins(TargetBraking braking) => braking.From - (before / lap.Length) is var place && place < 0 ? place + 1 : place;

        TargetBraking? In(float from, float until)
        {
            foreach (var braking in brakings)
                if (TrackCorners.Ahead(from, braking.From) < TrackCorners.Ahead(from, until)) return braking;
            return null;
        }
    }

    /// <summary>The rows of a comparison that is over, with the names of today. The same ones when none is another.</summary>
    private static IReadOnlyList<TargetRow> Renamed(RaceState race, TargetView view)
    {
        if (race.Track.Corners.Count == 0 || view.Rows.All(row => NameOf(race, row.At, view.Lap!) == (row.Words, row.Own))) return view.Rows;
        return [.. view.Rows.Select(row => NameOf(race, row.At, view.Lap!) is var name ? row with { Words = name.Words, Own = name.Own } : row)];
    }

    /// <summary>Metres alone say little to a driver. Which way it goes is certain, and he sees it before him.</summary>
    private static (string Words, string Own) NameOf(RaceState race, float place, TargetLap lap)
    {
        var (metres, side) = ($"at {MathF.Round(place * lap.Length / 10) * 10:F0} m", race.Track.CornerAt(place)?.Left switch { true => "left-hander ", false => "right-hander ", _ => "" });
        return (SessionNumbers.WordsFor(race.Track.PlaceAt(place)) ?? side + metres, race.Track.CornerBefore(place)?.Own ?? "");
    }
}
