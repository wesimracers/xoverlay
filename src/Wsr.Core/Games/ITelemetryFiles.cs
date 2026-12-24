using Wsr.Core.Model;

namespace Wsr.Core.Games;

/// <summary>Metres over the driven part of a lap. NaN when the car has no such sensor.</summary>
public readonly record struct HeightRange(float Low, float High, float Mean);

/// <summary>One lap out of a telemetry file that the game wrote.</summary>
/// <param name="Time">NaN when the lap was not driven from line to line, and when LMU does not count it.</param>
/// <param name="Heights">Left front, right front, left rear, right rear, splitter.</param>
/// <param name="SplitterDips">Separate moments below zero, -1 when unknown.</param>
public sealed record RecordedLap(int Stint, int Number, float Time, bool OutLap, bool InLap, bool Complete, IReadOnlyList<HeightRange> Heights, int SplitterDips)
{
    /// <summary>Thickness of the brake discs at the end of the lap in metres, left front, right front, left rear, right rear. Empty when the file does not say.</summary>
    public IReadOnlyList<float> BrakeDiscs { get; init; } = [];
}

public sealed record RecordedSession(DateTimeOffset At, string Track, string Car, string Kind, IReadOnlyList<string> Files)
{
    /// <summary>The setup of the newest file, with the limits of every setting where the game writes them.</summary>
    public SetupSheet? Setup { get; init; }
}

/// <summary>The files with everything the live data leaves out, above all ride heights. Read after the run, never while the game writes.</summary>
public interface ITelemetryFiles
{
    Task<IReadOnlyList<RecordedSession>> NewestAsync(int files, CancellationToken stop);

    Task<IReadOnlyList<RecordedLap>> LapsAsync(RecordedSession session, CancellationToken stop);

    /// <summary>What there is to learn from an older session. Meant for the background: it stops within a second when asked to.</summary>
    Task<IReadOnlyList<RecordedRun>> RunsAsync(RecordedSession session, CancellationToken stop);
}
