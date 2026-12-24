namespace Wsr.Core.Race;

/// <summary>The one thing that matters in this minute, most important first.</summary>
public enum NowKind : byte
{
    None,
    /// <summary>A penalty to serve or a repair flag.</summary>
    Penalty,
    /// <summary>From the pit entry to the exit. Value = metres to the box, then seconds of work left.</summary>
    PitLane,
    BoxThisLap,
    FasterBehind,
    SlowerAhead,
    Slippery,
    /// <summary>A fight for position. Place = where the driver is quicker.</summary>
    Fight,
    NotYourRace,
    /// <summary>For some seconds after a stop or a yellow. Before and Value = class position.</summary>
    Changed,
    OtherTyres,
    StopWindow,
}

/// <param name="Count">Cars in the group.</param>
/// <param name="Seconds">Until it happens, or the gap. NaN when it makes no sense.</param>
/// <param name="Place">Kind Unknown when we do not know it well enough to name it.</param>
public readonly record struct NowTopic(NowKind Kind, int Car, int Count, float Seconds, Place Place, float Value, float Before, Trust Trust);

/// <summary>
/// Chooses what the driver should know right now. The panel shows it and the engineer takes his subject from it, so voice
/// and screen never disagree. A topic stays at least five seconds; only penalty, pit lane, box and faster cars cut in.
/// </summary>
public sealed class NowBoard(RaceState race) : RaceModule(race)
{
    public NowTopic Topic { get; private set; }
    /// <summary>Our clock when this topic began.</summary>
    public double Since { get; private set; }

    public override void Reset() => Topic = default;

    public override void Update()
    {
    }
}
