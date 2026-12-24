using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What must be alike before two laps can be compared. To a driver "dry" and "mostly dry" are the same.</summary>
/// <param name="Fuel">Litres, NaN when unknown.</param>
internal readonly record struct DrivingConditions(TyreKind Tyre, int Wetness, float Fuel)
{
    /// <summary>Litres. So much more cost about half a percent of the lap time.</summary>
    private const float SameFuel = 15;

    public static DrivingConditions Of(in LapRecord lap)
    {
        // Where the box lies before the line most of the lap was driven with the old fuel: like no other lap.
        const LapMarks refuelledAtTheEnd = LapMarks.In | LapMarks.Refuelled;
        return new DrivingConditions(TyreMark.KindOf(lap.Tyre), Math.Max(2, (int)lap.Wetness), (lap.Marks & refuelledAtTheEnd) == refuelledAtTheEnd ? float.PositiveInfinity : lap.FuelLeft);
    }

    public bool AreLike(in DrivingConditions other) => Tyre == other.Tyre && Wetness == other.Wetness && !(MathF.Abs(Fuel - other.Fuel) > SameFuel);
}

/// <summary>One finished lap with everything needed to look at it in the background: copies only.</summary>
/// <param name="Samples">From the straight before the first corner to the straight after the last one. Borrowed.</param>
/// <param name="LineFrom">The last sample before the lap; <paramref name="LineUntil"/> is the first one after it.</param>
/// <param name="Cuts">For every corner the place where its section begins, in the middle of the straight before. The section ends where the next one begins.</param>
/// <param name="BestSlip">Best front slip angle by <see cref="CornerSpeed"/>, NaN when unknown.</param>
/// <param name="Slides">Session times of the slides.</param>
/// <param name="HardestForce">Side force of a normal lap, see <see cref="TrackEffort.HardestForce"/>.</param>
/// <param name="Watched">Places on long straights where the car is almost at its fastest.</param>
internal sealed record LapToReview(ArraySegment<TraceSample> Samples, int LineFrom, int LineUntil, LapRecord Lap, float Length, IReadOnlyList<Corner> Corners, IReadOnlyList<float> Cuts,
    SlipRuler Ruler, float[] BestSlip, (double From, double Until)[] Slides, float HardestForce, bool KnowsKerbs, bool KnowsAbs, bool KnowsTraction, float[] Watched);

/// <summary>The car near the end of a straight. Not free = it was held up, helped by a tow, or not at full throttle for long enough: then the speed means nothing.</summary>
/// <param name="Steering">Degrees of the steering wheel, positive to the left. NaN where the road bends.</param>
internal readonly record struct StraightRun(float Speed, float Steering, float Heading, bool IsFree);

/// <summary>What was found in a lap.</summary>
/// <param name="Balance">Sum of the balance near the limit and its seconds, by <see cref="CornerSpeed"/>.</param>
/// <param name="RearSlip">Readings of hard cornering in steps of a quarter degree, for every <see cref="CornerSpeed"/> one row of <see cref="DrivingReview.SlipSteps"/>.</param>
internal sealed record LapReview(LapDriving Lap, CornerPass[] Passes, (float Sum, float Seconds)[] Balance, int[] RearSlip, DrivingTyreCurve Curve, StraightRun[] Straights);

/// <summary>Looks at one lap. Runs in the background, knows nothing but what it is given, and gives the same answer every time.</summary>
internal sealed class DrivingReview
{
    /// <summary>Pedals: from here on they are used; a braking worth the name reaches Hard.</summary>
    private const float BrakeOn = 0.05f, BrakeOff = 0.03f, Hard = 0.15f, ThrottleOn = 0.1f, ThrottleOff = 0.05f, FullThrottle = 0.95f;
    /// <summary>Hertz. Hands and sensors tremble faster than a car can react.</summary>
    public const float Cutoff = 6;
    /// <summary>10 degrees of the steering wheel: the driver has turned in.</summary>
    private const float TurnedIn = 0.175f;
    /// <summary>Share of the hardest side force from which on the tyres work enough to tell something.</summary>
    private const float Working = 0.4f;
    /// <summary>m/s: slower than that a car does not coast.</summary>
    private const float Slowest = 15;
    public const int SlipSteps = 80;
    public const float SlipStep = 0.25f;

    private readonly LapToReview _lap;
    /// <summary>A borrowed array can be longer than what is in it: the length of the others counts.</summary>
    private readonly TraceSample[] _samples;
    /// <summary>Per sample: metres from the line, seconds that belong to it, and the angles in degrees, NaN where they cannot be told.</summary>
    private readonly float[] _metres, _seconds, _front, _rear, _balance;
    private readonly bool[] _slides;

    private DrivingReview(LapToReview lap)
    {
        (_lap, _samples) = (lap, lap.Samples.Array!);
        var count = lap.Samples.Count;
        (_metres, _seconds, _front, _rear, _balance, _slides) = (new float[count], new float[count], new float[count], new float[count], new float[count], new bool[count]);
        // The lap itself is lap 0, the sample before it still lies on the one before.
        var laps = -1;
        for (var i = lap.LineFrom; i >= 0; i--)
        {
            if (i < lap.LineFrom) laps -= Crossed(i + 1);
            _metres[i] = (_samples[i].Place + laps) * lap.Length;
        }
        laps = -1;
        for (var i = lap.LineFrom + 1; i < count; i++)
        {
            laps += Crossed(i);
            _metres[i] = (_samples[i].Place + laps) * lap.Length;
        }
        for (var i = 1; i < count; i++) _seconds[i] = _samples[i].Is(TraceMarks.Gap) ? 0 : (float)(_samples[i].Time - _samples[i - 1].Time);
        foreach (var (from, until) in lap.Slides)
            for (var i = 0; i < count; i++)
                if (_samples[i].Time >= from && _samples[i].Time <= until) _slides[i] = true;
    }

    public static LapReview Of(LapToReview lap)
    {
        var review = new DrivingReview(lap);
        review.FindAngles();
        var passes = new List<CornerPass>();
        for (var i = 0; i < lap.Corners.Count; i++)
            if (review.Pass(i) is { } pass) passes.Add(pass);
        var found = new LapReview(review.WholeLap(), [.. passes], review.BalanceBySpeed(), review.RearSlip(), review.TyreCurve(), [.. lap.Watched.Select(review.Straight)]);
        TrackTrace.GiveBack(lap.Samples);
        return found;
    }

    /// <summary>Only the corners, null for one that was not driven as a whole; without anything that needs the angles of the tyres.</summary>
    public static CornerPass?[] PassesOf(LapToReview lap)
    {
        var review = new DrivingReview(lap);
        return [.. lap.Corners.Select((_, i) => review.Pass(i))];
    }

    /// <summary>1 when the car came over the line just before this sample.</summary>
    private int Crossed(int i) => (int)MathF.Round(_samples[i - 1].Place - _samples[i].Place);

    // ---- angles ----

    private void FindAngles()
    {
        var (forward, side, yaw, steering) = (Smooth(sample => sample.Forward), Smooth(sample => sample.Side), Smooth(sample => sample.Yaw), Smooth(sample => sample.Steering));
        for (var i = 0; i < _rear.Length; i++)
        {
            // A car needs a moment to follow its steering wheel.
            var steered = steering[Math.Max(0, i - 1)];
            _rear[i] = _lap.Ruler.Rear(forward[i], side[i], yaw[i]);
            _front[i] = _lap.Ruler.Front(forward[i], side[i], yaw[i], steered);
            _balance[i] = _lap.Ruler.Balance(forward[i], yaw[i], steered);
        }
    }

    /// <summary>Once forwards and once backwards: so nothing arrives late.</summary>
    private float[] Smooth(Func<TraceSample, float> part)
    {
        var smooth = new float[_seconds.Length];
        var value = float.NaN;
        for (var i = 0; i < smooth.Length; i++) smooth[i] = value = Next(value, part(_samples[i]), _seconds[i]);
        value = float.NaN;
        for (var i = smooth.Length - 1; i >= 0; i--) smooth[i] = value = Next(value, smooth[i], i + 1 < smooth.Length ? _seconds[i + 1] : 0);
        return smooth;

        static float Next(float before, float now, float seconds) =>
            float.IsNaN(before) || float.IsNaN(now) || seconds == 0 ? now : before + ((now - before) * SmoothMotion.Fresh(Cutoff, seconds));
    }

    // ---- one corner ----

    /// <summary>Null when the car did not drive through the whole section on the track, or readings are missing.</summary>
    private CornerPass? Pass(int index)
    {
        var corner = _lap.Corners[index];
        var apex = corner.Apex * _lap.Length;
        var begins = apex - (TrackCorners.Ahead(_lap.Cuts[index], corner.Apex) * _lap.Length);
        var ends = apex + (TrackCorners.Ahead(corner.Apex, _lap.Cuts[(index + 1) % _lap.Cuts.Count]) * _lap.Length);
        if (_lap.Cuts.Count == 1) ends = begins + _lap.Length;
        var (from, until) = (FirstAt(begins), FirstAt(ends));
        if (from < 1 || until <= from || until >= _metres.Length) return null;
        for (var i = from; i <= until; i++)
            if (_samples[i].Is(TraceMarks.Gap | TraceMarks.Pits)) return null;
        var (entry, exit) = (apex - (TrackCorners.Ahead(corner.Entry, corner.Apex) * _lap.Length), Math.Min(ends, apex + (TrackCorners.Ahead(corner.Apex, corner.Exit) * _lap.Length)));
        // The slowest point of this pass: where the corner is, not on the way to it.
        var slowest = Math.Min(FirstAt(entry), until);
        for (var i = slowest; i <= until && _metres[i] <= exit; i++)
            if (_samples[i].Speed < _samples[slowest].Speed) slowest = i;
        var hardest = from;
        for (var i = from; i <= slowest; i++)
            if (_samples[i].Brake > _samples[hardest].Brake) hardest = i;
        var brakes = _samples[hardest].Brake >= Hard;
        var brakeFrom = hardest;
        // Back to where the foot came down. For a blink it may have been off meanwhile.
        for (var i = hardest - 1; brakes && i > 0 && (i == brakeFrom - 1 || _samples[brakeFrom].Time - _samples[i].Time < TargetBraking.Blink) && _samples[hardest].Time - _samples[i].Time < 8; i--)
            if (_samples[i].Brake >= BrakeOn) brakeFrom = i;
        var turnedIn = slowest;
        var side = corner.Left ? 1 : -1;
        while (turnedIn > from && _samples[turnedIn - 1].Steering * side > TurnedIn) turnedIn--;
        var released = slowest;
        while (released > turnedIn && _samples[released - 1].Brake < BrakeOff) released--;
        // Without the brake in it the entry is the first half of the way to the slowest point.
        if (released == turnedIn) released = (turnedIn + slowest) / 2;
        var opens = OpensThrottle(from, slowest, until);
        return new CornerPass
        {
            Corner = corner.Number, Lap = _lap.Lap.Number, Time = (float)(TimeAt(ends, until) - TimeAt(begins, from)), Lost = float.NaN,
            EntrySpeed = SpeedAt(entry), ApexSpeed = _samples[slowest].Speed, SlowestAt = _samples[slowest].Place, Gear = _samples[slowest].Gear, ExitSpeed = SpeedAt(exit),
            BrakePoint = brakes ? entry - Where(brakeFrom, sample => sample.Brake, BrakeOn) : float.NaN, PeakBrake = _samples[hardest].Brake,
            TrailBraking = Share(turnedIn, slowest, i => _samples[i].Brake > BrakeOn),
            ThrottlePoint = opens < 0 ? float.NaN : Where(opens, sample => sample.Throttle, ThrottleOn) - _metres[slowest],
            CoastSeconds = Seconds(from, until, Coasts),
            BalanceEntry = Mean(turnedIn, released), BalanceMiddle = Mean(released, Math.Max(slowest, opens)), BalanceExit = Mean(Math.Max(slowest, opens), Math.Min(FirstAt(exit), until)),
            FrontOverSlip = OverSlip(from, until), FrontOverAngle = OverAngle(from, until), SlideSeconds = Angled(from, until, i => _slides[i]), KerbSeconds = Known(_lap.KnowsKerbs, from, until, TraceMarks.Kerb),
            AbsSeconds = Known(_lap.KnowsAbs, from, until, TraceMarks.Abs), TractionControlSeconds = Known(_lap.KnowsTraction, from, until, TraceMarks.TractionControl),
            Traffic = Seconds(from, until, i => _samples[i].Is(TraceMarks.Traffic)) > 0.3f,
        };
    }

    /// <summary>The first sample with the foot on the throttle again, -1 when it never left it.</summary>
    private int OpensThrottle(int from, int slowest, int until)
    {
        var closed = slowest;
        while (closed > from && _samples[closed].Throttle > ThrottleOn) closed--;
        if (_samples[closed].Throttle > ThrottleOn) return -1;
        while (closed <= until && _samples[closed].Throttle <= ThrottleOn) closed++;
        return closed > until ? -1 : closed;
    }

    private bool Coasts(int i) => _samples[i].Throttle < ThrottleOff && _samples[i].Brake < BrakeOff && _samples[i].Speed > Slowest;

    /// <summary>The first sample at or behind this place, metres from the line of this lap.</summary>
    private int FirstAt(float metres)
    {
        var (low, high) = (0, _metres.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_metres[middle] < metres) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    /// <param name="after">The first sample at or behind the place.</param>
    private double TimeAt(float metres, int after)
    {
        var way = _metres[after] - _metres[after - 1];
        return _samples[after].Time - (way > 0 ? _seconds[after] * (_metres[after] - metres) / way : 0);
    }

    private float SpeedAt(float metres) => FirstAt(metres) is var i && i < _metres.Length ? _samples[i].Speed : float.NaN;

    /// <summary>Metres at which a pedal passed this value, just before the sample.</summary>
    private float Where(int i, Func<TraceSample, float> pedal, float value)
    {
        var (before, now, next) = (pedal(_samples[i - 1]), pedal(_samples[i]), pedal(_samples[Math.Min(i + 1, _samples.Length - 1)]));
        return now > before && before < value ? _metres[i] - ((_metres[i] - _metres[i - 1]) * Math.Clamp(TargetBraking.Since(before, now, next, value), 0, 1)) : _metres[i];
    }

    private float Seconds(int from, int until, Func<int, bool> when)
    {
        var sum = 0f;
        for (var i = from; i <= until; i++)
            if (when(i)) sum += _seconds[i];
        return sum;
    }

    /// <summary>Share of the way.</summary>
    private float Share(int from, int until, Func<int, bool> when)
    {
        if (_metres[until] - _metres[from] < 1) return float.NaN;
        var sum = 0f;
        for (var i = from + 1; i <= until; i++)
            if (when(i)) sum += _metres[i] - _metres[i - 1];
        return Math.Clamp(sum / (_metres[until] - _metres[from]), 0, 1);
    }

    private float Known(bool isKnown, int from, int until, TraceMarks mark) => isKnown ? Seconds(from, until, i => _samples[i].Is(mark)) : float.NaN;

    /// <summary>Unknown when the game does not tell how the car moves sideways.</summary>
    private float Angled(int from, int until, Func<int, bool> when) => float.IsNaN(_rear[from]) ? float.NaN : Seconds(from, until, when);

    private float Force(int i) => MathF.Abs(_samples[i].Yaw * _samples[i].Speed);

    /// <summary>The balance can only be read while the tyres work, and not on a kerb or in a slide.</summary>
    private bool Tells(int i) => Force(i) > _lap.HardestForce * Working && !_slides[i] && !_samples[i].Is(TraceMarks.Kerb | TraceMarks.Pits | TraceMarks.Gap) && _samples[i].Speed > Slowest;

    private float Mean(int from, int until)
    {
        var (sum, seconds) = (0f, 0f);
        for (var i = from; i < until; i++)
            if (Tells(i)) (sum, seconds) = (sum + (_balance[i] * _seconds[i]), seconds + _seconds[i]);
        return seconds < 0.1f ? float.NaN : sum / seconds;
    }

    /// <summary>Seconds with the wheel turned more than one degree beyond the best angle. Unknown where no best angle is known.</summary>
    private float OverSlip(int from, int until)
    {
        var (sum, isKnown) = (0f, false);
        for (var i = from; i <= until; i++)
        {
            if (float.IsNaN(PastBest(i))) continue;
            isKnown = true;
            if (PastBest(i) > 1) sum += _seconds[i];
        }
        return isKnown ? sum : float.NaN;
    }

    private float OverAngle(int from, int until)
    {
        var (sum, seconds) = (0f, 0f);
        for (var i = from; i <= until; i++)
            if (PastBest(i) is > 1 and var past) (sum, seconds) = (sum + (past * _seconds[i]), seconds + _seconds[i]);
        return sum / seconds;
    }

    /// <summary>Degrees that the front tyres are turned beyond their best angle, NaN where that is not known or they do not work hard.</summary>
    private float PastBest(int i) => _samples[i].Speed < Slowest || Force(i) < _lap.HardestForce * Working ? float.NaN : _front[i] - _lap.BestSlip[(int)Corner.SpeedOf(_samples[i].Speed)];

    // ---- the whole lap ----

    private LapDriving WholeLap()
    {
        var (from, until) = (_lap.LineFrom + 1, _lap.LineUntil);
        var time = Math.Max(0.1f, Seconds(from, until, _ => true));
        var slides = _lap.Slides.Count(slide => slide.From >= _samples[from].Time && slide.From < _samples[until].Time);
        var (full, brakes) = (Seconds(from, until, i => _samples[i].Throttle >= FullThrottle), Seconds(from, until, i => _samples[i].Brake > BrakeOn));
        return new LapDriving(_lap.Lap.Number, _lap.Lap.Time, full / time, brakes / time, Seconds(from, until, Coasts) / time, Mean(from, until),
            Angled(from, until, i => _slides[i]), slides, OverSlip(from, until), Known(_lap.KnowsKerbs, from, until, TraceMarks.Kerb), Known(_lap.KnowsAbs, from, until, TraceMarks.Abs),
            Known(_lap.KnowsTraction, from, until, TraceMarks.TractionControl), _lap.Lap.FuelUsed);
    }

    private (float Sum, float Seconds)[] BalanceBySpeed()
    {
        var sums = new (float Sum, float Seconds)[3];
        for (var i = _lap.LineFrom + 1; i <= _lap.LineUntil; i++)
        {
            if (!Tells(i) || float.IsNaN(_balance[i])) continue;
            ref var sum = ref sums[(int)Corner.SpeedOf(_samples[i].Speed)];
            sum = (sum.Sum + (_balance[i] * _seconds[i]), sum.Seconds + _seconds[i]);
        }
        return sums;
    }

    private int[] RearSlip()
    {
        var readings = new int[3 * SlipSteps];
        for (var i = _lap.LineFrom + 1; i <= _lap.LineUntil; i++)
            if (_rear[i] >= 0 && Force(i) > _lap.HardestForce * Working && _samples[i].Speed > Slowest && !_samples[i].Is(TraceMarks.OffTrack | TraceMarks.Pits | TraceMarks.Gap))
                readings[((int)Corner.SpeedOf(_samples[i].Speed) * SlipSteps) + Math.Min(SlipSteps - 1, (int)(_rear[i] / SlipStep))]++;
        return readings;
    }

    /// <summary>Steady cornering only: a tyre that brakes or drives hard has less left for the side.</summary>
    private DrivingTyreCurve TyreCurve()
    {
        const float mostPull = 6;
        const TraceMarks elsewhere = TraceMarks.Kerb | TraceMarks.OffTrack | TraceMarks.Pits | TraceMarks.Gap;
        var curve = new DrivingTyreCurve();
        for (var i = Math.Max(2, _lap.LineFrom + 1); i <= _lap.LineUntil; i++)
        {
            var pull = (_samples[i].Speed - _samples[i - 2].Speed) / Math.Max(0.01f, _seconds[i] + _seconds[i - 1]);
            if (!_slides[i] && MathF.Abs(pull) < mostPull && Force(i) > 4 && !_samples[i].Is(elsewhere)) curve.Note(_samples[i].Speed, _front[i], Force(i));
        }
        return curve;
    }

    /// <summary>Speed and steering at a place that the car reached at full throttle for at least three seconds, with nobody close ahead.</summary>
    private StraightRun Straight(float place)
    {
        const double run = 3, end = 0.5;
        const float widest = 1500;
        var i = FirstAt(place * _lap.Length);
        if (i < 1 || i >= _metres.Length) return default;
        var (speed, steering, yaw, count, isFree) = (0f, 0f, 0f, 0, false);
        for (var k = i; k >= 0 && !isFree; k--)
        {
            ref readonly var sample = ref _samples[k];
            if (sample.Throttle < FullThrottle || sample.Brake > BrakeOff || sample.Is(TraceMarks.Gap | TraceMarks.Pits | TraceMarks.OffTrack | TraceMarks.Tow)) break;
            var before = _samples[i].Time - sample.Time;
            if (before < end) (speed, steering, yaw, count) = (speed + sample.Speed, steering + sample.Steering, yaw + sample.Yaw, count + 1);
            isFree = before >= run;
        }
        return isFree ? new StraightRun(speed / count, MathF.Abs(yaw) * widest < speed ? float.RadiansToDegrees(steering / count) : float.NaN, _samples[i].Heading, true) : default;
    }
}
