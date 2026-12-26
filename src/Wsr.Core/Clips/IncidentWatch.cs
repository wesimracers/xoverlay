using Wsr.Core.Race;

namespace Wsr.Core.Clips;

/// <summary>Saves a clip after an incident of the driver in a race: some seconds later, because what came of it belongs to the film. Several in a row make one film. On the race thread.</summary>
/// <param name="isOn">He wants that.</param>
public sealed class IncidentWatch(Func<bool> isOn, Action save)
{
    /// <summary>Seconds. The shortest film has fifteen, and the first contact of a pile-up must still be in it.</summary>
    private const double After = 7, Longest = 11;
    private int _epoch = -1;
    private long _lastEvent;
    private double _began = double.NaN, _due;

    public void Follow(RaceState race)
    {
        // After a restart of the app the race is known again with all that has happened: nothing of it happens now.
        if (race.Epoch != _epoch || !race.Session.IsRace || !isOn())
        {
            (_epoch, _lastEvent, _began) = (race.Epoch, race.Events.LastNumber, double.NaN);
            return;
        }
        while (race.Events.TryNext(ref _lastEvent, out var happened))
        {
            if (happened.Kind != RaceEventKind.IncidentPoints || (happened.Car >= 0 && happened.Car != race.Me)) continue;
            if (double.IsNaN(_began)) _began = race.Now;
            _due = Math.Min(race.Now + After, _began + Longest);
        }
        if (double.IsNaN(_began) || race.Now < _due) return;
        _began = double.NaN;
        save();
    }
}
