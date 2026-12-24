namespace Wsr.Core.Race;

/// <summary>Sector times of every car. Times are per sector, never added up, whatever the game does.</summary>
public sealed class SectorBoard(RaceState race) : RaceModule(race)
{
    public const int MaxSectors = 12;

    /// <summary>Timing sectors of this track, 0 when unknown.</summary>
    public int Count { get; private set; }
    /// <summary>The three longest sectors by mean time, in driving order: the ones worth showing.</summary>
    public ReadOnlySpan<int> Shown => default;
    /// <summary>Sector the player is in, -1 when unknown.</summary>
    public int Current { get; private set; } = -1;

    /// <summary>
    /// Time of a sector on the car's latest finished lap. NaN for the whole lap when a border was missed or the sectors do
    /// not add up to the game's lap time within one second; never an older lap. The Sectors overlay ranks cars by this lap:
    /// three on dry and three on wet tyres, or five of one kind. The player's row shows the running lap where it is known.
    /// </summary>
    public float Last(int car, int sector) => float.NaN;
    /// <summary>Time of a sector on the car's best lap. NaN when unknown. A lap counts only when its sectors add up to the game's lap time within one second.</summary>
    public float OnBestLap(int car, int sector) => float.NaN;
    /// <summary>The car's fastest time ever in this sector.</summary>
    public float Best(int car, int sector) => float.NaN;
    /// <summary>Fastest time in a class, or in all classes with -1.</summary>
    public float ClassBest(int classId, int sector) => float.NaN;
    /// <summary>Sum of the car's best sectors.</summary>
    public float Ideal(int car) => float.NaN;
    /// <summary>Sector times of the running lap, NaN for sectors not finished yet.</summary>
    public float Running(int car, int sector) => float.NaN;

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
