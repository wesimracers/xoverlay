using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>What was learned, kept in memory. What a race adds stays its own.</summary>
internal sealed class TestShelf(TestShelf? below = null) : IKnowledge
{
    private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _documents = [];

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents.TryGetValue(key, out var found) ? found as T : below?.Load(key, type);

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents[key] = document;
}

/// <summary>
/// An invented race and the engineer who watches it, on a track the driver has driven before. A test can change what the game shows,
/// and what the modules make of it, before the engineer looks.
/// </summary>
internal sealed class DirectorRace
{
    /// <summary>Small field, long race, nothing goes wrong: every reason to speak comes from the test.</summary>
    public static readonly DemoScript Calm = DemoScript.Busy with { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 6)], Player = 6, Incidents = [], Seed = 5 };

    private static readonly Lazy<TestShelf> Learned = new(static () =>
    {
        var shelf = new TestShelf();
        var race = new DirectorRace(Calm, knowledge: shelf);
        race.Run(480, 0.05);
        race.Race.End();
        return shelf;
    });

    private readonly RaceSimulator _simulator;
    private readonly Frame _frame = new();

    public DirectorRace(DemoScript? script = null, Action<AppSettings>? set = null, IKnowledge? knowledge = null, Func<string, RaceState, PictureRules, CallSubject, FactSheet>? facts = null, VoiceNotes? notes = null)
    {
        _simulator = new RaceSimulator(script ?? Calm);
        Info = _simulator.Info;
        Race = new RaceState(knowledge ?? new TestShelf(Learned.Value));
        Planted.Silence(Race);
        set?.Invoke(Settings);
        Director = facts is null ? new Director(Line, Desk, () => Settings) { Notes = notes } : new Director(Line, Desk, () => Settings) { Notes = notes, Facts = facts };
    }

    public AppSettings Settings { get; } = new();
    public RaceState Race { get; }
    public RaceInfo Info { get; set; }
    public StageLine Line { get; } = new();
    public StageDesk Desk { get; } = new();
    public Director Director { get; }
    public RaceSimulator Truth => _simulator;

    /// <summary>What the strategist says, until the test lets him say something else.</summary>
    public PaceGoal Goal { get; set; } = PaceGoal.None;
    public StopOption? Plan { get; set; }
    public (int First, int Last) Window { get; set; } = (-1, -1);

    /// <summary>Nobody is ever beside him: invented cars of the same pace can stay so for a whole lap.</summary>
    public bool Alone { get; init; } = true;
    /// <summary>Has the last word on what the game shows.</summary>
    public Action<Frame>? Game { get; set; }
    /// <summary>Has the last word on what the modules say.</summary>
    public Action<RaceState>? Modules { get; set; }
    /// <summary>After the engineer has looked.</summary>
    public Action<RaceState>? Then { get; set; }

    /// <param name="step">Seconds between two looks. Left out: ten per second, in a long wait four.</param>
    public DirectorRace Run(double seconds, double step = 0)
    {
        if (step == 0) step = seconds > 100 ? 0.25 : 0.1;
        _simulator.RunUntil(_simulator.Time + seconds, step, _frame, frame =>
        {
            if (Alone) frame.Player.Beside = SideBySide.Clear;
            Game?.Invoke(frame);
            Race.Update(frame, Info);
            Planted.Set(Race.Strategy, nameof(StrategyDesk.Goal), Goal);
            Planted.Set(Race.Strategy, nameof(StrategyDesk.Plan), Plan);
            Planted.Set(Race.Strategy, nameof(StrategyDesk.Window), Window);
            Modules?.Invoke(Race);
            Line.Step(Race.Now);
            Director.Watch(Race);
            Then?.Invoke(Race);
        });
        return this;
    }

    /// <summary>Runs until it is so, at most so many seconds.</summary>
    public bool Until(Func<bool> reached, double atMost = 240, double step = 0.1)
    {
        for (var end = _simulator.Time + atMost; _simulator.Time < end;)
        {
            Run(step, step);
            if (reached()) return true;
        }
        return false;
    }

    /// <summary>He is to come in at the end of these laps, for fuel and slicks.</summary>
    public DirectorRace Stops(params int[] laps)
    {
        Plan = new StopOption { Stops = [.. laps.Select(lap => new PlannedStop(lap, 40, float.NaN, 'D'))] };
        return this;
    }

    /// <summary>To the lap and place where a test wants to begin.</summary>
    public DirectorRace To(int lap, float place, double step = 0.25)
    {
        Assert.True(Until(() => Race.Frame.PlayerCar.Lap > lap || (Race.Frame.PlayerCar.Lap == lap && Race.Frame.PlayerCar.LapFraction >= place), 4000, step));
        return this;
    }

    /// <summary>What he has said, by its name in Words/Data.</summary>
    public IEnumerable<string> Said => Line.Heard.Select(heard => heard.Call.Name);

    public int Times(string call) => Said.Count(name => name == call);

    /// <summary>All he wanted to say and what became of it, for the message of a test that fails.</summary>
    public string Story() => string.Join("\n", Director.Calls.All.Select(remark => $"{remark.Clock:0.0} lap {remark.Lap} {remark.Call} {remark.Fate} {remark.Why} \"{remark.Text}\"").Append($"now {Race.Now:0.0}, lap {(Race.Me < 0 ? -1 : Race.Frame.PlayerCar.Lap)}"));
}
