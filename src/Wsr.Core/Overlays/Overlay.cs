using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>What an overlay may look at. The extras are complete snapshots, replaced as a whole by other threads.</summary>
public sealed class OverlayContext(RaceState race)
{
    public RaceState Race { get; } = race;
    public HeartRate Heart { get; set; } = HeartRate.None;
    public ChatPanel Chat { get; set; } = ChatPanel.Empty;
    public EngineerCard Card { get; set; } = EngineerCard.Empty;
    /// <summary>What the driver just switched, shown for two seconds.</summary>
    public Notice Notice { get; set; } = Notice.None;
    /// <summary>Marks the driver set on other drivers, by driver id. Never contains 0: games that tell no ids cannot have marks.</summary>
    public IReadOnlySet<long> MarkedDrivers { get; set; } = new HashSet<long>();
    /// <summary>The driver arranges overlays: show sample content when there is no data.</summary>
    public bool Editing { get; set; }
}

/// <param name="Text">"Profile: Racing", "Buttons off".</param>
public sealed record Notice(string Text, double Clock)
{
    public static readonly Notice None = new("", double.NegativeInfinity);
}

/// <param name="Beats">Beats per minute, 0 when nothing arrives.</param>
/// <param name="Clock">Our steady clock when it arrived.</param>
public sealed record HeartRate(int Beats, double Clock)
{
    public static readonly HeartRate None = new(0, double.NegativeInfinity);
}

/// <param name="Channel">Discord only.</param>
public sealed record ChatLine(string Platform, string Channel, string Author, string Text, bool Mine, bool Highlight);

/// <summary>The last few messages of the race chat.</summary>
/// <param name="Target">Where the draft goes, for example "Twitch, reply to Mark".</param>
public sealed record ChatPanel(IReadOnlyList<ChatLine> Lines, string Draft, string Target, bool Recording)
{
    public static readonly ChatPanel Empty = new([], "", "", false);
}

/// <param name="Done">Null = open, true = done and checked in the game, false = the game shows something else.</param>
public sealed record CardStep(string Text, string From, string To, bool? Done);

/// <summary>What the engineer shows: the last sentence, a proposal waiting for the driver's button, or a checklist for the garage.</summary>
public sealed record EngineerCard(string Text, string Speaker, bool Listening, bool Thinking, string Proposal, IReadOnlyList<CardStep> Steps, IReadOnlyList<string> Proof, double Clock)
{
    public static readonly EngineerCard Empty = new("", "", false, false, "", [], [], double.NegativeInfinity);
}

/// <summary>
/// One overlay. It only describes its picture; windows, painting and timing are none of its business. Compose writes the
/// whole picture every time, the app finds out what changed. Rules: no allocation on ordinary frames (use stackalloc and
/// TryFormat), never show 0 for unknown, never change the size while driving.
/// </summary>
public abstract class Overlay
{
    public abstract OverlaySpec Spec { get; }

    /// <summary>The size it needs. Asked again when a setting or the session changed (game, classes), never while driving.</summary>
    public abstract (int Width, int Height) Measure(OverlayContext context, OverlayStyle style);

    /// <summary>Writes the picture. <paramref name="list"/> has been started with the right size and background.</summary>
    public abstract void Compose(OverlayContext context, OverlayStyle style, DisplayList list);

    /// <summary>False hides the overlay because this game or car has no such data, for example wind in LMU.</summary>
    public virtual bool HasData(OverlayContext context) => true;

    /// <summary>It shows something to click with this style: its window takes clicks even when all others let them through.</summary>
    public virtual bool WantsClicks(OverlayStyle style) => false;

    /// <summary>What a mouse click at this place means, if anything.</summary>
    public virtual AppCommand Click(OverlayContext context, OverlayStyle style, int x, int y) => default;
}
