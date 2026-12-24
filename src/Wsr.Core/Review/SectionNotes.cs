using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Review;

/// <summary>
/// Where on the lap the driver loses time to each car of his class. The learned laps of a car are its last three only, so they are
/// compared every few minutes of a race and the mean of it all is what counts. On the race thread.
/// </summary>
public sealed class SectionNotes
{
    private const int Sections = 20, FewestLaps = 4;
    /// <summary>Seconds. By then most cars have three new laps.</summary>
    private const double Every = 240;
    private readonly Dictionary<int, (float[] Lost, int Looks)> _cars = [];
    private double _next;
    private int _epoch = -1;

    public void Follow(RaceState race)
    {
        if (race.Epoch != _epoch)
        {
            _cars.Clear();
            (_epoch, _next) = (race.Epoch, 0);
        }
        if (race.Now < _next || race.Me < 0 || !race.Session.Racing || race.Session.Neutralised || race.Laps[race.Me].All.Length < FewestLaps || race.Info.Driver(race.Me) is not { } driver) return;
        _next = race.Now + Every;
        foreach (var other in race.Info.Drivers)
        {
            if (other is null || other.ClassId != driver.ClassId || other.CarIndex == race.Me || Between(race, race.Me, other.CarIndex) is not { Length: > 0 } lost) continue;
            var known = _cars.GetValueOrDefault(other.CarIndex, ([], 0));
            for (var i = 0; i < known.Lost.Length; i++) lost[i] += known.Lost[i];
            _cars[other.CarIndex] = (lost, known.Looks + 1);
        }
    }

    /// <summary>Seconds per lap by twentieths of the lap, positive = lost to the other car. Empty when nobody knows.</summary>
    public float[] Against(int car) => _cars.TryGetValue(car, out var known) ? [.. known.Lost.Select(lost => lost / known.Looks)] : [];

    /// <summary>
    /// The same from the last laps of both only. Like <see cref="DrivingAnalysis.LossBySection"/>, but for a car that may not be the
    /// driver's any more: the last look at a race comes when the frame belongs to the next session already.
    /// </summary>
    internal static float[] Between(RaceState race, int me, int other)
    {
        var mine = race.Curves.CellTimes(me);
        var theirs = race.Curves.CellTimes(other);
        if (mine.IsEmpty || theirs.IsEmpty) return [];
        var lost = new float[Sections];
        for (var cell = 0; cell < mine.Length; cell++) lost[cell * Sections / mine.Length] += mine[cell] - theirs[cell];
        return lost;
    }
}
