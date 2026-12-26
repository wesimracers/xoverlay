using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>What an overlay may look at. The extras are complete snapshots, replaced as a whole by other threads.</summary>
public sealed class OverlayContext(RaceState race)
{
    public RaceState Race { get; } = race;
    /// <summary>Seconds. So long whatever glides goes on without news of the game.</summary>
    public const double LongestWait = 0.5;
    /// <summary>Seconds since the newest reading of the game, for what glides: some games have news only five times a second. 0 in a replay: its clock stands still with its picture.</summary>
    public double Late { get; set; }

    /// <summary>Right before a picture of this moment is made.</summary>
    /// <param name="clock">Our own, see <see cref="RaceState.Now"/>.</param>
    public void Go(double clock) => Late = Race.IsPast ? 0 : Math.Clamp(clock - Race.Now, 0, LongestWait);

    public HeartRate Heart { get; set; } = HeartRate.None;
    /// <summary>Others are watching, and some may be rivals: what comes out of fuel, stops and plans stays away also where it would only change a colour.</summary>
    public bool HidesPlans { get; set; }
    /// <summary>Others are watching: what the driver has bought for himself, a lap of a coach, is not for them.</summary>
    public bool ForViewers { get; set; }
    /// <summary>For the preview and while the driver arranges: an overlay that is mostly empty (alerts, traffic) shows an example.</summary>
    public bool Example { get; set; }
    /// <summary>The driver is out of the car: an overlay may be larger and tell more. Changes only together with the size, see <see cref="Overlay.Measure"/>.</summary>
    public bool Garage { get; set; }
    public ChatPanel Chat { get; set; } = ChatPanel.Empty;
    public EngineerCard Card { get; set; } = EngineerCard.Empty;
    public PointedCar Pointed { get; set; } = PointedCar.None;
    /// <summary>What a short press of the talk button does now: "what was that". Empty = nothing special.</summary>
    public string Tap { get; set; } = "";
    /// <summary>What the driver just switched, shown for two seconds.</summary>
    public Notice Notice { get; set; } = Notice.None;
    /// <summary>For the grid: whether anything is still wrong before the race. Null = nobody has looked, or the race is on.</summary>
    public CheckUp? CheckUp { get; set; }
    /// <summary>Cars of marked drivers, by car index. Worked out again for every new <see cref="RaceInfo"/>.</summary>
    public IReadOnlySet<int> MarkedCars { get; set; } = new HashSet<int>();
}

/// <summary>The car the engineer is talking about: its row gets a frame for three seconds, never while the driver brakes.</summary>
public sealed record PointedCar(int Car, double Until)
{
    public static readonly PointedCar None = new(-1, double.NegativeInfinity);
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

/// <param name="Platform">"Twitch", "YouTube", "Discord"; empty = a line of our own.</param>
/// <param name="Channel">Where it was written, when that is worth a word: "#team".</param>
/// <param name="Highlight">Meant for the driver, or somebody paid for it.</param>
/// <param name="Target">The one who gets the answer.</param>
public sealed record ChatLine(string Platform, string Channel, string Author, string Text, bool Mine, bool Highlight, bool Target = false);

/// <summary>The last few messages of the race chat. <see cref="Empty"/> itself means that there is no chat.</summary>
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

    /// <summary>Of the list, or of the passage to read. Empty = the list is something to do.</summary>
    public string Title { get; init; } = "";
    /// <summary>What the buttons for tests mean while he waits for an answer, by their names on the page Buttons.</summary>
    public IReadOnlyList<(string Button, string Meaning)> Keys { get; init; } = [];
    /// <summary>A passage to read in the garage, for example from the manual of the car.</summary>
    public string Passage { get; init; } = "";
    /// <summary>The proposal is an order that he has spoken himself: his word makes it valid, and a short press only brings the question again.</summary>
    public bool ByVoice { get; init; }
    /// <summary>The list is something to turn in the cockpit: it is needed on the track.</summary>
    public bool InCar { get; init; }

    /// <summary>What he can do now, as a sign and what stands behind it.</summary>
    /// <param name="tap">What a short press of the talk button does, see <see cref="OverlayContext.Tap"/>.</param>
    public (string Sign, string Does) Hint(string tap) => ByVoice && Proposal.Length > 0 ? ("SAY", "yes") : ("TAP", tap);
}

/// <summary>
/// One overlay. It only describes its picture; windows, painting and timing are none of its business. Compose writes the
/// whole picture every time, the app finds out what changed. Rules: no allocation on ordinary frames (use stackalloc and
/// TryFormat), never show 0 for unknown, never change the size while driving.
/// </summary>
public abstract class Overlay
{
    /// <summary>The one clock of all overlays. Each paints on a part of its steps, see <see cref="OverlaySpec.Rate"/>.</summary>
    public const int StepsPerSecond = 30;

    /// <summary>A rate beyond that clock: a new picture with every one of the game, sixty times per second at most. For the few where a movement has to be as smooth as in the game itself.</summary>
    public const int WithTheGame = 60;

    public abstract OverlaySpec Spec { get; }

    /// <summary>The size it needs. Asked again when a setting, the session (game, classes) or <see cref="OverlayContext.Garage"/> changed, and now and then in the garage. Never while driving.</summary>
    public abstract (int Width, int Height) Measure(OverlayContext context, OverlayStyle style);

    /// <summary>Writes the picture. <paramref name="list"/> has been started with the right size and background.</summary>
    public abstract void Compose(OverlayContext context, OverlayStyle style, DisplayList list);

    /// <summary>False hides the overlay because this game or car has no such data, for example wind in LMU.</summary>
    public virtual bool HasData(OverlayContext context) => true;

    /// <summary>The ids of other overlays that it shows in itself with these settings: he does not need them once more beside it.</summary>
    public virtual IReadOnlyList<string> Holds(OverlaySettings settings) => [];

    /// <summary>For those that go with the game (<see cref="WithTheGame"/>): false while everything in it stands still, so that nobody works out the same picture sixty times a second.</summary>
    public virtual bool Moves(OverlayContext context, OverlayStyle style) => true;

    /// <summary>It shows something to click with this style: its window takes clicks even when all others let them through.</summary>
    public virtual bool WantsClicks(OverlayStyle style) => false;

    /// <summary>What a mouse click at this place means, if anything.</summary>
    public virtual AppCommand Click(OverlayContext context, OverlayStyle style, int x, int y) => default;
}
