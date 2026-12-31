using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// One warning at a time, never two and never a queue: an old warning is worse than none. Its place on the screen exists from
/// the start, so nothing opens when it comes. What is behind the driver, a blue flag, stands at the lower edge.
/// </summary>
public sealed class AlertsOverlay : Overlay
{
    /// <summary>In the order in which one wins against the others, until the driver chooses another one.</summary>
    private static readonly (string Id, string Title)[] Kinds =
    [
        ("red", "Red flag"), ("penalty", "Penalty or damage flag"), ("hazard", "Stopped or slow car ahead"), ("closing", "Closing fast"), ("caution", "Caution over the whole track"),
        ("yellow", "Yellow flag"), ("debris", "Debris"), ("blue", "Blue flag"), ("last-lap", "Last lap"), ("fuel", "Little fuel or energy"),
    ];
    /// <summary>
    /// Seconds. What stays true for many laps, a penalty for example, is told when it begins and then makes room: it must not
    /// hide a stopped car. What the game or we see for a moment only is not shown at all, and what is shown stays long enough to be
    /// read. The side blocks flash during the first second, twice.
    /// </summary>
    private const double Fades = 8, Sure = 0.3, AtLeast = 2, Flashing = 1, FlashesPerSecond = 2;
    /// <summary>Seconds: what is closer than InSight he sees himself. Whether a car leaves the pits just in front of him is only sure when he is near.</summary>
    private const float InSight = 1.5f, PitExitFrom = 4, ClosingFrom = 0.8f, ClosingTo = 0.3f;
    private const float FewLaps = 2, EnoughLaps = 2.3f;

    /// <param name="Began">Our clock when it became true, NaN = it is not.</param>
    /// <param name="Told">When it was on the screen for the first time, NaN = not yet.</param>
    /// <param name="Subject">What it was about when it was true: another subject is news again.</param>
    private readonly record struct Story(double Began, double Told, int Subject);

    private readonly Story[] _stories = new Story[Kinds.Length];
    private RaceState? _race;
    private int _epoch, _shown = -1;
    private double _since;
    /// <summary>The danger and the gap that were seen last: a car may be gone before anybody can have read about it.</summary>
    private TrafficItem _hazard;
    private float _gap;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "alerts", Title = "Alerts", Purpose = "One warning at a time, the most important first.", Rate = 10, OnByDefault = true, SeeThrough = true, HoldsWhenBusy = false,
        Options =
        [
        // Options = [new OrderOption("order", "What wins", "Only one is shown at a time. Drag the most important one to the top. Without its tick a warning never comes.", Kinds)],  // 261231-193552 CLA
            new OrderOption("order", "What wins", "Only one is shown at a time. Drag the most important one to the top. Without its tick a warning never comes.", Kinds),  // 261231-193552 CLA
            new SwitchOption(Sound, "Sound for a stopped car", "You hear it when a car stands on the road less than 5 seconds ahead. Once for each car.", true),
            new NumberOption(Volume, "How loud", "Its own volume. You hear it when you change it.", StartVolume, 0, 100, 5, "%"),
        ],
    };

    private const string Sound = "sound", Volume = "volume";
    private const float StartVolume = 60;

    /// <summary>For the part of the app that plays it.</summary>
    public static bool HasSound(OverlaySettings settings) => settings.Options.GetValueOrDefault(Sound) != "off";

    /// <returns>0..1.</returns>
    public static float VolumeOf(OverlaySettings settings) => Math.Clamp(float.TryParse(settings.Options.GetValueOrDefault(Volume), out var percent) ? percent : StartVolume, 0, 100) / 100;

    /// <summary>The card without the air that the driver has given it.</summary>
    private static int Lowest(OverlayStyle style) => style.Hero.CapHeight + (8 * style.Unit);

    private static int CardHeight(OverlayStyle style) => style.Raised(Lowest(style));

    private static int StripHeight(OverlayStyle style) => style.HeaderHeight + style.Unit;

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.Widened(style.DigitsToPixels(41)), style.Raised(Lowest(style) + style.LabelHeight) + (2 * style.Unit));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        if (!ReferenceEquals(race, _race) || race.Epoch != _epoch)
        {
            (_race, _epoch, _shown) = (race, race.Epoch, -1);
            Array.Fill(_stories, new Story(double.NaN, double.NaN, 0));
        }
        Follow(race, context.HidesPlans);
        var kind = Choose(race, style.Order("order"));
        if (kind != _shown)
        {
            (_shown, _since) = (kind, race.Now);
            if (kind >= 0 && double.IsNaN(_stories[kind].Told)) _stories[kind] = _stories[kind] with { Told = race.Now };
        }
        var flash = style.Look.Blinking && race.Now - _since < Flashing && (race.Now - _since) * FlashesPerSecond % 1 >= 0.5;
        if (kind >= 0) Draw(race, style, list, kind, !flash);
        if (kind >= 0 || !context.Example) return;
        // Both places: whoever moves it must see how much of the screen it can take.
        Card(style, list, style.Theme.Panel, style.Theme.Key, style.Theme.Caution, "CLOSING FAST", "0.9 s");
        Strip(style, list, lit: true, "");
    }

    /// <summary>Keeps count of what is true and since when. Little fuel is nothing for rivals who watch the stream.</summary>
    private void Follow(RaceState race, bool hidesPlans)
    {
        for (var kind = 0; kind < Kinds.Length; kind++)
        {
            ref var story = ref _stories[kind];
            var id = Kinds[kind].Id;
            var subject = SubjectOf(race, id);
            var goesOn = !double.IsNaN(story.Began) && story.Subject == subject;
            // What is on the screen, and what lasts, ends later than it would begin: values that swing around a border must not flicker.
            if ((hidesPlans && id == "fuel") || !IsTrue(race, id, kind == _shown || (goesOn && Lasts(id)))) story = story with { Began = double.NaN, Told = double.NaN };
            else if (!goesOn)
            {
                story = new Story(double.IsNaN(story.Began) ? race.Now : story.Began, double.NaN, subject);
                if (kind == _shown) _shown = -1;
            }
        }
    }

    /// <summary>The end of a caution, a repair flag after a penalty, and a last lap that has moved because the leader was quicker.</summary>
    private static int SubjectOf(RaceState race, string id) => race.Me < 0 ? 0 : id switch
    {
        "penalty" => (int)race.Status[race.Me], "caution" => (int)(race.Frame.Flags & TrackFlags.OneToGreen), "last-lap" => race.Frame.PlayerCar.Lap, _ => 0,
    };

    /// <summary>The first one of the driver's list that is true now.</summary>
    private int Choose(RaceState race, IReadOnlyList<string> order)
    {
        for (var i = 0; i < order.Count; i++)
        {
            var kind = IndexOf(order[i]);
            if (kind == _shown && race.Now - _since < AtLeast) return kind;
            if (race.Now - _stories[kind].Began >= Sure && !(Lasts(order[i]) && race.Now - _stories[kind].Told >= Fades)) return kind;
        }
        return -1;
    }

    private static int IndexOf(string id)
    {
        var kind = Kinds.Length - 1;
        while (kind >= 0 && Kinds[kind].Id != id) kind--;
        return kind;
    }

    private static bool Lasts(string id) => id is "penalty" or "caution" or "last-lap" or "fuel";

    /// <summary>Also notes what the card says about it.</summary>
    /// <param name="isOn">He has just been told.</param>
    private bool IsTrue(RaceState race, string id, bool isOn)
    {
        if (race.Me < 0) return false;
        var flags = race.Frame.Flags;
        switch (id)
        {
            case "red": return (flags & TrackFlags.Red) != 0;
            case "penalty": return race.Status[race.Me] is CarStatus.Disqualified or CarStatus.Penalty or CarStatus.MustRepair or CarStatus.CutWarning;
            case "hazard":
                foreach (ref readonly var item in race.Traffic.Hazards)
                {
                    var isSame = isOn && item.Car == _hazard.Car;
                    if (!isSame && (!(item.Seconds >= InSight) || item is { Hazard: HazardKind.PitExit, Seconds: > PitExitFrom })) continue;
                    _hazard = item;
                    return true;
                }
                return false;
            case "closing":
                // Side by side it is too late to say so.
                if (!(race.Traffic.ClosingFast && race.Traffic.ClosingGap >= (isOn ? ClosingTo : ClosingFrom))) return false;
                // Half seconds: a number that runs down cannot be read, and only its size matters.
                _gap = MathF.Max(1, MathF.Round(race.Traffic.ClosingGap * 2)) / 2;
                return true;
            case "caution": return (flags & TrackFlags.Caution) != 0;
            case "yellow": return (flags & TrackFlags.Yellow) != 0;
            case "debris": return (flags & TrackFlags.Debris) != 0;
            // At the start iRacing takes a car that is not over the line yet for a lapping one.
            case "blue": return (flags & TrackFlags.Blue) != 0 && !(race.Session.TimeGone < 30);
            case "last-lap": return race.Session.IsRace && (isOn || race.Finish.LastLap) && !race.Laps[race.Me].Finished;
            // In qualifying nobody takes more than he needs.
            default:
                return race.Session.Kind != SessionKind.Qualifying && !race.Pits[race.Me].InLane
                    && race.Scarcer is { Available: true } scarce && scarce.LapsLeft < (isOn ? EnoughLaps : FewLaps) && !(scarce.Margin >= 0);
        }
    }

    private void Draw(RaceState race, OverlayStyle style, DisplayList list, int kind, bool lit)
    {
        var theme = style.Theme;
        var subject = _stories[kind].Subject;
        Span<char> buffer = stackalloc char[16], number = stackalloc char[8];
        var amber = lit ? theme.Caution : theme.Panel;
        switch (Kinds[kind].Id)
        {
            case "red": Card(style, list, theme.FlagRed, Rgba.White, lit ? Rgba.White : theme.FlagRed, "RED FLAG", ""); break;
            case "penalty":
                var status = (CarStatus)subject;
                var word = status switch { CarStatus.Disqualified => "DISQUALIFIED", CarStatus.MustRepair => "REPAIR", CarStatus.CutWarning => "SLOW DOWN", _ => "PENALTY" };
                Card(style, list, Rgba.Black, Rgba.White, !lit ? Rgba.Black : status == CarStatus.MustRepair ? theme.Meatball : Rgba.White, word, "");
                list.Stroke(new Box(0, 0, list.Width, CardHeight(style)), Rgba.White, Math.Max(1, style.Unit / 2));
                break;
            case "hazard":
                var danger = _hazard.Hazard switch { HazardKind.StoppedCar => "STOPPED CAR", HazardKind.OffTrackCar => "CAR OFF", HazardKind.PitExit => "PIT EXIT", _ => "SLOW CAR" };
                Card(style, list, theme.Panel, theme.Key, amber, danger, Format.Line(buffer, $"{Format.Number(number, Math.Max(1, _hazard.Seconds))} s"));
                break;
            case "closing": Card(style, list, theme.Panel, theme.Key, amber, "CLOSING FAST", Format.Line(buffer, $"{Format.Number(number, _gap, 1)} s")); break;
            case "caution":
                if (subject != 0) Card(style, list, theme.FlagGreen, theme.Panel, lit ? theme.Panel : theme.FlagGreen, "GREEN NEXT LAP", "");
                else Card(style, list, theme.FlagYellow, theme.Panel, lit ? theme.Panel : theme.FlagYellow, "CAUTION", "");
                break;
            case "yellow": Card(style, list, theme.FlagYellow, theme.Panel, lit ? theme.Panel : theme.FlagYellow, "YELLOW", ""); break;
            case "debris":
                Card(style, list, theme.FlagYellow, theme.Panel, lit ? theme.FlagRed : theme.FlagYellow, "DEBRIS", "");
                break;
            case "blue": Blue(race, style, list, lit); break;
            case "last-lap": Card(style, list, theme.FlagWhite, theme.Panel, lit ? theme.Panel : theme.FlagWhite, "LAST LAP", ""); break;
            case "fuel":
                var (what, laps) = (race.Scarcer.Kind == ResourceKind.Fuel ? "LOW FUEL" : "LOW ENERGY", race.Scarcer.LapsLeft);
                Card(style, list, theme.Panel, theme.Key, amber, what, Format.Line(buffer, $"{Format.Number(number, laps, 1)} laps"));
                break;
        }
    }

    /// <summary>The word first, a number behind it, and a block at each side: only the blocks ever flash.</summary>
    private static void Card(OverlayStyle style, DisplayList list, Rgba ground, Rgba ink, Rgba blocks, string word, scoped ReadOnlySpan<char> number)
    {
        var card = new Box(0, 0, list.Width, CardHeight(style));
        list.Fill(card, ground);
        var (inset, wide) = (2 * style.Unit, 3 * style.Unit);
        foreach (var x in (ReadOnlySpan<int>)[inset, card.Right - inset - wide]) list.Fill(new Box(x, inset, wide, card.Height - (2 * inset)), blocks);
        var room = card.Inset((2 * inset) + wide, 0);
        if (number.IsEmpty)
        {
            list.Text(room, word, style.Hero, ink, TextAlign.Center);
            return;
        }
        var apart = 4 * style.Unit;
        int first = (int)style.Hero.Measure(word) + 1, second = (int)style.Hero.Measure(number) + 1;
        var left = room.X + Math.Max(0, (room.Width - first - apart - second) / 2);
        list.Text(new Box(left, 0, first, card.Height), word, style.Hero, ink);
        list.Text(Box.FromEdges(left + first + apart, 0, room.Right, card.Bottom), number, style.Hero, ink);
    }

    private static readonly int Stripe = Shapes.Add("M15 0 L24 0 L9 24 L0 24 Z");

    /// <summary>Who comes is behind: a thin strip at the lower edge, blue with a white stripe at both ends as on the real flag.</summary>
    private static void Blue(RaceState race, OverlayStyle style, DisplayList list, bool lit)
    {
        var who = "";
        foreach (ref readonly var row in race.Relative.Behind)
        {
            if (row.Role != RelativeRole.FasterClass && row.LapsApart <= 0) continue;
            who = race.Info.Driver(row.Car) is { } driver ? ClassPlates.For(driver, style.Plates, 1).Code : "";
            break;
        }
        Strip(style, list, lit, who);
    }

    private static void Strip(OverlayStyle style, DisplayList list, bool lit, string who)
    {
        var theme = style.Theme;
        var strip = Box.FromEdges(0, list.Height - StripHeight(style), list.Width, list.Height);
        list.Fill(strip, theme.FlagBlue);
        if (lit)
            foreach (var x in (ReadOnlySpan<int>)[strip.X + style.Unit, strip.Right - style.Unit - strip.Height]) list.Shape(new Box(x, strip.Y, strip.Height, strip.Height), Stripe, Rgba.White);
        Span<char> buffer = stackalloc char[24];
        list.Text(strip, who.Length > 0 ? Format.Line(buffer, $"BLUE FLAG  {who}") : "BLUE FLAG", style.ValueBold, theme.Panel, TextAlign.Center);
    }
}
