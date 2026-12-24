using Wsr.Core.Model;

namespace Wsr.Core.Knowledge;

/// <summary>
/// One incident or close call with everything that was true at that moment: the raw material for finding patterns.
/// Values are NaN when unknown.
/// </summary>
public sealed record IncidentRecord
{
    public DateTimeOffset At { get; init; }
    public double SessionTime { get; init; }
    public SessionKind Session { get; init; }
    public int Lap { get; init; }
    public float Fraction { get; init; }
    public int Corner { get; init; }
    /// <summary>Nothing happened, but nearly.</summary>
    public bool CloseCall { get; init; }
    /// <summary>-1 when the game has no points (LMU, rFactor 2).</summary>
    public int Points { get; init; } = -1;
    public IncidentCause Cause { get; init; }
    public string Car { get; init; } = "";
    public string GameBuild { get; init; } = "";

    public float Wetness { get; init; }
    public float TrackTemp { get; init; } = float.NaN;
    public float HeadWind { get; init; } = float.NaN;
    public float SideWind { get; init; } = float.NaN;
    public int TyreLaps { get; init; }
    public float Tread { get; init; } = float.NaN;
    public TyreKind Tyre { get; init; }
    public float Fuel { get; init; } = float.NaN;
    public int StintLap { get; init; }

    public float Speed { get; init; } = float.NaN;
    public float Throttle { get; init; } = float.NaN;
    public float Brake { get; init; } = float.NaN;
    /// <summary>Largest rear slip angle in the seconds before, degrees.</summary>
    public float PeakSlide { get; init; } = float.NaN;
    public bool OnKerb { get; init; }
    /// <summary>The floor touched the ground.</summary>
    public bool Bottomed { get; init; }
    /// <summary>Seconds to the nearest car ahead and behind.</summary>
    public float GapAhead { get; init; } = float.NaN;
    public float GapBehind { get; init; } = float.NaN;
    /// <summary>What happened in the ten seconds before, in order: "kerb", "lift", "slide".</summary>
    public IReadOnlyList<string> Chain { get; init; } = [];
}

/// <summary>What the bad passes at a place have in common, compared with the driver's other passes there.</summary>
public enum Condition : byte { None, Wet, Damp, ColdTrack, HotTrack, HeadWind, TailWind, SideWind, WornTyres, ColdTyres, HeavyFuel, CloseTraffic, LateInStint, Kerb, FloorContact }

/// <summary>A place where things keep happening to this driver.</summary>
/// <param name="Count">Incidents plus close calls within the spot.</param>
/// <param name="Sessions">In how many different sessions.</param>
/// <param name="ByChance">Chance that a cluster like this is pure luck, 0..1. Above 0.05 it is only "happened here before".</param>
/// <param name="Strength">How many times more often it happens under this condition than without it, NaN without a condition.</param>
public sealed record HotSpot(float Fraction, int Corner, int Count, int Points, int Sessions, float ByChance, Condition Condition, float Strength);
