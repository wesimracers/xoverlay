namespace Wsr.Core.Race;

/// <summary>A stretch where the whole field has just become slower.</summary>
/// <param name="Slower">0.08 = 8% slower than before, compared with the rest of the lap.</param>
/// <param name="Cars">How many different cars it rests on, at most one of every train.</param>
public readonly record struct SlipperyStretch(float From, float To, float Slower, int Cars, double Since);

/// <summary>A place where many different drivers lose the car. It speaks about the place, never about who it was.</summary>
public readonly record struct TrapPlace(float Fraction, int Moments, int Cars, bool Wet);

/// <summary>
/// The other cars feel the track for the driver. The lap is cut into equal parts; every car's time through each part is
/// compared with its own earlier passes, so class and skill do not matter. From this come slippery stretches, places that
/// catch people, and the comparison of wet and dry tyres.
/// </summary>
public sealed class FieldScout(RaceState race) : RaceModule(race)
{
    public const int Parts = 40;

    /// <summary>Seconds of a car's latest clean pass through a part. NaN when there was none, or with pits, a yellow or a standstill in it.</summary>
    public float Time(int car, int part) => float.NaN;
    /// <summary>Session time at which that pass ended, NaN when there was none.</summary>
    public double PassedAt(int car, int part) => double.NaN;
    /// <summary>The same part on the car's best clean dry lap of this session (measured), else worked out from the game's reference lap (estimated).</summary>
    public Reading DryTime(int car, int part) => Reading.Unknown;
    /// <summary>How much slower the field is here now than in its own last passes, compared with the rest of the lap: 0.05 = 5%. NaN with too few cars.</summary>
    public float Slow(int part) => float.NaN;

    public ReadOnlySpan<SlipperyStretch> Slippery => default;
    /// <summary>At most three, the worst first. Learned over sessions, for this class and for wet or dry.</summary>
    public ReadOnlySpan<TrapPlace> Traps => default;

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
