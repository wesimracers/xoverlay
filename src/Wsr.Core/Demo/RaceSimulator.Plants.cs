using Wsr.Core.Model;

namespace Wsr.Core.Demo;

/// <summary>What a script plants into the race, and the truth about it. Without plants and pass costs nothing here changes the race.</summary>
public sealed partial class RaceSimulator
{
    /// <summary>The faster car loses this share of what a pass costs the slower one.</summary>
    public const float PassingShare = 0.5f;

    private const float OffSeconds = 2.5f, ApproachMetres = 60, HeldShare = 0.3f, MeetEvery = 0.0999f;
    private readonly Plant[] _plants;
    private readonly bool[] _given;
    /// <summary>Dice of its own, so that planting does not shuffle the luck of the whole race.</summary>
    private readonly Random _luck;
    private readonly List<Happening> _happened = [];
    private readonly List<DemoPass> _passes = [];
    private readonly List<GameReport> _reports = [];
    private readonly Dictionary<(int Class, float Metres), float[]> _lifted = [];
    private double _met;

    /// <summary>Every plant that came true so far, oldest first.</summary>
    public IReadOnlyList<Happening> Happened => _happened;
    /// <summary>Every pass between classes so far, only with <see cref="DemoScript.PassCost"/>.</summary>
    public IReadOnlyList<DemoPass> Passes => _passes;

    /// <summary>While it is set, the game shows a replay of this session time. A test may move it back and forth; the race goes on.</summary>
    public double ReplayTime { get; set; } = double.NaN;

    /// <summary>Session time from which this kind of tyre stays the faster one until the end, NaN when it never does.</summary>
    public double FasterFrom(TyreKind tyre)
    {
        var from = double.NaN;
        for (var i = _script.Weather.Count - 1; i >= 0; i--)
        {
            var (wet, dry) = (Slowdown(true, _script.Weather[i].Wetness), Slowdown(false, _script.Weather[i].Wetness));
            if (tyre == TyreKind.Wet ? wet >= dry : dry >= wet) break;
            from = _script.Weather[i].Time;
        }
        return from;
    }

    /// <summary>Seconds this car needs for a lap as it is now, without luck, passes and stops.</summary>
    public float LapTime(int car)
    {
        var seconds = 0f;
        for (var i = 0; i < DemoTrack.Points; i++) seconds += _track.Length / DemoTrack.Points / SpeedAt(_cars[car], i / (float)DemoTrack.Points);
        return seconds / _cars[car].LapFactor;
    }

    /// <summary>What a SlowPlace, LostTopSpeed or Lifts costs this car on a lap, and the litres it saves.</summary>
    public (float Seconds, float Litres) PerLap(int car, Plant plant)
    {
        var (one, seconds, litres) = (_cars[car], 0f, 0f);
        for (var i = 0; i < DemoTrack.Points; i++)
        {
            var fraction = i / (float)DemoTrack.Points;
            var left = SpeedLeft(plant, one, fraction);
            seconds += _track.Length / DemoTrack.Points / Unhindered(one, fraction) / one.LapFactor * ((1 / left) - 1);
            if (plant.Kind == PlantKind.Lifts && left < 1) litres += one.Class.FuelPerLap * one.Thirst / DemoTrack.Points;
        }
        return (seconds, litres);
    }

    private float SpeedAt(Car car, float fraction, out bool rolling)
    {
        var speed = Unhindered(car, fraction);
        rolling = false;
        foreach (var plant in _plants)
        {
            if (!plant.Hits(car.Index, _time)) continue;
            var left = SpeedLeft(plant, car, fraction);
            speed *= left;
            rolling |= plant.Kind == PlantKind.Lifts && left < 1;
        }
        return speed;
    }

    /// <summary>The share of its speed a car keeps at this place with this plant.</summary>
    private float SpeedLeft(in Plant plant, Car car, float fraction)
    {
        switch (plant.Kind)
        {
            case PlantKind.SlowPlace:
                var into = fraction - plant.Place;
                return into - MathF.Floor(into) < plant.Length ? 1 / (1 + plant.Strength) : 1;
            case PlantKind.LostTopSpeed:
                var share = _track.At(car.Speed, fraction) / car.Fastest;
                return 1 - (plant.Strength / car.Fastest * share * share);
            case PlantKind.Lifts:
                return Math.Min(1, _track.At(Lifted(car, plant.Strength), fraction) / _track.At(car.Speed, fraction));
            default:
                return 1;
        }
    }

    /// <summary>
    /// The speed along the lap of a driver who lifts some metres before every braking point and rolls until he has to brake,
    /// later than normal because he is slower. Straights under 300 metres are left alone: lifting there is far too dear.
    /// </summary>
    private float[] Lifted(Car car, float metres)
    {
        const int points = DemoTrack.Points;
        if (_lifted.TryGetValue((car.Class.Id, metres), out var known)) return known;
        var (normal, step) = (car.Speed, _track.Length / points);
        var speed = (float[])normal.Clone();
        // The engine only just beats the air at top speed: that is what slows a rolling car. The speed falls by the same share on every metre.
        var air = MathF.Exp(-car.Class.Power / MathF.Pow(car.Class.TopSpeed, 3) * step);
        for (var brake = 0; brake < points; brake++)
        {
            if (normal[(brake + 1) % points] >= normal[brake] || normal[(brake + points - 1) % points] > normal[brake]) continue;
            var (low, straight) = (0, 0);
            while (normal[(brake + low + 1) % points] <= normal[(brake + low) % points]) low++;
            var corner = normal[(brake + low) % points];
            if (corner > normal[brake] - 5) continue;
            while (normal[(brake + points - straight - 1) % points] <= normal[(brake + points - straight) % points]) straight++;
            if (straight * step < 300) continue;
            var lift = brake + points - Math.Min((int)(metres / step), straight / 2);
            var rolling = normal[lift % points];
            for (var at = lift + 1; at < brake + points || (at < brake + points + low && rolling < normal[at % points]); at++)
            {
                rolling = Math.Max(corner, rolling * air);
                speed[at % points] = Math.Min(speed[at % points], rolling);
            }
        }
        return _lifted[(car.Class.Id, metres)] = speed;
    }

    /// <summary>Flags and penalties are handed out.</summary>
    private void HandOut()
    {
        for (var i = 0; i < _plants.Length; i++)
        {
            var plant = _plants[i];
            if (_given[i] || _time < plant.From || plant.Kind is not (PlantKind.RepairFlag or PlantKind.Penalty)) continue;
            _given[i] = true;
            foreach (var car in _cars)
            {
                if (plant.Car >= 0 && plant.Car != car.Index) continue;
                if (plant.Kind == PlantKind.RepairFlag)
                {
                    (car.Damaged, car.Repair, car.RepairAfter) = (true, plant.Strength, plant.Until);
                    continue;
                }
                (car.Punished, car.Penalty, car.ServesAfter) = (true, plant.Strength, plant.Until);
                Tell(GameReportKind.PenaltyGiven, car, (PenaltyReason)(int)plant.Place);
            }
        }
    }

    /// <summary>Only LMU says what a penalty is and why. In iRacing there is a flag, in rFactor 2 a number.</summary>
    private void Tell(GameReportKind kind, Car car, PenaltyReason reason = PenaltyReason.Unknown)
    {
        if (_script.Sim != Sim.LeMansUltimate) return;
        _reports.Add(new GameReport(kind, car.Index, -1, car.Penalty, Penalty: car.Penalty > 0 ? PenaltyKind.StopAndGo : PenaltyKind.DriveThrough, Reason: reason));
    }

    /// <summary>Cars leave the track where it is planted, and passes cost time. Ten times per second is exact to a few metres.</summary>
    private void Meet(bool racing)
    {
        if (_time - _met < MeetEvery) return;
        _met = _time;
        if (racing)
        {
            foreach (var plant in _plants)
                if (plant.Kind == PlantKind.OffTrack) LeaveTrack(plant);
            if (_script.PassCost.Count > 0) Pass(_script.PassCost);
        }
        foreach (var car in _cars) car.Before = car.Distance;
    }

    private void LeaveTrack(in Plant plant)
    {
        foreach (var car in _cars)
        {
            if (!plant.Hits(car.Index, _time) || !car.OnTrack || car.Trouble > 0) continue;
            if (Math.Floor(car.Distance - plant.Place) <= Math.Floor(car.Before - plant.Place) || _luck.NextSingle() >= plant.Strength) continue;
            car.Trouble = OffSeconds;
            _happened.Add(new Happening(PlantKind.OffTrack, car.Index, _time, plant.Place));
        }
    }

    private void Pass(IReadOnlyList<float> price)
    {
        foreach (var fast in _cars)
        {
            if (!fast.OnTrack) continue;
            foreach (var slow in _cars)
            {
                // One lap more between the two than a moment ago: the faster car is past.
                if (slow.LapSeconds <= fast.LapSeconds || Math.Floor(fast.Distance - slow.Distance) <= Math.Floor(fast.Before - slow.Before) || !slow.OnTrack) continue;
                var place = (float)(slow.Distance - Math.Floor(slow.Distance));
                var cost = price[(int)(place * price.Count)];
                slow.Held += cost;
                fast.Held += cost * PassingShare;
                _passes.Add(new DemoPass(fast.Index, slow.Index, _time, place, cost * PassingShare, cost));
            }
        }
    }

    /// <summary>Strength of the last plant of this kind that holds for the car now, NaN when none does.</summary>
    private float Planted(PlantKind kind, Car car)
    {
        for (var i = _plants.Length - 1; i >= 0; i--)
            if (_plants[i].Kind == kind && _plants[i].Hits(car.Index, _time)) return _plants[i].Strength;
        return float.NaN;
    }

    private bool WantsWet(Car car, DemoWeather weather) => Planted(PlantKind.ChangesTyres, car) is var kind && float.IsNaN(kind) ? weather.Wetness >= 4 : kind > 0;

    private bool ShowsWet(Car car) => car.Wet == float.IsNaN(Planted(PlantKind.ShowsWrongTyre, car));

    private float LaneSpeed(Car car, float fraction)
    {
        var slow = Planted(PlantKind.SlowApproach, car);
        if (car.Served || float.IsNaN(slow) || fraction < BoxFrom - (ApproachMetres / _track.Length) || fraction > BoxFrom) return PitSpeed;
        return ApproachMetres / ((ApproachMetres / PitSpeed) + slow);
    }

    /// <summary>During a stop the tank fills second by second, as in the games. The race itself only needs the end.</summary>
    private static float FuelNow(Car car) => car.Standing > 0 ? car.Fuel + Math.Min((car.StandSeconds - car.Standing) * FuelPerSecond, car.Filling) : car.Fuel;

    /// <summary>In a replay iRacing gives apps nothing about the own car.</summary>
    private void ShowReplay(Frame frame)
    {
        if (double.IsNaN(ReplayTime)) return;
        (frame.ReplayTime, frame.ReplaySession, frame.WatchedCar) = (ReplayTime, 0, _script.Player);
        frame.Player.Clear();
        frame.Player.InReplay = true;
    }
}
