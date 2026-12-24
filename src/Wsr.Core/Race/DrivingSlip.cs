namespace Wsr.Core.Race;

/// <summary>What turns steering, rotation and sideways speed of one car into slip angles. Angles are in degrees at the road wheel, positive = normal cornering.</summary>
/// <param name="ToRear">Metres from the point whose speed the game gives to the rear axle.</param>
/// <param name="Steering">Steering ratio times wheelbase. NaN until it has been measured.</param>
internal readonly record struct SlipRuler(float ToRear, float Steering, float Wheelbase)
{
    /// <summary>How far the rear tyres point away from where they go.</summary>
    public float Rear(float forward, float side, float yaw) => -SideOf(yaw) * Angle(side - (ToRear * yaw), forward);

    public float Front(float forward, float side, float yaw, float steering) =>
        SideOf(yaw) * (float.RadiansToDegrees(steering * Wheelbase / Steering) - Angle(side + ((Wheelbase - ToRear) * yaw), forward));

    /// <summary>Steering beyond what the bend needs; positive = understeer.</summary>
    public float Balance(float forward, float yaw, float steering) => SideOf(yaw) * float.RadiansToDegrees(((steering / Steering) - (yaw / MathF.Max(forward, 1))) * Wheelbase);

    /// <summary>1 = to the left. Math.Sign would throw for an unknown value.</summary>
    internal static int SideOf(float yaw) => yaw > 0 ? 1 : yaw < 0 ? -1 : 0;

    private static float Angle(float side, float forward) => float.RadiansToDegrees(MathF.Atan2(side, MathF.Max(forward, 1)));
}

/// <summary>One slow turn: out of the box, round a hairpin.</summary>
/// <param name="Readings">At 60 per second.</param>
internal sealed record SlowTurn(float ToRear, float Steering, int Readings);

/// <summary>
/// Measures a car where its tyres do not slip: below 12 m/s in the pit lane and in very slow corners. There the way of the
/// rear axle gives the place of the centre of gravity, and steering against rotation gives the ratio. Never on the track at
/// speed: there ratio and understeer cannot be told apart, and the result is confident nonsense.
/// </summary>
internal sealed class DrivingCalibration
{
    private const float Slowest = 1.5f, Slow = 6, Fastest = 12, LeastYaw = 0.06f, MostForce = 4, Cutoff = 4;
    private const int FewestTurns = 2, FewestReadings = 60, FewestInOne = 20, EnoughSlow = 40, MostTurns = 12;
    private readonly (float Speed, float ToRear, float Steering)[] _readings = new (float, float, float)[300];
    private readonly List<SlowTurn> _turns = [];
    private float _forward = float.NaN, _side, _yaw, _steering, _force;
    private int _count;
    private double _lastAt;

    public IReadOnlyList<SlowTurn> Turns => _turns;
    /// <summary>At least two slow turns that agree with what a car can be.</summary>
    public bool IsDone { get; private set; }

    public void Reset(IEnumerable<SlowTurn>? known = null)
    {
        _turns.Clear();
        if (known is not null) _turns.AddRange(known);
        (_count, _forward) = (0, float.NaN);
        Evaluate();
    }

    /// <summary>The middle one of the last turns, where a long one weighs more than a short one: a wrong one among them does no harm.</summary>
    public (float ToRear, float Steering) Result { get; private set; }

    private void Evaluate()
    {
        IsDone = _turns.Count >= FewestTurns && _turns.Sum(turn => turn.Readings) >= FewestReadings;
        Result = (Middle(turn => turn.ToRear), Middle(turn => turn.Steering));
    }

    private float Middle(Func<SlowTurn, float> part)
    {
        var (rest, all) = (_turns.Sum(turn => turn.Readings) / 2, _turns.OrderBy(part).ToArray());
        foreach (var turn in all)
            if ((rest -= turn.Readings) <= 0) return part(turn);
        return float.NaN;
    }

    /// <param name="slipped">The car has just been sliding: then slow does not mean without slip.</param>
    /// <returns>True when a slow turn has just been finished and counts.</returns>
    public bool Take(in TraceSample sample, float sideForce, bool slipped)
    {
        if (float.IsNaN(sample.Forward + sample.Side + sample.Yaw + sample.Steering)) return false;
        if (float.IsNaN(_forward) || sample.Is(TraceMarks.Gap))
            (_forward, _side, _yaw, _steering, _force, _lastAt) = (sample.Forward, sample.Side, sample.Yaw, sample.Steering, sideForce, sample.Time);
        var fresh = 1 - MathF.Exp(-MathF.Tau * Cutoff * (float)Math.Clamp(sample.Time - _lastAt, 0, 0.25));
        _lastAt = sample.Time;
        _forward += (sample.Forward - _forward) * fresh;
        _side += (sample.Side - _side) * fresh;
        _yaw += (sample.Yaw - _yaw) * fresh;
        _steering += (sample.Steering - _steering) * fresh;
        if (!float.IsNaN(sideForce)) _force += (sideForce - _force) * fresh;
        var fits = !slipped && _forward is > Slowest and < Fastest && MathF.Abs(_yaw) > LeastYaw && MathF.Abs(_force) < MostForce;
        if (fits && _count < _readings.Length) _readings[_count++] = (_forward, _side / _yaw, _steering * _forward / _yaw);
        return !fits && _count > 0 && Finish();
    }

    private bool Finish()
    {
        var readings = _readings.AsSpan(0, _count);
        _count = 0;
        readings.Sort((a, b) => a.Speed.CompareTo(b.Speed));
        var slow = readings.Length;
        while (slow > 0 && readings[slow - 1].Speed > Slow) slow--;
        if (slow >= EnoughSlow) readings = readings[..slow];
        if (readings.Length < FewestInOne) return false;
        Span<float> toRear = stackalloc float[readings.Length], steering = stackalloc float[readings.Length];
        for (var i = 0; i < readings.Length; i++) (toRear[i], steering[i]) = (readings[i].ToRear, readings[i].Steering);
        var turn = new SlowTurn(TrackLap.MiddleOf(toRear), TrackLap.MiddleOf(steering), readings.Length);
        if (turn.ToRear is not (> 0.5f and < 3) || turn.Steering is not (> 15 and < 90)) return false;
        if (_turns.Count == MostTurns) _turns.RemoveAt(0);
        _turns.Add(turn);
        Evaluate();
        return true;
    }
}

/// <summary>
/// How hard one car pushes sideways at which front slip angle, on one kind of tyre: up to the best angle more, behind it
/// less. Speed changes the force by far more than the angle does, so readings are only compared with others at the same speed.
/// </summary>
internal sealed class DrivingTyreCurve
{
    private const int Angles = 24, Speeds = 14, Fewest = 25;
    private const float AngleStep = 0.5f, SlowestSpeed = 15, SpeedStep = 5, Fall = 0.97f;
    private readonly float[] _best = new float[3];

    public DrivingTyreCurve(float[]? count = null, float[]? force = null)
    {
        var fits = count is { Length: Speeds * Angles } && force is { Length: Speeds * Angles };
        (Count, Force) = fits ? ([.. count!], [.. force!]) : (new float[Speeds * Angles], new float[Speeds * Angles]);
        Evaluate();
    }

    /// <summary>Readings and the sum of their side forces, for every speed all angles in a row.</summary>
    public float[] Count { get; }
    public float[] Force { get; }

    /// <summary>Degrees, NaN until the force has been seen to fall.</summary>
    public float Best(CornerSpeed speed) => _best[(int)speed];

    public void Note(float speed, float angle, float force)
    {
        var (row, column) = ((int)((speed - SlowestSpeed) / SpeedStep), (int)(angle / AngleStep));
        if (speed < SlowestSpeed || row >= Speeds || angle < 0 || column >= Angles || float.IsNaN(angle + force)) return;
        Count[(row * Angles) + column]++;
        Force[(row * Angles) + column] += force;
    }

    public void Add(DrivingTyreCurve more)
    {
        for (var i = 0; i < Count.Length; i++) (Count[i], Force[i]) = (Count[i] + more.Count[i], Force[i] + more.Force[i]);
        Evaluate();
    }

    /// <summary>A new version of the game can bring new tyres: what is known counts less from then on and is soon outvoted.</summary>
    public void Doubt()
    {
        for (var i = 0; i < Count.Length; i++) (Count[i], Force[i]) = (Count[i] / 10, Force[i] / 10);
        Evaluate();
    }

    private void Evaluate()
    {
        Span<float> share = stackalloc float[Angles], readings = stackalloc float[Angles];
        for (var speed = CornerSpeed.Slow; speed <= CornerSpeed.Fast; speed++)
        {
            share.Clear();
            readings.Clear();
            for (var row = 0; row < Speeds; row++)
                if (Corner.SpeedOf(SlowestSpeed + ((row + 0.5f) * SpeedStep)) == speed) AddRow(row, share, readings);
            _best[(int)speed] = BestOf(share, readings);
        }
    }

    /// <summary>One speed: every angle against the strongest one.</summary>
    private void AddRow(int row, Span<float> share, Span<float> readings)
    {
        var count = Count.AsSpan(row * Angles, Angles);
        var force = Force.AsSpan(row * Angles, Angles);
        var most = 0f;
        for (var i = 0; i < Angles; i++)
            if (count[i] >= Fewest) most = Math.Max(most, force[i] / count[i]);
        for (var i = 0; i < Angles && most > 0; i++)
        {
            share[i] += force[i] / most;
            readings[i] += count[i];
        }
    }

    /// <param name="share">Sums of the shares; they become means.</param>
    private static float BestOf(Span<float> share, ReadOnlySpan<float> readings)
    {
        for (var i = 0; i < Angles; i++) share[i] /= Math.Max(1, readings[i]);
        var (top, most) = (-1, 0f);
        for (var i = 1; i < Angles - 1; i++)
        {
            if (Math.Min(readings[i], Math.Min(readings[i - 1], readings[i + 1])) < Fewest || !(Mean(share, readings, i - 1, i + 2) > most)) continue;
            (top, most) = (i, Mean(share, readings, i - 1, i + 2));
        }
        if (top < 0) return float.NaN;
        // From one degree behind the top on the force must be lower: with few readings by much, so that it is no chance, with many by 3%.
        var behind = 0f;
        for (var i = top + 2; i < Angles; i++) behind += readings[i];
        if (behind < Fewest || Mean(share, readings, top + 2, Angles) > most * (1 - Math.Max(1 - Fall, 0.63f / MathF.Sqrt(behind)))) return float.NaN;
        // The top is flat: its middle is where the force is almost the highest.
        var (sum, weights) = (0f, 0f);
        for (var i = Math.Max(0, top - 3); i < Math.Min(Angles, top + 4); i++)
        {
            var weight = readings[i] < Fewest ? 0 : Math.Max(0, share[i] - (most * Fall));
            (sum, weights) = (sum + (weight * (i + 0.5f) * AngleStep), weights + weight);
        }
        return sum / weights;
    }

    private static float Mean(ReadOnlySpan<float> share, ReadOnlySpan<float> readings, int from, int until)
    {
        var (sum, count) = (0f, 0f);
        for (var i = from; i < until; i++) (sum, count) = (sum + (share[i] * readings[i]), count + readings[i]);
        return sum / count;
    }
}
