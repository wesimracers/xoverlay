using System.Diagnostics;
using Wsr.Core.Games;
using Wsr.Core.Model;

namespace Wsr.Core.Demo;

/// <summary>An invented race in real time, for trying the app without a game. It starts in the middle of the race so that every overlay has something to show.</summary>
public sealed class DemoReader(DemoScript script, double startAt = 900) : IGameReader
{
    private readonly RaceSimulator _race = new(script);
    private long _last;

    public Sim Sim => script.Sim;
    public IReadOnlyList<string> ProcessNames => [];
    public nint NewsEvent => 0;
    public RaceInfo Info => _race.Info;
    public string? Problem => null;

    /// <summary>Set by the loop: frames of the past are handed over as fast as they can be taken.</summary>
    public bool CatchingUp => _race.Time < startAt;

    public ReadResult Read(Frame frame)
    {
        if (CatchingUp)
        {
            _race.Step(0.1, frame);
            _last = Stopwatch.GetTimestamp();
            return ReadResult.Fresh;
        }
        var passed = Stopwatch.GetElapsedTime(_last).TotalSeconds;
        if (passed < 1 / 60.0) return ReadResult.Nothing;
        _last = Stopwatch.GetTimestamp();
        _race.Step(Math.Min(passed, 0.25), frame);
        return ReadResult.Fresh;
    }

    public void Close()
    {
    }

    public void Dispose()
    {
    }
}
