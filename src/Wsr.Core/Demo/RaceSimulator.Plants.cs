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
    private readonly Dictionary<(int Class, PlantKind Kind, float Place, bool IsOne, float Strength), (float[] Speed, bool[] Rolls)> _habits = [];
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
            rolling |= left < 1 && plant.Kind is PlantKind.Lifts or PlantKind.BrakesEarly && Habit(car, plant).Rolls[(int)(fraction * DemoTrack.Points) % DemoTrack.Points];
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
            case PlantKind.Lifts or PlantKind.BrakesEarly or PlantKind.SlowInside:
                return Math.Min(1, _track.At(Habit(car, plant).Speed, fraction) / _track.At(car.Speed, fraction));
            default:
                return 1;
        }
    }

    /// <summary>The speed along the lap of a driver who does one thing otherwise than the best one could, and where both his feet are up.</summary>
    private (float[] Speed, bool[] Rolls) Habit(Car car, Plant plant)
    {
        const int points = DemoTrack.Points;
        var isOne = plant.Kind != PlantKind.Lifts || plant.Length > 0;
        var key = (car.Class.Id, plant.Kind, isOne ? plant.Place : 0, isOne, plant.Strength);
        if (_habits.TryGetValue(key, out var known)) return known;
        var (normal, step) = (car.Speed, _track.Length / points);
        var (speed, rolls, first) = ((float[])normal.Clone(), new bool[points], (int)(plant.Place * points));
        for (var i = 0; i < points; i++)
        {
            var brake = isOne ? first + i : i;
            if (normal[(brake + 1) % points] >= normal[brake % points] || normal[(brake + points - 1) % points] > normal[brake % points]) continue;
            var low = 0;
            while (normal[(brake + low + 1) % points] <= normal[(brake + low) % points]) low++;
            if (normal[(brake + low) % points] > normal[brake % points] - 5) continue;
            if (plant.Kind == PlantKind.Lifts) Lift(brake, low);
            else if (plant.Kind == PlantKind.BrakesEarly) BrakeEarly(brake, low);
            else BeSlowInside(brake + low);
            if (isOne) break;
        }
        return _habits[key] = (speed, rolls);

        void Set(int at, float slower, bool rolling)
        {
            if (slower < speed[at % points]) (speed[at % points], rolls[at % points]) = (slower, rolling);
        }

        // He rolls until he has to brake, later than normal because he is slower. Straights under 300 metres are left alone: lifting there is far too dear.
        void Lift(int brake, int low)
        {
            var straight = 0;
            while (normal[(brake + points - straight - 1) % points] <= normal[(brake + points - straight) % points]) straight++;
            if (straight * step < 300) return;
            var lift = brake + points - Math.Min((int)(plant.Strength / step), straight / 2);
            var (rolling, corner) = (normal[lift % points], normal[(brake + low) % points]);
            rolls[lift % points] = true;
            // The engine only just beats the air at top speed: that is what slows a rolling car. The speed falls by the same share on every metre.
            var air = MathF.Exp(-car.Class.Power / MathF.Pow(car.Class.TopSpeed, 3) * step);
            for (var at = lift + 1; at < brake + points || (at < brake + points + low && rolling < normal[at % points]); at++) Set(at, rolling = Math.Max(corner, rolling * air), rolling: true);
        }

        void BrakeEarly(int brake, int low)
        {
            var early = (int)(plant.Strength / step);
            for (var k = 0; k < low + early; k++) Set(brake + points - early + k, normal[(brake + Math.Min(k, low)) % points], rolling: k >= low);
        }

        void BeSlowInside(int apex)
        {
            const float middle = 1.02f;
            var (from, until, corner) = (apex + points, apex + points, normal[apex % points]);
            while (normal[(from - 1) % points] < corner * middle) from--;
            while (normal[(until + 1) % points] < corner * middle) until++;
            for (var at = from; at <= until; at++) Set(at, normal[at % points] * (1 - plant.Strength), rolling: false);
            for (var at = from - 1; Faster(at + 1, car.Class.Brakes) < normal[at % points]; at--) Set(at, Faster(at + 1, car.Class.Brakes), rolling: false);
            for (var at = until + 1; Faster(at - 1, DemoTrack.PullOf(car.Class, speed[(at - 1) % points])) < normal[at % points]; at++) Set(at, Faster(at - 1, DemoTrack.PullOf(car.Class, speed[(at - 1) % points])), rolling: false);

            float Faster(int than, float pull) => MathF.Sqrt((speed[than % points] * speed[than % points]) + (2 * pull * step));
        }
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
            _happened.Add(new Happening(PlantKind.OffTrack, car.Index, _time));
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
