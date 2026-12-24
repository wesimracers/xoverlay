using System.Runtime.InteropServices;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Why a lap may not be comparable with others.</summary>
[Flags]
public enum LapMarks : ushort
{
    None = 0,
    /// <summary>Ended in the pit lane.</summary>
    In = 1 << 0,
    /// <summary>Started in the pit lane.</summary>
    Out = 1 << 1,
    /// <summary>Full-course yellow, safety car or red flag during the lap.</summary>
    Neutralised = 1 << 2,
    /// <summary>The car got incident points (own car only) or left the track.</summary>
    Incident = 1 << 3,
    OffTrack = 1 << 4,
    /// <summary>First lap after the start of the session or race.</summary>
    First = 1 << 5,
    /// <summary>We did not see the whole lap.</summary>
    Incomplete = 1 << 6,
    /// <summary>More than 7% slower than the car's usual lap.</summary>
    Slow = 1 << 7,
    /// <summary>First full lap on tyres fitted at the last stop.</summary>
    FreshTyres = 1 << 8,
    /// <summary>The track became clearly wetter or drier during the lap.</summary>
    TrackChanged = 1 << 9,
    /// <summary>Fuel was added during the lap.</summary>
    Refuelled = 1 << 10,
    /// <summary>The game says the lap does not count.</summary>
    Invalid = 1 << 11,
    /// <summary>Another car was within 1.5 seconds ahead for more than a tenth of the lap.</summary>
    Traffic = 1 << 12,
}

/// <summary>One finished lap of one car.</summary>
/// <param name="Time">Lap time in seconds as the game reports it, or measured by us when it does not. NaN when unknown.</param>
/// <param name="EndedAt">Session time of the line crossing, from <see cref="RaceState.Passed"/>.</param>
/// <param name="Tyre">What the game said, see <see cref="TyreMark"/>. Not checked: for wet against dry ask <see cref="TyreBook.Kind"/>.</param>
/// <param name="StintLap">1 for the first lap after a stop.</param>
/// <param name="TyreLaps">Laps on these tyres, 1 = first; not StintLap after a stop for fuel only. -1 when unknown.</param>
/// <param name="FuelUsed">Litres, own car only.</param>
/// <param name="FuelLeft">Litres in the tank at the end of the lap, own car only.</param>
/// <param name="EnergyUsed">Percent of virtual energy like in <see cref="ResourcePlan"/>, every car (LMU).</param>
/// <param name="TrafficCost">Seconds lost to other classes, estimated from the passes. Take it off before comparing laps, never before forecasting.</param>
public readonly record struct LapRecord(int Number, float Time, LapMarks Marks, double EndedAt, char Tyre, byte Wetness, short StintLap, short TyreLaps,
    float FuelUsed, float FuelLeft, float EnergyUsed, float TrackTemp, float TrafficCost)
{
    private const LapMarks NotClean = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incident | LapMarks.OffTrack | LapMarks.First
        | LapMarks.Incomplete | LapMarks.Slow | LapMarks.Refuelled | LapMarks.Invalid;

    /// <summary>For the averages on display.</summary>
    public bool IsClean => (Marks & NotClean) == 0 && Time > 0;

    /// <summary>For pace and forecasts: also without the slow first lap on new tyres and laps on a changing track.</summary>
    public bool CountsForPace => IsClean && (Marks & (LapMarks.FreshTyres | LapMarks.TrackChanged)) == 0;

    /// <summary>Usable for fuel and energy use: a lap with an incident, a slow or an invalid lap burns like any other.</summary>
    public bool CountsForFuel => (Marks & (LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incomplete | LapMarks.Refuelled)) == 0;
}

/// <summary>The laps of one car in this session.</summary>
public sealed class CarLaps
{
    private readonly List<LapRecord> _laps = new(64);

    /// <summary>
    /// Oldest first. A lap is added once, complete and for good, as soon as the game has published its time, after 4 seconds
    /// with our own; LapCompleted is raised then. Whoever records a trace of the lap keeps the finished one until that moment.
    /// </summary>
    public ReadOnlySpan<LapRecord> All => CollectionsMarshal.AsSpan(_laps);
    /// <summary>The newest finished lap with a known time, whatever its marks. NaN when none.</summary>
    public float Last { get; internal set; } = float.NaN;
    /// <summary>Fastest completed lap between 20 and 2000 seconds, also when the game calls it invalid.</summary>
    public float Best { get; internal set; } = float.NaN;
    /// <summary>Session time at which the running lap began, NaN when we did not see it.</summary>
    public double RunningSince { get; internal set; } = double.NaN;
    /// <summary>Marks collected so far on the running lap.</summary>
    public LapMarks RunningMarks { get; internal set; }

    /// <summary>Mean of the newest clean laps within 5% of the best one: the AVG column, normally over 5 laps. NaN when there are none.</summary>
    public float AverageOf(int laps)
    {
        float sum = 0;
        var count = 0;
        for (var i = _laps.Count - 1; i >= 0 && count < laps; i--)
        {
            if (!_laps[i].IsClean || _laps[i].Time > Best * 1.05f) continue;
            sum += _laps[i].Time;
            count++;
        }
        return count == 0 ? float.NaN : sum / count;
    }

    internal void Add(in LapRecord lap) => _laps.Add(lap);

    internal void Clear()
    {
        _laps.Clear();
        Last = Best = float.NaN;
        RunningSince = double.NaN;
        RunningMarks = LapMarks.None;
    }
}

/// <summary>Lap times of every car, with the reasons why a lap does not count.</summary>
public sealed class LapBook : RaceModule
{
    private readonly CarLaps[] _cars = new CarLaps[Frame.MaxCars];

    public LapBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarLaps();
    }

    public CarLaps this[int car] => _cars[car];
    /// <summary>Fastest lap of the whole session per class id is asked here; NaN when unknown.</summary>
    public float ClassBest(int classId) => float.NaN;

    public override void Reset()
    {
        foreach (var car in _cars) car.Clear();
    }

    public override void Update()
    {
    }
}
