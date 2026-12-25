using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>How the player drove one corner once. Seconds, metres, m/s, degrees. NaN = could not be measured.</summary>
public sealed record CornerPass
{
    /// <summary>Our own count, here and in everything below: see <see cref="Race.Corner.Number"/> for what to show or say.</summary>
    public int Corner { get; init; }
    public int Lap { get; init; }
    /// <summary>Time from the middle of the straight before to the middle of the straight after.</summary>
    public float Time { get; init; }
    /// <summary>
    /// Time lost against the driver's own best clean pass of this session on the same kind of tyre, as wet, and with a tank as
    /// full; below 0 when he was quicker, for example in a tow. NaN until there are three clean ones, and behind the safety car.
    /// </summary>
    public float Lost { get; init; }
    public float EntrySpeed { get; init; }
    public float ApexSpeed { get; init; }
    /// <summary>Lap fraction of the slowest point.</summary>
    public float SlowestAt { get; init; } = float.NaN;
    /// <summary>Gear at the slowest point.</summary>
    public sbyte Gear { get; init; } = sbyte.MinValue;
    public float ExitSpeed { get; init; }
    /// <summary>Metres before the corner entry where braking began. Below 0 when he braked only behind it.</summary>
    public float BrakePoint { get; init; }
    public float PeakBrake { get; init; }
    /// <summary>Share of the way from turn-in to the slowest point with the brake still on.</summary>
    public float TrailBraking { get; init; }
    /// <summary>Metres after the slowest point where the throttle opened. NaN when the foot never left it.</summary>
    public float ThrottlePoint { get; init; }
    public float CoastSeconds { get; init; }
    /// <summary>Steering beyond what the car needed, front slip minus rear slip, by phase. Positive = understeer.</summary>
    public float BalanceEntry { get; init; }
    public float BalanceMiddle { get; init; }
    public float BalanceExit { get; init; }
    /// <summary>Seconds with the front tyres turned past their best angle, and how many degrees past it on average in this time, NaN when it never was.</summary>
    public float FrontOverSlip { get; init; }
    public float FrontOverAngle { get; init; } = float.NaN;
    public float SlideSeconds { get; init; }
    public float KerbSeconds { get; init; }
    public float AbsSeconds { get; init; }
    public float TractionControlSeconds { get; init; }
    /// <summary>Another car was close enough to change the line.</summary>
    public bool Traffic { get; init; }
}

public enum SlideCause : byte { Unknown, Power, Braking, LiftOff, Kerb }

/// <summary>The rear stepped out and was caught, or not.</summary>
/// <param name="Clock">See <see cref="RaceState.Now"/>.</param>
/// <param name="Corner">0 on a straight.</param>
/// <param name="PeakAngle">Largest slip angle of the rear axle in degrees.</param>
public readonly record struct Slide(double Clock, int Lap, float Fraction, int Corner, SlideCause Cause, float Seconds, float PeakAngle, bool Spin);

/// <summary>A corner over many passes: what is normal for this driver, and what is worth talking about. From clean passes, if there are any.</summary>
/// <param name="Spread">Like a standard deviation, in seconds; BrakePointSpread the same in metres. NaN with fewer than three passes.</param>
/// <param name="TypicalLoss">Seconds between his typical and his best pass.</param>
/// <param name="Balance">Degrees in the middle of the corner; positive = understeer.</param>
public sealed record CornerSummary(int Corner, int Passes, float TypicalTime, float BestTime, float Spread, float TypicalLoss, float BrakePointSpread, int Slides, float Balance);

/// <summary>Is the car hurt? Free laps before and after the last contact compared: top speed, and the steering needed to go straight.</summary>
/// <param name="SinceLap">Lap of the contact, -1 when there was none: then everything is unknown.</param>
/// <param name="Laps">Free laps since then that can be compared with laps before. From three on there is an answer.</param>
/// <param name="TopSpeedLoss">m/s at the end of the longest straight that could be compared; less than about 0.6 counts as none.</param>
/// <param name="Pull">Degrees of the steering wheel that are needed to go straight, compared with before; less than about 1 counts as none. NaN on a track without a real straight.</param>
/// <param name="SecondsPerLap">What the lost speed costs, estimated from a normal lap as if the car had more drag. NaN when it cannot be told.</param>
public readonly record struct CarCheck(int SinceLap, int Laps, float TopSpeedLoss, float Pull, float SecondsPerLap, Trust Trust)
{
    public static readonly CarCheck Unknown = new(-1, 0, float.NaN, float.NaN, float.NaN, Trust.Unknown);
}

/// <summary>One whole lap in a few numbers. NaN = could not be measured.</summary>
/// <param name="FullThrottle">Share of the lap time from 0 to 1, like Braking and Coasting (neither pedal).</param>
/// <param name="Balance">Degrees near the limit, mean of the lap; positive = understeer.</param>
/// <param name="FrontOverSlip">Seconds with the front tyres turned past their best angle.</param>
public sealed record LapDriving(int Lap, float Time, float FullThrottle, float Braking, float Coasting, float Balance, float SlideSeconds, int Slides, float FrontOverSlip, float KerbSeconds,
    float AbsSeconds, float TractionControlSeconds, float FuelUsed);

/// <summary>
/// Reads the driving out of steering, pedals, speed and rotation. The steering ratio and the car's centre are measured in
/// the pit lane, where tyres do not slip; until then the angles stay unknown. What happens now is worked out on every frame;
/// a whole lap is looked at in the background when it is over.
/// </summary>
public sealed class DrivingAnalysis(RaceState race) : RaceModule(race)
{
    /// <summary>Metres between the axles of a car we have no manual for: then angles are estimates.</summary>
    private const float UsualWheelbase = 2.75f;
    private const int MostSlides = 200, MostPasses = 100, FewestPasses = 3;
    /// <summary>Samples before a lap that belong to its first corner.</summary>
    private const int BeforeTheLap = 1500;
    /// <summary>Seconds between two looks at the other cars, and after which the last corner of a lap is no longer waited for.</summary>
    private const double LookEvery = 0.1, LongestWait = 25;
    /// <summary>Seconds after a slide in which a slow car may still be a spinning one.</summary>
    private const double AfterASlide = 10;
    /// <summary>Seconds of balance near the limit that are enough for a number.</summary>
    private const float EnoughSeconds = 5;

    private readonly DrivingCalibration _calibration = new();
    private readonly DrivingSlides _slideWatch = new();
    private readonly DrivingHealth _health = new();
    private readonly List<Slide> _slides = [];
    private readonly List<(double From, double Until)> _slideTimes = [];
    private readonly Dictionary<int, List<Drive>> _drives = [];
    private readonly (float Sum, float Seconds)[] _balance = new (float, float)[3];
    private int[] _rearSlip = new int[3 * DrivingReview.SlipSteps];
    private DrivingTyreCurve _dry = new(), _wet = new();
    private SlipRuler _ruler;
    private float[] _cuts = [], _watched = [];
    private LapRecord? _waiting;
    private double _waitingSince, _nextLook, _takenAt, _kerbAt, _slidAt;
    private float _weight, _lowest, _deepest;
    private SmoothMotion _motion = new(DrivingReview.Cutoff);
    private int _version = -1;
    private long _seen;
    private bool _knowsGround;
    private SetupSheet? _setup;
    /// <summary>How the steering was set when it was measured, in the words of the setup. Empty when the setup does not say it.</summary>
    private string _steeringSet = "";

    /// <param name="IsClean">Says what the driver can do here.</param>
    private readonly record struct Drive(CornerPass Pass, DrivingConditions On, bool IsClean);
    private DrivingConditions _now;

    /// <summary>Angles can be trusted for this car.</summary>
    public bool Calibrated => _calibration.IsDone;
    /// <summary>Slip angle of the rear and front axle now, degrees, positive = normal cornering. NaN until calibrated.</summary>
    public float RearSlip { get; private set; } = float.NaN;
    public float FrontSlip { get; private set; } = float.NaN;
    public bool OnKerb { get; private set; }
    /// <summary>The floor touches the ground now. Only a hard hit while the car is as low as it ever gets counts.</summary>
    public bool Bottoming { get; private set; }
    public LapDriving? LastLap { get; private set; }
    /// <summary>The fastest clean lap of the session.</summary>
    public LapDriving? BestLap { get; private set; }
    /// <summary>
    /// Corner passes of the last finished lap in driving order. The last corner ends half way down the next straight, so they come
    /// some seconds after the line: LapAnalysed is raised then.
    /// </summary>
    public IReadOnlyList<CornerPass> LastPasses { get; private set; } = [];
    /// <summary>Every corner of the track seen over the session, in conditions like now.</summary>
    public IReadOnlyList<CornerSummary> Corners { get; private set; } = [];
    /// <summary>Slides of the session, oldest first, at most the last 200.</summary>
    public IReadOnlyList<Slide> Slides => _slides;

    public CarCheck Health => _health.Check;

    /// <summary>The rear slides now.</summary>
    internal bool Sliding => _slideWatch.IsOn;
    /// <summary>Another car is close enough to change the line, and one ahead is close enough to take the wind away.</summary>
    internal bool InTraffic { get; private set; }
    internal bool InTow { get; private set; }

    /// <summary>
    /// Front slip angle in degrees at which this car grips best in this speed range, learned on a track as dry or wet as now. Unknown
    /// until the force has been seen to fall behind the peak.
    /// </summary>
    public Reading BestFrontSlip(CornerSpeed speed) => AsReading((Race.Track.IsWet ? _wet : _dry).Best(speed));

    private DrivingTyreCurve CurveOf(in LapRecord lap) => TrackModel.Wet(lap.Wetness, lap.Tyre) ? _wet : _dry;

    /// <summary>Balance over the session for one speed range, degrees; positive = understeer.</summary>
    public Reading Balance(CornerSpeed speed) => _balance[(int)speed] is { Seconds: >= EnoughSeconds } known ? AsReading(known.Sum / known.Seconds) : Reading.Unknown;

    /// <summary>Without the wheelbase from the car's manual an angle is only an estimate.</summary>
    private Reading AsReading(float degrees) => Info.PlayerCar.Wheelbase > 0 ? Reading.Measured(degrees) : Reading.Estimated(degrees);

    /// <summary>
    /// Seconds per lap the player loses in each twentieth of the lap against the class (or one car), from the pace curves
    /// of both. Length 20, empty when unknown.
    /// </summary>
    public IReadOnlyList<float> LossBySection(int againstCar = -1)
    {
        const int sections = 20, cells = PaceCurves.Cells / sections;
        if (Info.Driver(Race.Me) is not { } me) return [];
        var mine = Race.Curves.CellTimes(Race.Me);
        var other = againstCar >= 0 ? Race.Curves.CellTimes(againstCar) : Race.Curves.ClassCellTimes(me.ClassId);
        if (mine.IsEmpty || other.IsEmpty) return [];
        var lost = new float[sections];
        for (var i = 0; i < sections * cells; i++) lost[i / cells] += mine[i] - other[i];
        return lost;
    }

    // ---- a session begins and ends ----

    public override void Reset()
    {
        _calibration.Reset();
        _slideWatch.Reset();
        _health.Reset();
        _slides.Clear();
        _slideTimes.Clear();
        _drives.Clear();
        Array.Clear(_balance);
        (_rearSlip, _dry, _wet) = (new int[3 * DrivingReview.SlipSteps], new DrivingTyreCurve(), new DrivingTyreCurve());
        (LastLap, BestLap, LastPasses, Corners) = (null, null, [], []);
        (_waiting, _version, _knowsGround, _seen, _setup, _steeringSet) = (null, -1, false, Race.Events.LastNumber, null, "");
        (_nextLook, _takenAt, _kerbAt, _slidAt, _lowest, _deepest, _weight) = (0, double.NaN, double.NaN, double.NaN, float.PositiveInfinity, float.NegativeInfinity, float.NaN);
        Rest();
        Measure();
    }

    private KnowledgeKey SlipKey => new("slip", Info.Sim, Car: Info.PlayerCar.Path);

    public override void Begin()
    {
        if (Info.PlayerCar.Path.Length > 0 && Race.Knowledge.Load(SlipKey, DrivingJson.Default.SlipDocument) is { SlowTurns: not null } known)
        {
            _calibration.Reset(known.SlowTurns);
            _steeringSet = known.Steering ?? "";
            if (known.RearSlip?.Length == _rearSlip.Length) _rearSlip = [.. known.RearSlip];
            (_dry, _wet) = (new DrivingTyreCurve(known.DryCount, known.DryForce), new DrivingTyreCurve(known.WetCount, known.WetForce));
            // New tyres may have come with it.
            if (GameUpdate.Between(Info.Sim, known.GameBuild, Info.GameBuild))
            {
                _dry.Doubt();
                _wet.Doubt();
            }
            _slideWatch.Learn(_rearSlip);
        }
        Measure();
    }

    public override void Store()
    {
        if (Info.PlayerCar.Path.Length == 0 || (_calibration.Turns.Count == 0 && LastLap is null)) return;
        // Old readings make room for new ones, or a driver could not change any more.
        var many = (_rearSlip.Sum() / 100_000) + 1;
        int[] rearSlip = [.. _rearSlip.Select(count => count / many)];
        var known = new SlipDocument([.. _calibration.Turns], _steeringSet, rearSlip, Rounded(_dry.Count), Rounded(_dry.Force), Rounded(_wet.Count), Rounded(_wet.Force)) { GameBuild = Info.GameBuild };
        Race.Knowledge.Save(SlipKey, known, DrivingJson.Default.SlipDocument);

        static float[] Rounded(float[] values) => [.. values.Select(value => MathF.Round(value, 1))];
    }

    private void Measure()
    {
        var wheelbase = Info.PlayerCar.Wheelbase > 0 ? Info.PlayerCar.Wheelbase : UsualWheelbase;
        // Where nothing was measured yet the middle of the car is a good guess for its centre: enough to notice a slide.
        _ruler = Calibrated ? new SlipRuler(_calibration.Result.ToRear, _calibration.Result.Steering, wheelbase) : new SlipRuler(wheelbase / 2, float.NaN, wheelbase);
    }

    /// <summary>Some cars have another steering ratio in every setup: then the old measurement gives wrong angles, and it is measured again.</summary>
    private void LookAtTheSetup()
    {
        _setup = Info.Setup;
        var set = _setup?.Values.FirstOrDefault(value => value.Key[(value.Key.LastIndexOf('/') + 1)..] is "SteeringRatio" or "SteeringPinion" or "SteerLock").Value ?? "";
        if (set.Length == 0 || set == _steeringSet) return;
        if (_steeringSet.Length > 0) _calibration.Reset();
        _steeringSet = set;
        Measure();
    }

    // ---- now ----

    public override void Update()
    {
        var track = Race.Track;
        if (!ReferenceEquals(Info.Setup, _setup)) LookAtTheSetup();
        TakeEvents();
        if (float.IsNaN(track.Here)) Rest();
        else
        {
            LookAtTheGround(Frame.Player);
            if (Race.Now >= _nextLook) LookAround();
            if (track.Trace.Count > 0 && track.Trace.Last.Time != _takenAt) Feel(track.Trace.Last);
        }
        if (_version != track.Version && track is { Ready: true, Pace: { } pace }) Divide(track.Corners, pace);
        if (_waiting is { } lap && IsComplete()) Review(lap);
    }

    private void Rest()
    {
        (RearSlip, FrontSlip) = (float.NaN, float.NaN);
        _motion.Stop();
        OnKerb = Bottoming = InTraffic = InTow = false;
    }

    private void Feel(in TraceSample sample)
    {
        _takenAt = sample.Time;
        if (_calibration.Take(sample, Frame.Player.LatAccel, Race.Now - _slidAt < AfterASlide)) Measure();
        _motion.Take(sample);
        var rear = _ruler.Rear(_motion.Forward, _motion.Side, _motion.Yaw);
        if (Sliding) _slidAt = Race.Now;
        (RearSlip, FrontSlip) = Calibrated ? (rear, _ruler.Front(_motion.Forward, _motion.Side, _motion.Yaw, _motion.Steering)) : (float.NaN, float.NaN);
        if (!_slideWatch.Take(sample, rear, _motion.Steering, _motion.Yaw, out var slide)) return;
        if (_slides.Count == MostSlides) _slides.RemoveAt(0);
        _slides.Add(new Slide(Race.Now - (sample.Time - slide.From), Frame.PlayerCar.Lap - (slide.Place > sample.Place + 0.5f ? 1 : 0), slide.Place, CornerOf(slide.Place), slide.Cause,
            (float)(slide.Until - slide.From), slide.Peak, slide.Spin));
        if (_slideTimes.Count == MostSlides) _slideTimes.RemoveAt(0);
        _slideTimes.Add((slide.From, slide.Until));
    }

    private int CornerOf(float place) => Race.Track.CornerAt(place)?.Number ?? 0;

    private void LookAtTheGround(PlayerSample player)
    {
        OnKerb = false;
        foreach (var ground in player.Ground)
        {
            _knowsGround |= ground != GroundKind.Unknown;
            OnKerb |= ground == GroundKind.Kerb;
        }
        if (OnKerb) _kerbAt = Race.Now;
        LookAtTheFloor(player);
    }

    /// <summary>
    /// iRacing does not tell the height of the car while it runs, but how far its springs are pressed. A hit alone can be a
    /// bump and a low car alone a fast one: both together are the floor.
    /// </summary>
    private void LookAtTheFloor(PlayerSample player)
    {
        const float hit = 14.7f, near = 0.003f, fast = 20;
        const double landing = 0.3;
        var up = player.VertAccel;
        if (player.HasFastData)
            foreach (var slice in player.FastVertAccel)
                if (MathF.Abs(slice - _weight) > MathF.Abs(up - _weight)) up = slice;
        Bottoming = false;
        if (float.IsNaN(_weight)) _weight = player.VertAccel;
        // A kerb and the landing behind it press the springs deeper than any road: whoever learned from them would not notice the floor again.
        if (!(player.Speed > fast) || float.IsNaN(up) || Race.Now - _kerbAt < landing) return;
        var isLow = false;
        for (var axle = 0; axle < 2; axle++)
        {
            var (left, right) = (axle * 2, (axle * 2) + 1);
            var heave = axle == 0 ? player.FrontHeaveDeflection : player.RearHeaveDeflection;
            var pressed = float.IsNaN(heave) ? (player.ShockDeflection[left] + player.ShockDeflection[right]) / 2 : heave;
            var height = Math.Min(player.RideHeight[left], player.RideHeight[right]);
            if (height < _lowest) _lowest = height;
            if (float.IsNaN(height) && pressed > _deepest) _deepest = pressed;
            isLow |= height < _lowest + near || (float.IsNaN(height) && pressed > _deepest - near);
        }
        Bottoming = isLow && MathF.Abs(up - _weight) > hit;
        _weight += (player.VertAccel - _weight) * 0.05f;
    }

    private void LookAround()
    {
        const float tow = 2, close = 1.5f, beside = 8;
        _nextLook = Race.Now + LookEvery;
        InTraffic = InTow = false;
        ref readonly var me = ref Frame.PlayerCar;
        if (me.OnPitRoad || !(Race.Track.Length > 0)) return;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var other = ref Frame.Cars[car];
            if (car == Race.Me || !other.InWorld || other.OnPitRoad || Frame.SessionTime - other.SeenAt > 1) continue;
            var ahead = other.LapFraction - Race.Track.Here;
            ahead = (ahead - MathF.Round(ahead)) * Race.Track.Length;
            InTraffic |= ahead > -beside && ahead < Math.Max(beside, Frame.Player.Speed * close);
            InTow |= ahead > -beside && ahead < Frame.Player.Speed * tow;
        }
    }

    private void TakeEvents()
    {
        for (var i = 0; i < Frame.ReportCount; i++)
        {
            ref readonly var report = ref Frame.Reports[i];
            var isContact = report.Kind is GameReportKind.Contact or GameReportKind.Damage
                || (report.Kind == GameReportKind.Incident && report.Cause is IncidentCause.CarContact or IncidentCause.WallContact);
            if (isContact && Race.Me >= 0 && (report.Car == Race.Me || report.Other == Race.Me)) _health.Contact(Frame.PlayerCar.Lap);
        }
        while (Race.Events.TryNext(ref _seen, out var happened))
        {
            if (happened.Car != Race.Me || Race.Me < 0) continue;
            if (happened.Kind == RaceEventKind.PitExited && happened.Before >= 2) _health.Stopped();
            if (happened.Kind == RaceEventKind.LapCompleted && Race.Laps[Race.Me].All is [.., var lap]) (_waiting, _waitingSince) = (lap, Race.Now);
        }
    }

    // ---- a lap is over ----

    /// <summary>The sections stay where they are for the whole session, or their times could not be compared.</summary>
    private void Divide(IReadOnlyList<Corner> corners, TrackPace pace)
    {
        _version = Race.Track.Version;
        _drives.Clear();
        (LastPasses, Corners) = ([], []);
        _cuts = Race.Track.Cuts();
        for (var i = 0; i < _slides.Count; i++) _slides[i] = _slides[i] with { Corner = CornerOf(_slides[i].Fraction) };
        // A little before the usual braking point, where he still has his foot down on every lap.
        const float metres = 40;
        _watched = [.. pace.LongestStraights(corners, DrivingHealth.Places, 4).Select(brakes => brakes - (metres / Race.Track.Length)).Select(place => place - MathF.Floor(place))];
        _health.Move();
    }

    private bool IsComplete()
    {
        var waited = Race.Now - _waitingSince;
        // This very lap may be the one that makes the corners known.
        if (_version != Race.Track.Version || _cuts.Length == 0) return waited > 3;
        // When the first corner begins behind the line, the last one of the lap ends there, too.
        return _cuts[0] > 0.5f || (Race.Track.Here > _cuts[0] + 0.001f && Race.Track.Here < 0.5f) || waited > LongestWait;
    }

    private void Review(LapRecord lap)
    {
        _waiting = null;
        var track = Race.Track;
        if (!track.TryLap(lap, out var from, out var until)) return;
        var first = Math.Max(track.Trace.First, from - BeforeTheLap);
        var samples = track.Trace.Borrow(first, track.Trace.Count);
        if (samples.Count == 0) return;
        var version = _version;
        var hasCorners = version == track.Version && _cuts.Length == track.Corners.Count;
        var curve = CurveOf(lap);
        var input = new LapToReview(samples, (int)(from - first), (int)(until - 1 - first), lap, track.Length, hasCorners ? track.Corners : [], _cuts, _ruler,
            [curve.Best(CornerSpeed.Slow), curve.Best(CornerSpeed.Medium), curve.Best(CornerSpeed.Fast)], [.. _slideTimes], track.HardestForce, _knowsGround,
            (Frame.Known & KnownFacts.Abs) != 0, (Frame.Known & KnownFacts.TractionControl) != 0, hasCorners ? _watched : []);
        // What happened since the line belongs to the next lap.
        _slideTimes.RemoveAll(slide => slide.Until < samples[(int)(from - first)].Time);
        Race.InBackground(() => DrivingReview.Of(input), review => Take(review, lap, version));
    }

    private void Take(LapReview review, LapRecord lap, int version)
    {
        LastLap = review.Lap;
        if (lap.IsClean && !(review.Lap.Time >= BestLap?.Time)) BestLap = review.Lap;
        for (var i = 0; i < _balance.Length; i++) _balance[i] = (_balance[i].Sum + review.Balance[i].Sum, _balance[i].Seconds + review.Balance[i].Seconds);
        for (var i = 0; i < _rearSlip.Length; i++) _rearSlip[i] += review.RearSlip[i];
        _slideWatch.Learn(_rearSlip);
        if (Calibrated) CurveOf(lap).Add(review.Curve);
        if (version == _version) TakePasses(review.Passes, lap);
        if (version == _version && Race.Track.Pace is { } pace)
        {
            var weather = Frame.Weather;
            var power = HashCode.Combine(Setting(InCarControl.EngineMap), Setting(InCarControl.FuelMixture), Setting(InCarControl.BoostLevel),
                Setting(InCarControl.HybridMode), Setting(InCarControl.HybridRegen));
            _health.Take(lap, review.Straights, [.. review.Straights.Select(run => weather.WindSpeed * MathF.Cos(weather.WindFrom - run.Heading))], power, [.. _watched.Select(pace.CostOfSpeed)]);
        }
        Race.Events.Add(RaceEventKind.LapAnalysed, Race.Me, lap: lap.Number);

        float Setting(InCarControl control) => Frame.Player.Controls[(int)control];
    }

    private void TakePasses(CornerPass[] passes, in LapRecord lap)
    {
        // On cold tyres, on the way to the box, behind the safety car or rolling home nobody shows what he can do.
        const LapMarks easy = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.First | LapMarks.Slow;
        var now = _now = DrivingConditions.Of(lap);
        for (var i = 0; i < passes.Length; i++)
        {
            var pass = passes[i];
            if (!_drives.TryGetValue(pass.Corner, out var drives)) _drives[pass.Corner] = drives = [];
            if (drives.Count == MostPasses) drives.RemoveAt(0);
            drives.Add(new Drive(pass, now, !pass.Traffic && !(pass.SlideSeconds > 0.5f) && (lap.Marks & easy) == 0));
            var clean = drives.FindAll(drive => drive.IsClean && drive.On.AreLike(now));
            if (clean.Count >= FewestPasses && (lap.Marks & LapMarks.Neutralised) == 0) passes[i] = pass with { Lost = pass.Time - clean.Min(drive => drive.Pass.Time) };
        }
        LastPasses = passes;
        Corners = [.. Race.Track.Corners.Select(corner => Summary(corner.Number, now)).OfType<CornerSummary>()];
    }

    /// <summary>
    /// The driver's quickest clean pass through a corner in conditions like those of the last lap, and how he usually takes it: the
    /// middle of his speeds, of his brake and throttle points and of what lies between them. Null with fewer than three clean ones.
    /// </summary>
    public (CornerPass Best, CornerPass Usual)? BestAndUsual(int corner)
    {
        if (_drives.GetValueOrDefault(corner)?.FindAll(drive => drive.IsClean && drive.On.AreLike(_now)) is not { Count: >= FewestPasses } clean) return null;
        return (clean.MinBy(drive => drive.Pass.Time).Pass, new CornerPass
        {
            Corner = corner, Time = Middle(pass => pass.Time), EntrySpeed = Middle(pass => pass.EntrySpeed), ApexSpeed = Middle(pass => pass.ApexSpeed), ExitSpeed = Middle(pass => pass.ExitSpeed),
            BrakePoint = Middle(pass => pass.BrakePoint), ThrottlePoint = Middle(pass => pass.ThrottlePoint), BalanceMiddle = Middle(pass => pass.BalanceMiddle),
            TrailBraking = Middle(pass => pass.TrailBraking), CoastSeconds = Middle(pass => pass.CoastSeconds),
        });

        float Middle(Func<CornerPass, float> part) => TrackLap.MiddleOf([.. clean.Select(drive => part(drive.Pass)).Where(value => !float.IsNaN(value))]);
    }

    private CornerSummary? Summary(int corner, DrivingConditions now)
    {
        if (_drives.GetValueOrDefault(corner)?.FindAll(drive => drive.On.AreLike(now)) is not { Count: > 0 } drives) return null;
        var clean = drives.FindAll(drive => drive.IsClean);
        if (clean.Count == 0) clean = drives;
        float[] times = [.. clean.Select(drive => drive.Pass.Time)];
        var (typical, best, slides) = (TrackLap.MiddleOf([.. times]), times.Min(), _slides.Count(slide => slide.Corner == corner));
        return new CornerSummary(corner, drives.Count, typical, best, Spread(times), typical - best, Spread([.. Known(drive => drive.Pass.BrakePoint)]), slides,
            TrackLap.MiddleOf([.. Known(drive => drive.Pass.BalanceMiddle)]));

        IEnumerable<float> Known(Func<Drive, float> part) => clean.Select(part).Where(value => !float.IsNaN(value));
    }

    /// <summary>One bad moment does not count more than any other.</summary>
    private static float Spread(float[] values)
    {
        if (values.Length < FewestPasses) return float.NaN;
        var middle = TrackLap.MiddleOf([.. values]);
        return 1.4826f * TrackLap.MiddleOf([.. values.Select(value => MathF.Abs(value - middle))]);
    }
}
