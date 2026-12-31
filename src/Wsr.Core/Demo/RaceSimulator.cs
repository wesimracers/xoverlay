using Wsr.Core.Model;

namespace Wsr.Core.Demo;

/// <summary>
/// Plays an invented race and writes it as frames, exactly as a game reader would. Used for tests with known answers,
/// for the previews in the settings, and to try the app without a game. The same script always gives the same race.
/// Lap and pace of every car are known, so a test can compare what the app worked out with the truth.
/// </summary>
public sealed partial class RaceSimulator
{
    private const float PitEntry = 0.955f, PitExit = 0.035f, BoxFrom = 0.999f, PitSpeed = 22f, FuelPerSecond = 2.18f;
    private static readonly float[] Sectors = [0, 0.33f, 0.66f];
    private readonly DemoScript _script;
    private readonly DemoTrack _track;
    private readonly Random _random;
    private readonly Car[] _cars;
    private readonly float[] _heading = new float[DemoTrack.Points], _x = new float[DemoTrack.Points], _y = new float[DemoTrack.Points];
    private double _time;
    /// <summary>When the first car had done one lap, two laps and so on. iRacing times everybody at the line against this.</summary>
    private readonly List<double> _firstAfter = [];
    private long _tick;
    private int _incidentPoints, _nextIncident, _finishers;
    private bool _clockOver;
    private float _lastSpeed;
    /// <summary>The weather of this moment.</summary>
    private DemoWeather _weather;

    public RaceSimulator(DemoScript script)
    {
        _script = script;
        _track = script.Track;
        _random = new Random(script.Seed);
        _luck = new Random(script.Seed + 1_000_003);
        _plants = [.. script.Plants];
        _given = new bool[_plants.Length];
        _weather = script.Weather[0];
        _cars = BuildField();
        DrawShape();
        Info = BuildInfo();
    }

    public RaceInfo Info { get; private set; }
    /// <summary>Seconds since the session began. The green flag falls at <see cref="DemoScript.Formation"/>.</summary>
    public double Time => _time;
    public SessionPhase Phase { get; private set; } = SessionPhase.Formation;
    public int CarCount => _cars.Length;

    // ---- the truth, for tests ----

    /// <summary>Laps driven as a decimal number.</summary>
    public double Distance(int car) => _cars[car].Distance;

    public int LapsCompleted(int car) => Math.Max(0, (int)Math.Floor(_cars[car].Distance));

    public bool Finished(int car) => _cars[car].Finished;

    public TyreKind Tyre(int car) => _cars[car].Wet ? TyreKind.Wet : TyreKind.Dry;

    public int Stops(int car) => _cars[car].Stops;

    public float Fuel(int car) => _cars[car].Fuel;

    public DemoClass ClassOf(int car) => _cars[car].Class;

    public DemoTrack Track => _track;

    public int Player => _script.Player;

    /// <summary>Session time of every line crossing, the first one at the start of the formation lap.</summary>
    public IReadOnlyList<double> LineCrossings(int car) => _cars[car].Lines;

    /// <summary>A place of the lap on the map, metres to the east and north of the line.</summary>
    public (float X, float Y) PointAt(float fraction) => (_x[(int)(fraction * DemoTrack.Points)], _y[(int)(fraction * DemoTrack.Points)]);

    /// <summary>Every finished visit to the pits.</summary>
    public IReadOnlyList<DemoStop> PitVisits(int car) => _cars[car].Visits;

    /// <summary>Seconds the car behind really needs to reach the place where the car ahead is now, at its present pace.</summary>
    public float TrueGap(int behind, int ahead)
    {
        var from = _cars[behind];
        var distance = _cars[ahead].Distance - from.Distance;
        distance -= Math.Floor(distance);
        var place = from.Distance;
        var seconds = 0f;
        const double step = 1.0 / DemoTrack.Points;
        for (var left = distance; left > 0; left -= step)
        {
            seconds += (float)(Math.Min(step, left) * _track.Length) / SpeedAt(from, (float)(place - Math.Floor(place)));
            place += step;
        }
        return seconds;
    }

    /// <summary>What iRacing's own list of the cars around him shows: the reference lap of the car that looks, from its place to the other's. Below 0 = behind.</summary>
    public float ShownGap(int car, int other)
    {
        float Place(int who) => (float)(_cars[who].Distance - Math.Floor(_cars[who].Distance));
        var type = _cars[car].Class;
        var way = _cars[other].Distance - _cars[car].Distance;
        way -= Math.Round(way);
        var seconds = ReferenceTime(type, Place(other)) - ReferenceTime(type, Place(car));
        return way > 0 == seconds > 0 ? seconds : seconds + (way > 0 ? _track.LapTimeOf(type) : -_track.LapTimeOf(type));
    }

    /// <summary>
    /// From now on a test decides when this car stops: at the end of this lap, for so many litres and with these tyres, Unknown = the old
    /// ones. Without a stop to make it drives on until the tank is nearly empty and then fills up like everybody else.
    /// </summary>
    public void Order(int car, int lap, float litres, TyreKind tyres) => (_cars[car].Obeys, _cars[car].OrderedLap, _cars[car].OrderedFuel, _cars[car].OrderedTyres) = (true, lap, litres, tyres);

    // ---- running ----

    /// <summary>Moves the race on and writes the frame. Steps of 1/60 s look like a game; larger steps up to 0.5 s are fine for filling history.</summary>
    public void Step(double seconds, Frame frame)
    {
        _tick++;
        const double finest = 1 / 50.0;
        var pieces = Math.Max(1, (int)Math.Ceiling((seconds / finest) - 1e-6));
        for (var i = 0; i < pieces; i++) Advance(seconds / pieces);
        Write(frame, (float)seconds, _weather);
    }

    private void Advance(double seconds)
    {
        _time += seconds;
        var racing = _time >= _script.Formation;
        if (racing && Phase == SessionPhase.Formation) Phase = SessionPhase.Racing;
        _weather = WeatherNow();
        HandOut();
        foreach (var car in _cars) Move(car, (float)seconds, _weather, racing);
        Meet(racing);
        CheckFinish();
    }

    /// <summary>Runs until a moment of the session, calling <paramref name="each"/> for every frame.</summary>
    public void RunUntil(double time, double step, Frame frame, Action<Frame> each)
    {
        while (_time < time)
        {
            Step(step, frame);
            each(frame);
        }
    }

    private DemoWeather WeatherNow()
    {
        var weather = _script.Weather;
        for (var i = weather.Count - 1; i >= 0; i--)
            if (_time >= weather[i].Time) return weather[i];
        return weather[0];
    }

    /// <summary>How much slower a lap is on this tyre with this much water, as a factor of the dry lap.</summary>
    private static float Slowdown(bool wetTyre, byte wetness) => wetTyre
        ? wetness switch { <= 2 => 1.115f, 3 => 1.12f, 4 => 1.125f, 5 => 1.13f, _ => 1.16f }
        : wetness switch { <= 1 => 1f, 2 => 1.015f, 3 => 1.05f, 4 => 1.17f, 5 => 1.27f, _ => 1.45f };

    private float SpeedAt(Car car, float fraction) => SpeedAt(car, fraction, out _);

    private float Unhindered(Car car, float fraction) => _track.At(car.Speed, fraction) / (car.Pace * car.LapFactor * Slowdown(car.Wet, _weather.Wetness) * (1 + (car.TyreLaps * 0.0005f) + (car.Fuel * 0.00025f)));

    private void Move(Car car, float seconds, DemoWeather weather, bool racing)
    {
        var before = car.Distance;
        var fraction = (float)(before - Math.Floor(before));
        car.Rolling = false;
        if (car.Finished && fraction < 0.9f && car.Distance > car.FinishDistance + 0.5)
        {
            car.Moving = 0;
            return;
        }
        float speed;
        if (!racing)
        {
            speed = 28f;
        }
        else if (car.InLane)
        {
            speed = LaneSpeed(car, fraction);
            if (car.Standing > 0)
            {
                car.Standing -= seconds;
                speed = 0;
                if (car.Standing <= 0) Serviced(car, weather);
            }
            else if (car.Waiting > 0)
            {
                car.Waiting -= seconds;
                speed = 0;
            }
            else if (!car.Served && fraction is < PitExit or > BoxFrom)
            {
                car.Served = true;
                car.Standing = car.StandSeconds = StandTime(car, weather);
                car.Visit = car.Visit with { Stood = car.Standing, Reached = _time };
                speed = 0;
            }
            else if (car.Served && fraction is > PitExit and < 0.5f)
            {
                LeaveLane(car);
            }
        }
        else
        {
            speed = SpeedAt(car, fraction, out car.Rolling);
            if (car.Trouble > 0)
            {
                car.Trouble -= seconds;
                speed *= 0.45f;
            }
            if (car.Held > 0)
            {
                var lost = Math.Min(car.Held, HeldShare * seconds);
                car.Held -= lost;
                speed *= 1 - (lost / seconds);
            }
            if ((car.WantsStop || (car.Obeys && LapsCompleted(car.Index) + 1 == car.OrderedLap)) && fraction is > PitEntry and < 0.99f)
            {
                (car.InLane, car.Served) = (true, car.Serving && car.Penalty <= 0);
                car.Visit = new DemoStop { Lap = LapsCompleted(car.Index) + 1, In = _time };
            }
        }
        car.Moving = speed;
        car.Distance += speed * seconds / _track.Length;
        if (!car.Rolling) car.Fuel = Math.Max(0, car.Fuel - (speed * seconds / _track.Length * car.Class.FuelPerLap * car.Thirst));
        TimeSectors(car, before, seconds);
        if (Math.Floor(car.Distance) > Math.Floor(before)) CrossLine(car, before, seconds, weather, racing);
    }

    private void TimeSectors(Car car, double before, float seconds)
    {
        var lap = Math.Floor(before);
        for (var i = 1; i < Sectors.Length; i++)
        {
            var line = lap + Sectors[i];
            if (before >= line || car.Distance < line || double.IsNaN(car.LapStarted)) continue;
            var time = (float)(_time - ((car.Distance - line) / Math.Max(1e-9, car.Distance - before) * seconds) - car.LapStarted);
            car.Running = i == 1 ? new Splits(time, float.NaN) : car.Running with { Two = time - car.Running.One };
        }
    }

    private float StandTime(Car car, DemoWeather weather)
    {
        if (!float.IsNaN(Planted(PlantKind.SlowApproach, car))) _happened.Add(new Happening(PlantKind.SlowApproach, car.Index, _time));
        if (car.Serving) return car.Penalty;
        var fuel = Math.Max(2, FuelWanted(car) / FuelPerSecond);
        var tyres = NewTyres(car, weather) ? _script.TyreSeconds : 0;
        var seconds = (_script.TyresBesideFuel ? Math.Max(fuel, tyres) : fuel + tyres) + car.Repair;
        car.Filling = FuelWanted(car, seconds);
        return seconds;
    }

    private bool NewTyres(Car car, DemoWeather weather) => IsOrdered(car) ? car.OrderedTyres != TyreKind.Unknown : car.TyreLaps > 12 || car.Wet != WantsWet(car, weather);

    private static bool IsOrdered(Car car) => car.Obeys && car.Visit.Lap == car.OrderedLap;

    private float FuelWanted(Car car, float later = 0)
    {
        if (IsOrdered(car)) return Math.Clamp(car.OrderedFuel, 0, car.Class.Tank - car.Fuel);
        var left = Math.Max(0, _script.RaceSeconds + _script.Formation - (float)_time - later);
        var laps = _script.RaceSeconds > 0 ? (left / _track.LapTimeOf(car.Class)) + 2 : _script.RaceLaps - car.Distance + 1;
        return Math.Clamp(((float)laps * car.Class.FuelPerLap * car.Thirst) - car.Fuel, 0, car.Class.Tank - car.Fuel);
    }

    private void Serviced(Car car, DemoWeather weather)
    {
        car.Standing = car.Filling = 0;
        if (car.Serving) return;
        var wantWet = IsOrdered(car) ? car.OrderedTyres == TyreKind.Wet : WantsWet(car, weather);
        car.Visit = car.Visit with { Fuel = FuelWanted(car), NewTyres = NewTyres(car, weather) };
        car.Fuel += car.Visit.Fuel;
        if (car.Wet != wantWet && !float.IsNaN(Planted(PlantKind.ChangesTyres, car))) _happened.Add(new Happening(PlantKind.ChangesTyres, car.Index, _time));
        if (car.Visit.NewTyres) (car.TyreLaps, car.Wet) = (0, wantWet);
        car.Stops++;
        car.WantsStop = false;
        if (car.Damaged) _happened.Add(new Happening(PlantKind.RepairFlag, car.Index, _time));
        (car.Damaged, car.Repair) = (false, 0);
        if (Planted(PlantKind.LateLaunch, car) is not > 0) return;
        car.Waiting = Planted(PlantKind.LateLaunch, car);
        car.Visit = car.Visit with { Stood = car.Visit.Stood + car.Waiting };
        _happened.Add(new Happening(PlantKind.LateLaunch, car.Index, _time));
    }

    private void LeaveLane(Car car)
    {
        car.InLane = false;
        car.Visits.Add(car.Visit with { Out = _time });
        if (!car.Serving) return;
        car.Serving = car.WantsStop = car.Punished = false;
        _happened.Add(new Happening(PlantKind.Penalty, car.Index, _time));
        Tell(GameReportKind.PenaltyServed, car);
    }

    private void CrossLine(Car car, double before, float seconds, DemoWeather weather, bool racing)
    {
        var overshoot = (car.Distance - Math.Floor(car.Distance)) / Math.Max(1e-9, car.Distance - before) * seconds;
        var crossed = _time - overshoot;
        if (!double.IsNaN(car.LapStarted) && racing && car.Distance >= 1)
        {
            (car.NewLap, car.NewLapAt) = ((float)(crossed - car.LapStarted), _script.Sim == Sim.IRacing ? _time + 1.6 : _time);
            car.LastSectors = car.Running;
            if (!(car.BestLap <= car.NewLap)) (car.BestLap, car.BestSectors) = (car.NewLap, car.Running);
            var laps = (int)Math.Floor(car.Distance);
            while (_firstAfter.Count < laps) _firstAfter.Add(crossed);
            car.BehindFirst = (float)(crossed - _firstAfter[laps - 1]);
        }
        car.Running = Splits.Unknown;
        car.Lines.Add(crossed);
        car.LapStarted = crossed;
        car.TyreLaps++;
        car.LapFactor = 1 + (_script.Noise * Gauss()) + (_random.NextSingle() < 0.03f ? 0.012f : 0);
        var lapsOfFuel = car.Fuel / (car.Class.FuelPerLap * car.Thirst);
        var wrongTyre = car.Wet ? weather.Wetness <= 2 : weather.Wetness >= 4;
        var planned = !float.IsNaN(Planted(PlantKind.ChangesTyres, car));
        if (lapsOfFuel < (car.Obeys ? 0.98f : 1.6f) || (!car.Obeys && planned ? car.Wet != WantsWet(car, weather) : !car.Obeys && wrongTyre && car.TyreLaps >= car.Patience) || (car.Damaged && _time >= car.RepairAfter)) car.WantsStop = true;
        if (racing && !car.InLane && !car.WantsStop && car.Punished && _time >= car.ServesAfter) car.WantsStop = car.Serving = true;
        if (!racing || car.Finished) return;
        // Over laps the first car that has driven them all wins, and everybody else finishes at the next line too.
        _clockOver |= _script.RaceLaps > 0 && car.Distance >= _script.RaceLaps;
        if (!_clockOver) return;
        car.Finished = true;
        car.FinishDistance = Math.Floor(car.Distance);
        car.FinishOrder = ++_finishers;
        Phase = SessionPhase.Checkered;
    }

    /// <summary>The race ends when the leader crosses the line after the clock has run out; everybody else then finishes at the line.</summary>
    private void CheckFinish()
    {
        if (_clockOver || _script.RaceSeconds <= 0 || _time < _script.Formation + _script.RaceSeconds) return;
        var leader = _cars.MaxBy(car => car.Distance)!;
        if (leader.LapStarted >= _script.Formation + _script.RaceSeconds)
        {
            _clockOver = true;
            leader.Finished = true;
            leader.FinishDistance = Math.Floor(leader.Distance);
            leader.FinishOrder = ++_finishers;
            Phase = SessionPhase.Checkered;
        }
    }

    private float Gauss() => MathF.Sqrt(-2 * MathF.Log(1 - _random.NextSingle())) * MathF.Cos(MathF.Tau * _random.NextSingle());

    // ---- writing frames ----

    private void Write(Frame frame, float seconds, DemoWeather weather)
    {
        var me = _script.Player;
        frame.Clear();
        frame.Sim = _script.Sim;
        frame.Tick = _tick;
        frame.SessionTime = _time;
        frame.Clock = _time;
        frame.SessionId = _script.Seed + 1;
        frame.SessionIndex = 0;
        frame.Phase = Phase;
        frame.TimeRemaining = _script.RaceSeconds > 0 && Phase == SessionPhase.Racing ? Math.Max(0, _script.Formation + _script.RaceSeconds - _time) : double.NaN;
        frame.LapLimit = _script.RaceLaps > 0 ? _script.RaceLaps : -1;
        frame.TimeOfDay = 50400 + (float)_time;
        frame.Flags = Phase switch { SessionPhase.Racing => TrackFlags.Green, SessionPhase.Checkered when _cars[me].Finished => TrackFlags.Checkered, _ => TrackFlags.None };
        frame.PlayerIndex = me;
        frame.CarCount = _cars.Length;
        WriteCars(frame);
        WritePlayer(frame, seconds, _cars[me]);
        frame.Weather = new WeatherSample
        {
            AirTemp = 24, TrackTemp = 31 - weather.Wetness, Wetness = weather.Wetness, DeclaredWet = weather.Wetness >= WeatherSample.WetFrom, Rain = weather.Rain,
            // Le Mans Ultimate keeps it for itself.
            WindSpeed = _script.Sim == Sim.LeMansUltimate ? float.NaN : 4.2f, WindFrom = _script.Sim == Sim.LeMansUltimate ? float.NaN : 1.1f,
            Humidity = 0.5f + (weather.Wetness * 0.05f), AirDensity = 1.18f, Fog = 0, Rubber = float.NaN,
        };
        if (_script.Sim == Sim.IRacing) frame.Known |= KnownFacts.WetDeclared;
        foreach (var report in _reports) frame.Report(report);
        _reports.Clear();
        ShowReplay(frame);
    }

    /// <summary>As the real games: iRacing shows every car in every frame, LMU and rFactor 2 measure them five times per second and tell other things about them.</summary>
    private void WriteCars(Frame frame)
    {
        if (_script.Sim != Sim.IRacing && _time - _measuredAt < 0.2)
        {
            _measured.CopyTo(frame.Cars, 0);
            return;
        }
        _measuredAt = _time;
        // Laps first, then who was at the line earlier: a car that was lapped may come home before the second.
        var order = _cars.OrderByDescending(car => car.Finished ? car.FinishDistance : car.Distance).ThenBy(car => car.FinishOrder).ToArray();
        var places = new Dictionary<int, int>();
        for (var i = 0; i < order.Length; i++)
        {
            var car = order[i];
            ref var sample = ref frame.Cars[car.Index];
            sample = CarSample.Unknown;
            var fraction = (float)(car.Distance - Math.Floor(car.Distance));
            sample.Spot = car.Standing > 0 || car.Waiting > 0 ? TrackSpot.PitStall : car.InLane ? TrackSpot.PitLane : car.Trouble > 0 ? TrackSpot.OffTrack : TrackSpot.OnTrack;
            sample.OnPitRoad = car.InLane;
            sample.LapsCompleted = Math.Max(-1, (int)Math.Floor(car.Distance));
            sample.Lap = sample.LapsCompleted + 1;
            sample.LapFraction = fraction;
            sample.SeenAt = _time;
            sample.TimeBehindLeader = i == 0 ? 0 : car.BehindFirst > 0 ? car.BehindFirst : float.NaN;
            // Late like in iRacing, or a lap book that reads it at the line passes every test and is wrong in every race.
            if (_time >= car.NewLapAt) car.LastLap = car.NewLap;
            sample.LastLap = car.LastLap;
            sample.BestLap = car.BestLap;
            sample.Position = i + 1;
            sample.ClassPosition = places[car.Class.Id] = places.GetValueOrDefault(car.Class.Id) + 1;
            var wet = ShowsWet(car);
            sample.TyreIndex = wet ? 1 : 0;
            sample.Flags = (car.Damaged ? CarFlags.Repair : 0) | (car.Punished ? CarFlags.Black : 0);
            sample.Outcome = car.Finished ? CarOutcome.Finished : CarOutcome.Running;
            sample.Rpm = 4000 + (car.Moving * 55);
            sample.Gear = DemoTrack.GearAt(car.Moving);
            sample.Speed = car.Moving;
            if (_script.Sim == Sim.IRacing)
            {
                sample.SimTimeAtPosition = ReferenceTime(car.Class, fraction);
                sample.Tyre = wet ? 'W' : 'D';
                continue;
            }
            if (_script.Sim == Sim.LeMansUltimate) sample.EnergyFraction = FuelNow(car) / car.Class.Tank;
            var at = (int)(fraction * DemoTrack.Points) % DemoTrack.Points;
            (sample.X, sample.Z) = (_x[at], _y[at]);
            sample.Tyre = wet ? 'W' : 'M';
            sample.PitStops = car.Stops;
            sample.PenaltyCount = car.Punished ? 1 : 0;
            sample.Sector = (sbyte)(fraction < Sectors[1] ? 0 : fraction < Sectors[2] ? 1 : 2);
            (sample.RunningSectors, sample.LastSectors, sample.BestLapSectors) = (car.Running, car.LastSectors, car.BestSectors);
        }
        Array.Copy(frame.Cars, _measured, _measured.Length);
    }

    private readonly CarSample[] _measured = new CarSample[Frame.MaxCars];
    private double _measuredAt = double.NegativeInfinity;

    /// <summary>What iRacing calls the estimated time: a fixed curve of the car model on its own lap-time scale.</summary>
    private float ReferenceTime(DemoClass type, float fraction)
    {
        if (!_reference.TryGetValue(type.Id, out var sums))
        {
            sums = new float[DemoTrack.Points + 1];
            var speed = _track.SpeedOf(type);
            for (var i = 0; i < DemoTrack.Points; i++) sums[i + 1] = sums[i] + (_track.Length / DemoTrack.Points / speed[i]);
            _reference[type.Id] = sums;
        }
        var place = fraction * DemoTrack.Points;
        var point = Math.Min((int)place, DemoTrack.Points - 1);
        return sums[point] + ((sums[point + 1] - sums[point]) * (place - point));
    }

    private readonly Dictionary<int, float[]> _reference = [];

    private void WritePlayer(Frame frame, float seconds, Car car)
    {
        var player = frame.Player;
        var fraction = (float)(car.Distance - Math.Floor(car.Distance));
        var curve = _track.At(_track.Curve, fraction);
        var speed = car.Moving;
        // At the start it has its speed from one moment to the next, and no car feels three hundred times its own weight.
        // var pull = seconds > 0 ? (speed - _lastSpeed) / seconds : 0;  // 261231-193552 CLA
        var pull = seconds > 0 ? Math.Clamp((speed - _lastSpeed) / seconds, -45, 45) : 0;  // 261231-193552 CLA
        _lastSpeed = speed;
        player.Driving = true;
        player.Speed = player.ForwardSpeed = speed;
        player.YawRate = speed * curve;
        player.LatAccel = speed * speed * curve;
        player.LongAccel = pull;
        player.VertAccel = 9.81f;
        const float ratio = 13f, wheelbase = 3.1f, toRear = 1.5f;
        var rearSlip = player.LatAccel / 9.81f * 0.018f;
        player.SideSpeed = (toRear * player.YawRate) - (rearSlip * speed);
        player.Steering = ratio * ((wheelbase * curve) + (player.LatAccel / 9.81f * 0.004f));
        player.SteeringLock = 7.8f;
        // The nose points a little into the corner.
        player.Heading = (_heading[(int)(fraction * DemoTrack.Points) % DemoTrack.Points] + MathF.Atan2(player.SideSpeed, Math.Max(1, speed)) + MathF.Tau) % MathF.Tau;
        (player.Throttle, player.Brake) = DemoTrack.PedalsAt(pull, speed, curve, car.Class);
        if (car.Rolling) player.Throttle = player.Brake = 0;
        player.ClutchPedal = 0;
        player.Gear = frame.Cars[car.Index].Gear;
        player.Rpm = frame.Cars[car.Index].Rpm;
        player.AbsActive = player.Brake > 0.9f;
        player.TractionControlActive = false;
        player.CurrentLapTime = double.IsNaN(car.LapStarted) ? float.NaN : (float)(_time - car.LapStarted);
        player.FuelLitres = FuelNow(car);
        player.FuelFraction = player.FuelLitres / car.Class.Tank;
        player.InPitStall = car.Standing > 0 || car.Waiting > 0;
        player.PitServiceActive = car.Standing > car.Repair && !car.Serving;
        if (car.Damaged)
        {
            frame.Known |= KnownFacts.RepairNeeded;
            player.RepairNeeded = true;
            if (car.Standing > 0) player.RepairSeconds = Math.Min(car.Repair, car.Standing);
        }
        player.PitLimiter = car.InLane;
        player.Incidents = player.TeamIncidents = _incidentPoints;
        player.FastRepairsLeft = 1;
        player.Beside = Beside(car);
        player.Controls[(int)InCarControl.BrakeBias] = 52.5f;
        player.Controls[(int)InCarControl.TractionControl] = 4;
        foreach (var plant in _plants)
            if (plant.Kind == PlantKind.Control && plant.Hits(car.Index, _time)) player.Controls[(int)plant.Place] = plant.Strength;
        var tread = Math.Clamp(1 - (car.TyreLaps * (car.Wet ? 0.018f : 0.006f)), 0.05f, 1);
        var live = _script.Sim != Sim.IRacing;
        // iRacing measures when the car stands, before the crew changes anything, and shows that until the next stop.
        if (live || car.Standing > 0) (car.ShownTread, car.ShownTemp) = (tread, 84 + (MathF.Abs(player.LatAccel) * 0.4f));
        Array.Fill(player.TyreWear, car.ShownTread);
        for (var zone = 0; zone < PlayerSample.Zones; zone++) player.CarcassTemp[zone] = car.ShownTemp + ((zone % 3) * 2);
        PlayIncident(frame, car);
    }

    private void PlayIncident(Frame frame, Car car)
    {
        if (_nextIncident >= _script.Incidents.Count || _time < _script.Incidents[_nextIncident].Time) return;
        var incident = _script.Incidents[_nextIncident++];
        _incidentPoints += incident.Points;
        frame.Player.Incidents = frame.Player.TeamIncidents = _incidentPoints;
        car.Trouble = 2.5f;
        frame.Report(new GameReport(GameReportKind.Incident, car.Index, -1, incident.Points, incident.Cause));
    }

    private SideBySide Beside(Car me)
    {
        foreach (var car in _cars)
        {
            var apart = Math.Abs(car.Distance - me.Distance);
            apart = Math.Abs(apart - Math.Round(apart)) * _track.Length;
            if (car != me && apart < 4.5 && !car.InLane && !me.InLane) return car.Index % 2 == 0 ? SideBySide.Left : SideBySide.Right;
        }
        return SideBySide.Clear;
    }

    // ---- building ----

    private Car[] BuildField()
    {
        var cars = new List<Car>();
        foreach (var (type, count) in _script.Field)
        {
            for (var i = 0; i < count; i++)
            {
                var car = new Car
                {
                    Index = cars.Count, Class = type, Speed = _track.SpeedOf(type), Pace = 1 + (i * 0.0016f) + (0.0015f * _random.NextSingle()), Thirst = 0.96f + (0.08f * _random.NextSingle()),
                    Distance = -0.004 * (cars.Count + 1), Fuel = type.Tank * _script.FuelAtStart * (1 - _script.FuelSpread + (_script.FuelSpread * _random.NextSingle())), Wet = _script.Weather[0].Wetness >= 4, Patience = 2 + _random.Next(5),
                    ShownTread = 1, ShownTemp = 70, Fastest = _track.SpeedOf(type).Max(), LapSeconds = _track.LapTimeOf(type),
                };
                cars.Add(car);
            }
        }
        return [.. cars];
    }

    /// <summary>
    /// The bends do not lead back to the start by themselves. A little more curve in two gentle waves over the whole lap closes
    /// the loop; how much of each is found from how far each of them moves the end.
    /// </summary>
    private void DrawShape()
    {
        const double little = 1e-3;
        var (a, b) = (0.0, 0.0);
        for (var round = 0; round < 12; round++)
        {
            var (x, y) = Draw(a, b);
            if (Math.Abs(x) + Math.Abs(y) < 0.01) return;
            var ((ax, ay), (bx, by)) = (Draw(a + little, b), Draw(a, b + little));
            (ax, ay, bx, by) = ((ax - x) / little, (ay - y) / little, (bx - x) / little, (by - y) / little);
            var area = (ax * by) - (bx * ay);
            (a, b) = (a - (((x * by) - (bx * y)) / area), b - (((ax * y) - (x * ay)) / area));
        }
        // A track that cannot be closed like this keeps its gap.
        Draw(0, 0);
    }

    /// <summary>Draws the lap and gives back where it ends: at 0, 0 when it is closed.</summary>
    private (double X, double Y) Draw(double cosine, double sine)
    {
        var step = _track.Length / DemoTrack.Points;
        var total = _track.Curve.Sum() * step;
        var rest = (total < 0 ? -Math.Tau : Math.Tau) - total;
        double heading = 0, x = 0, y = 0;
        for (var i = 0; i < DemoTrack.Points; i++)
        {
            (_heading[i], _x[i], _y[i]) = ((float)(((-heading % Math.Tau) + Math.Tau) % Math.Tau), (float)x, (float)y);
            var (sin, cos) = Math.SinCos(i * Math.Tau / DemoTrack.Points);
            heading += (_track.Curve[i] * step) + ((rest + (cosine * cos) + (sine * sin)) / DemoTrack.Points);
            x -= Math.Sin(heading) * step;
            y += Math.Cos(heading) * step;
        }
        return (x, y);
    }

    private RaceInfo BuildInfo()
    {
        string[] names = ["A. Costa", "B. Keller", "C. Novák", "D. Moreau", "E. Silva", "F. Rossi", "G. O'Neil", "H. Tanaka", "I. Larsen", "J. Müller", "K. Popescu", "L. García", "M. Svensson", "N. Dubois", "O. Yılmaz", "P. Žukov"];
        var drivers = new DriverEntry?[_cars.Length];
        var iRacing = _script.Sim == Sim.IRacing;
        foreach (var car in _cars)
        {
            drivers[car.Index] = new DriverEntry
            {
                CarIndex = car.Index, EntryId = car.Index + 1, Name = names[car.Index % names.Length], TeamName = $"Demo Team {car.Index + 1}", DriverId = iRacing ? 1000 + car.Index : 0, CarNumber = ((car.Index * 7) + 3).ToString(),
                CarPath = car.Class.CarPath, CarName = car.Class.CarName, ClassId = car.Class.Id, ClassName = car.Class.Name, ClassColor = car.Class.Color, ClassSpeed = (int)car.Class.TopSpeed,
                ReferenceLap = iRacing ? _track.LapTimeOf(car.Class) : float.NaN, Rating = iRacing ? 1500 + (car.Index * 137 % 4200) : -1, Licence = iRacing ? "A 3.42" : "", LicenceColor = iRacing ? 0x0153DB : -1, IsAi = true,
            };
        }
        var mine = _cars[_script.Player].Class;
        return new RaceInfo
        {
            Sim = _script.Sim, Version = 1, SessionId = _script.Seed + 1,
            Track = new TrackInfo { Key = "demo-park", Path = _track.Name.ToLowerInvariant(), Name = _track.Name, Layout = "Full", LengthMetres = _track.Length, PitSpeedLimit = PitSpeed, SectorStarts = iRacing ? Sectors : [], PitStallFraction = 0.0f, TurnCount = _track.Bends.Count },
            Sessions = [new SessionItem(0, SessionKind.Race, "RACE", _script.RaceSeconds > 0 ? _script.RaceSeconds : double.NaN, _script.RaceLaps > 0 ? _script.RaceLaps : -1)],
            Drivers = drivers,
            PlayerCar = new PlayerCarInfo { Path = mine.CarPath, Name = mine.CarName, RedlineRpm = 9000, ShiftRpm = 8700, TankLitres = mine.Tank, FuelKgPerLitre = 0.745f, ForwardGears = 7, SetupName = "demo.sto", TyreMarks = iRacing ? ['D', 'W'] : ['M', 'W'] },
            Rules = new EventRules { IncidentPenaltyAt = _script.IncidentPenaltyAt, IncidentPenaltyEvery = 10, FastRepairs = 1, SeriesTag = iRacing ? _script.SeriesTag : "" },
        };
    }

    private sealed class Car
    {
        public required DemoClass Class;
        public required float[] Speed;
        public int Index, Stops, TyreLaps, FinishOrder, Patience;
        public float Pace, LapFactor = 1, Thirst, Fuel, Standing, Trouble, Moving, LastLap = float.NaN, BestLap = float.NaN, BehindFirst = float.NaN, ShownTread, ShownTemp;
        public Splits Running = Splits.Unknown, LastSectors = Splits.Unknown, BestSectors = Splits.Unknown;
        public readonly List<double> Lines = [];
        public readonly List<DemoStop> Visits = [];
        public DemoStop Visit;
        public double Distance, LapStarted = double.NaN, FinishDistance, NewLapAt = double.NaN;
        public float NewLap;
        public bool Wet, InLane, Served, WantsStop, Finished;
        /// <summary>Distance at the last look for passes.</summary>
        public double Before;
        /// <summary>Highest speed on the lap and lap time of the class.</summary>
        public float Fastest, LapSeconds;
        /// <summary>The length of the running stop, litres it adds, seconds of standing around afterwards, and seconds still to lose after a pass.</summary>
        public float StandSeconds, Filling, Waiting, Held;
        public float Repair, RepairAfter, Penalty, ServesAfter;
        /// <summary>The stop a test has asked for.</summary>
        public bool Obeys;
        public int OrderedLap;
        public float OrderedFuel;
        public TyreKind OrderedTyres;
        /// <summary>Damaged and Punished until it is repaired or served; Serving on the lap in which the car comes in for it.</summary>
        public bool Rolling, Damaged, Punished, Serving;
        public bool OnTrack => !InLane && !Finished;
    }
}
