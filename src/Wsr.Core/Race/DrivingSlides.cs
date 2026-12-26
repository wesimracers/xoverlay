namespace Wsr.Core.Race;

/// <summary>
/// Notices when the rear of the car steps out: more slip angle than this car has on its hardest normal laps, or steering
/// against the turn. Steering alone would also find every quick change of direction.
/// </summary>
internal sealed class DrivingSlides
{
    /// <summary>Degrees beyond the normal 95 of 100 readings; what counts while the normal is unknown; and from here on it is a spin.</summary>
    private const float Beyond = 1.5f, UsualLimit = 7, SpinAngle = 20;
    /// <summary>m/s, rad/s, and 3 degrees of the steering wheel against the turn.</summary>
    private const float Slowest = 15, LeastYaw = 0.12f, Against = 0.052f, AgainstShare = 0.6f;
    /// <summary>Seconds: a shorter one is a twitch, a shorter break does not end it, and so long a kerb can be the reason.</summary>
    private const double Shortest = 0.12, Break = 0.25, KerbBefore = 0.3;
    private const int FewestReadings = 300;
    private readonly float[] _limits = new float[3];
    private double _from, _last, _onKerbSince;
    private float _place, _peak;
    private SlideCause _cause;

    /// <summary>The rear slides now, or did a moment ago.</summary>
    public bool IsOn => !double.IsNaN(_from);

    public void Reset()
    {
        (_from, _onKerbSince) = (double.NaN, double.NaN);
        Array.Fill(_limits, UsualLimit);
    }

    /// <summary>In slow corners every car slips more than in fast ones, so each <see cref="CornerSpeed"/> has a normal of its own.</summary>
    /// <param name="readings">See <see cref="LapReview.RearSlip"/>, from all laps in this car.</param>
    public void Learn(ReadOnlySpan<int> readings)
    {
        for (var speed = 0; speed < _limits.Length; speed++)
        {
            var own = readings.Slice(speed * DrivingReview.SlipSteps, DrivingReview.SlipSteps);
            var (sum, all, step) = (0L, 0L, 0);
            foreach (var count in own) all += count;
            if (all < FewestReadings) continue;
            for (; step < own.Length && sum < all * 0.95; step++) sum += own[step];
            _limits[speed] = Math.Clamp((step * DrivingReview.SlipStep) + Beyond, 3, 12);
        }
    }

    /// <param name="rear">Slip angle of the rear axle in degrees.</param>
    /// <param name="steering">Smoothed like the angle.</param>
    /// <returns>True when a slide is over; then it is in <paramref name="slide"/>.</returns>
    public bool Take(in TraceSample sample, float rear, float steering, float yaw, out (double From, double Until, float Place, float Peak, SlideCause Cause, bool Spin) slide)
    {
        slide = default;
        if (!sample.Is(TraceMarks.Kerb)) _onKerbSince = double.NaN;
        else if (double.IsNaN(_onKerbSince)) _onKerbSince = sample.Time;
        if (sample.Is(TraceMarks.Gap | TraceMarks.Pits)) _from = double.NaN;
        var limit = _limits[(int)Corner.SpeedOf(sample.Speed)];
        var against = MathF.Abs(yaw) > LeastYaw && steering * SlipRuler.SideOf(yaw) < -Against && rear > limit * AgainstShare;
        if (!sample.Is(TraceMarks.Pits) && (sample.Speed > Slowest || IsOn) && (rear > limit || against))
        {
            if (!IsOn) (_from, _place, _peak, _cause) = (sample.Time, sample.Place, 0, CauseOf(sample));
            (_last, _peak) = (sample.Time, Math.Max(_peak, rear));
            return false;
        }
        if (!IsOn || sample.Time - _last < Break) return false;
        slide = (_from, _last, _place, _peak, _cause, _peak > SpinAngle);
        _from = double.NaN;
        return slide.Until - slide.From >= Shortest;
    }

    private SlideCause CauseOf(in TraceSample sample) => sample.Time - _onKerbSince < KerbBefore ? SlideCause.Kerb
        : sample.Brake > 0.05f ? SlideCause.Braking : sample.Throttle > 0.5f ? SlideCause.Power : sample.Throttle < 0.05f ? SlideCause.LiftOff : SlideCause.Unknown;
}
