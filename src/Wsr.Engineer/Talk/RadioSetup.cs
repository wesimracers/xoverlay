using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>Who listens, thinks and speaks, and how. When the driver changes something, a new one takes its place as a whole.</summary>
/// <param name="Windows">Speaks when the chosen voice is late or does not work.</param>
public sealed record RadioSetup(EngineerParts Parts, ITextToSpeech Windows, EngineerSettings Settings, PictureRules Rules)
{
    /// <summary>Where the brains get their facts from. Tests bring their own.</summary>
    public Knowledge Knows { get; init; } = Knowledge.Everything;

    /// <summary>Where the sentences that cannot wait are kept in the voices of the services. Null: they are made when they are needed.</summary>
    public ClipStore? Store { get; init; }

    /// <summary>Learns what an answer takes and costs.</summary>
    public AnswerMeter Meter { get; init; } = new();

    /// <summary>False when the driver's own limit is reached: then no line stays open for the next question.</summary>
    public Func<bool> MaySpend { get; init; } = static () => true;

    /// <summary>Hears the driver and speaks the answers. Null when nobody can hear him.</summary>
    public ILiveVoice? Line { get; init; } = Parts.Listener is null ? null : Parts.Voice.Part ?? new CascadeVoice(Parts.Ears.Part, Parts.Ears.Model, new NoMouth());

    /// <summary>He speaks. Otherwise his words only stand on the screen.</summary>
    public bool Speaks => Parts.Mouth.Part is not null;

    public bool WindowsSpeaks => Parts.Mouth.Part?.Provider == Windows.Provider;
}

/// <summary>What an answer of the AI takes and costs with what the driver has chosen: the mean of the last ten, measured. Any thread.</summary>
/// <param name="spent">All that was paid until now, in US dollars.</param>
public sealed class AnswerMeter(Func<decimal>? spent = null)
{
    private const int Most = 10;
    private readonly Lock _gate = new();
    private readonly Queue<(double Seconds, decimal Usd)> _last = [];

    internal decimal Spent => spent?.Invoke() ?? 0;

    /// <summary>Zero as long as he has answered nothing.</summary>
    public (float Seconds, float Cents) Mean
    {
        get
        {
            lock (_gate) return _last.Count == 0 ? default : ((float)_last.Average(answer => answer.Seconds), (float)_last.Average(answer => answer.Usd * 100));
        }
    }

    /// <param name="seconds">From letting go of the button to the first sentence.</param>
    internal void Add(double seconds, decimal usd)
    {
        lock (_gate)
        {
            _last.Enqueue((seconds, usd));
            if (_last.Count > Most) _last.Dequeue();
        }
    }
}

/// <param name="Picture">The situation in about a page. On the race thread.</param>
/// <param name="LookUps">What a brain can ask, always the same list in the same order.</param>
/// <param name="LookUpAsync">Called on the race thread, may end elsewhere.</param>
public sealed record Knowledge(Func<RaceState, PictureRules, FactSheet> Picture, IReadOnlyList<ToolSpec> LookUps,
    Func<ToolCall, RaceState, PictureRules, CancellationToken, Task<FactSheet>> LookUpAsync)
{
    /// <summary>
    /// He asks about what he is looking at: while the game shows a replay, and we know that moment, it is the race of then. His target
    /// lap is in no recording: it belongs to the laps of today.
    /// </summary>
    public static readonly Knowledge Everything = new(static (race, rules) => RacePicture.Whole(race.OnScreen, rules), Lookups.All,
        static (call, race, rules, stop) => Lookups.AnswerAsync(call, call.Name == Lookups.CompareTarget ? race : race.OnScreen, rules, stop)) { Background = static (race, rules) => RacePicture.Seldom(race.OnScreen, rules) };

    /// <summary>What seldom changes: it goes to the AI before the conversation, and the services keep it. On the race thread. Null = nothing.</summary>
    public Func<RaceState, PictureRules, FactSheet?> Background { get; init; } = static (_, _) => null;

    /// <summary>What is known about his car in general, as JSON. It goes the same way, but his words are not checked by it: it says nothing about this race. On the race thread. Empty = nothing.</summary>
    public Func<RaceState, string> CarSheet { get; init; } = static _ => "";

    /// <summary>What the driver wants him to know in every talk. It may read a file, so never on the race thread.</summary>
    public Func<IReadOnlyList<string>> Notes { get; init; } = static () => [];

    /// <summary>What he looks for and knows, see <see cref="Core.Knowledge.AiBook"/>. It may read a file. Asked once for every talk that begins.</summary>
    public Func<string?> Handbook { get; init; } = static () => null;

    /// <summary>There is somebody who works on the setup with the driver: then the brains may pass on what he says about his car.</summary>
    public bool HasGarage { get; init; }

    /// <summary>What the driver's own words for his car mean.</summary>
    public Func<IReadOnlyList<OwnWord>> Words { get; init; } = static () => [];

    /// <summary>The brains can change the program itself when he asks for it, see <see cref="AppTools"/>.</summary>
    public bool HasHands { get; init; }

    /// <summary>The race is one of another day: nothing can be noted down for it.</summary>
    public bool IsOver { get; init; }
}
