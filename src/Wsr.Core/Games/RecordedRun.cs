using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Games;

/// <summary>The car at one place of a lap.</summary>
/// <param name="Time">Seconds since the line.</param>
/// <param name="X">Metres to the east and north of a point that is the same for the whole run, like <see cref="TrackPoint"/>. NaN when the file has no positions.</param>
public readonly record struct TracePoint(float Time, float Speed, float Throttle, float Brake, float Steering, float LatAccel, sbyte Gear, float X, float Y);

/// <summary>One lap to learn from: the same record as of a lap driven live, and the car every ten metres.</summary>
/// <param name="Trace">The point with index i is i times <see cref="Step"/> metres behind the line. Empty when the lap was not driven from line to line.</param>
public sealed record RunLap(LapRecord Lap, IReadOnlyList<TracePoint> Trace)
{
    public const float Step = 10;
}

/// <summary>One drive from getting into the car to getting out: one setup, but perhaps several stints.</summary>
/// <param name="SetupPrint">The same number for the same setup whatever its name is; what changes just by driving is left out. 0 when the file has no setup.</param>
public sealed record RecordedRun(DateTimeOffset At, SessionKind Kind, string GameBuild, TrackInfo Track, PlayerCarInfo Car, long SetupPrint, IReadOnlyList<RunLap> Laps);
