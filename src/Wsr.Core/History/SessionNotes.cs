using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;

namespace Wsr.Core.History;

/// <summary>
/// Follows the running session and notes what only the frames show: at the end of a session the race state still has its
/// laps and stops, but the frame already belongs to the next one. Race thread, no allocation on ordinary frames.
/// </summary>
internal sealed class SessionNotes
{
    /// <summary>A car this close when points are given is noted as "was there".</summary>
    private const float Near = 1.5f;
    private const double MarkSeconds = 30;
    private readonly CarNote[] _cars = new CarNote[Frame.MaxCars];
    private readonly List<(int Car, int Lap)> _near = [];
    private readonly List<MarkedMoment> _marks = [];
    private int _epoch = -1, _me, _started, _incidents;
    private double _began, _last, _nextLook;
    private long _seenEvent;
    private DateTimeOffset _at;
    private SessionEnd _end;
    private (float Low, float High, float Air) _temperature;
    private (byte Low, byte High) _wetness;
    private bool _rain;

    /// <summary>What was last known of a car.</summary>
    private struct CarNote
    {
        public int Place, ClassPlace, Laps;
        public float Best;
    }

    /// <summary>Seconds the driver himself was in the car.</summary>
    public double Driven { get; private set; }
    /// <summary>The driver's car, also when the frame belongs to the next session already.</summary>
    public int Me => _me;
    /// <summary>Name of the entry and number of the session in its event.</summary>
    public string Id { get; private set; } = "";
    public int SessionIndex { get; private set; }
    /// <summary>Worth an entry: the driver raced, drove at least one lap or marked a moment.</summary>
    public bool Counts(RaceState race) => _me >= 0 && (_marks.Count > 0 || (Driven >= Recorder.LeastDriven && (race.Session.IsRace || _cars[_me].Laps > 0)));

    public void Follow(RaceState race)
    {
        if (race.Epoch != _epoch) Begin(race);
        if (race.Session.Settling || race.Info.SessionId != race.Frame.SessionId) return;
        var frame = race.Frame;
        if (race.Me >= 0) _me = race.Me;
        if (frame.Player.Driving) Driven += Math.Clamp(race.Now - _last, 0, 1);
        _last = race.Now;
        SessionIndex = frame.SessionIndex;
        if (frame.Player.Incidents >= 0) _incidents = frame.Player.Incidents;
        while (race.Events.TryNext(ref _seenEvent, out var happened))
            if (happened.Kind == RaceEventKind.IncidentPoints) NoteWhoWasNear(race);
        if (race.Now < _nextLook) return;
        _nextLook = race.Now + 1;
        LookAtCars(frame);
        LookAtWeather(frame.Weather);
        if (_me < 0) return;
        if (_started == 0 && race.Session.IsRace && race.Session.Racing) _started = race.Info.QualifyingClassPosition.GetValueOrDefault(_me, _cars[_me].ClassPlace);
        _end = frame.Cars[_me].Outcome switch { CarOutcome.Finished => SessionEnd.Finished, CarOutcome.Retired => SessionEnd.Retired, CarOutcome.Disqualified => SessionEnd.Disqualified, _ => _end };
    }

    private void Begin(RaceState race)
    {
        (_epoch, _me, _started, _incidents, SessionIndex, _end, _rain) = (race.Epoch, -1, 0, -1, -1, SessionEnd.Left, false);
        (_began, _last, _nextLook, _at, Driven) = (race.Now, race.Now, 0, DateTimeOffset.Now, 0);
        Id = $"{_at:yyMMdd-HHmmss}";
        _temperature = (float.NaN, float.NaN, float.NaN);
        _wetness = default;
        _seenEvent = race.Events.LastNumber;
        _near.Clear();
        _marks.Clear();
        Array.Fill(_cars, new CarNote { Best = float.NaN });
    }

    private void LookAtCars(Frame frame)
    {
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref readonly var sample = ref frame.Cars[car];
            ref var note = ref _cars[car];
            if (sample.Position > 0) note.Place = sample.Position;
            if (sample.ClassPosition > 0) note.ClassPlace = sample.ClassPosition;
            if (sample.LapsCompleted > note.Laps) note.Laps = sample.LapsCompleted;
            if (sample.BestLap > 0) note.Best = sample.BestLap;
        }
    }

    private void LookAtWeather(in WeatherSample weather)
    {
        // Compared so that a first known value replaces "unknown".
        if (!(weather.TrackTemp >= _temperature.Low)) _temperature.Low = weather.TrackTemp;
        if (!(weather.TrackTemp <= _temperature.High)) _temperature.High = weather.TrackTemp;
        if (!float.IsNaN(weather.AirTemp)) _temperature.Air = weather.AirTemp;
        if (weather.Wetness > 0) _wetness = (_wetness.Low == 0 ? weather.Wetness : Math.Min(_wetness.Low, weather.Wetness), Math.Max(_wetness.High, weather.Wetness));
        _rain |= weather.Rain > 0.01f;
    }

    private void NoteWhoWasNear(RaceState race)
    {
        if (_me < 0) return;
        var lap = race.Frame.Cars[_me].Lap;
        foreach (var rows in (ReadOnlySpan<int>)[1, -1])
        {
            var side = rows > 0 ? race.Relative.Ahead : race.Relative.Behind;
            if (side.Length > 0 && MathF.Abs(side[0].Interval) < Near && !_near.Contains((side[0].Car, lap))) _near.Add((side[0].Car, lap));
        }
    }

    /// <summary>Notes a moment that the driver marked.</summary>
    public void Mark(RaceState race, string clip)
    {
        if (_me < 0) return;
        ref readonly var mine = ref race.Frame.Cars[_me];
        var before = new List<string>();
        var number = 0L;
        while (race.Events.TryNext(ref number, out var happened))
            if (happened.Clock > race.Now - MarkSeconds && (happened.Car == _me || happened.Car < 0) && happened.Kind is not (RaceEventKind.DriverMark or RaceEventKind.LapAnalysed)) before.Add(happened.Kind.ToString());
        _marks.Add(new MarkedMoment(race.Frame.SessionTime, mine.Lap, mine.LapFraction, race.Track.CornerAt(mine.LapFraction)?.Number ?? 0, before, clip));
    }

    /// <summary>The entry for the list. Call it while the race state still belongs to this session.</summary>
    public SessionRecord Record(RaceState race)
    {
        var info = race.Info;
        var mine = info.Driver(_me);
        var me = _me >= 0 ? _cars[_me] : default;
        return new SessionRecord
        {
            Id = Id, At = _at, Minutes = (float)((_last - _began) / 60), Sim = info.Sim, EventKey = info.EventKey, SessionIndex = SessionIndex, Kind = race.Session.Kind,
            Track = TrackName(info.Track), TrackKey = info.Track.Key,
            Car = info.PlayerCar.Name.Length > 0 ? info.PlayerCar.Name : mine?.CarName ?? "", CarPath = info.PlayerCar.Path, Class = mine?.ClassName ?? "",
            End = _end == SessionEnd.Left && _me >= 0 && race.Laps[_me].Finished ? SessionEnd.Finished : _end, ClassPlace = me.ClassPlace, Place = me.Place, StartedFrom = _started, CarsInClass = info.Drivers.Count(driver => driver is { IsPaceCar: false, IsSpectator: false } && driver.ClassId == mine?.ClassId),
            Laps = me.Laps, BestLap = _me < 0 ? float.NaN : float.IsNaN(race.Laps[_me].Best) ? me.Best : race.Laps[_me].Best, Stops = _me < 0 ? 0 : CountStops(race.Pits[_me].Stops), Incidents = _incidents,
            AirTemp = _temperature.Air, CoolestTrack = _temperature.Low, HottestTrack = _temperature.High, Driest = _wetness.Low, Wettest = _wetness.High, Rain = _rain,
            Marks = [.. _marks], People = People(race),
        };
    }

    private static int CountStops(ReadOnlySpan<PitStop> stops)
    {
        var count = 0;
        foreach (var stop in stops)
            if (!stop.DriveThrough) count++;
        return count;
    }

    /// <summary>In a race everybody who drove since the green flag, elsewhere those who are there at the end. Who was near when points were given stands first, then the own class.</summary>
    private List<Person> People(RaceState race)
    {
        var all = race.Session.IsRace && !double.IsNaN(race.Session.GreenAt) && race.Entrants.All.Count > 0 ? race.Entrants.All : Present(race.Info);
        var own = race.Info.Driver(_me)?.ClassName;
        return
        [
            .. all.Where(entrant => entrant.Car != _me)
                .Select(entrant => new Person(entrant.DriverId, entrant.Name, entrant.TeamName, entrant.CarNumber, entrant.ClassName, _cars[entrant.Car].ClassPlace, [.. _near.Where(near => near.Car == entrant.Car).Select(near => near.Lap)]))
                .OrderByDescending(person => person.NearAt.Count).ThenByDescending(person => person.Class == own).ThenBy(person => person.Class, StringComparer.Ordinal).ThenBy(person => person.Place == 0).ThenBy(person => person.Place),
        ];
    }

    public static IReadOnlyList<Entrant> Present(RaceInfo info) =>
        [.. info.Drivers.OfType<DriverEntry>().Where(driver => !driver.IsPaceCar && !driver.IsSpectator).Select(driver => new Entrant(driver.DriverId, driver.Name, driver.TeamName, driver.CarNumber, driver.ClassName, driver.CarIndex))];

    public static string TrackName(TrackInfo track) =>
        track.Layout.Length == 0 || track.Name.Contains(track.Layout, StringComparison.OrdinalIgnoreCase) ? track.Name : $"{track.Name} {track.Layout}";
}
