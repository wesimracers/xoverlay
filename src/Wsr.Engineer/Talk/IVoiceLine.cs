using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>Something the engineer says on his own, or an answer that needs no AI. The director makes it on the race thread, the voice line speaks it.</summary>
/// <param name="Name">The fixed call as in Words/Data: "fuel.short", "answer.gap-ahead". It also says how urgent it is.</param>
/// <param name="Facts">All it rests on, read in the moment of the decision. "Prove it" shows them.</param>
/// <param name="Room">Seconds until the driver needs his ears again: a sentence that does not fit is said in its short form.</param>
/// <param name="Until">On the clock of <see cref="RaceState.Now"/>. Later it would be old news: dropped.</param>
/// <param name="Car">Gets a frame in the lists while he speaks of it, -1 = nobody.</param>
/// <param name="Free">The AI may find its own words for it, through the same check. Never for anything that cannot wait.</param>
/// <param name="Line">The sentence, when the director has chosen it already. For a free call it is what is said when the AI finds nothing better.</param>
/// <param name="Note">The driver's own voice, played after the sentence.</param>
public sealed record Call(string Name, FactSheet Facts, float Room = float.PositiveInfinity, double Until = double.PositiveInfinity, int Car = -1, bool Free = false, Line? Line = null,
    VoiceNote? Note = null);

/// <param name="Text">What the driver really heard, cut where it was cut off.</param>
/// <param name="Call">Null for an answer out of a conversation.</param>
/// <param name="Whole">False when it was stopped half-way or could not be said.</param>
public sealed record Spoken(string Text, Call? Call, bool Whole)
{
    /// <summary>What the words rest on, for "prove it".</summary>
    public IReadOnlyList<Fact> Facts { get; init; } = [];
    /// <summary>How long it took to hear it, without the wait before the first sound. NaN when nobody knows.</summary>
    public float Seconds { get; init; } = float.NaN;
}

public enum LineState : byte { Silent, Listening, Thinking, Speaking }

/// <summary>The engineer's mouth, as the director sees it. Fit for the race thread: nothing waits, nothing throws.</summary>
public interface IVoiceLine
{
    /// <summary>Anything but Silent: nobody else may begin to speak. The race chat asks too.</summary>
    LineState State { get; }

    /// <summary>The last thing that was said, replaced as a whole.</summary>
    Spoken? Last { get; }

    /// <summary>The language he speaks now, "pt-BR": whoever is asked in another one is ahead of his settings. Empty = that of the settings. Any thread.</summary>
    string LanguageNow => "";

    /// <summary>Will probably be said in some seconds: sentence and sound can be made now, a clip in the AI's voice takes a moment. A newer one takes its place.</summary>
    void Prepare(Call call);

    /// <summary>Says it now. What was prepared starts at once. When the AI's voice would come too late, the voice of Windows says it.</summary>
    void Say(Call call);

    /// <summary>The driver needs his ears, or it is not true any more: silent within a tenth of a second.</summary>
    void Stop();
}
