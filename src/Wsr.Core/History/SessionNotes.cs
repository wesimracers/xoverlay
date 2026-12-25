using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.History;

/// <summary>
/// Follows the running session and notes what only the frames show: at the end of a session the race state still has its
/// laps and stops, but the frame already belongs to the next one. Race thread, no allocation on ordinary frames.
/// </summary>
/// <param name="now">The time of day.</param>
internal sealed class SessionNotes(Func<DateTimeOffset> now)
{
    /// <summary>A car this close when points are given is noted as "was there".</summary>
    private const float Near = 1.5f;
    /// <summary>Seconds in the car that make a session worth keeping.</summary>
    private const double LeastDriven = 60;
    /// <summary>What belongs to a marked moment.</summary>
    public const double MarkSeconds = 30;
    private readonly CarNote[] _cars = new CarNote[Frame.MaxCars];
    private readonly List<(int Car, int Lap)> _near = [];
    private readonly List<MarkedMoment> _marks = [];
    private volatile int _epoch = -1;
    private int _me, _started, _incidents;
    /// <summary>Clock at the start of the session, at the last frame and at the next look; seconds the driver himself was in the car.</summary>
    private double _began, _last, _nextLook, _driven;
    private long _seenEvent;
    private DateTimeOffset _at;
    private SessionEnd _end;
    private (float Low, float High, float Air) _temperature;
    private (byte Low, byte High) _wetness;
    private bool _rain, _kept, _wanted;

    /// <summary>What was last known of an entry. Another one may take its car index when it has left.</summary>
    private struct CarNote
    {
        public long Entry;
        public int Place, ClassPlace, Laps;
        /// <summary>The game's own best: a lap that does not count is not in it.</summary>
        public float BestLap;
    }

    /// <summary>The driver's car, also when the frame belongs to the next session already.</summary>
    public int Me => _me;
    /// <summary>Name of the entry and number of the session in its event.</summary>
    public string Id { get; private set; } = "";
    public int SessionIndex { get; private set; }
    /// <summary>In class, 0 when unknown. See <see cref="LookAtCars"/>.</summary>
    public int ClassPlaceOf(int car) => _cars[car].ClassPlace;
    /// <summary>Worth an entry and its recording: the driver raced or drove at least one lap, marked a moment or asked for the recording.</summary>
    public bool Counts(RaceState race) => race.Epoch == _epoch && (_wanted || _marks.Count > 0 || (_kept && _driven >= LeastDriven && _me >= 0 && (race.Session.IsRace || _cars[_me].Laps > 0)));

    /// <summary>An earlier run of the app has seen the session first, at this time and with this on our clock: its entry is the one for all of it.</summary>
    public void Began(DateTimeOffset at, double clock) => (_at, _began, Id) = (at, clock, NameOf(at));

    private static string NameOf(DateTimeOffset at) => $"{at:yyMMdd-HHmmss}";

    /// <summary>The driver has asked for a recording of this session.</summary>
    public void Want() => _wanted = true;

    /// <summary>The driver has erased the session. If it goes on, notes begin anew with the next frame. Any thread.</summary>
    public void Forget() => _epoch = -1;

    /// <param name="keep">The driver wants the data of his races kept.</param>
    public void Follow(RaceState race, bool keep)
    {
        if (race.Epoch != _epoch) Begin(race);
        _kept |= keep;
        if (race.Session.Settling || race.Info.SessionId != race.Frame.SessionId) return;
        var frame = race.Frame;
        if (race.Me >= 0) _me = race.Me;
        if (frame.Player.Driving) _driven += Math.Clamp(race.Now - _last, 0, 1);
        _last = race.Now;
        if (frame.SessionIndex >= 0) SessionIndex = frame.SessionIndex;
        if (frame.Player.Incidents >= 0) _incidents = frame.Player.Incidents;
        while (race.Events.TryNext(ref _seenEvent, out var happened))
            if (happened.Kind == RaceEventKind.IncidentPoints && _me >= 0) NoteWhoWasNear(race, happened.Other);
        if (race.Now < _nextLook) return;
        _nextLook = race.Now + 1;
        LookAtCars(race);
        LookAtWeather(race);
        if (_me < 0) return;
        // Without a qualifying result only the first seconds show the grid.
        if (_started == 0 && race.Session is { IsRace: true, Racing: true }) _started = race.Info.QualifyingClassPosition.GetValueOrDefault(_me, race.Session is { SawStart: true, TimeGone: < 5 } ? _cars[_me].ClassPlace : 0);
        // Who has lost the connection is out for the game until he comes back.
        _end = frame.Cars[_me].Outcome switch { CarOutcome.Finished => SessionEnd.Finished, CarOutcome.Retired => SessionEnd.Retired, CarOutcome.Disqualified => SessionEnd.Disqualified, CarOutcome.Running => SessionEnd.Left, _ => _end };
    }

    private void Begin(RaceState race)
    {
        (_epoch, _me, _started, _incidents, SessionIndex, _end) = (race.Epoch, -1, 0, -1, -1, SessionEnd.Left);
        (_began, _last, _nextLook, _driven) = (race.Now, race.Now, 0, 0);
        // An entry is named after its second: a session that begins in the same one as the last would take its place.
        var here = now();
        _at = (here - _at).Duration() < TimeSpan.FromSeconds(1) ? _at.AddSeconds(1) : here;
        _rain = _kept = _wanted = false;
        Id = NameOf(_at);
        _temperature = (float.NaN, float.NaN, float.NaN);
        _wetness = default;
        _seenEvent = race.Events.LastNumber;
        _near.Clear();
        _marks.Clear();
        Array.Clear(_cars);
    }

    /// <summary>
    /// LMU and rFactor 2 place only those who are there: when somebody goes, everybody behind him moves up. After the flag that is
    /// no better place, so whoever went home with his result still counts. Who left without one has no place any more, except the driver.
    /// </summary>
    private void LookAtCars(RaceState race)
    {
        var frame = race.Frame;
        Span<int> home = stackalloc int[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < frame.CarCount; car++)
            if (frame.Cars[car].Position == 0 && _cars[car].Place > 0 && race.Laps[car].Finished) home[count++] = car;
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref readonly var sample = ref frame.Cars[car];
            ref var note = ref _cars[car];
            if (race.Info.Driver(car) is { } driver && driver.EntryId != note.Entry) note = new CarNote { Entry = driver.EntryId };
            var (ahead, inClass) = (0, 0);
            foreach (var other in home[..count])
            {
                if (!IsAhead(race, other, car)) continue;
                ahead++;
                if (race.SameClass(other, car)) inClass++;
            }
            if (sample.Position > 0) note.Place = sample.Position + ahead;
            if (sample.ClassPosition > 0) note.ClassPlace = sample.ClassPosition + inClass;
            if (sample.Position == 0 && car != _me && !race.Laps[car].Finished) (note.Place, note.ClassPlace) = (0, 0);
            if (sample.LapsCompleted > note.Laps) note.Laps = sample.LapsCompleted;
            if (sample.BestLap > 0) note.BestLap = sample.BestLap;
        }
    }

    /// <summary>One who is home against anybody else: more laps, or as many and earlier at the line.</summary>
    private static bool IsAhead(RaceState race, int home, int car)
    {
        if (race.Laps[home].All is not [.., var his]) return false;
        if (race.Laps[car] is { Finished: true, All: [.., var last] }) return his.Number > last.Number || (his.Number == last.Number && his.EndedAt < last.EndedAt);
        return !(race.Frame.Cars[car].RaceDistance >= his.Number);
    }

    private void LookAtWeather(RaceState race)
    {
        var weather = race.Frame.Weather;
        // Compared so that a first known value replaces "unknown".
        if (!(weather.TrackTemp >= _temperature.Low)) _temperature.Low = weather.TrackTemp;
        if (!(weather.TrackTemp <= _temperature.High)) _temperature.High = weather.TrackTemp;
        if (!float.IsNaN(weather.AirTemp)) _temperature.Air = weather.AirTemp;
        if (weather.Wetness > 0) _wetness = (_wetness.Low == 0 ? weather.Wetness : Math.Min(_wetness.Low, weather.Wetness), Math.Max(_wetness.High, weather.Wetness));
        _rain |= race.Weather.Raining;
    }

    /// <param name="other">The car that the game names, or -1.</param>
    private void NoteWhoWasNear(RaceState race, int other)
    {
        if (other >= 0) Add(other);
        if (race.Relative.Ahead is [var ahead, ..] && MathF.Abs(ahead.Interval) < Near) Add(ahead.Car);
        if (race.Relative.Behind is [var behind, ..] && MathF.Abs(behind.Interval) < Near) Add(behind.Car);

        void Add(int car)
        {
            var note = (car, race.Frame.Cars[_me].Lap);
            if (!_near.Contains(note)) _near.Add(note);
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
        _marks.Add(new MarkedMoment(race.Frame.SessionTime, mine.Lap, race.Track.PlaceAt(mine.LapFraction), before, clip));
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
            End = _me >= 0 && race.Laps[_me].Finished && _end != SessionEnd.Disqualified ? SessionEnd.Finished : _end, ClassPlace = me.ClassPlace, Place = me.Place, StartedFrom = _started, CarsInClass = info.Drivers.Count(driver => driver is { IsPaceCar: false, IsSpectator: false } && driver.ClassId == mine?.ClassId),
            Laps = me.Laps, BestLap = me.BestLap > 0 ? me.BestLap : _me < 0 ? float.NaN : race.Laps[_me].Best, Stops = _me < 0 ? -1 : race.Pits[_me].Count, Incidents = _incidents,
            AirTemp = _temperature.Air, CoolestTrack = _temperature.Low, HottestTrack = _temperature.High, Driest = _wetness.Low, Wettest = _wetness.High, Rain = _rain,
            Marks = [.. _marks], People = People(race),
        };
    }

    /// <summary>In a race everybody who drove since the green flag, elsewhere those who are there at the end. Who was near when points were given stands first, then the own class.</summary>
    private List<Person> People(RaceState race)
    {
        var all = Drove(race) is { Count: > 0 } drove ? drove : Present(race.Info);
        var own = race.Info.Driver(_me)?.ClassName;
        return
        [
            .. all.Where(entrant => entrant.Car != _me)
                .Select(entrant => new Person(entrant.DriverId, entrant.Name, entrant.TeamName, entrant.CarNumber, entrant.ClassName, PlaceOf(entrant), [.. _near.Where(near => near.Car == entrant.Car).Select(near => near.Lap)]))
                .OrderByDescending(person => person.NearAt.Count).ThenByDescending(person => person.Class == own).ThenBy(person => person.Class, StringComparer.Ordinal).ThenBy(person => person.Place == 0).ThenBy(person => person.Place),
        ];

        // Whoever has left and lost his car index to somebody else must not get the place of that one.
        int PlaceOf(Entrant entrant) => race.Info.Driver(entrant.Car)?.CarNumber == entrant.CarNumber ? _cars[entrant.Car].ClassPlace : 0;
    }

    /// <summary>Everybody since the green flag of this race. Before it falls the race state still tells who drove in the race before.</summary>
    private static IReadOnlyList<Entrant> Drove(RaceState race) => race.Session.IsRace && !double.IsNaN(race.Session.GreenAt) ? race.Entrants.All : [];

    private static IReadOnlyList<Entrant> Present(RaceInfo info) =>
        [.. info.Drivers.OfType<DriverEntry>().Where(driver => !driver.IsPaceCar && !driver.IsSpectator).Select(driver => new Entrant(driver.DriverId, driver.Name, driver.TeamName, driver.CarNumber, driver.ClassName, driver.CarIndex))];

    /// <summary>Who is there now, or was a moment ago.</summary>
    public static IEnumerable<Entrant> Here(RaceState race, RaceInfo info) => Present(info).Concat(Drove(race)).DistinctBy(entrant => (entrant.DriverId, entrant.Car, entrant.Name));

    public static string TrackName(TrackInfo track) =>
        track.Layout.Length == 0 || track.Name.Contains(track.Layout, StringComparison.OrdinalIgnoreCase) ? track.Name : $"{track.Name} {track.Layout}";
}
