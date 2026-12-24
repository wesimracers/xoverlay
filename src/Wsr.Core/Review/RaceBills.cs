using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Review;

/// <summary>The bills of the running race: against the first three of the class and the three before and behind the driver.</summary>
public static class RaceBills
{
    private const int First = 3, Around = 3;

    /// <summary>
    /// Copies what is needed, on the race thread. What comes back makes the bills on any other: the winner first, or the second
    /// when the driver has won, then the others by place.
    /// </summary>
    /// <param name="placeOf">Class place of a car as the game says it, 0 when it does not.</param>
    public static Func<IReadOnlyList<RaceBill>> Of(RaceState race, int me, Func<int, int> placeOf)
    {
        if (race.Info.Driver(me) is not { } driver) return static () => [];
        var cars = race.Info.Drivers.OfType<DriverEntry>().Where(other => other.ClassId == driver.ClassId && !other.IsPaceCar && race.Laps[other.CarIndex].All.Length > 0)
            .Select(other => (other.CarNumber, Car: other.CarIndex, Place: placeOf(other.CarIndex), Last: race.Laps[other.CarIndex].All[^1]))
            .OrderBy(other => other.Place == 0).ThenBy(other => other.Place).ThenByDescending(other => other.Last.Number).ThenBy(other => other.Last.EndedAt).ToList();
        var mine = cars.FindIndex(other => other.Car == me);
        if (mine < 0) return static () => [];
        var (my, green, road) = (BillCar.Of(race, me), race.Session.GreenAt, RoadBesideTheLane(race, driver.ClassId));
        var others = cars.Where((other, i) => other.Car != me && (i < First || Math.Abs(i - mine) <= Around)).Select(other =>
        {
            var sections = LostBySection(race.Curves.CellTimes(me), race.Curves.CellTimes(other.Car));
            return (other.CarNumber, other.Place, Car: BillCar.Of(race, other.Car), Sections: sections, Places: PlacesIn(race.Track, sections));
        }).ToList();
        return () => [.. others.Select(other => RaceBill.Between(my, other.Car, green, road) is { } bill ? bill with { Number = other.CarNumber, Place = other.Place, Sections = other.Sections, Places = other.Places } : null).OfType<RaceBill>()];
    }

    /// <summary>
    /// Seconds per lap by twentieths of the lap, from the last laps of both. Like <see cref="DrivingAnalysis.LossBySection"/>, but
    /// for a car that may not be the driver's any more: the last look comes when the frame belongs to the next session already.
    /// </summary>
    private static float[] LostBySection(ReadOnlySpan<float> mine, ReadOnlySpan<float> theirs)
    {
        if (mine.IsEmpty || theirs.IsEmpty) return [];
        var lost = new float[20];
        for (var cell = 0; cell < mine.Length; cell++) lost[cell * lost.Length / mine.Length] += mine[cell] - theirs[cell];
        return lost;
    }

    /// <summary>Its share of a normal lap in time, 0 when the lane or the pace is not known.</summary>
    public static float RoadBesideTheLane(RaceState race, int classId)
    {
        var (from, until) = (race.Track.PitEntry, race.Track.PitExit);
        var cells = race.Curves.ClassCellTimes(classId);
        if (cells.Length == 0 || float.IsNaN(from) || float.IsNaN(until)) return 0;
        var (beside, lap) = (0f, 0f);
        for (var i = 0; i < cells.Length; i++)
        {
            var at = (i + 0.5f) / cells.Length;
            lap += cells[i];
            if (from < until ? at >= from && at < until : at >= from || at < until) beside += cells[i];
        }
        return beside / lap;
    }

    /// <summary>
    /// Where the loss sits, when it sits somewhere: at most two corners with their straights that together hold 40% of it, each
    /// at least twice as much as its share of the lap. Without corners the twentieths of the lap stand for themselves.
    /// </summary>
    internal static IReadOnlyList<Place> PlacesIn(TrackModel track, IReadOnlyList<float> sections)
    {
        const float much = 0.4f, dense = 2, least = 0.1f;
        var corners = new Dictionary<int, (float Lost, int Sections, float Worst, float At)>();
        var all = 0f;
        for (var i = 0; i < sections.Count; i++)
        {
            var (at, lost) = ((i + 0.5f) / sections.Count, float.MaxNumber(0, sections[i]));
            var corner = track.CornerBefore(at)?.Number ?? -1 - i;
            var known = corners.GetValueOrDefault(corner);
            corners[corner] = (known.Lost + lost, known.Sections + 1, Math.Max(known.Worst, lost), lost > known.Worst ? at : known.At);
            all += lost;
        }
        if (all < least) return [];
        var places = corners.Values.Where(corner => corner.Lost / all >= dense * corner.Sections / sections.Count).OrderByDescending(corner => corner.Lost).Take(2).ToList();
        return places.Sum(corner => corner.Lost) < much * all ? [] : [.. places.Select(corner => track.PlaceAt(corner.At))];
    }
}
