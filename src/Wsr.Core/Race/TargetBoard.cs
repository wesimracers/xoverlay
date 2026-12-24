namespace Wsr.Core.Race;

/// <summary>The one thing that explains most of the time between two passes of a corner.</summary>
public enum TargetCause : byte { None, BrakesLater, BrakesLess, CarriesSpeed, ThrottleEarlier, OtherGear, SpeedOnTheStraight }

/// <summary>
/// One corner: the driver's typical pass in this session against the target lap. Every difference says what the TARGET does:
/// seconds he is faster, metres he brakes later, m/s he is faster at the slowest point, metres his foot is down earlier.
/// NaN = could not be measured.
/// </summary>
/// <param name="Lost">Seconds, positive = the target is faster here.</param>
/// <param name="Worth">Of that, what is more than the driver loses everywhere: a full tank and old tyres cost time in every corner, a mistake only in one.</param>
/// <param name="Passes">How many clean passes it rests on.</param>
public sealed record TargetCorner(Corner Corner, float Lost, float Worth, float BrakesLater, float SlowestFaster, float ThrottleEarlier, sbyte Gear, sbyte HisGear, TargetCause Cause, int Passes)
{
    /// <summary>The driver's lap with the pass that is typical here, in the same form as the target: for the graph of both. Null = not known.</summary>
    public TargetLap? Mine { get; init; }
}

public enum CueKind : byte { None, Brake, Throttle }

/// <summary>The next moment a sound belongs to.</summary>
/// <param name="At">See <see cref="RaceState.Now"/>. Worked out anew for every frame from where the driver is and how fast.</param>
/// <param name="Corner">Our own count, see <see cref="Race.Corner.Number"/>.</param>
public readonly record struct TargetCue(CueKind Kind, double At, int Corner)
{
    public static readonly TargetCue None = new(CueKind.None, double.PositiveInfinity, 0);
}

/// <summary>
/// The driver against one other lap: a lap file, or his own best. Where he is now, corner by corner, and what comes next.
/// Everything is compared at the same place of the road. Wet roads and laps in traffic are left out.
/// </summary>
public sealed class TargetBoard(RaceState race) : RaceModule(race)
{
    /// <summary>The lap he drives against. Null = none chosen, none that fits, or it means nothing now (a dry lap on a wet road).</summary>
    public TargetLap? Lap { get; private set; }

    /// <summary>In driving order. Empty until there are clean passes to compare.</summary>
    public IReadOnlyList<TargetCorner> Corners { get; private set; } = [];

    /// <summary>The next braking or throttle point worth a sound, however far away. It stays until its moment is over. None when no cue comes at all.</summary>
    public TargetCue Next { get; private set; } = TargetCue.None;

    /// <summary>On the race thread, by whoever keeps the laps.</summary>
    public void Choose(TargetLap? lap) => Lap = lap;

    /// <summary>What the target does so many seconds ahead of the place where the driver is now, or did so many seconds before it. By the target's own clock.</summary>
    public (byte Throttle, byte Brake, sbyte Gear) At(float seconds) =>
        Lap is { } lap && Race.Me >= 0 && Frame.Cars[Race.Me] is { InWorld: true } me ? lap.PedalsAt(lap.PlaceAt(lap.SecondsAt(me.LapFraction) + seconds)) : default;

    /// <summary>What the target did at the place where the driver was at this sample of <see cref="PedalTrace.At"/>: so both lie on top of each other when they do the same at the same place.</summary>
    public (byte Throttle, byte Brake) Then(int back) => default;

    public override void Reset() => (Corners, Next) = ([], TargetCue.None);

    public override void Update()
    {
    }
}
