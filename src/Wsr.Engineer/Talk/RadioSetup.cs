using System.Runtime.CompilerServices;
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

    /// <summary>False when the driver's own limit is reached: then no line stays open for the next question.</summary>
    public Func<bool> MaySpend { get; init; } = static () => true;

    /// <summary>Hears the driver and speaks the answers. Null when nobody can hear him.</summary>
    public ILiveVoice? Line { get; init; } = Parts.Voice.Part is { } voice and not CascadeVoice ? voice
        : Parts.Ears.Part is not { } ears ? null
        : Parts.Voice.Part ?? new CascadeVoice(ears, Parts.Ears.Model, new Nobody());

    /// <summary>He speaks. Otherwise his words only stand on the screen.</summary>
    public bool Speaks => Parts.Mouth.Part is not null;

    public bool WindowsSpeaks => Parts.Mouth.Part?.Provider == Windows.Provider;

    /// <summary>For a driver who only reads.</summary>
    private sealed class Nobody : ITextToSpeech
    {
        public string Provider => "none";
        public int SampleRate => 24_000;
        public IReadOnlyList<VoiceInfo> Voices => [];
        public bool Exact => true;

        public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
        {
            await Task.CompletedTask;
            yield break;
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
        static (call, race, rules, stop) => Lookups.AnswerAsync(call, call.Name == Lookups.CompareTarget ? race : race.OnScreen, rules, stop));

    /// <summary>There is somebody who works on the setup with the driver: then the brains may pass on what he says about his car.</summary>
    public bool HasGarage { get; init; }

    /// <summary>What the driver's own words for his car mean.</summary>
    public Func<IReadOnlyList<OwnWord>> Words { get; init; } = static () => [];

    /// <summary>The race is one of another day: nothing can be noted down for it.</summary>
    public bool IsOver { get; init; }
}
