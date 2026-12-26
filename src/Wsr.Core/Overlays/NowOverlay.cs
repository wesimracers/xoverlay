using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The panel for this minute. Top: the one topic that matters. Middle: what the engineer says, or a few words more about the
/// topic. Bottom: how hard to drive and what comes next. A line without news is not there at all, the game stays visible.
/// Half a sentence can mean the opposite: long ones go on in the lower line, which makes room for these seconds.
/// </summary>
public sealed class NowOverlay : Overlay
{
    /// <summary>Seconds. A sentence that was said while he was busy is still worth reading when it is not older than StillNews.</summary>
    private const double NoticeFor = 2, SentenceFor = 6, StillNews = 15;
    private const float Digits = 46;
    /// <summary>The way to the box as blocks of five metres.</summary>
    private const int BoxBlocks = 12;
    private static readonly int Disc = Shapes.Add("M12 2 C17.5 2 22 6.5 22 12 C22 17.5 17.5 22 12 22 C6.5 22 2 17.5 2 12 C2 6.5 6.5 2 12 2 Z");

    private enum Voice : byte { Silent, Listening, Thinking, Proposal, Proof, Sentence }

    // Everything but the topic changes only while the driver is not busy, so it has to be remembered.
    private RaceState? _race;
    private Voice _voice;
    private EngineerCard _card = EngineerCard.Empty;
    private double _cardAt;
    private string _tap = "";
    private PaceGoal _goal = PaceGoal.None;
    private NextMark _next;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "now", Title = "Now", Purpose = "The one thing that matters in this minute.", Rate = 10, OnByDefault = true, SeeThrough = true, HoldsWhenBusy = false, Audience = Audience.DriverOnly,
        // In less width a sentence goes on in the second line.
        Least = (0.7f, 1),
    };

    private static int TopHeight(OverlayStyle style) => style.Raised(SignWidth(style));

    /// <summary>The top line is as high as this by itself. In a higher one the sign gets no wider: the words need the room.</summary>
    private static int SignWidth(OverlayStyle style) => style.Hero.CapHeight + (5 * style.Unit);

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (style.Widened(style.DigitsToPixels(Digits)), style.Raised(SignWidth(style) + (2 * style.ValueHeight)));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        Remember(context);
        var topic = race.Moment.Topic;
        if (context.Example && topic.Kind == NowKind.None) topic = Example(race);
        var top = new Box(0, 0, list.Width, TopHeight(style));
        var middle = new Box(0, top.Bottom, list.Width, style.RowHeight);
        Span<char> buffer = stackalloc char[64];
        scoped ReadOnlySpan<char> words = "";
        var hasTop = true;
        if (topic.Kind != NowKind.None)
        {
            Ground(style, list, top);
            words = Topic(context, style, list, top, topic, buffer);
        }
        else if (context.CheckUp is { } found && IsOnGrid(race))
        {
            Ground(style, list, top);
            words = Grid(found, style, list, top);
        }
        else hasTop = false;

        if (topic.Kind == NowKind.PitLane && race.Pits.Mine.Step == StopStep.In)
        {
            // Only the metres count now, unless he would stand there for nothing.
            Ground(style, list, middle);
            if (race.Session.IsRace && race.Pits.NothingOrdered) list.Text(middle.Inset(2 * style.Unit, 0), "no fuel, no tyres ordered", style.ValueBold, style.Theme.Caution);
            else WayToTheBox(race, style, list, middle, topic);
            if (HasQuietLine) Quiet(race, style, list, middle.Offset(0, middle.Height), _next);
            return;
        }
        var hasNotice = race.Now - context.Notice.Clock < NoticeFor;
        var voice = hasNotice ? Voice.Silent : _voice;
        if (hasNotice) words = context.Notice.Text;
        else if (voice != Voice.Silent) words = voice switch { Voice.Proposal => _card.Proposal, Voice.Sentence => _card.Text, Voice.Listening => "listening", Voice.Thinking => "thinking", _ => "" };
        var ink = hasNotice || voice != Voice.Silent ? style.Theme.Key : style.Theme.Text;
        Lower(race, style, list, middle, hasTop, voice, words, voice == Voice.Proposal ? style.ValueBold : style.Value, ink);
    }

    /// <summary>
    /// The middle and the bottom line. When the words need the whole width, the tap goes down to the place of what comes next. When
    /// they need more they go on there, instead of the quiet line, and for the very longest there is no tap.
    /// </summary>
    private void Lower(RaceState race, OverlayStyle style, DisplayList list, Box middle, bool hasTop, Voice voice, ReadOnlySpan<char> words, SizedFont font, Rgba ink)
    {
        var (line, tap, needs) = (middle.Inset(2 * style.Unit, 0), TapWidth(style), voice == Voice.Proof ? ProofWidth(style) : Wide(font, words));
        var (isLong, isTwo) = (needs > line.Width - tap, needs > line.Width);
        var (goesOn, room) = (isTwo && voice != Voice.Proof, line with { Height = 2 * middle.Height });
        var bottom = middle.Offset(0, middle.Height);
        // Between two lines with something on them there is no gap.
        if (needs > 0 || tap > 0 || (hasTop && HasQuietLine)) Ground(style, list, middle);
        if (isTwo || (isLong && !HasQuietLine)) Ground(style, list, bottom);
        else if (HasQuietLine) Quiet(race, style, list, isLong ? bottom with { Width = bottom.Width - tap } : bottom, isLong ? default : _next);

        if (goesOn)
        {
            var left = Words(style, list, room, words, font, ink, RowsOf(words, style.Label, room, tap) > 0 ? tap : 0);
            if (tap > 0 && left.Width >= tap) Tap(style, list, left);
            return;
        }
        var last = isLong ? line.Offset(0, middle.Height) : line;
        if (isTwo)
        {
            // However high the lines are, the two halves stay together.
            var apart = middle.Height - style.ValueHeight;
            (line, last) = (line.Offset(0, apart / 2), last.Offset(0, (apart / 2) - apart));
        }
        if (tap > 0) Tap(style, list, last);
        last = last with { Width = last.Width - tap };
        if (!isLong) line = last;
        if (voice is Voice.Listening or Voice.Thinking)
        {
            var size = style.Value.Size;
            list.Shape(new Box(line.X, line.Y + ((line.Height - size) / 2), size, size), voice == Voice.Listening ? Shapes.Microphone : Shapes.Chat, ink);
            line = Box.FromEdges(line.X + size + style.Unit, line.Y, line.Right, line.Bottom);
        }
        if (voice == Voice.Proof) Proof(style, list, line, last);
        else list.Text(line, words, font, ink);
    }

    /// <summary>Only behind lines with something on them.</summary>
    private static void Ground(OverlayStyle style, DisplayList list, Box line)
    {
        if (style.SeeThrough) list.Fill(line, style.Theme.Panel);
    }

    /// <summary>In the car, and the race has not begun.</summary>
    private static bool IsOnGrid(RaceState race) => race.Session is { IsRace: true, Phase: < SessionPhase.Racing } && !(race.Frame.Player.Speed > 1);

    // ---- top line ----

    /// <summary>Draws the topic and gives back what else there is to say about it.</summary>
    private static ReadOnlySpan<char> Topic(OverlayContext context, OverlayStyle style, DisplayList list, Box line, in NowTopic topic, Span<char> detail)
    {
        var (race, theme) = (context.Race, style.Theme);
        Span<char> first = stackalloc char[32], second = stackalloc char[32], third = stackalloc char[24], fourth = stackalloc char[8], number = stackalloc char[16];
        var seconds = Format.Number(number, MathF.Abs(topic.Seconds));
        var (isAhead, isSure) = (topic.Seconds >= 0, topic.Trust == Trust.Measured);
        switch (topic.Kind)
        {
            case NowKind.Penalty: return Penalty(race, style, list, line, topic, detail);
            case NowKind.PitLane: return PitLane(race, style, list, line, topic, detail);
            case NowKind.BoxThisLap:
                var refill = topic.Before > 0 ? Format.Line(first, $"NRG {Format.Number(number, topic.Before)}%")
                    : topic.Value > 0 ? Format.Line(first, $"{Format.Number(number, style.Units.Refill(topic.Value), style.Units.RefillDecimals)} {style.Units.VolumeUnit}") : "";
                Instruct(style, list, line, theme.Caution, theme.Panel, Shapes.Fuel, "BOX THIS LAP", refill);
                if (isSure || race.Strategy.Plan is not { Stops: [var stop, ..] }) return race.Energy.Limiting ? "the energy does not last another lap" : "the tank does not last another lap";
                var tyres = race.Strategy.TakesTyres(stop) ? "with new tyres" : "keep these tyres";
                return race.FuelRatio is > 0 and var ratio ? Format.Line(detail, $"fuel ratio {Format.Number(number, ratio, 2)}, {tyres}") : tyres;
            case NowKind.FasterBehind or NowKind.SlowerAhead:
                var driver = race.Info.Driver(topic.Car);
                var plate = driver is null ? new ClassPlate("CAR", theme.Line, theme.Key, 1) : ClassPlates.For(driver, style.Plates, 1);
                Sign(style, list, line, plate.Plate, plate.Ink, topic.Kind == NowKind.FasterBehind ? Shapes.TriangleDown : Shapes.TriangleUp);
                var cars = topic.Value > 1 ? "CARS" : plate.Word;
                var who = topic.Count > 1 ? Format.Line(first, $"{topic.Count} {cars}") : cars;
                var soon = topic.Seconds < 1 ? "now" : Format.Line(second, $"{seconds} s");
                Headline(style, list, line, who, topic.Kind == NowKind.FasterBehind ? "behind" : "ahead", soon, ShortPlace(fourth, topic.Place));
                return topic.Place is { Turn: 0, Name.Length: > 0 } ? Format.Line(detail, $"at {topic.Place.Name}") : "";
            case NowKind.Slippery:
                Sign(style, list, line, theme.PanelAlt, theme.Caution, Shapes.Warning);
                Headline(style, list, line, "SLIPPERY", "", topic.Seconds < 1 ? "here" : Format.Line(second, $"{seconds} s"), Stretch(third, race, topic));
                return Format.Line(detail, $"{topic.Count} cars were slower there just now");
            case NowKind.Fight or NowKind.NotYourRace:
                Sign(style, list, line, theme.PanelAlt, topic.Kind == NowKind.Fight ? theme.Key : theme.Label, isAhead ? Shapes.TriangleUp : Shapes.TriangleDown);
                seconds = Format.Number(number, MathF.Abs(topic.Seconds), 1);
                var rival = float.IsNaN(topic.Value) ? "RIVAL" : Format.Line(first, $"P{(int)topic.Value}");
                Headline(style, list, line, rival, isAhead ? "ahead" : "behind", Format.Line(second, $"{seconds} s"), "", isSure, quiet: topic.Kind == NowKind.NotYourRace);
                if (topic.Kind == NowKind.NotYourRace) return Format.Line(detail, $"{LapsApart(third, (int)topic.Before)}, not your race");
                return LongPlace(third, topic.Place) is { IsEmpty: false } where ? Format.Line(detail, $"you are quicker {where}") : "";
            case NowKind.Changed:
                Places(style, list, line, topic);
                return topic.Car >= 0 ? "the leader has stopped" : topic.Before == topic.Value ? "you kept your place" : "your place before and now";
            case NowKind.OtherTyres:
                var wet = (TyreKind)(int)topic.Before == TyreKind.Wet;
                Sign(style, list, line, theme.PanelAlt, wet ? theme.Wet : theme.Key, Shapes.Tyre);
                Headline(style, list, line, wet ? "WET TYRES" : "DRY TYRES", "", Format.Line(second, $"{Format.Number(number, topic.Value, 1)} s"), "", isSure);
                return isSure ? Format.Line(detail, $"a lap quicker, {topic.Count} cars show it") : "a lap quicker, not proven yet";
            case NowKind.StopWindow:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.Fuel);
                Headline(style, list, line, "ANY LAP", "", Format.Line(second, $"{(int)topic.Before}\u2013{(int)topic.Value}"), "");
                return "for your stop, they all cost the same";
            default: return "";
        }
    }

    /// <summary>Before the start: all is well, or the first thing that is not and what to do about it.</summary>
    private static ReadOnlySpan<char> Grid(CheckUp found, OverlayStyle style, DisplayList list, Box line)
    {
        var theme = style.Theme;
        if (!found.Ready)
        {
            Instruct(style, list, line, theme.Caution, theme.Panel, Shapes.Warning, found.Findings[0].Title, "");
            return found.Findings[0].Text;
        }
        Sign(style, list, line, theme.PanelAlt, theme.Gain, Shapes.Check);
        Headline(style, list, line, "READY", "", "", "");
        return "";
    }

    private static ReadOnlySpan<char> Penalty(RaceState race, OverlayStyle style, DisplayList list, Box line, in NowTopic topic, Span<char> detail)
    {
        var theme = style.Theme;
        switch (race.Status[topic.Car])
        {
            case CarStatus.Disqualified:
                Instruct(style, list, line, theme.Critical, Rgba.White, Shapes.Cross, "DISQUALIFIED", "");
                return "";
            case CarStatus.MustRepair:
                Instruct(style, list, line, Rgba.Black, Rgba.White, Disc, "REPAIR", "", theme.Meatball);
                return "box, the damage must be repaired";
            case CarStatus.CutWarning:
                Instruct(style, list, line, theme.Caution, theme.Panel, Shapes.Warning, "SLOW DOWN", "");
                return "give back what the cut has gained";
        }
        var note = race.Status.LastPenalty(topic.Car);
        Span<char> buffer = stackalloc char[16], number = stackalloc char[8];
        var stand = float.IsNaN(topic.Value) ? "" : Format.Line(buffer, $"{Format.Number(number, topic.Value)} s");
        var order = note.Kind switch { PenaltyKind.DriveThrough => "DRIVE-THROUGH", PenaltyKind.StopAndGo => "STOP AND GO", _ => "PENALTY" };
        Instruct(style, list, line, theme.Critical, Rgba.White, Shapes.Warning, order, stand);
        var reason = note.Reason switch
        {
            PenaltyReason.PitSpeeding => "for speeding in the pits", PenaltyReason.TrackLimits => "for track limits", PenaltyReason.Contact => "for a contact",
            PenaltyReason.JumpStart => "for a jump start", PenaltyReason.Energy => "for too much energy", _ => "to serve",
        };
        // In the lane with a penalty the game does not explain, he may have to stand in his box.
        if (note.Kind != PenaltyKind.DriveThrough && race.Pits.Mine is { Step: StopStep.In, ToBox: >= 0 and var metres })
            return Format.Line(detail, $"your box in {(int)MathF.Ceiling(metres / 5) * 5} m");
        return topic.Count > 1 ? Format.Line(detail, $"{reason}, {topic.Count} to serve") : reason;
    }

    private static ReadOnlySpan<char> PitLane(RaceState race, OverlayStyle style, DisplayList list, Box line, in NowTopic topic, Span<char> detail)
    {
        var (theme, stop) = (style.Theme, race.Pits.Mine);
        Span<char> buffer = stackalloc char[16];
        var number = float.IsNaN(topic.Value) ? "" : Format.Line(buffer, $"{(stop.Step == StopStep.Optional ? "~" : "")}{(int)topic.Value} {(stop.Step is StopStep.In or StopStep.Out ? "m" : "s")}");
        var isSure = topic.Trust == Trust.Measured;
        switch (stop.Step)
        {
            case StopStep.In:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.ArrowUp);
                Headline(style, list, line, "BOX", stop.ToBrake <= 0 ? "brake" : "", number, "", isSure, tint: theme.Caution);
                return "";
            case StopStep.Misplaced:
                var (word, how) = race.Frame.Player.StallStatus switch
                {
                    PitStallStatus.TooFarLeft => ("TOO FAR LEFT", "move right"), PitStallStatus.TooFarRight => ("TOO FAR RIGHT", "move left"),
                    PitStallStatus.TooFarForward => ("TOO FAR FORWARD", "back up"), PitStallStatus.TooFarBack => ("NOT THERE YET", "pull forward"), _ => ("CROOKED", "straighten the car"),
                };
                Instruct(style, list, line, theme.Caution, theme.Panel, Shapes.Warning, word, "");
                return how;
            case StopStep.Work:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.Wrench);
                Headline(style, list, line, race.Frame.Player.RepairSeconds > 0 ? "REPAIR" : "WORK", "", number, "", isSure);
                return "";
            case StopStep.Optional:
                Instruct(style, list, line, theme.FlagGreen, theme.Panel, Shapes.Play, "GO", number);
                return "or stay for the repair, it is optional";
            case StopStep.Go:
                Instruct(style, list, line, theme.FlagGreen, theme.Panel, Shapes.Play, "GO", "");
                return stop.Enough ? "enough fuel for the flag" : "";
            default:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.ArrowUp);
                Headline(style, list, line, "EXIT", "", number, "", isSure);
                var limit = MathF.Round(style.Units.Speed(race.Info.Track.PitSpeedLimit));
                return limit > 0 ? Format.Line(detail, $"{(int)limit} {style.Units.SpeedUnit} up to the line") : "";
        }
    }

    /// <summary>What the driver has to do now fills the whole line.</summary>
    private static void Instruct(OverlayStyle style, DisplayList list, Box line, Rgba fill, Rgba ink, int sign, scoped ReadOnlySpan<char> text, scoped ReadOnlySpan<char> number,
        Rgba? tint = null)
    {
        list.Fill(line, fill);
        if (fill == Rgba.Black) list.Stroke(line, Rgba.White, Math.Max(1, style.Unit / 2));
        list.Shape(SignPlace(style, line), sign, tint ?? ink);
        var room = Box.FromEdges(TextLeft(style, line), line.Y, line.Right - (2 * style.Unit), line.Bottom);
        var apart = number.IsEmpty ? 0 : 3 * style.Unit;
        // What he has to do is never smaller than the number that goes with it.
        var font = Fits(style.Hero, text, number) ? style.Hero : Fits(style.Key, text, number) ? style.Key : style.ValueBold;
        list.Text(room with { Width = room.Width - Wide(font, number) - apart }, text, font, ink);
        list.Text(room, number, font, ink, TextAlign.Right);

        bool Fits(SizedFont font, ReadOnlySpan<char> text, ReadOnlySpan<char> number) => Wide(font, text) + apart + Wide(font, number) <= room.Width;
    }

    private static Box SignPlace(OverlayStyle style, Box line)
    {
        var size = SignWidth(style);
        return (OverlayStyle.Middle(line, size) with { Width = size }).Inset((int)(size * 0.2f));
    }

    private static int TextLeft(OverlayStyle style, Box line) => line.X + SignWidth(style) + (2 * style.Unit);

    private static void Sign(OverlayStyle style, DisplayList list, Box line, Rgba fill, Rgba ink, int shape)
    {
        list.Fill(line with { Width = SignWidth(style) }, fill);
        list.Shape(SignPlace(style, line), shape, ink);
    }

    /// <summary>The large word with a small one behind it, the number at the right edge and the place it is about before that. In front of a number that is not sure stands a quiet "~".</summary>
    private static void Headline(OverlayStyle style, DisplayList list, Box line, scoped ReadOnlySpan<char> word, scoped ReadOnlySpan<char> small, scoped ReadOnlySpan<char> number,
        scoped ReadOnlySpan<char> place, bool isSure = true, bool quiet = false, Rgba? tint = null)
    {
        var theme = style.Theme;
        var ink = quiet ? theme.Text : theme.Key;
        var right = line.Right - (2 * style.Unit);
        var width = Wide(style.Hero, number);
        list.Text(Box.FromEdges(right - width, line.Y, right, line.Bottom), number, style.Hero, ink, TextAlign.Right);
        if (!isSure && !number.IsEmpty)
        {
            var about = Wide(style.Key, "~") + (style.Unit / 2);
            list.Text(new Box(right - width - about, line.Y, about, line.Height), "~", style.Key, theme.Label);
            width += about;
        }
        // Always the same room, so that nothing moves when a second digit goes.
        right -= Math.Max(width, Wide(style.Hero, "10 s")) + (3 * style.Unit);
        width = place.IsEmpty ? 0 : Wide(style.Key, place);
        // Small letters stand on the same ground as the large ones.
        list.Text(Lowered(style, Box.FromEdges(right - width, line.Y, right, line.Bottom), style.Key), place, style.Key, theme.Text, TextAlign.Right);
        right -= width + (2 * style.Unit);
        var left = TextLeft(style, line);
        left += Shrinking(style, list, Box.FromEdges(left, line.Y, right, line.Bottom), word, ink) + (2 * style.Unit);
        var font = Wide(style.Value, small) <= right - left ? style.Value : style.Label;
        // The sign has said it already.
        if (Wide(font, small) <= right - left) list.Text(Lowered(style, Box.FromEdges(left, line.Y, right, line.Bottom), font), small, font, tint ?? theme.Label);
    }

    private static Box Lowered(OverlayStyle style, Box box, SizedFont font) => box.Offset(0, (style.Hero.CapHeight - font.CapHeight) / 2);

    /// <summary>In the largest size that fits: without its end a word could be taken for another one.</summary>
    private static int Shrinking(OverlayStyle style, DisplayList list, Box box, scoped ReadOnlySpan<char> text, Rgba color)
    {
        var font = style.Hero.Measure(text) <= box.Width ? style.Hero : style.Key.Measure(text) <= box.Width ? style.Key : style.ValueBold;
        list.Text(box, text, font, color);
        return Wide(font, text);
    }

    private static int Wide(SizedFont font, scoped ReadOnlySpan<char> text) => (int)MathF.Ceiling(font.Measure(text));

    /// <summary>"P11 > P8", the new place in the colour of what it means.</summary>
    private static void Places(OverlayStyle style, DisplayList list, Box line, in NowTopic topic)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[8];
        Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.Flag);
        var x = TextLeft(style, line);
        var before = Format.Line(buffer, $"P{(int)topic.Before}");
        list.Text(Box.FromEdges(x, line.Y, line.Right, line.Bottom), before, style.Hero, theme.Label);
        x += Wide(style.Hero, before) + style.Unit;
        var size = style.Hero.CapHeight;
        list.Shape(new Box(x, line.Y + ((line.Height - size) / 2), size, size), Shapes.ChevronRight, theme.Label);
        x += size + style.Unit;
        var now = Format.Line(buffer, $"P{(int)topic.Value}");
        list.Text(Box.FromEdges(x, line.Y, line.Right, line.Bottom), now, style.Hero, topic.Value < topic.Before ? theme.Gain : topic.Value > topic.Before ? theme.Loss : theme.Key);
    }

    // ---- places ----

    /// <summary>"T9". Names are too long for the top line.</summary>
    private static ReadOnlySpan<char> ShortPlace(Span<char> buffer, in Place place) =>
        place.Turn > 0 ? Format.Line(buffer, $"T{place.Turn}") : "";

    private static ReadOnlySpan<char> LongPlace(Span<char> buffer, in Place place)
    {
        var after = place.Kind == PlaceKind.StraightAfterTurn;
        if (place.Name is { Length: > 0 and < 16 }) return Format.Line(buffer, $"{(after ? "after" : "in")} {place.Name}");
        return place.Turn > 0 ? Format.Line(buffer, $"{(after ? "after" : "in")} T{place.Turn}") : "";
    }

    /// <summary>"T6–T8", or nothing where the turns have no numbers.</summary>
    private static ReadOnlySpan<char> Stretch(Span<char> buffer, RaceState race, in NowTopic topic)
    {
        var to = race.Track.PlaceAt(topic.Value);
        if (topic.Place.Turn == 0) return "";
        return to.Turn == 0 || to.Turn == topic.Place.Turn ? Format.Line(buffer, $"T{topic.Place.Turn}") : Format.Line(buffer, $"T{topic.Place.Turn}\u2013T{to.Turn}");
    }

    private static ReadOnlySpan<char> LapsApart(Span<char> buffer, int laps) => laps switch
    {
        1 => "a lap ahead", -1 => "a lap down", > 1 => Format.Line(buffer, $"{laps} laps ahead"), _ => Format.Line(buffer, $"{-laps} laps down"),
    };

    // ---- middle line ----

    private static void WayToTheBox(RaceState race, OverlayStyle style, DisplayList list, Box line, in NowTopic topic)
    {
        if (float.IsNaN(topic.Value)) return;
        var theme = style.Theme;
        var lit = Math.Min(BoxBlocks, (int)(topic.Value / 5));
        var color = race.Pits.Mine.ToBrake <= 0 ? theme.Caution : theme.Key;
        var room = line.Inset(2 * style.Unit, line.Height / 4);
        for (var i = 0; i < BoxBlocks; i++)
        {
            var left = room.X + (i * room.Width / BoxBlocks);
            list.Fill(Box.FromEdges(left, room.Y, room.X + ((i + 1) * room.Width / BoxBlocks) - style.Unit, room.Bottom), i < lit ? color : theme.PanelAlt);
        }
    }

    /// <summary>
    /// What is too long for one row, in as many as the room has: whoever pulls the panel higher reads more of it. The rows stay together. What is too long even for that is written smaller, as small as it can
    /// just be read. Gives back what is left of the last row.
    /// </summary>
    /// <param name="less">So much of the last row must be left.</param>
    private static Box Words(OverlayStyle style, DisplayList list, Box room, ReadOnlySpan<char> words, SizedFont font, Rgba ink, int less)
    {
        const int smallest = 11;
        var rows = RowsOf(words, font, room, less);
        for (var size = style.Label.Size; rows == 0 && size >= smallest; size--)
        {
            font = style.Sized(size);
            rows = RowsOf(words, font, room, less);
        }
        if (rows == 0) font = style.Label;
        Span<int> ends = stackalloc int[MostRows(font, room)];
        rows = font.Rows(words, room.Width, ends);
        var height = Math.Min(style.ValueHeight, room.Height / rows);
        var row = room with { Y = room.Y + ((room.Height - (rows * height)) / 2), Height = height };
        var from = 0;
        for (var i = 0; i < rows; i++)
        {
            if (i > 0) (row, from) = (row.Offset(0, height), ends[i - 1]);
            list.Text(row, words[from..ends[i]].TrimEnd(), font, ink);
        }
        return Box.FromEdges(row.X + Wide(font, words[from..]), row.Y, row.Right, row.Bottom);
    }

    private static int MostRows(SizedFont font, Box room) => Math.Clamp(room.Height / font.LineHeight, 2, 6);

    /// <summary>In how many rows the words fit into the room. 0 = they do not.</summary>
    private static int RowsOf(ReadOnlySpan<char> words, SizedFont font, Box room, int less)
    {
        Span<int> ends = stackalloc int[MostRows(font, room)];
        var rows = font.Rows(words, room.Width, ends);
        return font.Measure(words[(rows < 2 ? 0 : ends[rows - 2])..]) <= room.Width - less ? rows : 0;
    }

    private int ProofWidth(OverlayStyle style)
    {
        var width = 0;
        for (var i = 0; i < _card.Proof.Count; i++) width += Wide(style.Value, _card.Proof[i]) + (4 * style.Unit);
        return width - (4 * style.Unit);
    }

    /// <summary>What the last sentence rests on. An old value says its age in brackets at the end and is grey, like old values everywhere.</summary>
    private void Proof(OverlayStyle style, DisplayList list, Box line, Box last)
    {
        var x = line.X;
        for (var i = 0; i < _card.Proof.Count; i++)
        {
            var fact = _card.Proof[i];
            var width = Wide(style.Value, fact);
            if (x > line.X && x + width > line.Right)
            {
                // Only in a very narrow panel: rather one fact less than half of one.
                if (line == last) return;
                (line, x) = (last, last.X);
            }
            list.Text(Box.FromEdges(x, line.Y, line.Right, line.Bottom), fact, style.Value, fact.EndsWith(')') ? style.Theme.Off : style.Theme.Key);
            x += width + (4 * style.Unit);
        }
    }

    private int TapWidth(OverlayStyle style) => _tap.Length == 0 ? 0 : Wide(style.Label, "TAP") + Wide(style.Label, _tap) + (5 * style.Unit);

    /// <summary>At the end of the line: what a short press of the talk button does.</summary>
    private void Tap(OverlayStyle style, DisplayList list, Box line)
    {
        var theme = style.Theme;
        var (key, text) = (Wide(style.Label, "TAP") + (2 * style.Unit), Wide(style.Label, _tap));
        list.Text(line, _tap, style.Label, theme.Text, TextAlign.Right);
        var plate = OverlayStyle.Middle(line, style.LabelHeight) with { X = line.Right - text - style.Unit - key, Width = key };
        list.Stroke(plate, theme.Label, style.Hair, style.Unit * 0.6f);
        list.Text(plate, "TAP", style.Label, theme.Label, TextAlign.Center);
    }

    // ---- bottom line ----

    private bool HasQuietLine => _goal.Kind != GoalKind.None || _next.LastLap > 0;

    private void Quiet(RaceState race, OverlayStyle style, DisplayList list, Box line, in NextMark mark)
    {
        Ground(style, list, line with { Width = list.Width });
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[48];
        var room = line.Inset(2 * style.Unit, 0);
        var next = Next(buffer, race, mark);
        list.Text(room, next, style.Label, theme.Label, TextAlign.Right);
        if (_goal.Kind == GoalKind.None) return;
        var word = _goal.Kind switch { GoalKind.Push => "PUSH", GoalKind.Save => "SAVE", _ => "HOLD" };
        list.Text(room, word, style.ValueBold, theme.Key);
        room = Box.FromEdges(room.X + Wide(style.ValueBold, word) + (2 * style.Unit), room.Y, room.Right - Wide(style.Label, next) - (2 * style.Unit), room.Bottom);
        list.Text(room, Goal(buffer, race, style.Units, _goal), style.Value, theme.Text);
    }

    /// <summary>Why he shall drive like that: "P4 is coming", "P14 after the stops", "35 s / 53 s".</summary>
    internal static ReadOnlySpan<char> Goal(Span<char> buffer, RaceState race, Units units, in PaceGoal goal)
    {
        Span<char> one = stackalloc char[12], two = stackalloc char[12];
        switch (goal.Kind)
        {
            case GoalKind.Save when float.IsNaN(goal.Amount): return "";
            case GoalKind.Save when race.Energy.Limiting: return Format.Line(buffer, $"{Format.Number(one, goal.Amount, 1)}% a lap");
            case GoalKind.Save: return Format.Line(buffer, $"{Format.Number(one, units.Volume(goal.Amount), 2)} {units.VolumeUnit} a lap");
            case GoalKind.Push when goal.Car >= 0 && race.Standings.PlaceOf(goal.Car) is > 0 and var place:
                if (race.Strategy.PlanOf(goal.Car).LapsUntilStop is >= 0 and < 5.5f and var laps) return Format.Line(buffer, $"P{place} stops in {(int)MathF.Round(laps)}");
                if (race.Strategy.MeetsAfterStops(goal)) return Format.Line(buffer, $"P{place} after the stops");
                return Format.Line(buffer, $"P{place} is {(goal.Reason == GoalReason.CarAheadIsInReach ? "in reach" : "coming")}");
            case GoalKind.Hold when goal.Reason == GoalReason.PointsNearlyGone: return "one contact is a penalty";
            case GoalKind.Hold:
                var (ahead, behind) = (!float.IsNaN(goal.Ahead), !float.IsNaN(goal.Behind));
                if (ahead && behind) return Format.Line(buffer, $"{Format.Number(one, goal.Ahead)} s / {Format.Number(two, goal.Behind)} s");
                if (ahead) return Format.Line(buffer, $"{Format.Number(one, goal.Ahead)} s ahead");
                return behind ? Format.Line(buffer, $"{Format.Number(one, goal.Behind)} s behind") : "";
            default: return "";
        }
    }

    private static ReadOnlySpan<char> Next(Span<char> buffer, RaceState race, in NextMark next)
    {
        if (next.LastLap <= 0) return "";
        // While he arranges the overlays there may be no car of his yet.
        if (next.Kind == NextKind.StopWindow && race.Me >= 0 && next.FirstLap <= race.Frame.PlayerCar.Lap) return Format.Line(buffer, $"window until L{next.LastLap}");
        if (next.Kind == NextKind.RivalStop && next.Car >= 0 && race.Standings.PlaceOf(next.Car) is > 0 and var place)
            return Format.Line(buffer, $"L{next.FirstLap}\u2013{next.LastLap} P{place} stops");
        Span<char> sun = stackalloc char[16];
        var what = next.Kind switch
        {
            NextKind.StopWindow => "window", NextKind.PlannedStop => "your stop", NextKind.LeaderLapsMe => "leader laps you", NextKind.LastLap => "last lap", NextKind.LowSun => LowSun(sun, race, next),
            _ => "a rival stops",
        };
        // "L20 last lap" would be wrong for whoever drives 21, as he did in two recorded races.
        return next.Kind is NextKind.LastLap or NextKind.LeaderLapsMe && next.LastLap > next.FirstLap ? Format.Line(buffer, $"L{next.FirstLap}\u2013{next.LastLap} {what}") : Format.Line(buffer, $"L{next.FirstLap} {what}");
    }

    /// <summary>"low sun T5", on the strip of the strategy overlay too.</summary>
    internal static ReadOnlySpan<char> LowSun(Span<char> buffer, RaceState race, in NextMark mark)
    {
        Span<char> turn = stackalloc char[8];
        return ShortPlace(turn, race.Track.PlaceAt(mark.At)) is { IsEmpty: false } where ? Format.Line(buffer, $"low sun {where}") : "low sun";
    }

    // ---- what it remembers ----

    private void Remember(OverlayContext context)
    {
        var race = context.Race;
        if (race.Track.Busy && ReferenceEquals(race, _race)) return;
        if (context.Card.Clock != _card.Clock || !ReferenceEquals(race, _race)) _cardAt = race.Now;
        // He asks something: a sentence from before that would look like the answer.
        if (context.Card.Listening && !_card.Listening) _cardAt = double.NegativeInfinity;
        (_race, _card, _tap, _goal) = (race, context.Card, context.Tap, race.Strategy.Goal);
        var fresh = race.Now - _cardAt < SentenceFor && race.Now - _card.Clock < StillNews;
        _voice = _card.Listening ? Voice.Listening : _card.Proposal.Length > 0 ? Voice.Proposal : fresh && _card.Proof.Count > 0 ? Voice.Proof : fresh && _card.Text.Length > 0 ? Voice.Sentence
            : _card.Thinking ? Voice.Thinking : Voice.Silent;
        _next = default;
        var lap = race.Me < 0 ? 0 : race.Frame.PlayerCar.Lap;
        for (var i = 0; i < race.Strategy.Next.Count; i++)
            if (race.Strategy.Next[i] is var mark && mark.LastLap >= lap && (_next.LastLap <= 0 || mark.FirstLap < _next.FirstLap)) _next = mark;
        if (!context.Example) return;
        if (_goal.Kind == GoalKind.None) _goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, lap);
        if (_next.LastLap <= 0) _next = new NextMark(NextKind.StopWindow, lap + 6, lap + 11, -1);
        if (_voice == Voice.Silent) (_voice, _card) = (Voice.Sentence, EngineerCard.Empty with { Text = "Hold this pace, you have room." });
        if (_tap.Length == 0) _tap = "say again";
    }

    /// <summary>Two cars of the fastest other class, as on any evening with more than one.</summary>
    private static NowTopic Example(RaceState race)
    {
        var mine = race.Info.Driver(race.Me);
        var car = -1;
        for (var i = 0; i < race.Info.Drivers.Count; i++)
            if (race.Info.Driver(i) is { IsPaceCar: false } driver && driver.ClassId != mine?.ClassId && (car < 0 || driver.ClassSpeed > race.Info.Driver(car)!.ClassSpeed)) car = i;
        return NowTopic.None with
        {
            Kind = race.Info.Driver(car)?.ClassSpeed < mine?.ClassSpeed ? NowKind.SlowerAhead : NowKind.FasterBehind, Car = car, Count = 2, Seconds = 8,
            Place = new Place(PlaceKind.Turn, 9, "", float.NaN), Value = 1, Trust = Trust.Estimated,
        };
    }
}
