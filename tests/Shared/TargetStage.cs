using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Tests;

/// <summary>How a corner is taken. Places in metres from the line.</summary>
/// <param name="Slowest">Speed in the middle, m/s.</param>
/// <param name="Brakes">Where the brake comes on. Infinite = he does not brake.</param>
/// <param name="Rolls">Where he wants to be slow enough: he brakes just as hard as he has to, but the car can only do so much.</param>
/// <param name="Throttle">Where the foot goes down.</param>
/// <param name="Pull">Share of the engine that is left on the way out, for a wrong gear.</param>
/// <param name="Lifts">Metres before the braking at which he takes his foot off.</param>
internal readonly record struct TargetTurn(float Slowest, float Brakes, float Rolls, float Throttle, sbyte Gear = 2, float Pull = 1, float Lifts = 0);

/// <summary>
/// An invented circuit and drivers whose habits are known to the last metre: a coach who drives it as well as the car can, and
/// a driver who does one thing in one corner differently, every pass a little different from the last. His laps are driven
/// through the frames like in the game.
/// </summary>
internal sealed class TargetStage
{
    public const float Length = 5200;
    /// <summary>The slowest point in metres from the line, the radius (positive to the left), the length of the bend and the speed in the middle.</summary>
    public static readonly (float Apex, float Radius, float Arc, float Speed)[] Turns =
    [
        (620, -42, 90, 25), (1060, 150, 150, 46), (1400, -28, 85, 18.5f), (2080, 48, 55, 27), (2170, -52, 60, 29), (2750, -190, 170, 55), (3560, -65, 105, 31), (3920, 85, 110, 36), (4560, -58, 120, 29),
    ];
    /// <summary>A bend that is taken flat out, in the long straight behind the seventh corner of the list.</summary>
    private static readonly (float Apex, float Radius, float Arc) Kink = (3150, 420, 130);
    private const float Fine = 0.5f, Traction = 8.5f, Power = 400, Drag = 9e-4f, Brakes = 12, Downforce = 1.2e-3f;

    private readonly Frame _frame = new();
    private readonly double _step;
    private double _clock;
    private int _laps;
    private float _best = float.NaN, _last = float.NaN;

    /// <param name="perSecond">Pictures per second of the game.</param>
    /// <param name="change">What the game says about itself, the track and the driver.</param>
    public TargetStage(double perSecond = 60, IKnowledge? knowledge = null, Sim sim = Sim.IRacing, Func<RaceInfo, RaceInfo>? change = null)
    {
        _step = 1 / perSecond;
        Race = new RaceState(knowledge ?? NoKnowledge.Instance);
        Info = new RaceInfo
        {
            Sim = sim, Version = 1, SessionId = 1, GameBuild = "2026.12.16.02", Sessions = [new SessionItem(0, SessionKind.Practice, "Practice", double.NaN, -1)],
            Track = new TrackInfo { Key = "iracing-900", Path = "invented gp", Name = "Invented Ring", Layout = "GP", LengthMetres = Length }, PlayerCar = new PlayerCarInfo { Path = "testcar", Name = "Test Car" },
            Drivers = [new DriverEntry { CarIndex = 0, EntryId = 1, DriverId = 1001, ClassId = 1, ClassName = "GT3", CarPath = "testcar", CarName = "Test Car" }],
        };
        Info = change?.Invoke(Info) ?? Info;
        // Until the race state trusts what it sees.
        for (var until = _clock + 7; _clock < until; _clock += 0.5)
        {
            Begin();
            Race.Update(_frame, Info);
        }
    }

    public RaceState Race { get; }
    public RaceInfo Info { get; set; }
    public double Clock => _clock;
    /// <summary>Changes what the game shows before the race state sees it.</summary>
    public Action<Frame>? Edit { get; set; }

    // ---- laps ----

    /// <summary>How the coach takes every corner: as late, as fast and as early as the car can.</summary>
    /// <param name="weight">Of the car, 1 = with an almost empty tank.</param>
    public static TargetTurn[] AtTheLimit(float weight = 1)
    {
        var turns = new TargetTurn[Turns.Length];
        // The heavier car is slower in the corners, brakes earlier and gets away later.
        for (var i = 0; i < turns.Length; i++) turns[i] = new TargetTurn(Turns[i].Speed * (1 - (0.35f * (weight - 1))), float.PositiveInfinity, Turns[i].Apex - 8, Turns[i].Apex + 6, GearAt(Turns[i].Speed));
        for (var round = 0; round < 2; round++)
            for (var i = 0; i < turns.Length; i++)
            {
                turns[i] = turns[i] with { Brakes = float.PositiveInfinity };
                var speed = Simulate(turns, weight).Speed;
                // Back from the corner until the car can just do it.
                var at = (int)(turns[i].Rolls / Fine);
                while (at > 0 && Needs(speed[at], turns[i].Slowest, weight) > turns[i].Rolls - (at * Fine)) at--;
                turns[i] = turns[i] with { Brakes = at * Fine };
            }
        return turns;
    }

    /// <summary>m/s2 at full effort. The brake is let go towards the middle of the corner.</summary>
    private static float Slows(float speed, float slowest, float weight) => (Brakes + (((Downforce / weight) + Drag) * speed * speed)) * LetsGo(speed, slowest);

    private static float LetsGo(float speed, float slowest) => Math.Clamp((speed - slowest) / 4, 0.35f, 1);

    /// <summary>Metres to become so slow.</summary>
    private static float Needs(float speed, float slowest, float weight)
    {
        var metres = 0f;
        for (; speed > slowest; metres += Fine) speed = MathF.Sqrt(Math.Max(1, (speed * speed) - (2 * Fine * Slows(speed, slowest, weight))));
        return metres;
    }

    private static sbyte GearAt(float speed) => (sbyte)Math.Clamp((int)(speed / 13) + 1, 1, 6);

    /// <summary>The car, and what its driver is doing.</summary>
    private struct Car(float speed, TargetTurn before)
    {
        /// <summary>Metres too late from which on he runs wide.</summary>
        private const float Wide = 12;
        private TargetTurn _last = before;
        private bool _rolls;
        private float _effort = 1;

        public float Speed = speed;
        /// <summary>The next corner, or the one he is in.</summary>
        public int Turn;
        public bool Brakes { get; private set; }

        /// <summary>A little further on.</summary>
        /// <param name="starts">He brakes for the corner now at the latest.</param>
        /// <param name="ability">The hardest he can brake, as a share of what the car can do.</param>
        public (float Throttle, float Brake, sbyte Gear) Drive(TargetTurn[] turns, float weight, float at, float metres, bool starts, float ability = 1)
        {
            var isLast = Turn >= turns.Length;
            if (!Brakes && !_rolls && !isLast && starts) (Brakes, _effort) = (Speed > turns[Turn].Slowest, Math.Min(ability, Needs(Speed, turns[Turn].Slowest, weight) / Math.Max(1, turns[Turn].Rolls - at)));
            if (Brakes && at > turns[Turn].Rolls + Wide) turns[Turn] = turns[Turn] with { Slowest = turns[Turn].Slowest * 0.9f, Throttle = turns[Turn].Throttle + 20, Rolls = float.PositiveInfinity };
            if (Brakes && Speed <= turns[Turn].Slowest) (Brakes, _rolls) = (false, true);
            if (!isLast && !Brakes && at >= turns[Turn].Throttle) (_rolls, _last, Turn) = (false, turns[Turn], Turn + 1);
            var lifts = !Brakes && Turn < turns.Length && at >= turns[Turn].Brakes - turns[Turn].Lifts;
            var pedal = Brakes ? 0.7f * LetsGo(Speed, turns[Turn].Slowest) * _effort : 0;
            var pull = Brakes ? -Slows(Speed, turns[Turn].Slowest, weight) * _effort : _rolls ? -0.4f : lifts ? -0.8f - (Drag / weight * Speed * Speed)
                : (Math.Min(Traction, Power / weight / Speed) * (Speed < 55 ? _last.Pull : 1)) - (Drag / weight * Speed * Speed);
            var gear = _rolls ? turns[Turn].Gear : ShiftsAt(Brakes ? turns[Turn] : _last, Speed);
            Speed = MathF.Sqrt(Math.Max(1, (Speed * Speed) + (2 * pull * metres)));
            return (Brakes || _rolls || lifts ? 0 : 1, pedal, gear);
        }

        // Whoever takes a corner in a lower gear shifts later on the way out.
        private static sbyte ShiftsAt(TargetTurn turn, float speed) => (sbyte)Math.Max(turn.Gear, GearAt(speed) - (turn.Pull < 1 ? 1 : 0));
    }

    /// <summary>Drives round twice, so that the lap begins as fast as it ends.</summary>
    private static (float[] Speed, byte[] Throttle, byte[] Brake, sbyte[] Gear) Simulate(TargetTurn[] turns, float weight)
    {
        var count = (int)(Length / Fine);
        var (speed, throttle, brake, gear) = (new float[count], new byte[count], new byte[count], new sbyte[count]);
        var car = new Car(60, turns[^1]);
        for (var round = 0; round < 2; round++)
        {
            car.Turn = 0;
            var plan = (TargetTurn[])turns.Clone();
            for (var i = 0; i < count; i++)
            {
                speed[i] = car.Speed;
                var (foot, brakes, shifts) = car.Drive(plan, weight, i * Fine, Fine, car.Turn < plan.Length && i * Fine >= plan[car.Turn].Brakes);
                (throttle[i], brake[i], gear[i]) = ((byte)(foot * 255), (byte)(brakes * 255), shifts);
            }
        }
        return (speed, throttle, brake, gear);
    }

    public static TargetLap Lap(TargetTurn[] turns, float weight = 1)
    {
        var (speed, throttle, brake, gear) = Simulate(turns, weight);
        var steps = TargetLap.StepsFor(Length);
        var every = speed.Length / steps;
        // var (seconds, speeds, throttles, brakes, gears) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);  // 261226-134130 CLA
        var (seconds, speeds, throttles, brakes, gears, yaw) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new float[steps + 1]);  // 261226-134130 CLA
        double time = 0;
        for (var step = 0; step <= steps; step++)
        {
            var at = step * every % speed.Length;
            (seconds[step], speeds[step], throttles[step], brakes[step], gears[step]) = ((float)time, speed[at], throttle[at], brake[at], gear[at]);
            for (var i = at; step < steps && i < at + every; i++) time += Fine / speed[i];
            yaw[step] = speed[at] * BendAt(at * Fine);
        }
        // return new TargetLap(Length, seconds, throttles, brakes, gears) { Speed = speeds, Source = TargetSource.LapFile, Driver = "Test Driver" };  // 261226-134130 CLA
        return new TargetLap(Length, seconds, throttles, brakes, gears) { Speed = speeds, Yaw = yaw, Source = TargetSource.LapFile, Driver = "Test Driver" };  // 261226-134130 CLA
    }

    // ---- what somebody does differently in one corner; numbers from 0 ----

    /// <summary>He brakes earlier and more softly, so that he is slow enough where everybody is.</summary>
    public static TargetTurn[] BrakesEarlier(TargetTurn[] turns, int turn, float metres = 15) => With(turns, turn, turns[turn] with { Brakes = turns[turn].Brakes - metres });

    /// <summary>He brakes earlier and as hard as everybody, and rolls for the rest of the way.</summary>
    public static TargetTurn[] BrakesEarlierAsHard(TargetTurn[] turns, int turn, float metres = 15) => With(turns, turn, turns[turn] with { Brakes = turns[turn].Brakes - metres, Rolls = turns[turn].Rolls - metres });

    /// <summary>He takes his foot off so many metres before he brakes, and brakes where everybody does.</summary>
    public static TargetTurn[] LiftsEarlier(TargetTurn[] turns, int turn, float metres = 60) => With(turns, turn, turns[turn] with { Lifts = metres });

    /// <summary>He is slower in the middle, and has to brake a little earlier for it.</summary>
    public static TargetTurn[] SlowerInside(TargetTurn[] turns, int turn, float speed = 8 / 3.6f)
    {
        var slowest = turns[turn].Slowest - speed;
        return With(turns, turn, turns[turn] with { Slowest = slowest, Brakes = turns[turn].Brakes - Needs(turns[turn].Slowest, slowest, 1) });
    }

    public static TargetTurn[] ThrottleLater(TargetTurn[] turns, int turn, float metres = 20) => With(turns, turn, turns[turn] with { Throttle = turns[turn].Throttle + metres });

    /// <summary>The engine turns too fast on the way out, and he has to shift once more.</summary>
    public static TargetTurn[] LowerGear(TargetTurn[] turns, int turn) => With(turns, turn, turns[turn] with { Gear = (sbyte)(turns[turn].Gear - 1), Pull = 0.8f });

    private static TargetTurn[] With(TargetTurn[] turns, int turn, TargetTurn one)
    {
        var own = (TargetTurn[])turns.Clone();
        own[turn] = one;
        return own;
    }

    /// <summary>The same corners as a person drives them: never twice the same.</summary>
    /// <param name="spread">1 = as good drivers have it from lap to lap: five metres at the brake, three at the throttle, one kilometre per hour in the middle.</param>
    public static TargetTurn[] Human(TargetTurn[] turns, Random luck, float spread = 1) =>
    [
        .. turns.Select(turn => turn with
        {
            Slowest = turn.Slowest * (1 + (0.01f * spread * Gauss(luck))), Brakes = turn.Brakes + (5 * spread * Gauss(luck)), Rolls = turn.Rolls + (2 * spread * Gauss(luck)), Throttle = turn.Throttle + (3 * spread * Gauss(luck)),
        }),
    ];

    private static float Gauss(Random luck) => MathF.Sqrt(-2 * MathF.Log(1 - luck.NextSingle())) * MathF.Cos(MathF.Tau * luck.NextSingle());

    // ---- the game ----

    /// <summary>How the road turns, 1 / metres, positive to the left.</summary>
    private static float BendAt(float metres)
    {
        foreach (var (apex, radius, arc) in Turns.Select(turn => (turn.Apex, turn.Radius, turn.Arc)).Append(Kink))
        {
            var away = MathF.Abs(metres - apex) / arc;
            if (away < 0.75f) return Math.Clamp((0.75f - away) * 2, 0, 1) / radius;
        }
        return 0;
    }

    /// <summary>One lap from the line to the line.</summary>
    /// <param name="each">After every picture, with the metres from the line.</param>
    public void Drive(TargetLap lap, float fuel = 40, Action<float>? each = null)
    {
        var (start, before) = (_clock, lap.SpeedAt(1));
        for (; _clock < start + lap.Time; _clock += _step)
        {
            var place = lap.PlaceAt((float)(_clock - start));
            var (throttle, brake, gear) = lap.PedalsAt(place);
            Show(place, lap.SpeedAt(place), before, throttle / 255f, brake / 255f, gear, fuel, start);
            before = lap.SpeedAt(place);
            each?.Invoke(place * Length);
        }
        Finish(start + lap.Time, lap.Time);
    }

    /// <summary>One lap by a driver who brakes when he hears that he should, and by habit in the corners without a sound.</summary>
    /// <param name="late">Seconds he is behind the moment, below 0 = before it.</param>
    /// <param name="ability">How hard he can brake, as a share of what the car can do.</param>
    /// <param name="each">After every picture.</param>
    /// <returns>How he took the corners.</returns>
    public TargetTurn[] DriveByEar(TargetTurn[] turns, Func<float> late, float weight = 1, float ability = 1, float fuel = 40, Action? each = null)
    {
        var (plan, start, metres, before) = ((TargetTurn[])turns.Clone(), _clock, 0f, _speed);
        var (car, reaction, turn, began) = (new Car(_speed, turns[^1]), late(), 0, -1);
        for (; metres < Length; _clock += _step)
        {
            Show(metres / Length, car.Speed, before, _foot, _brakes, _gear, fuel, start);
            each?.Invoke();
            before = car.Speed;
            if (car.Turn != turn) (turn, reaction) = (car.Turn, late());
            var cue = Race.Target.Next;
            // The app finds exactly the corners of the list, in the same order.
            var hears = cue.Kind == CueKind.Brake && cue.Corner == car.Turn + 1;
            for (double left = _step; left > 0 && metres < Length;)
            {
                var way = Math.Min(Fine, (float)(car.Speed * left));
                var starts = car.Turn < plan.Length && (hears ? _clock + _step - left >= cue.At + reaction : metres >= plan[car.Turn].Brakes);
                if (starts && began != car.Turn) (began, plan[car.Turn]) = (car.Turn, plan[car.Turn] with { Brakes = metres });
                left -= way / car.Speed;
                (_foot, _brakes, _gear) = car.Drive(plan, weight, metres, way, starts, ability);
                metres += way;
            }
        }
        _speed = car.Speed;
        Finish(_clock, (float)(_clock - start));
        return plan;
    }

    private float _speed = 60, _foot = 1, _brakes;
    private sbyte _gear = 5;

    private void Finish(double at, float seconds)
    {
        _clock = at;
        (_laps, _last, _best) = (_laps + 1, seconds, float.MinNumber(_best, seconds));
    }

    /// <summary>One picture of the game.</summary>
    private void Show(float place, float speed, float before, float throttle, float brake, sbyte gear, float fuel, double start)
    {
        var bend = BendAt(place * Length);
        Begin();
        // The time of a lap comes a moment after the line.
        if (_clock - start > 1.6 && _laps > 0) (_frame.Cars[0].LastLap, _frame.Cars[0].BestLap) = (_last, _best);
        ref var car = ref _frame.Cars[0];
        var player = _frame.Player;
        (car.SeenAt, car.LapFraction, car.Spot, car.Outcome, car.Tyre, car.Position, car.ClassPosition) = (_clock, Math.Min(place, 0.9999999f), TrackSpot.OnTrack, CarOutcome.Running, 'D', 1, 1);
        (car.LapsCompleted, car.Lap, car.Speed) = (_laps, _laps + 1, speed);
        (player.Driving, player.Speed, player.ForwardSpeed, player.SideSpeed, player.Gear) = (true, speed, speed, 0, gear);
        (player.Throttle, player.Brake, player.Steering) = (throttle, brake, 13 * 3 * bend);
        (player.YawRate, player.LatAccel, player.LongAccel, player.VertAccel, player.Heading) = (speed * bend, speed * speed * bend, (float)((speed - before) / _step), 9.81f, 0);
        player.FuelLitres = fuel;
        _frame.Weather = WeatherSample.Unknown with { Wetness = 1, TrackTemp = 30 };
        Edit?.Invoke(_frame);
        Race.Update(_frame, Info);
    }

    private void Begin()
    {
        _frame.Clear();
        (_frame.Sim, _frame.SessionId, _frame.SessionIndex, _frame.Phase, _frame.PlayerIndex, _frame.CarCount, _frame.SessionTime, _frame.Clock) = (Info.Sim, Info.SessionId, 0, SessionPhase.Racing, 0, 1, _clock, _clock);
        _frame.Cars[0].LapsCompleted = _laps;
    }
}
