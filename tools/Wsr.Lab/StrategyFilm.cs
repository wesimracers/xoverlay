using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// A race that can be played again and again with another car in the place of the player: an invented one, or an old recording, where the
/// fuel of that car is made up from the stops it really made.
/// </summary>
internal sealed class StrategyFilm
{
    private const double Step = 0.5, SecondsToFill = 40;

    private readonly List<(Frame Facts, CarSample[] Cars, RaceInfo Info)> _frames = [];
    private readonly bool _obeys;
    private readonly DemoScript? _script;
    /// <summary>Of the recorded cars: litres that go into a tank, litres that the rules allow in it, and litres per lap.</summary>
    private float _whole = 100, _tank = 100, _use = 3;

    /// <summary>What was learned in the races before, in memory.</summary>
    public IKnowledge Knowledge { get; } = new Notes();
    public int Player { get; private set; } = -1;
    public int CarCount { get; private set; }
    public double RaceSeconds { get; private set; }

    private sealed class Notes : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _pages = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _pages.GetValueOrDefault(key) as T;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _pages[key] = document;
    }

    private StrategyFilm(DemoScript? script, bool obeys)
    {
        _obeys = obeys;
        if (script is null) return;
        // As in the real games: everybody starts with a full tank. In iRacing four tyres take 20 s, and the crew needs a moment to begin and to end.
        script = script with { FuelSpread = 0 };
        if (script.Sim == Sim.IRacing) script = script with { TyreSeconds = 20, SeriesTag = script.TyresBesideFuel ? "IMSA" : "", Plants = [.. script.Plants, new Plant(PlantKind.LateLaunch, 0, float.MaxValue, Strength: 1.3f)] };
        _script = script;
        (Player, RaceSeconds, CarCount) = (script.Player, script.RaceSeconds, script.Field.Sum(group => group.Cars));
    }

    /// <param name="name">An invented race, or an old recording with its next parts behind a +.</param>
    public static StrategyFilm Of(string name, bool obeys)
    {
        DemoScript? script = name switch
        {
            "dry" => DemoScript.Dry,
            "two" => DemoScript.Dry with { RaceSeconds = 6000 },
            "together" => DemoScript.Dry with { RaceSeconds = 6000, TyresBesideFuel = true },
            "long" => DemoScript.Dry with { RaceSeconds = 9600 },
            "day" => DemoScript.Dry with { RaceSeconds = 86400 },
            "busy" => DemoScript.Busy,
            "traffic" => DemoScript.Busy with { RaceSeconds = 5400, PassCost = [0.4f, 0.1f, 0.3f, 0, 0.2f] },
            "drying" => DemoScript.Drying,
            "rain" => DemoScript.RainBegins,
            "lmu" => DemoScript.Dry with { Sim = Sim.LeMansUltimate },
            _ => null,
        };
        var film = new StrategyFilm(script, obeys);
        if (script is null) film.Read(name.Split('+'));
        return film;
    }

    /// <summary>An invented race driven before with the same car: then its crew is known, and the pit lane.</summary>
    public void Learn(int me)
    {
        if (_script is null || !_obeys) return;
        var race = new RaceState(Knowledge);
        PlayScript(_script, race, me, static _ => { });
        race.Keep();
    }

    public void Play(RaceState race, int me, Action<Frame> each)
    {
        if (_script is null) PlayFrames(race, me, each);
        else if (PlayScript(_script, race, me, each) is var words && _obeys) Console.WriteLine(words);
    }

    private string PlayScript(DemoScript script, RaceState race, int me, Action<Frame> each)
    {
        var simulator = new RaceSimulator(script with { Player = me });
        var (told, info, end) = (RaceInfo.Empty, RaceInfo.Empty, script.Formation + script.RaceSeconds);
        var (rest, far) = (0f, 0.0);
        simulator.RunUntil(end + 200, Step, new Frame(), frame =>
        {
            if (!ReferenceEquals(told, simulator.Info)) (told, info) = (simulator.Info, WithCrew(simulator.Info, script.TyreSeconds));
            race.Update(frame, info);
            each(frame);
            if (_obeys && race.Strategy.Plan is { } plan && !race.Pits[me].InLane)
            {
                var next = plan.Stops is [var stop, ..] ? stop : new PlannedStop(-1, 0, 0, TyreMark.Unknown);
                simulator.Order(me, next.Lap, next.Fuel, TyreMark.KindOf(next.Tyres));
            }
            if (frame.SessionTime <= end) far = simulator.Distance(me);
            if (!simulator.Finished(me)) rest = simulator.Fuel(me);
        });
        var stops = simulator.PitVisits(me).Select(stop => $"L{stop.Lap} {stop.Fuel:F0} L{(stop.NewTyres ? " and tyres" : "")} {stop.Stood:F0} s");
        return $"car {me} drove {far:F3} laps in the time of the race, stops {string.Join(", ", stops)}, {rest:F1} L left at the flag";
    }

    /// <summary>LMU tells how long its crews take.</summary>
    private static RaceInfo WithCrew(RaceInfo info, float tyres) =>
        info.Sim != Sim.LeMansUltimate ? info : info with { PitTimes = new PitTimes { LitresPerSecond = 2.18f, EnergyPerSecond = 2.18f / info.PlayerCar.TankLitres, FourTyres = tyres, TwoTyres = 4.5f } };

    // ---- recordings ----

    private void Read(string[] files)
    {
        var track = "";
        foreach (var file in files)
            foreach (var (frame, info) in new OldRecording(file).Read())
            {
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key == track) Keep(frame, info);
            }
        var race = _frames.Where(frame => frame.Facts.Phase == SessionPhase.Racing && frame.Info.Session(frame.Facts.SessionIndex)?.Kind == SessionKind.Race).ToList();
        RaceSeconds = race[^1].Facts.SessionTime - race[0].Facts.SessionTime;
        var length = race[0].Facts.TimeRemaining > 0 ? Math.Round(race[0].Facts.TimeRemaining / 60) * 60 : double.NaN;
        _frames.RemoveAll(frame => frame.Facts.SessionId != race[0].Facts.SessionId);
        // The old app did not write down all of this. Half a tank is a common rule: so much is allowed as the player ever had, up to the next tenth.
        // And where several classes race together, tyres are changed beside the fuel.
        if (_frames.Max(frame => frame.Info.PlayerCar.TankLitres) is > 0 and var whole) _whole = whole;
        _tank = _whole * (_frames.Max(frame => float.MaxNumber(0, frame.Facts.Player.FuelFraction)) is > 0 and var most ? MathF.Ceiling((most * 10) - 0.01f) / 10 : 1);
        var tag = race[^1].Info.Drivers.Where(driver => driver is { IsPaceCar: false }).DistinctBy(driver => driver!.ClassId).Count() > 1 ? "IMSA" : "";
        for (var i = 0; i < _frames.Count; i++)
        {
            var (facts, cars, info) = _frames[i];
            var sessions = info.Sessions.Select(session => session with { TimeLimit = length }).ToArray();
            _frames[i] = (facts, cars, info with { Sessions = sessions, PlayerCar = info.PlayerCar with { TankLitres = _tank, WholeTankLitres = _whole }, Rules = info.Rules with { SeriesTag = tag } });
        }
        // Cars of a class use about the same, and each of them has used less than it could have: one of the lowest numbers is nearest to the truth.
        var classId = race[^1].Info.Driver(Player)?.ClassId;
        if (Enumerable.Range(0, CarCount).Where(car => race[^1].Info.Driver(car)?.ClassId == classId).Select(MostUse).Where(use => use > 0).Order().ToArray() is { Length: > 0 } uses) _use = uses[uses.Length / 10];
    }

    private void Keep(Frame frame, RaceInfo info)
    {
        if (Player < 0 && frame.PlayerIndex >= 0) Player = frame.PlayerIndex;
        CarCount = Math.Max(CarCount, frame.CarCount);
        var facts = new Frame();
        Copy(frame, facts);
        var cars = frame.Cars.AsSpan(0, frame.CarCount).ToArray();
        if (_frames.Count > 0) AddSpeeds(cars, _frames[^1].Cars, frame.SessionTime - _frames[^1].Facts.SessionTime, info.Track.LengthMetres);
        _frames.Add((facts, cars, info));
    }

    /// <summary>The recordings do not hold the speed of other cars.</summary>
    private static void AddSpeeds(CarSample[] cars, CarSample[] before, double seconds, float metres)
    {
        if (seconds is not (> 0.2 and < 2)) return;
        for (var car = 0; car < Math.Min(cars.Length, before.Length); car++)
        {
            var way = cars[car].LapFraction - before[car].LapFraction;
            var speed = (way - Math.Floor(way)) * metres / seconds;
            if (cars[car].InWorld && before[car].InWorld) cars[car].Speed = speed < 120 ? (float)speed : float.NaN;
        }
    }

    /// <summary>Everything but the cars.</summary>
    private static void Copy(Frame from, Frame to)
    {
        (to.Sim, to.Known, to.Tick, to.SessionTime, to.Clock, to.SessionId, to.SessionIndex, to.Phase) = (from.Sim, from.Known, from.Tick, from.SessionTime, from.Clock, from.SessionId, from.SessionIndex, from.Phase);
        (to.TimeRemaining, to.LapLimit, to.Flags, to.PlayerIndex, to.CarCount, to.Weather) = (from.TimeRemaining, from.LapLimit, from.Flags, from.PlayerIndex, from.CarCount, from.Weather);
        var (one, two) = (from.Player, to.Player);
        (two.Driving, two.FuelLitres, two.FuelFraction, two.Speed) = (one.Driving, one.FuelLitres, one.FuelFraction, one.Speed);
        (two.InPitStall, two.PitServiceActive, two.PitRequest, two.Incidents) = (one.InPitStall, one.PitServiceActive, one.PitRequest, one.Incidents);
    }

    private void PlayFrames(RaceState race, int me, Action<Frame> each)
    {
        var use = MostUse(me) is > 0 and var most ? Math.Min(most, _use) : _use;
        var (frame, level, last) = (new Frame(), _tank, 0.0);
        foreach (var (facts, cars, info) in _frames)
        {
            frame.Clear();
            Copy(facts, frame);
            cars.CopyTo(frame.Cars, 0);
            frame.PlayerIndex = me;
            if (me != Player)
            {
                if (me < cars.Length) level = Math.Max(0.5f, LevelAfter(facts, cars[me], level, use, ref last));
                frame.Player.Clear();
                (frame.Player.Driving, frame.Player.FuelLitres, frame.Player.FuelFraction) = (true, level, level / _whole);
            }
            race.Update(frame, me == Player ? info : info with { PlayerCar = info.PlayerCar with { Path = info.Driver(me)?.CarPath ?? "" } });
            each(frame);
        }
    }

    private float LevelAfter(Frame facts, in CarSample car, float level, float use, ref double last)
    {
        if (!car.InWorld || facts.Phase < SessionPhase.Racing) return level;
        var driven = car.RaceDistance - last;
        if (driven > 0) last = car.RaceDistance;
        if (driven is > 0 and < 0.5) level -= use * (float)driven;
        return car.Spot == TrackSpot.PitStall ? Math.Min(_tank, level + (_whole * (float)(Step / SecondsToFill))) : level;
    }

    /// <summary>Litres per lap this car can have used at most without ever running dry, as long as it stood in its box. NaN when it has not driven enough to tell.</summary>
    private float MostUse(int car)
    {
        const float everybodyKeeps = 0.7f;
        const int fewest = 5;
        var (least, most, laps) = (0f, _tank, 0.0);
        for (var step = 0; step < 16; step++)
        {
            var use = (least + most) / 2;
            var (level, last, isDry) = (_tank, 0.0, false);
            foreach (var (facts, cars, _) in _frames)
            {
                if (car < cars.Length) level = LevelAfter(facts, cars[car], level, use, ref last);
                isDry |= level < use * everybodyKeeps;
            }
            (least, most, laps) = (isDry ? least : use, isDry ? use : most, last);
        }
        return laps >= fewest ? least : float.NaN;
    }
}
