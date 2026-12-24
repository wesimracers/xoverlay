using System.Runtime.InteropServices;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>One visit to the pit lane.</summary>
/// <param name="LaneSeconds">From the pit entry line to the exit line.</param>
/// <param name="StandSeconds">Standing still in or near the box; 0 for a drive-through.</param>
/// <param name="FuelAdded">Litres, own car only. With StandSeconds it gives the filling speed.</param>
/// <param name="EnergyAdded">Percent, every car (LMU).</param>
public readonly record struct PitStop(int Lap, double EnteredAt, float LaneSeconds, float StandSeconds, char TyreBefore, char TyreAfter, bool Neutralised, float FuelAdded, float EnergyAdded)
{
    public bool DriveThrough => StandSeconds < 2;
}

public sealed class CarPits
{
    private readonly List<PitStop> _stops = new(8);

    public ReadOnlySpan<PitStop> Stops => CollectionsMarshal.AsSpan(_stops);
    /// <summary>We have watched this car since the green flag. False = <see cref="Stops"/> is only what we saw, and <see cref="StintLaps"/> is -1 until its next stop.</summary>
    public bool Complete { get; internal set; }
    public bool InLane { get; internal set; }
    public bool Standing { get; internal set; }
    /// <summary>Session time of the current or latest pit entry, NaN when never.</summary>
    public double EnteredAt { get; internal set; } = double.NaN;
    /// <summary>Seconds in the pit lane: running while in it, then the length of the latest visit.</summary>
    public float LaneSeconds { get; internal set; } = float.NaN;
    /// <summary>Lap of the latest real stop, -1 when none.</summary>
    public int LastStopLap { get; internal set; } = -1;
    /// <summary>Laps completed since the last stop, or since the start.</summary>
    public int StintLaps { get; internal set; }

    internal void Add(in PitStop stop) => _stops.Add(stop);

    internal void Clear()
    {
        _stops.Clear();
        Complete = false;
        InLane = Standing = false;
        EnteredAt = double.NaN;
        LaneSeconds = float.NaN;
        LastStopLap = -1;
        StintLaps = 0;
    }
}

/// <summary>
/// Pit visits of every car. A flicker of the pit flag shorter than five seconds is not a visit. Driving to the garage in
/// practice or towing is not a stop.
/// </summary>
public sealed class PitBook : RaceModule
{
    private readonly CarPits[] _cars = new CarPits[Frame.MaxCars];

    public PitBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarPits();
    }

    public CarPits this[int car] => _cars[car];

    public override void Reset()
    {
        foreach (var car in _cars) car.Clear();
    }

    public override void Update()
    {
    }
}
