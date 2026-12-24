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
/// <param name="Line">The sentence, already chosen for this room: say it as it is. For a free call what is said when the AI has nothing better in time. Null = choose one by the name.</param>
public sealed record Call(string Name, FactSheet Facts, float Room = float.PositiveInfinity, double Until = double.PositiveInfinity, int Car = -1, bool Free = false, Line? Line = null);

/// <param name="Text">What the driver really heard, cut where it was cut off.</param>
/// <param name="Call">Null for an answer out of a conversation.</param>
/// <param name="Whole">False when it was stopped half-way or could not be said.</param>
/// <param name="Clock">Our steady clock at its end.</param>
public sealed record Spoken(string Text, Call? Call, bool Whole, double Clock);

public enum LineState : byte { Silent, Listening, Thinking, Speaking }

/// <summary>The engineer's mouth, as the director sees it. Fit for the race thread: nothing waits, nothing throws.</summary>
public interface IVoiceLine
{
    /// <summary>Anything but Silent: nobody else may begin to speak. The race chat asks too.</summary>
    LineState State { get; }

    /// <summary>The last thing that was said, replaced as a whole before <see cref="State"/> goes back to Silent. A call that could not be said at all: not whole, and no text.</summary>
    Spoken? Last { get; }

    /// <summary>Will probably be said in some seconds: sentence and sound can be made now, a clip in the AI's voice takes a moment. A newer one takes its place.</summary>
    void Prepare(Call call);

    /// <summary>
    /// Says it now, in place of what is being said. What was prepared, with the same <see cref="Call.Facts"/> object, starts at once. When the
    /// AI's voice would come too late, the voice of Windows says it.
    /// </summary>
    void Say(Call call);

    /// <summary>The driver needs his ears, or it is not true any more: silent within a tenth of a second.</summary>
    void Stop();
}
