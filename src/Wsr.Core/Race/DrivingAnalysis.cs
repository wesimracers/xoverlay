using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>How the player drove one corner once. Seconds, metres, m/s, degrees. NaN = could not be measured.</summary>
public sealed record CornerPass
{
    public int Corner { get; init; }
    public int Lap { get; init; }
    /// <summary>Time from the middle of the straight before to the middle of the straight after.</summary>
    public float Time { get; init; }
    /// <summary>Time lost against the driver's own best pass in similar conditions.</summary>
    public float Lost { get; init; }
    public float EntrySpeed { get; init; }
    public float ApexSpeed { get; init; }
    /// <summary>Gear at the slowest point.</summary>
    public sbyte Gear { get; init; } = sbyte.MinValue;
    public float ExitSpeed { get; init; }
    /// <summary>Metres before the corner entry where braking began.</summary>
    public float BrakePoint { get; init; }
    public float PeakBrake { get; init; }
    /// <summary>Share of the way from turn-in to the slowest point with the brake still on.</summary>
    public float TrailBraking { get; init; }
    /// <summary>Metres after the slowest point where the throttle opened.</summary>
    public float ThrottlePoint { get; init; }
    public float CoastSeconds { get; init; }
    /// <summary>Steering beyond what the car needed, front slip minus rear slip, by phase. Positive = understeer.</summary>
    public float BalanceEntry { get; init; }
    public float BalanceMiddle { get; init; }
    public float BalanceExit { get; init; }
    /// <summary>Seconds with the front tyres turned past their best angle.</summary>
    public float FrontOverSlip { get; init; }
    public float SlideSeconds { get; init; }
    public float KerbSeconds { get; init; }
    public float AbsSeconds { get; init; }
    public float TractionControlSeconds { get; init; }
    /// <summary>Another car was close enough to change the line.</summary>
    public bool Traffic { get; init; }
}

public enum SlideCause : byte { Unknown, Power, Braking, LiftOff, Kerb }

/// <summary>The rear stepped out and was caught, or not.</summary>
public readonly record struct Slide(double Clock, int Lap, float Fraction, int Corner, SlideCause Cause, float Seconds, float PeakAngle, bool Spin);

/// <summary>A corner over many passes: what is normal for this driver, and what is worth talking about.</summary>
public sealed record CornerSummary(int Corner, int Passes, float TypicalTime, float BestTime, float Spread, float TypicalLoss, float BrakePointSpread, int Slides, float Balance);

/// <summary>Is the car hurt? Free laps before and after the last contact compared: top speed, and the steering needed to go straight.</summary>
/// <param name="SinceLap">Lap of the contact, -1 when there was none: then everything is unknown.</param>
/// <param name="Laps">Free laps since then.</param>
/// <param name="TopSpeedLoss">m/s; less than about 0.6 counts as none.</param>
/// <param name="Pull">Degrees of steering wheel that are needed to go straight, compared with before.</param>
/// <param name="SecondsPerLap">What the lost speed costs, NaN when it cannot be told.</param>
public readonly record struct CarCheck(int SinceLap, int Laps, float TopSpeedLoss, float Pull, float SecondsPerLap, Trust Trust)
{
    public static readonly CarCheck Unknown = new(-1, 0, float.NaN, float.NaN, float.NaN, Trust.Unknown);
}

/// <summary>One whole lap in a few numbers.</summary>
public sealed record LapDriving(int Lap, float Time, float FullThrottle, float Braking, float Coasting, float Balance, float SlideSeconds, int Slides, float FrontOverSlip, float KerbSeconds, float AbsSeconds, float TractionControlSeconds, float FuelUsed);

/// <summary>
/// Reads the driving out of steering, pedals, speed and rotation. The steering ratio and the car's centre are measured in
/// the pit lane, where tyres do not slip; until then the angles stay unknown.
/// </summary>
public sealed class DrivingAnalysis(RaceState race) : RaceModule(race)
{
    /// <summary>Angles can be trusted for this car.</summary>
    public bool Calibrated { get; private set; }
    /// <summary>Slip angle of the rear and front axle now, degrees, positive = normal cornering. NaN until calibrated.</summary>
    public float RearSlip { get; private set; } = float.NaN;
    public float FrontSlip { get; private set; } = float.NaN;
    public bool OnKerb { get; private set; }
    /// <summary>The floor touches the ground now.</summary>
    public bool Bottoming { get; private set; }
    public LapDriving? LastLap { get; private set; }
    public LapDriving? BestLap { get; private set; }
    /// <summary>Corner passes of the last finished lap in driving order. The last corner ends half way down the next straight, so they come some seconds after the line: LapAnalysed is raised then.</summary>
    public IReadOnlyList<CornerPass> LastPasses { get; private set; } = [];
    /// <summary>Every corner of the track seen over the session.</summary>
    public IReadOnlyList<CornerSummary> Corners { get; private set; } = [];
    /// <summary>Slides of the session, oldest first, at most the last 200.</summary>
    public IReadOnlyList<Slide> Slides { get; private set; } = [];

    public CarCheck Health { get; private set; } = CarCheck.Unknown;

    /// <summary>Front slip angle in degrees at which this car grips best in this speed range, learned on this kind of tyre. Unknown until the force has been seen to fall behind the peak.</summary>
    public Reading BestFrontSlip(CornerSpeed speed) => Reading.Unknown;

    /// <summary>Balance over the session for one speed range, degrees; positive = understeer.</summary>
    public Reading Balance(CornerSpeed speed) => Reading.Unknown;

    /// <summary>
    /// Seconds per lap the player loses in each twentieth of the lap against the class (or one car), from the pace curves
    /// of both. Length 20, empty when unknown.
    /// </summary>
    public IReadOnlyList<float> LossBySection(int againstCar = -1) => [];

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
