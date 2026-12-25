using System.Globalization;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Buttons;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>What was learned, kept in memory: the same one again is the next evening.</summary>
internal sealed class GarageShelf : IKnowledge
{
    private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _documents = [];

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents.GetValueOrDefault(key) as T;

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents[key] = document;
}

/// <summary>What is true about a car, and nobody in the app knows it: seconds against its best, degrees of understeer per g more than usual, and how much the rear slides. All from the values of the garage.</summary>
internal readonly record struct CarTruth(float Seconds, float Understeer = 0, float Slides = 0, FeelingPhase Where = FeelingPhase.Everywhere);

/// <summary>
/// A garage, a track and one car that is really driven: laps of a simulated driver, stretched to the time that the setup is worth. The
/// engineer watches it as in the app, with the real lab, and speaks on the clock of the session. A test, or the lab, plays the driver.
/// </summary>
internal sealed class GarageStage
{
    private const double OnTrackStep = 0.05, InGarageStep = 0.2;
    private static readonly Lazy<(float Seconds, (float Place, PlayerSample Player)[] Samples, RaceInfo Info)> Lap = new(DriveOneLap);

    private readonly Frame _frame = new();
    private readonly Random _random = new(11);
    private readonly Clock _clock = new();
    private double _time = 100, _distance = 0.02, _line = double.NaN, _showAt = double.NaN;
    private float _lastLap = float.NaN, _nextLap = float.NaN;
    private int _updates = 1, _laps;
    private RaceInfo _info;
    private bool _isLate;
    private readonly bool _isFixed;

    /// <param name="setup">The values of the garage, as the game writes them.</param>
    public GarageStage(Dictionary<string, string> setup, Sim sim = Sim.IRacing, SessionKind kind = SessionKind.Testing, Action<AppSettings>? set = null, GarageShelf? shelf = null, string car = "demogt3", ICarLibrary? cars = null, bool hears = true, bool isFixed = false, Func<CarOfManual, string>? manual = null)
    {
        (Values, _isFixed) = (setup, isFixed);
        Settings.Engineer.On = true;
        foreach (var command in new[] { CommandKind.NextTestStep, CommandKind.BetterThanBefore, CommandKind.SameAsBefore, CommandKind.WorseThanBefore, CommandKind.Confirm })
            Settings.Buttons.Always.Add(new Mapping { Input = $"Joy:wheel:{command}", Action = new ButtonAction { Kind = ActionKind.App, Command = new AppCommand(command).ToString() } });
        set?.Invoke(Settings);
        Shelf = shelf ?? new GarageShelf();
        Lab = new SetupLab(Shelf, cars ?? NoCars.Instance, RunAtOnce.Instance, _clock);
        Lab.Apply(Settings.SetupLab);
        Race = new RaceState(Shelf);
        Desk = new GarageDesk(Lab, () => Settings, cars, manual) { Hears = hears };
        Director = new Director(Line, Pits, () => Settings, Desk) { Shelf = Lab.Shelf };
        _info = Lap.Value.Info with
        {
            Sim = sim, SessionId = 1, Version = 1, GameBuild = "2026.12.16.02", EventKey = "", Sessions = [new SessionItem(0, kind, kind.ToString(), 7200, -1)], Setup = Sheet(car),
            PlayerCar = Lap.Value.Info.PlayerCar with { Path = car }, Rules = Lap.Value.Info.Rules with { FixedSetup = isFixed },
        };
        Live(8);
    }

    public AppSettings Settings { get; } = new();
    public GarageShelf Shelf { get; }
    public SetupLab Lab { get; }
    public RaceState Race { get; }
    public GarageDesk Desk { get; }
    public Director Director { get; }
    public StageLine Line { get; } = new();
    public StageDesk Pits { get; } = new();
    public double Now => _clock.Seconds;

    /// <summary>What is on the car now, by the paths of the game.</summary>
    public Dictionary<string, string> Values { get; private set; }

    /// <summary>What this setup is worth. The driver is better or worse from lap to lap, and learns.</summary>
    public Func<IReadOnlyDictionary<string, string>, CarTruth> Truth { get; init; } = static _ => default;

    /// <summary>His spread in percent of a lap, and how much of his time he still finds in the first laps of an evening.</summary>
    public double Noise { get; set; } = 0.12;
    public double Learns { get; set; } = 0.4;

    public bool Drives { get; private set; }
    public float UsualLap => Lap.Value.Seconds;

    /// <summary>Lap times as he drove them.</summary>
    public List<float> Laps { get; } = [];

    /// <summary>Turns what the game shows of the dials in the cockpit. Without it the game tells nothing about them.</summary>
    public Action<PlayerSample>? Dials { get; set; }

    /// <summary>Has the last word on what the modules of the race have found.</summary>
    public Action<RaceState>? Modules { get; set; }

    /// <summary>What he has said, by its name in Words/Data.</summary>
    public IEnumerable<string> Said => Line.Heard.Select(heard => heard.Call.Name);

    // ---- time goes on ----

    public void Live(double seconds)
    {
        for (var until = _clock.Seconds + seconds; _clock.Seconds < until;) Step(Drives ? OnTrackStep : InGarageStep);
    }

    public bool Until(Func<bool> reached, double atMost)
    {
        for (var until = _clock.Seconds + atMost; _clock.Seconds < until;)
        {
            if (reached()) return true;
            Step(Drives ? OnTrackStep : InGarageStep);
        }
        return reached();
    }

    private void Step(double step)
    {
        _time += step;
        _clock.Seconds += step;
        var truth = Drives ? Truth(Values) : default;
        if (Drives) Roll(step, truth);
        Show(truth);
        Dials?.Invoke(_frame.Player);
        Race.Update(_frame, _info);
        Modules?.Invoke(Race);
        Lab.Follow(Race);
        Line.Step(Race.Now);
        var (known, heard) = (Director.Calls.All.Count, Line.Heard.Count);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Director.Watch(Race);
        var used = GC.GetAllocatedBytesForCurrentThread() - before;
        // Whoever finds something to say builds a sentence.
        if (Director.Calls.All.Count == known && Line.Heard.Count == heard) Quiet = (Quiet.Frames + 1, Quiet.Dear + (used > 0 ? 1 : 0));
    }

    /// <summary>Frames in which he found nothing to say, and how many of them left garbage.</summary>
    public (int Frames, int Dear) Quiet { get; private set; }

    private double _lapSeconds, _wentOut;

    /// <summary>Metres per second on the way out of the pits.</summary>
    private const float LaneSpeed = 5;
    private bool IsInLane => Drives && _laps == 0 && _distance - Math.Floor(_distance) < 0.03;

    private void Roll(double step, CarTruth truth)
    {
        if (_time >= _showAt) (_lastLap, _showAt) = (_nextLap, double.NaN);
        if (_lapSeconds == 0) _lapSeconds = NextLap(truth);
        var before = _distance;
        _distance += IsInLane ? step * LaneSpeed / _info.Track.LengthMetres : step / _lapSeconds;
        if (Math.Floor(_distance) <= Math.Floor(before)) return;
        var at = _time - ((_distance - Math.Floor(_distance)) * _lapSeconds);
        if (!double.IsNaN(_line)) (_nextLap, _showAt) = ((float)(at - _line), _time + 1.6);
        if (!double.IsNaN(_line)) Laps.Add((float)(at - _line));
        _line = at;
        _laps++;
        LapEnds?.Invoke(_laps);
        _lapSeconds = NextLap(Truth(Values));
    }

    /// <summary>He has crossed the line so many times since he came out.</summary>
    public Action<int>? LapEnds { get; set; }
    /// <summary>Seconds that he throws away on the lap that begins now.</summary>
    public float Mistake { get; set; }

    private double NextLap(CarTruth truth)
    {
        var (one, two) = (_random.NextDouble(), _random.NextDouble());
        var chance = Math.Sqrt(-2 * Math.Log(1 - one)) * Math.Cos(Math.Tau * two);
        // The first lap out of the pits is on cold tyres.
        var cold = _laps == 0 ? 2.5 : _laps == 1 ? 0.8 : 0;
        var lap = UsualLap + truth.Seconds + (UsualLap * Noise / 100 * chance) + (Learns * Math.Exp(-Laps.Count / 12.0)) + cold + Mistake;
        Mistake = 0;
        return lap;
    }

    // ---- what the driver does ----

    /// <summary>Out of the garage.</summary>
    public void GoOut()
    {
        (Drives, _laps, _line, _lapSeconds, _distance, _wentOut) = (true, 0, double.NaN, 0, Math.Floor(_distance) + 0.02, _time);
        if (!_isLate) return;
        Live(8);
        ShowSetup();
    }

    /// <summary>Back to the garage with the escape key, or at the end of the lap.</summary>
    public void ComeIn()
    {
        (Drives, _lastLap, _showAt, _line) = (false, float.NaN, double.NaN, double.NaN);
        Live(1);
    }

    /// <summary>The game begins its next session, and he sits in the garage.</summary>
    public void NextSession()
    {
        ComeIn();
        _info = _info with { SessionId = _info.SessionId + 1, Version = _info.Version + 1 };
        _time = 100;
        Live(8);
    }

    /// <summary>He changes something in the garage. In LMU the game shows it only after he has left the garage.</summary>
    public void Change(params (string Path, string Value)[] changes)
    {
        Values = new Dictionary<string, string>(Values);
        foreach (var (path, value) in changes) Values[path] = value;
        if (_info.Sim == Sim.LeMansUltimate) _isLate = true;
        else ShowSetup();
    }

    /// <summary>Another complete setup.</summary>
    public void Load(Dictionary<string, string> values)
    {
        Values = values;
        ShowSetup();
    }

    private void ShowSetup()
    {
        _isLate = false;
        _updates++;
        _info = _info with { Setup = Sheet(_info.PlayerCar.Path), Version = _info.Version + 1 };
        Live(1);
    }

    private SetupSheet Sheet(string car) => new(car, "evening", _updates, new Dictionary<string, string>(Values)) { Origin = _isFixed ? SetupOrigin.Series : SetupOrigin.Unknown };

    /// <summary>What the driver says into the button, as a recogniser writes it. True when the engineer took it without a brain.</summary>
    public bool Tell(string words)
    {
        Director.BeginsToSpeak(Race);
        // Pressing the button silences him, and then the driver needs his time to speak.
        Line.Stop();
        Line.Listening = true;
        Live(0.6 + (0.3 * words.Split(' ').Length));
        Line.Listening = false;
        var language = Languages.Parse(Settings.Engineer.Language);
        return Director.Handle(Hearing.Understand(words, language) with { Car = GarageWords.Read(words, language) }, Race);
    }

    /// <summary>The driver has said on the page that the setup is his own.</summary>
    public void IsOwn()
    {
        Lab.SetupIsFrom(SetupOrigin.Own);
        Live(2);
    }

    /// <summary>A button on the wheel. The lab gets what the engineer does not want.</summary>
    public void Press(CommandKind command)
    {
        var word = new AppCommand(command);
        if (Desk.TakesButtons || command is CommandKind.Confirm or CommandKind.Dismiss) Director.Handle(word, Race);
        else Lab.Handle(word);
    }

    // ---- what the game shows ----

    private void Show(CarTruth truth)
    {
        var frame = _frame;
        frame.Clear();
        (frame.Sim, frame.SessionId, frame.SessionIndex, frame.SessionTime, frame.Clock, frame.LapLimit) = (_info.Sim, _info.SessionId, 0, _time, _clock.Seconds, -1);
        (frame.Phase, frame.Weather, frame.TimeRemaining, frame.PlayerIndex, frame.CarCount) = (SessionPhase.Racing, WeatherSample.Unknown with { Wetness = 1, Rain = 0, TrackTemp = 30, AirTemp = 22 }, 7200 - _time, 0, 1);
        var place = (float)(_distance - Math.Floor(_distance));
        var stretch = (float)(_lapSeconds > 0 ? _lapSeconds / UsualLap : 1);
        var player = frame.Player;
        var isInLane = IsInLane;
        if (Drives && isInLane) Manoeuvre(player, _time - _wentOut);
        else if (Drives) CopyLap(player, place, stretch, truth);
        frame.Cars[0] = CarSample.Unknown with
        {
            Spot = !Drives ? TrackSpot.PitStall : isInLane ? TrackSpot.PitLane : TrackSpot.OnTrack, OnPitRoad = !Drives || isInLane, SeenAt = _time, LapFraction = place,
            LapsCompleted = (int)Math.Floor(_distance), Lap = (int)Math.Floor(_distance) + 1, LastLap = _lastLap, Tyre = 'D', Speed = Drives ? player.Speed : 0, Gear = player.Gear, Rpm = player.Rpm,
        };
        (player.Driving, player.InGarage, player.InPitStall, player.FuelLitres, player.Beside) = (Drives, !Drives, !Drives, 50, SideBySide.Clear);
    }

    /// <summary>Out of the box and into the lane, slowly: where the tyres do not slip the app learns how far the wheel turns the car.</summary>
    private static void Manoeuvre(PlayerSample to, double since)
    {
        const float speed = LaneSpeed, turning = 0.25f, toRear = 1.5f, ratio = 13, wheelbase = 3.1f;
        var yaw = since switch { > 0.5 and < 2.5 => turning, > 3 and < 5 => -turning, _ => 0 };
        (to.Speed, to.ForwardSpeed, to.YawRate, to.SideSpeed, to.Steering, to.SteeringLock, to.LatAccel, to.LongAccel, to.VertAccel, to.Throttle, to.Brake, to.Gear) = (speed, speed, yaw, toRear * yaw, ratio * wheelbase * yaw / speed, 7.8f, speed * yaw, 0, 9.81f, 0.2f, 0, 1);
    }

    private static void CopyLap(PlayerSample to, float place, float stretch, CarTruth truth)
    {
        var samples = Lap.Value.Samples;
        var (low, high) = (0, samples.Length - 1);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (samples[middle].Place < place) low = middle + 1;
            else high = middle;
        }
        const float ratio = 13f, gravity = 9.81f;
        var from = samples[low].Player;
        (to.Throttle, to.Brake, to.Gear, to.Rpm, to.SteeringLock, to.Heading, to.VertAccel, to.AbsActive) = (from.Throttle, from.Brake, from.Gear, from.Rpm, from.SteeringLock, from.Heading, from.VertAccel, from.AbsActive);
        (to.Speed, to.ForwardSpeed, to.YawRate) = (from.Speed / stretch, from.ForwardSpeed / stretch, from.YawRate / stretch);
        (to.LatAccel, to.LongAccel, to.SideSpeed) = (from.LatAccel / stretch / stretch, from.LongAccel / stretch / stretch, from.SideSpeed / stretch);
        var isHere = truth.Where switch { FeelingPhase.Exit => from.Throttle > 0.4f, FeelingPhase.Entry or FeelingPhase.Braking => from.Brake > 0 || from.Throttle < 0.1f, FeelingPhase.Middle => from.Throttle is < 0.6f and > 0.05f, _ => true };
        var g = to.LatAccel / gravity;
        to.Steering = from.Steering + (isHere ? ratio * truth.Understeer * MathF.PI / 180 * g : 0);
        if (isHere && truth.Slides > 0 && MathF.Abs(g) > 0.8f) to.SideSpeed -= MathF.Sign(g) * truth.Slides * to.Speed;
    }

    /// <summary>The second lap of a simulated driver who is alone on the track.</summary>
    private static (float, (float, PlayerSample)[], RaceInfo) DriveOneLap()
    {
        var truth = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gt3, 1)], Player = 0, Noise = 0, Formation = 10, Incidents = [], Plants = [] });
        var (samples, from, until) = (new List<(float, PlayerSample)>(), double.NaN, double.NaN);
        var frame = new Frame();
        while (double.IsNaN(until)) truth.RunUntil(truth.Time + 10, 0.05, frame, seen =>
        {
            var car = seen.PlayerCar;
            if (car.LapsCompleted == 2 && double.IsNaN(from)) from = seen.SessionTime;
            if (car.LapsCompleted == 3 && double.IsNaN(until)) until = seen.SessionTime;
            if (car.LapsCompleted != 2) return;
            var player = seen.Player;
            samples.Add((car.LapFraction, new PlayerSample
            {
                Throttle = player.Throttle, Brake = player.Brake, Gear = car.Gear, Rpm = car.Rpm, SteeringLock = player.SteeringLock, Heading = player.Heading, VertAccel = player.VertAccel, AbsActive = player.AbsActive, Speed = player.Speed,
                ForwardSpeed = player.ForwardSpeed, YawRate = player.YawRate, LatAccel = player.LatAccel, LongAccel = player.LongAccel, SideSpeed = player.SideSpeed, Steering = player.Steering,
            }));
        });
        return ((float)(until - from), [.. samples], truth.Info);
    }

    /// <summary>The number in a value of the garage.</summary>
    public static float NumberOf(string value)
    {
        var end = value.TakeWhile((letter, at) => char.IsAsciiDigit(letter) || letter == '.' || (at == 0 && letter is '-' or '+')).Count();
        return float.Parse(value.AsSpan(0, end), CultureInfo.InvariantCulture);
    }

    /// <summary>Steady seconds that only this stage moves.</summary>
    private sealed class Clock : TimeProvider
    {
        private static readonly DateTimeOffset Begin = new(2026, 12, 20, 19, 0, 0, TimeSpan.Zero);
        public double Seconds { get; set; } = 1000;
        public override DateTimeOffset GetUtcNow() => Begin.AddSeconds(Seconds);
        public override long GetTimestamp() => (long)(Seconds * TimestampFrequency);
    }
}

/// <summary>Setups as the games write them, with invented values.</summary>
internal static class GarageSetups
{
    public static Dictionary<string, string> Gt3() => new()
    {
        ["TiresAero/TireType/TireType"] = "Dry", ["TiresAero/LeftFront/StartingPressure"] = "138 kPa", ["TiresAero/RightFront/StartingPressure"] = "138 kPa", ["TiresAero/AeroBalanceCalc/RearWingAngle"] = "7 degrees",
        ["Chassis/FrontBrakes/ArbBlades"] = "4", ["Chassis/FrontBrakes/TotalToeIn"] = "-1.2 mm", ["Chassis/LeftFront/RideHeight"] = "50.0 mm", ["Chassis/RightFront/RideHeight"] = "50.0 mm", ["Chassis/LeftFront/BumpRubberGap"] = "15 mm",
        ["Chassis/RightFront/BumpRubberGap"] = "15 mm", ["Chassis/LeftFront/SpringRate"] = "230 N/mm", ["Chassis/RightFront/SpringRate"] = "230 N/mm", ["Chassis/LeftFront/Camber"] = "-3.5 deg", ["Chassis/RightFront/Camber"] = "-3.5 deg",
        ["Chassis/LeftRear/RideHeight"] = "66.0 mm", ["Chassis/RightRear/RideHeight"] = "66.0 mm", ["Chassis/LeftRear/BumpRubberGap"] = "20 mm", ["Chassis/RightRear/BumpRubberGap"] = "20 mm", ["Chassis/LeftRear/SpringRate"] = "200 N/mm",
        ["Chassis/RightRear/SpringRate"] = "200 N/mm", ["Chassis/LeftRear/Camber"] = "-2.8 deg", ["Chassis/RightRear/Camber"] = "-2.8 deg", ["Chassis/Rear/FuelLevel"] = "50.0 L", ["Chassis/Rear/ArbBlades"] = "3",
        ["Chassis/Rear/RearWingAngle"] = "7 degrees", ["Chassis/InCarAdjustments/BrakePressureBias"] = "52.50%", ["Chassis/InCarAdjustments/AbsSetting"] = "5 (ABS)", ["Chassis/InCarAdjustments/TcSetting"] = "4 (TC)",
        ["Chassis/GearsDifferential/DiffPreload"] = "100 Nm", ["Dampers/FrontDampers/LowSpeedCompressionDamping"] = "6 clicks", ["Dampers/RearDampers/LowSpeedReboundDamping"] = "7 clicks",
    };

    /// <summary>Of a prototype, which only shows its ride heights.</summary>
    public static Dictionary<string, string> Prototype() => new()
    {
        ["TiresAero/AeroSettings/RearWingAngle"] = "8 deg", ["Chassis/Front/HeaveSpring"] = "180 N/mm", ["Chassis/Front/HeavePerchOffset"] = "-10.5 mm", ["Chassis/Front/ArbSize"] = "Medium", ["Chassis/Front/ArbBlades"] = "3",
        ["Chassis/Front/PushrodLengthOffset"] = "-30.0 mm", ["Chassis/LeftFront/RideHeight"] = "30.2 mm", ["Chassis/RightFront/RideHeight"] = "30.2 mm", ["Chassis/LeftRear/RideHeight"] = "48.8 mm", ["Chassis/RightRear/RideHeight"] = "48.8 mm",
        ["Chassis/LeftRear/SpringRate"] = "160 N/mm", ["Chassis/RightRear/SpringRate"] = "160 N/mm", ["Chassis/Rear/ThirdSpring"] = "450 N/mm", ["Chassis/Rear/ArbBlades"] = "2", ["Chassis/Rear/PushrodLengthOffset"] = "-24.0 mm",
        ["BrakesDriveUnit/BrakeSpec/BrakePressureBias"] = "47.50%", ["BrakesDriveUnit/Fuel/FuelLevel"] = "58.0 L", ["BrakesDriveUnit/TractionControl/TractionControlGain"] = "4 (TCLAT)", ["BrakesDriveUnit/RearDiffSpec/Preload"] = "75 Nm",
    };

    /// <summary>Which lines of the garage a name on the card means on this car.</summary>
    public static IReadOnlyList<string> PathsOf(string name, IReadOnlyDictionary<string, string> car) => [.. PathsOf(name).Where(car.ContainsKey)];

    private static string[] PathsOf(string name) => name switch
    {
        "Front anti-roll bar" => ["Chassis/FrontBrakes/ArbBlades", "Chassis/Front/ArbBlades"], "Rear anti-roll bar" => ["Chassis/Rear/ArbBlades"],
        "Rear wing" => ["Chassis/Rear/RearWingAngle", "TiresAero/AeroBalanceCalc/RearWingAngle", "TiresAero/AeroSettings/RearWingAngle"], "Front heave spring" => ["Chassis/Front/HeaveSpring"], "Rear third spring" => ["Chassis/Rear/ThirdSpring"],
        "Front pushrod" => ["Chassis/Front/PushrodLengthOffset", "Chassis/LeftFront/RideHeight", "Chassis/RightFront/RideHeight"], "Rear pushrod" => ["Chassis/Rear/PushrodLengthOffset", "Chassis/LeftRear/RideHeight", "Chassis/RightRear/RideHeight"],
        "Front ride height" => ["Chassis/LeftFront/RideHeight", "Chassis/RightFront/RideHeight"], "Rear ride height" => ["Chassis/LeftRear/RideHeight", "Chassis/RightRear/RideHeight"], "Front spring" => ["Chassis/LeftFront/SpringRate", "Chassis/RightFront/SpringRate"],
        "Rear spring" => ["Chassis/LeftRear/SpringRate", "Chassis/RightRear/SpringRate"], "Differential preload" => ["Chassis/GearsDifferential/DiffPreload", "BrakesDriveUnit/RearDiffSpec/Preload"], "Brake bias" => ["Chassis/InCarAdjustments/BrakePressureBias", "BrakesDriveUnit/BrakeSpec/BrakePressureBias"],
        "Front camber" => ["Chassis/LeftFront/Camber", "Chassis/RightFront/Camber"], "Rear camber" => ["Chassis/LeftRear/Camber", "Chassis/RightRear/Camber"], "Front toe-in" or "Front toe" => ["Chassis/FrontBrakes/TotalToeIn"], "Fuel" => ["Chassis/Rear/FuelLevel"],
        _ => [],
    };
}
