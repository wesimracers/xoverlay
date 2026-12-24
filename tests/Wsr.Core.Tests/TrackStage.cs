using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>What was learned, kept as text like on the disk. A new race with the same shelf is the next evening.</summary>
internal sealed class TrackShelf : IKnowledge
{
    private readonly Dictionary<KnowledgeKey, string> _kept = [];

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept.TryGetValue(key, out var json) ? JsonSerializer.Deserialize(json, type) : null;

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept[key] = JsonSerializer.Serialize(document, type);
}

/// <summary>An invented race and the race state that watches it. The race state goes on when a module fails, so a fault would pass unseen: here every one counts.</summary>
internal sealed class TrackEvening
{
    private static readonly ConcurrentQueue<string> Faults = new();
    public readonly RaceState Race;
    public readonly RaceSimulator Truth;
    public readonly List<RaceEvent> Events = [];
    /// <summary>Changes what the game shows before the race state sees it.</summary>
    public Action<Frame>? Edit;
    private readonly Frame _frame = new();
    private readonly double _step;
    private long _seen;

    public TrackEvening(DemoScript script, IKnowledge? knowledge = null, double perSecond = 20)
    {
        (Race, Truth, _step) = (new RaceState(knowledge ?? NoKnowledge.Instance), new RaceSimulator(script), 1 / perSecond);
        Info = Truth.Info;
    }

    static TrackEvening() => Log.Written += line =>
    {
        if (line.Contains("error TrackModel", StringComparison.Ordinal) || line.Contains("error DrivingAnalysis", StringComparison.Ordinal) || line.Contains("error background work", StringComparison.Ordinal)) Faults.Enqueue(line);
    };

    public RaceInfo Info { get; set; }

    /// <summary>One car alone, always the same lap.</summary>
    public static DemoScript Alone(DemoClass type, params Plant[] plants) => DemoScript.Dry with { Field = [(type, 1)], Player = 0, Noise = 0, Formation = 10, Plants = plants };

    public void Run(double until, Action<Frame>? each = null)
    {
        Truth.RunUntil(until, _step, _frame, frame =>
        {
            Edit?.Invoke(frame);
            Race.Update(frame, Info);
            each?.Invoke(frame);
            while (Race.Events.TryNext(ref _seen, out var next)) Events.Add(next);
        });
        Assert.Empty(Faults);
    }

    /// <summary>Until the player has done so many laps, and some seconds more.</summary>
    public void RunLaps(double laps, Action<Frame>? each = null)
    {
        while (Truth.Distance(Race.Frame.PlayerIndex < 0 ? 0 : Race.Frame.PlayerIndex) < laps) Run(Truth.Time + _step, each);
    }
}
