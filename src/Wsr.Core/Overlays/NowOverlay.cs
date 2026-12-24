using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The panel for this minute. Top: the one topic that matters. Middle: what the engineer says, or a few words more about the
/// topic. Bottom: how hard to drive and what comes next. A line without news is not there at all, the game stays visible.
/// </summary>
public sealed class NowOverlay : Overlay
{
    /// <summary>Seconds.</summary>
    private const double NoticeFor = 2, SentenceFor = 6;
    private const float Digits = 46;
    /// <summary>The way to the box as blocks of five metres.</summary>
    private const int BoxBlocks = 12;
    private static readonly int Disc = Shapes.Add("M12 2 C17.5 2 22 6.5 22 12 C22 17.5 17.5 22 12 22 C6.5 22 2 17.5 2 12 C2 6.5 6.5 2 12 2 Z");

    private enum Voice : byte { Silent, Listening, Thinking, Proposal, Proof, Sentence }

    // Everything but the topic changes only while the driver is not busy, so it has to be remembered.
    private RaceState? _race;
    private Voice _voice;
    private EngineerCard _card = EngineerCard.Empty;
    private string _tap = "";
    private PaceGoal _goal = PaceGoal.None;
    private NextMark _next;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "now", Title = "Now", Purpose = "The one thing that matters in this minute.", Rate = 10, OnByDefault = true, SeeThrough = true, HoldsWhenBusy = false, Audience = Audience.DriverOnly,
        Options = [new NumberOption("width", "Width", "", 100, 70, 200, 5, "%")],
    };

    private static int TopHeight(OverlayStyle style) => style.Hero.CapHeight + (5 * style.Unit);

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        ((int)(style.DigitsToPixels(Digits) * style.Number("width") / 100), TopHeight(style) + (2 * style.RowHeight));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        Remember(context);
        var topic = race.Moment.Topic;
        if (context.Example && topic.Kind == NowKind.None) topic = Example(race);
        var top = new Box(0, 0, list.Width, TopHeight(style));
        var middle = new Box(0, top.Bottom, list.Width, style.RowHeight);
        var bottom = middle.Offset(0, middle.Height);
        var (hasTopic, notice, isQuiet) = (topic.Kind != NowKind.None, race.Now - context.Notice.Clock < NoticeFor, _goal.Kind == GoalKind.None && _next.LastLap <= 0);
        var speaks = notice || _voice != Voice.Silent || _tap.Length > 0;
        // One piece of ground from the first line with something on it to the last one.
        var ground = Box.FromEdges(0, hasTopic ? top.Y : speaks ? middle.Y : bottom.Y, list.Width, !isQuiet ? bottom.Bottom : speaks || hasTopic ? middle.Bottom : 0);
        if (style.SeeThrough) list.Fill(ground, style.Theme.Panel);
        Span<char> buffer = stackalloc char[64];
        var detail = hasTopic ? Topic(context, style, list, top, topic, buffer) : "";
        if (!isQuiet) Quiet(race, style, list, bottom);
        var room = Tap(style, list, middle);
        if (topic.Kind == NowKind.PitLane && race.Pits.Mine.Step == StopStep.In) WayToTheBox(race, style, list, middle, topic);
        else if (notice) list.Text(room, context.Notice.Text, style.Value, style.Theme.Key);
        else if (_voice != Voice.Silent) Engineer(style, list, room);
        else list.Text(room, detail, style.Value, style.Theme.Text);
    }

    // ---- top line ----

    /// <summary>Draws the topic and gives back what else there is to say about it.</summary>
    private static ReadOnlySpan<char> Topic(OverlayContext context, OverlayStyle style, DisplayList list, Box line, in NowTopic topic, Span<char> detail)
    {
        var (race, theme) = (context.Race, style.Theme);
        Span<char> first = stackalloc char[32], second = stackalloc char[32], third = stackalloc char[24], fourth = stackalloc char[8], number = stackalloc char[16];
        var seconds = Format.Number(number, MathF.Abs(topic.Seconds));
        var isAhead = topic.Seconds >= 0;
        switch (topic.Kind)
        {
            case NowKind.Penalty: return Penalty(race, style, list, line, topic, detail);
            case NowKind.PitLane: return PitLane(race, style, list, line, topic, detail);
            case NowKind.BoxThisLap:
                var litres = float.IsNaN(topic.Value) ? "" : Format.Line(first, $"{Format.Number(number, MathF.Ceiling(style.Units.Volume(topic.Value)))} {style.Units.VolumeUnit}");
                Instruct(style, list, line, theme.Caution, theme.Panel, Shapes.Fuel, "BOX THIS LAP", litres);
                if (!float.IsNaN(topic.Before)) return Format.Line(detail, $"with {Format.Number(number, topic.Before)}% energy");
                return race.Strategy.Plan is { Stops: [var stop, ..] } ? stop.Tyres == TyreMark.Unknown ? "keep these tyres" : "with new tyres" : "the tank does not last another lap";
            case NowKind.FasterBehind or NowKind.SlowerAhead:
                var driver = race.Info.Driver(topic.Car);
                var plate = driver is null ? new ClassPlate("CAR", theme.Line, theme.Key, 1) : ClassPlates.For(driver, style.Plates, 1);
                Sign(style, list, line, plate.Plate, plate.Ink, topic.Kind == NowKind.FasterBehind ? Shapes.TriangleDown : Shapes.TriangleUp);
                // "P2" would look like a place in the race.
                var cars = topic.Value > 1 ? "CARS" : Format.Line(third, $"{(plate.Code.StartsWith('P') && plate.Code is [_, '2' or '3', ..] ? "LM" : "")}{plate.Code}");
                Headline(style, list, line, topic.Count > 1 ? Format.Line(first, $"{topic.Count} {cars}") : cars, topic.Kind == NowKind.FasterBehind ? "behind" : "ahead", topic.Seconds < 1 ? "now" : Format.Line(second, $"{seconds} s"), ShortPlace(fourth, topic.Place));
                return topic.Place is { Turn: 0, Name.Length: > 0 } ? Format.Line(detail, $"at {topic.Place.Name}") : topic.Kind == NowKind.FasterBehind ? Cheapest(race, topic, detail) : "";
            case NowKind.Slippery:
                Sign(style, list, line, theme.PanelAlt, theme.Caution, Shapes.Warning);
                Headline(style, list, line, "SLIPPERY", "", topic.Seconds < 1 ? "here" : Format.Line(second, $"{seconds} s"), Stretch(third, race, topic));
                return Format.Line(detail, $"{topic.Count} cars were slower there just now");
            case NowKind.Fight or NowKind.NotYourRace:
                Sign(style, list, line, theme.PanelAlt, topic.Kind == NowKind.Fight ? theme.Key : theme.Label, isAhead ? Shapes.TriangleUp : Shapes.TriangleDown);
                seconds = Format.Number(number, MathF.Abs(topic.Seconds), 1);
                Headline(style, list, line, float.IsNaN(topic.Value) ? "RIVAL" : Format.Line(first, $"P{(int)topic.Value}"), isAhead ? "ahead" : "behind", Format.Line(second, $"{seconds} s"), "", quiet: topic.Kind == NowKind.NotYourRace);
                if (topic.Kind == NowKind.NotYourRace) return Format.Line(detail, $"{LapsApart(third, (int)topic.Before)}, not your race");
                return LongPlace(third, topic.Place) is { IsEmpty: false } where ? Format.Line(detail, $"you are quicker {where}") : "";
            case NowKind.Changed:
                Places(style, list, line, topic);
                return topic.Car >= 0 ? "the leader has stopped" : topic.Before == topic.Value ? "you kept your place" : "your place before and now";
            case NowKind.OtherTyres:
                var wet = (TyreKind)(int)topic.Before == TyreKind.Wet;
                Sign(style, list, line, theme.PanelAlt, wet ? theme.Wet : theme.Key, Shapes.Tyre);
                var gain = Format.Number(number, topic.Value, 1);
                Headline(style, list, line, wet ? "WET" : "DRY", "tyres are quicker", topic.Trust == Trust.Measured ? Format.Line(second, $"{gain} s") : Format.Line(second, $"~{gain} s"), "");
                return topic.Trust == Trust.Measured ? Format.Line(detail, $"a lap, {topic.Count} cars show it") : "a lap, not proven yet";
            case NowKind.StopWindow:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.Fuel);
                Headline(style, list, line, "ANY LAP", "for the stop", Format.Line(second, $"{(int)topic.Before}\u2013{(int)topic.Value}"), "");
                return "they all cost the same";
            default: return "";
        }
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
        Instruct(style, list, line, theme.Critical, Rgba.White, Shapes.Warning, note.Kind switch { PenaltyKind.DriveThrough => "DRIVE-THROUGH", PenaltyKind.StopAndGo => "STOP AND GO", _ => "PENALTY" }, stand);
        var reason = note.Reason switch
        {
            PenaltyReason.PitSpeeding => "for speeding in the pits", PenaltyReason.TrackLimits => "for track limits", PenaltyReason.Contact => "for a contact", PenaltyReason.JumpStart => "for a jump start",
            PenaltyReason.Energy => "for too much energy", _ => "to serve",
        };
        // In the lane with a penalty the game does not explain, he may have to stand in his box.
        if (race.Pits.Mine is { Step: StopStep.In, ToBox: var metres } && note.Kind != PenaltyKind.DriveThrough && metres >= 0) return Format.Line(detail, $"your box in {(int)MathF.Ceiling(metres / 5) * 5} m");
        return topic.Count > 1 ? Format.Line(detail, $"{reason}, {topic.Count} to serve") : reason;
    }

    private static ReadOnlySpan<char> PitLane(RaceState race, OverlayStyle style, DisplayList list, Box line, in NowTopic topic, Span<char> detail)
    {
        var (theme, stop) = (style.Theme, race.Pits.Mine);
        Span<char> one = stackalloc char[16], two = stackalloc char[16];
        var metres = float.IsNaN(topic.Value) ? "" : Format.Line(one, $"{(int)topic.Value} m");
        var seconds = float.IsNaN(topic.Value) ? "" : Format.Line(two, $"~{(int)topic.Value} s");
        switch (stop.Step)
        {
            case StopStep.In:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.ArrowUp);
                Headline(style, list, line, "BOX", "", metres, "");
                return "";
            case StopStep.Misplaced:
                var (word, how) = race.Frame.Player.StallStatus switch
                {
                    PitStallStatus.TooFarLeft => ("TOO FAR LEFT", "move right"), PitStallStatus.TooFarRight => ("TOO FAR RIGHT", "move left"), PitStallStatus.TooFarForward => ("TOO FAR FORWARD", "back up"),
                    PitStallStatus.TooFarBack => ("NOT THERE YET", "pull forward"), _ => ("CROOKED", "straighten the car"),
                };
                Instruct(style, list, line, theme.Caution, theme.Panel, Shapes.Warning, word, "");
                return how;
            case StopStep.Work:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.Wrench);
                Headline(style, list, line, race.Frame.Player.RepairSeconds > 0 ? "REPAIR" : "WORK", "", seconds, "");
                return "";
            case StopStep.Optional:
                Instruct(style, list, line, theme.FlagGreen, theme.Panel, Shapes.Play, "GO", seconds);
                return "or stay for the repair, it is optional";
            case StopStep.Go:
                Instruct(style, list, line, theme.FlagGreen, theme.Panel, Shapes.Play, "GO", "");
                return stop.Enough ? "enough fuel for the flag" : "";
            default:
                Sign(style, list, line, theme.PanelAlt, theme.Key, Shapes.ArrowUp);
                Headline(style, list, line, "EXIT", "", metres, "");
                return race.Info.Track.PitSpeedLimit > 0 ? Format.Line(detail, $"{(int)MathF.Round(style.Units.Speed(race.Info.Track.PitSpeedLimit))} {style.Units.SpeedUnit} up to the line") : "";
        }
    }

    /// <summary>What the driver has to do now fills the whole line.</summary>
    private static void Instruct(OverlayStyle style, DisplayList list, Box line, Rgba fill, Rgba ink, int sign, scoped ReadOnlySpan<char> text, scoped ReadOnlySpan<char> number, Rgba? tint = null)
    {
        list.Fill(line, fill);
        if (fill == Rgba.Black) list.Stroke(line, Rgba.White, Math.Max(1, style.Unit / 2));
        list.Shape(SignPlace(style, line), sign, tint ?? ink);
        var right = line.Right - (2 * style.Unit);
        var width = number.IsEmpty ? 0 : Wide(style.Hero, number) + (3 * style.Unit);
        Shrinking(style, list, Box.FromEdges(TextLeft(style, line), line.Y, right - width, line.Bottom), text, ink, TextAlign.Left);
        list.Text(Box.FromEdges(right - width, line.Y, right, line.Bottom), number, style.Hero, ink, TextAlign.Right);
    }

    private static Box SignPlace(OverlayStyle style, Box line) => new Box(line.X, line.Y, line.Height, line.Height).Inset((int)(line.Height * 0.2f));

    private static int TextLeft(OverlayStyle style, Box line) => line.X + line.Height + (2 * style.Unit);

    private static void Sign(OverlayStyle style, DisplayList list, Box line, Rgba fill, Rgba ink, int shape)
    {
        list.Fill(new Box(line.X, line.Y, line.Height, line.Height), fill);
        list.Shape(SignPlace(style, line), shape, ink);
    }

    /// <summary>The large word with a small one behind it, the number at the right edge and the place it is about before that.</summary>
    private static void Headline(OverlayStyle style, DisplayList list, Box line, scoped ReadOnlySpan<char> word, scoped ReadOnlySpan<char> small, scoped ReadOnlySpan<char> number, scoped ReadOnlySpan<char> place, bool quiet = false)
    {
        var theme = style.Theme;
        var ink = quiet ? theme.Text : theme.Key;
        var right = line.Right - (2 * style.Unit);
        // Always the same room, so that nothing moves when a second digit goes.
        var width = Math.Max(Wide(style.Hero, number), Wide(style.Hero, "10 s"));
        list.Text(Box.FromEdges(right - width, line.Y, right, line.Bottom), number, style.Hero, ink, TextAlign.Right);
        right -= width + (3 * style.Unit);
        width = place.IsEmpty ? 0 : Wide(style.Key, place);
        // Small letters stand on the same ground as the large ones.
        list.Text(Lowered(style, Box.FromEdges(right - width, line.Y, right, line.Bottom), style.Key), place, style.Key, theme.Text, TextAlign.Right);
        right -= width + (2 * style.Unit);
        var left = TextLeft(style, line);
        left += Shrinking(style, list, Box.FromEdges(left, line.Y, right, line.Bottom), word, ink, TextAlign.Left) + (2 * style.Unit);
        list.Text(Lowered(style, Box.FromEdges(left, line.Y, right, line.Bottom), style.Value), small, style.Value, theme.Label);
    }

    private static Box Lowered(OverlayStyle style, Box box, SizedFont font) => box with { Y = box.Y + ((style.Hero.CapHeight - font.CapHeight) / 2 * 2) };

    /// <summary>In the largest size that fits: without its end a word could be taken for another one.</summary>
    private static int Shrinking(OverlayStyle style, DisplayList list, Box box, scoped ReadOnlySpan<char> text, Rgba color, TextAlign align)
    {
        var font = style.Hero.Measure(text) <= box.Width ? style.Hero : style.Key.Measure(text) <= box.Width ? style.Key : style.ValueBold;
        list.Text(box, text, font, color, align);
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

    /// <summary>Where it costs least to let them by, once enough passes have been seen here.</summary>
    private static ReadOnlySpan<char> Cheapest(RaceState race, in NowTopic topic, Span<char> buffer)
    {
        if (race.Info.Driver(race.Me) is not { } mine || race.Info.Driver(topic.Car) is not { } other) return "";
        Span<char> where = stackalloc char[24];
        return LongPlace(where, race.Track.PlaceAt(race.Prices.Cheapest(mine.ClassId, other.ClassId))) is { IsEmpty: false } known ? Format.Line(buffer, $"it costs least {known}") : "";
    }

    /// <summary>"T9". Names are too long for the top line.</summary>
    private static ReadOnlySpan<char> ShortPlace(Span<char> buffer, in Place place) => place is { Turn: > 0, Kind: PlaceKind.Turn or PlaceKind.StraightAfterTurn } ? Format.Line(buffer, $"T{place.Turn}") : "";

    private static ReadOnlySpan<char> LongPlace(Span<char> buffer, in Place place)
    {
        var after = place.Kind == PlaceKind.StraightAfterTurn;
        if (place.Turn > 0) return Format.Line(buffer, $"{(after ? "after" : "in")} T{place.Turn}");
        return place.Name is { Length: > 0 and < 16 } ? Format.Line(buffer, $"{(after ? "after" : "in")} {place.Name}") : "";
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

    /// <summary>At the right: what a short press of the talk button does. Gives back the room that is left.</summary>
    private Box Tap(OverlayStyle style, DisplayList list, Box line)
    {
        var room = Box.FromEdges(line.X + (2 * style.Unit), line.Y, line.Right - (2 * style.Unit), line.Bottom);
        if (_tap.Length == 0) return room;
        var theme = style.Theme;
        var (key, text) = (Wide(style.Label, "TAP") + (2 * style.Unit), Wide(style.Label, _tap));
        list.Text(room, _tap, style.Label, theme.Text, TextAlign.Right);
        var plate = new Box(room.Right - text - style.Unit - key, line.Y + ((line.Height - style.HeaderHeight) / 2), key, style.HeaderHeight);
        list.Stroke(plate, theme.Label, 1, style.Unit * 0.6f);
        list.Text(plate, "TAP", style.Label, theme.Label, TextAlign.Center);
        return Box.FromEdges(room.X, room.Y, plate.X - (2 * style.Unit), room.Bottom);
    }

    private void Engineer(OverlayStyle style, DisplayList list, Box room)
    {
        var theme = style.Theme;
        if (_voice is Voice.Listening or Voice.Thinking)
        {
            var size = style.Value.Size;
            list.Shape(new Box(room.X, room.Y + ((room.Height - size) / 2), size, size), _voice == Voice.Listening ? Shapes.Microphone : Shapes.Chat, theme.Key);
            list.Text(Box.FromEdges(room.X + size + style.Unit, room.Y, room.Right, room.Bottom), _voice == Voice.Listening ? "listening" : "thinking", style.Value, theme.Text);
            return;
        }
        if (_voice != Voice.Proof)
        {
            list.Text(room, _voice == Voice.Proposal ? _card.Proposal : _card.Text, _voice == Voice.Proposal ? style.ValueBold : style.Value, theme.Key);
            return;
        }
        // An old value says its age in brackets at the end and is grey, like old values everywhere.
        for (var i = 0; i < _card.Proof.Count && room.Width > 0; i++)
        {
            var fact = _card.Proof[i];
            list.Text(room, fact, style.Value, fact.EndsWith(')') ? theme.Off : theme.Key);
            room = Box.FromEdges(room.X + Wide(style.Value, fact) + (4 * style.Unit), room.Y, room.Right, room.Bottom);
        }
    }

    // ---- bottom line ----

    private void Quiet(RaceState race, OverlayStyle style, DisplayList list, Box line)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[48];
        var room = line.Inset(2 * style.Unit, 0);
        var next = Next(buffer, race, _next);
        list.Text(room, next, style.Label, theme.Label, TextAlign.Right);
        if (_goal.Kind == GoalKind.None) return;
        var word = _goal.Kind switch { GoalKind.Push => "PUSH", GoalKind.Save => "SAVE", _ => "HOLD" };
        list.Text(room, word, style.ValueBold, theme.Key);
        room = Box.FromEdges(room.X + Wide(style.ValueBold, word) + (2 * style.Unit), room.Y, room.Right - Wide(style.Label, next) - (2 * style.Unit), room.Bottom);
        list.Text(room, Goal(buffer, race, style.Units, _goal), style.Value, theme.Text);
    }

    private static ReadOnlySpan<char> Goal(Span<char> buffer, RaceState race, Units units, in PaceGoal goal)
    {
        Span<char> one = stackalloc char[12], two = stackalloc char[12];
        switch (goal.Kind)
        {
            case GoalKind.Save when race.Energy.Limiting: return Format.Line(buffer, $"{Format.Number(one, goal.Amount, 1)}% a lap");
            case GoalKind.Save: return Format.Line(buffer, $"{Format.Number(one, units.Volume(goal.Amount), 2)} {units.VolumeUnit} a lap");
            case GoalKind.Push when goal.Car >= 0 && race.Frame.Cars[goal.Car].ClassPosition is > 0 and var place:
                if (race.Strategy.PlanOf(goal.Car).LapsUntilStop is >= 0 and < 5.5f and var laps) return Format.Line(buffer, $"P{place} stops in {(int)MathF.Round(laps)}");
                return Format.Line(buffer, $"P{place} is {(goal.Reason == GoalReason.CarAheadIsInReach ? "in reach" : "coming")}");
            case GoalKind.Hold when goal.Reason == GoalReason.PointsNearlyGone: return "one contact is a penalty";
            case GoalKind.Hold:
                if (!float.IsNaN(goal.Ahead) && !float.IsNaN(goal.Behind)) return Format.Line(buffer, $"{Format.Number(one, goal.Ahead)} s / {Format.Number(two, goal.Behind)} s");
                return !float.IsNaN(goal.Ahead) ? Format.Line(buffer, $"{Format.Number(one, goal.Ahead)} s ahead") : !float.IsNaN(goal.Behind) ? Format.Line(buffer, $"{Format.Number(one, goal.Behind)} s behind") : "";
            default: return "";
        }
    }

    private static ReadOnlySpan<char> Next(Span<char> buffer, RaceState race, in NextMark next)
    {
        if (next.LastLap <= 0) return "";
        var what = next.Kind switch
        {
            NextKind.StopWindow => "window", NextKind.PlannedStop => "your stop", NextKind.LeaderLapsMe => "leader laps you", NextKind.LastLap => "last lap", NextKind.LowSun => "low sun", _ => "stops",
        };
        if (next.Kind == NextKind.RivalStop && next.Car >= 0 && race.Frame.Cars[next.Car].ClassPosition is > 0 and var place) return Format.Line(buffer, $"L{next.FirstLap}\u2013{next.LastLap} P{place} stops");
        return next.Kind == NextKind.StopWindow && next.FirstLap <= race.Frame.PlayerCar.Lap ? Format.Line(buffer, $"window until L{next.LastLap}") : Format.Line(buffer, $"L{next.FirstLap} {what}");
    }

    // ---- what it remembers ----

    private void Remember(OverlayContext context)
    {
        var race = context.Race;
        if (race.Track.Busy && ReferenceEquals(race, _race)) return;
        (_race, _card, _tap, _goal) = (race, context.Card, context.Tap, race.Strategy.Goal);
        var fresh = race.Now - _card.Clock < SentenceFor;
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
        return NowTopic.None with { Kind = NowKind.FasterBehind, Car = car, Count = 2, Seconds = 8, Place = new Place(PlaceKind.Turn, 9, "", float.NaN), Value = 1, Trust = Trust.Estimated };
    }
}
