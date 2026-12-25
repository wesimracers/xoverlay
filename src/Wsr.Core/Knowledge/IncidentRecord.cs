using Wsr.Core.Model;

namespace Wsr.Core.Knowledge;

/// <summary>
/// One incident or close call with everything that was true at that moment: the raw material for finding patterns.
/// Values are NaN when unknown.
/// </summary>
public sealed record IncidentRecord
{
    public DateTimeOffset At { get; init; }
    /// <summary>When and where it began, not when the game counted it.</summary>
    public double SessionTime { get; init; }
    public SessionKind Session { get; init; }
    public int Lap { get; init; }
    /// <summary>To show or say it: <see cref="Race.TrackModel.PlaceAt"/>.</summary>
    public float Fraction { get; init; }
    /// <summary>Nothing happened, but nearly.</summary>
    public bool CloseCall { get; init; }
    /// <summary>-1 when the game has no points (LMU, rFactor 2).</summary>
    public int Points { get; init; } = -1;
    public IncidentCause Cause { get; init; }
    public string Car { get; init; } = "";
    public string GameBuild { get; init; } = "";
    /// <summary>Number of the session on this track in this class: the same number = the same session.</summary>
    public int Visit { get; init; }
    /// <summary>What was special at that moment: bit n is set for the <see cref="Condition"/> with the number n.</summary>
    public int Conditions { get; init; }

    public float Wetness { get; init; }
    public float TrackTemp { get; init; } = float.NaN;
    public float HeadWind { get; init; } = float.NaN;
    public float SideWind { get; init; } = float.NaN;
    /// <summary>Laps on these tyres before the running one, -1 when unknown.</summary>
    public int TyreLaps { get; init; } = -1;
    public float Tread { get; init; } = float.NaN;
    public TyreKind Tyre { get; init; }
    public float Fuel { get; init; } = float.NaN;
    public int StintLap { get; init; }

    public float Speed { get; init; } = float.NaN;
    public float Throttle { get; init; } = float.NaN;
    public float Brake { get; init; } = float.NaN;
    /// <summary>Largest rear slip angle from three seconds before until it was over, degrees.</summary>
    public float PeakSlide { get; init; } = float.NaN;
    public bool OnKerb { get; init; }
    /// <summary>The floor touched the ground.</summary>
    public bool Bottomed { get; init; }
    /// <summary>Seconds to the nearest car on the track ahead and behind.</summary>
    public float GapAhead { get; init; } = float.NaN;
    public float GapBehind { get; init; } = float.NaN;
    /// <summary>What happened from ten seconds before until it was over, in order: "kerb", "lift", "slide", "off track".</summary>
    public IReadOnlyList<string> Chain { get; init; } = [];
}

/// <summary>What the bad passes at a place have in common, compared with the driver's other passes there.</summary>
public enum Condition : byte { None, Wet, Damp, ColdTrack, HotTrack, HeadWind, TailWind, SideWind, WornTyres, ColdTyres, HeavyFuel, CloseTraffic, LateInStint, Kerb, FloorContact }

/// <summary>A place where things keep happening to this driver.</summary>
/// <param name="Fraction">To show or say it: <see cref="Race.TrackModel.PlaceAt"/>.</param>
/// <param name="Count">Incidents plus close calls within the spot.</param>
/// <param name="Sessions">In how many different sessions.</param>
/// <param name="ByChance">Chance that a cluster like this is pure luck, 0..1. Above 0.05 it is only "happened here before".</param>
public sealed record HotSpot(float Fraction, int Count, int Points, int Sessions, float ByChance, Condition Condition)
{
    /// <summary>How many of <see cref="Count"/> happened under the condition, and the share of the driver's other passes here that had it too: "4 of 6, normally 1 of 5".</summary>
    public int With { get; init; }
    public float Usual { get; init; } = float.NaN;
    /// <summary>Enough cases to call the condition a strong pattern. Otherwise it is a possible one, never a cause.</summary>
    public bool Strong { get; init; }
    /// <summary>How many of them were real incidents of this session.</summary>
    public int Today { get; init; }
    /// <summary>A hot spot. Anything less only "happened here before".</summary>
    public bool Proven => ByChance < Luck && Count >= Enough && Sessions >= 2;
    /// <summary>The same corner again and again in this session. For another evening that proves nothing, for the next laps it does.</summary>
    public bool Again => ByChance < Luck && Today >= Enough;
    private const float Luck = 0.05f;
    private const int Enough = 3;
}
