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
    /// <summary>Cars of marked drivers, by car index. Worked out again for every new <see cref="RaceInfo"/>.</summary>
    public IReadOnlySet<int> MarkedCars { get; set; } = new HashSet<int>();
    /// <summary>The driver arranges overlays: show sample content when there is no data.</summary>
    public bool Editing { get; set; }
}

/// <param name="Beats">Beats per minute, 0 when nothing arrives.</param>
/// <param name="Clock">Our steady clock when it arrived.</param>
public sealed record HeartRate(int Beats, double Clock)
{
    public static readonly HeartRate None = new(0, double.NegativeInfinity);
}

public sealed record ChatLine(string Platform, string Author, string Text, bool Mine, bool Highlight);

/// <summary>The last few messages of the race chat.</summary>
/// <param name="ReplyTo">Who gets the draft, in words: "Mark on Twitch". Empty = nobody chosen, so nothing can be sent.</param>
/// <param name="Note">The last reply or the connection: "sent", "not sent: slow mode", "maybe sent, check the chat".</param>
public sealed record ChatPanel(IReadOnlyList<ChatLine> Lines, string Draft, bool Recording, string ReplyTo, string Note)
{
    public static readonly ChatPanel Empty = new([], "", false, "", "");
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

    /// <summary>The size it needs with this style. Fixed until a setting changes.</summary>
    public abstract (int Width, int Height) Measure(OverlayStyle style);

    /// <summary>Writes the picture. <paramref name="list"/> has been started with the right size and background.</summary>
    public abstract void Compose(OverlayContext context, OverlayStyle style, DisplayList list);

    /// <summary>False hides the overlay because this game or car has no such data, for example wind in LMU.</summary>
    public virtual bool HasData(OverlayContext context) => true;

    /// <summary>True when this style contains something to click, for example the RPT column. Only then its window takes clicks; all others let them through to the game.</summary>
    public virtual bool TakesClicks(OverlayStyle style) => false;

    /// <summary>What a mouse click at this place means, if anything.</summary>
    public virtual AppCommand Click(OverlayContext context, OverlayStyle style, int x, int y) => default;
}
