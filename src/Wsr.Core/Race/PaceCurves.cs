namespace Wsr.Core.Race;

/// <summary>
/// How long each car needs from any place on the lap to any other, learned from its own laps. This is what makes gaps
/// between different classes correct: a gap is the time the car BEHIND needs to reach the place where the car ahead is now.
/// Order of trust: the car's own curve, its class's curve, the game's reference curve scaled to a real lap, distance times
/// lap time.
/// </summary>
public sealed class PaceCurves(RaceState race) : RaceModule(race)
{
    /// <summary>The lap is cut into this many equal pieces.</summary>
    public const int Cells = 200;

    /// <summary>Seconds this car needs from one place to another, driving forwards (a lap fraction may wrap over the line).</summary>
    public Reading Seconds(int car, float from, float to) => Reading.Unknown;

    /// <summary>Seconds until the car behind reaches the place of the car ahead.</summary>
    public Reading Gap(int behind, int ahead) => Reading.Unknown;

    /// <summary>
    /// Time per cell in seconds for one car (index = cell), empty when nothing is known yet. The sum is one lap.
    /// Valid until the next frame.
    /// </summary>
    public ReadOnlySpan<float> CellTimes(int car) => default;

    /// <summary>Median time per cell of a class in this session, empty when unknown.</summary>
    public ReadOnlySpan<float> ClassCellTimes(int classId) => default;

    public override void Update()
    {
    }
}
