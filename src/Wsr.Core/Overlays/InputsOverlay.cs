using Wsr.Core.Drawing;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The pedals and the steering wheel of the last seconds as lines, beside them gear, speed and the wheel itself. With another lap to compare the graph has a "now": left of it lies under his own lines what the other
/// one did at the same places, right of it that lap's next seconds run towards him. It is the one overlay where looks count more than the last bit of processor: it moves with every picture of the game, and by
/// parts of a pixel.
/// </summary>
public sealed class InputsOverlay : Overlay
{
    public const string Id = "inputs";
    /// <summary>The option that says what his lines are compared with, and its value for nothing at all.</summary>
    public const string Compare = "compare", Nothing = "none";
    private const string Yours = "lines", Its = "its-lines", Throttle = "throttle", Brake = "brake", Steering = "steering";
    private const int MostColumns = 4096;
    /// <summary>A foot that is lighter than this is beside the pedal.</summary>
    private const float Touch = 0.01f;
    /// <summary>Degrees of the steering wheel at the upper and lower end of the graph, and up to where its line is almost straight. Behind that it gets flatter, so that a quick bend and an oval are seen as well as a hairpin.</summary>
    private const float Farthest = 270, Quick = 30;
    private static readonly float Ends = MathF.Asinh(Farthest / Quick);
    /// <summary>Seconds between two lines of the grid.</summary>
    private static readonly float[] Paces = [1, 2, 5, 10];
    /// <summary>The rim with its hole and the three spokes; the red mark at its top; the round end of a line.</summary>
    private static readonly int Wheel = Shapes.Add("M12 0.6 C18.296 0.6 23.4 5.704 23.4 12 C23.4 18.296 18.296 23.4 12 23.4 C5.704 23.4 0.6 18.296 0.6 12 C0.6 5.704 5.704 0.6 12 0.6 Z M12 3.2 C7.14 3.2 3.2 7.14 3.2 12 C3.2 16.86 7.14 20.8 12 20.8 C16.86 20.8 20.8 16.86 20.8 12 C20.8 7.14 16.86 3.2 12 3.2 Z "
            + "M2.6 11 Q12 9.4 21.4 11 L21.1 13.7 Q15 14.1 13.9 17.4 L13.7 21.6 L10.3 21.6 L10.1 17.4 Q9 14.1 2.9 13.7 Z"),
        Mark = Shapes.Add("M10.09 0.61 Q12 0.28 13.91 0.61 L13.43 3.47 Q12 3.22 10.57 3.47 Z"), Tip = Shapes.Add("M12 0.5 C18.35 0.5 23.5 5.65 23.5 12 C23.5 18.35 18.35 23.5 12 23.5 C5.65 23.5 0.5 18.35 0.5 12 C0.5 5.65 5.65 0.5 12 0.5 Z");
    private static readonly IReadOnlyList<(string, string)> Lines = [(Throttle, "Throttle"), (Brake, "Brake"), (Steering, "Steering")];
    /// <summary>One line after the other is worked out in these: its height in every column, and whether there is anything.</summary>
    private readonly ushort[] _heights = new ushort[MostColumns];
    private readonly bool[] _shown = new bool[MostColumns];
    /// <summary>Where the other lap is looked at, for every column and every part of it.</summary>
    private readonly float[] _places = new float[MostColumns];
    private TargetLap? _lap;
    private TargetBraking[] _brakings = [];

    public override OverlaySpec Spec { get; } = new()
    {
        Id = Id, Title = "Inputs", Purpose = "Your pedals and your steering wheel, beside your best lap or a lap file.", Rate = WithTheGame, FreeSize = (420, 76), HoldsWhenBusy = false, IsRound = true,
        Options =
        [
            new TicksOption(Yours, "Your lines", "While the ABS works the line of the brake has a yellow edge.", Lines),
            new ChoiceOption(Compare, "Compare with", "What that lap did at the same place. The lap file is the fastest one for this car and track, or the one you have chosen on the page Target lap. With both, your best lap is an area behind the lines.", "target",
                [("target", "The lap you drive against"), ("own", "Your best lap"), ("file", "The lap file (.blap)"), ("both", "Your best lap and the lap file"), (Nothing, "Nothing")]),
            new TicksOption(Its, "Lines of that lap", "There is no steering wheel in a lap file. Its line shows where yours would be.", Lines) { MeansNothingWhile = (Compare, Nothing) },
            new NumberOption("line", "Thickness of your lines", "", 3, 1, 12, 0.5f, "px"),
            new NumberOption("its-line", "Thickness of its lines", "", 2, 1, 12, 0.5f, "px") { MeansNothingWhile = (Compare, Nothing) },
            new NumberOption("seconds", "Seconds behind you", "", 6, 2, 40, 1, "s"),
            new NumberOption("ahead", "Seconds ahead", "What that lap does next: its braking points run towards you, with the gear for the corner. 0 = only what is behind you.", 3, 0, 10, 0.5f, "s") { MeansNothingWhile = (Compare, Nothing) },
            new SwitchOption("gear", "Gear and speed", "", true),
            new SwitchOption("wheel", "Steering wheel", "It turns as yours does.", true),
        ],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Throttle);

    // ---- where everything stands ----

    /// <param name="Size">Of the parts beside the graph: they are as high as the overlay, unless that is very high.</param>
    /// <param name="Edge">Air around everything.</param>
    internal readonly record struct Parts(Box Graph, Box Gear, Box Speed, Box Wheel, int Size, int Edge);

    /// <summary>The graph gets what the others leave, and never less than half: where there is little room the speed goes first, then the gear, and the wheel at last.</summary>
    internal static Parts PartsOf(OverlayStyle style, int width, int height)
    {
        var size = Math.Min(height, width * 27 / 100);
        var edge = Math.Max(2, (int)MathF.Round(size * 0.11f));
        var (side, top) = (size - (2 * edge), (height - size) / 2);
        var (right, room) = (width - edge, (width / 2) - (2 * edge));
        // Letters do not get as small as that.
        const int readable = 20;
        var (gear, speed) = style.Switch("gear") && size >= readable ? ((int)MathF.Round(size * 0.44f), WidthOfSpeed(style, size)) : (0, 0);
        var wheel = Fits(style.Switch("wheel") ? side : 0);
        (gear, speed) = Fits(gear) is var plate && plate > 0 ? (plate, Fits(speed)) : (0, 0);
        var (wheelBox, speedBox, gearBox) = (Next(wheel), Next(speed), Next(gear));
        var graph = Box.FromEdges(edge, edge, Math.Min(right, edge + MostColumns), height - edge);
        return new Parts(graph.IsEmpty ? default : graph, gearBox, speedBox, wheelBox, size, edge);

        int Fits(int wide)
        {
            if (wide == 0 || wide + edge > room) return 0;
            room -= wide + edge;
            return wide;
        }

        // From right to left.
        Box Next(int wide)
        {
            if (wide == 0) return default;
            var box = new Box(right - wide, top + edge, wide, side);
            right -= wide + edge;
            return box;
        }
    }

    private static SizedFont NumberOf(OverlayStyle style, int size) => style.Sized(size * 0.27f, 600);

    private static SizedFont UnitOf(OverlayStyle style, int size) => style.Sized(size * 0.16f);

    private static int WidthOfSpeed(OverlayStyle style, int size) => (int)MathF.Ceiling(Math.Max(NumberOf(style, size).Measure("300"), UnitOf(style, size).Measure(style.Units.SpeedUnit))) + 2;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (theme, player, parts, (line, area)) = (style.Theme, context.Race.Frame.Player, PartsOf(style, list.Width, list.Height), LapsFor(context, style));
        var clock = ClockFor(context, style, parts.Graph, (line ?? area) is not null);
        DrawPanel(style, list, parts);
        if (!parts.Graph.IsEmpty) DrawGrid(style, list, parts, clock);
        if (!parts.Gear.IsEmpty) list.Fill(parts.Gear, Lighter(style, 0.06f), parts.Edge / 3f);
        // Everything from here on moves, and is painted alone over what stands still.
        list.StandStill();
        if (!parts.Graph.IsEmpty) DrawGraph(line, area, clock, style, list, parts.Graph);
        if (!parts.Gear.IsEmpty)
        {
            Span<char> buffer = stackalloc char[4];
            list.Text(parts.Gear, player.Gear switch { < 0 => "R", 0 => "N", var gear => Format.Whole(buffer, gear) }, style.Sized(parts.Size * 0.48f, 600), theme.Caution, TextAlign.Center);
        }
        if (!parts.Speed.IsEmpty)
        {
            Span<char> buffer = stackalloc char[8];
            var (number, unit) = (NumberOf(style, parts.Size), UnitOf(style, parts.Size));
            var gap = Math.Max(2, parts.Edge * 2 / 3);
            var top = parts.Speed.Y + ((parts.Speed.Height - number.CapHeight - gap - unit.CapHeight) / 2);
            list.Text(new Box(parts.Speed.X, top - 2, parts.Speed.Width, number.CapHeight + 4), float.IsNaN(player.Speed) ? Format.Missing : Format.Whole(buffer, (int)MathF.Round(style.Units.Speed(player.Speed))), number, theme.Key, TextAlign.Center);
            list.Text(new Box(parts.Speed.X, top + number.CapHeight + gap - 2, parts.Speed.Width, unit.CapHeight + 4), style.Units.SpeedUnit, unit, theme.Label, TextAlign.Center);
        }
        if (parts.Wheel.IsEmpty) return;
        // Half a degree: a hand that rests on it trembles less, and then nothing has to be painted.
        var turn = float.IsNaN(player.Steering) ? 0 : -MathF.Round(float.RadiansToDegrees(player.Steering) * 2) / 2;
        list.Shape(parts.Wheel, Wheel, float.IsNaN(player.Steering) ? theme.Off : theme.Key, float.DegreesToRadians(turn));
        list.Shape(parts.Wheel, Mark, theme.Brake, float.DegreesToRadians(turn));
    }

    /// <summary>With the wheel at its end the panel goes round it.</summary>
    private static void DrawPanel(OverlayStyle style, DisplayList list, in Parts parts)
    {
        var (whole, corner) = (new Box(0, 0, list.Width, list.Height), parts.Edge * 0.8f);
        var isPill = !parts.Wheel.IsEmpty && parts.Size == list.Height;
        var middle = list.Width / 2;
        list.Clip = whole with { Width = middle };
        list.Fill(whole, style.Panel, corner);
        list.Clip = Box.FromEdges(middle, 0, whole.Right, whole.Bottom);
        list.Fill(whole, style.Panel, isPill ? list.Height / 2f : corner);
        list.Clip = whole;
    }

    /// <summary>A little lighter than the panel.</summary>
    private static Rgba Lighter(OverlayStyle style, float share) => Quiet(style, Rgba.White, share);

    /// <summary>So much of a colour. Mixed beforehand where the ground is known: large areas are painted three times quicker without looking at what is below.</summary>
    internal static Rgba Quiet(OverlayStyle style, Rgba color, float share) => style.SeeThrough ? color.WithAlpha(share) : style.Panel.Mix(color, share);

    // ---- the graph ----

    private enum Line : byte { Throttle, Brake, Steering }

    /// <summary>What every line of one picture has in common.</summary>
    /// <param name="Columns">Of the whole graph; the past ends before <paramref name="Now"/>.</param>
    /// <param name="PerColumn">Seconds.</param>
    /// <param name="Behind">How many samples the moment of this picture is older than the newest one.</param>
    /// <param name="Fine">So many times each column is looked at: with many seconds in little room a short press would come and go while it moves.</param>
    private readonly record struct Clockwork(RaceState Race, Box Field, int Columns, int Now, float PerColumn, double Behind, int Fine)
    {
        /// <summary>The sample right before this place of the graph, counted in columns, and how far it is from there to the next one.</summary>
        public (long Back, float Share) At(double column)
        {
            var back = Math.Max(0, Behind + ((Now - column) * PerColumn * PedalTrace.PerSecond));
            var older = (long)Math.Ceiling(back);
            return (older, (float)(older - back));
        }

        /// <summary>The middle of each part of each column, one after the other.</summary>
        public (long Back, float Share) AtPart(int part) => At((part + 0.5) / Fine);
    }

    private static Clockwork ClockFor(OverlayContext context, OverlayStyle style, Box graph, bool compares)
    {
        var (race, columns) = (context.Race, Math.Max(1, graph.Width));
        var (behind, ahead) = (style.Number("seconds"), compares ? style.Number("ahead") : 0);
        var now = Math.Max(1, (int)MathF.Round(columns * behind / (behind + ahead)));
        // One sample late: so it lies between two that are known, and nothing has to be guessed.
        return new Clockwork(race, graph.Inset(0, 1), columns, now, behind / now, (race.Pedals.NextAt - race.Now - context.Late) * PedalTrace.PerSecond,
            Math.Clamp((int)MathF.Ceiling(behind / now * PedalTrace.PerSecond), 1, Math.Max(1, MostColumns / columns)));
    }

    private void DrawGraph(TargetLap? line, TargetLap? area, in Clockwork clock, OverlayStyle style, DisplayList list, Box graph)
    {
        var (theme, goesOn, (back, share)) = (style.Theme, clock.Now < clock.Columns, clock.At(clock.Now));
        var here = clock.Race.Target.PlaceThen(back, share);
        if (area is not null) DrawOther(area, isArea: true, here, clock, style, list);
        if (line is not null) DrawOther(line, isArea: false, here, clock, style, list);
        if (goesOn && !float.IsNaN(here)) DrawBrakings((line ?? area)!, here, clock, style, list, graph);

        var pen = Pen(style, "line", clock);
        if (style.Ticked(Yours, Steering)) DrawYours(Line.Steering, pen * 0.75f, theme.Key, goesOn, clock, theme, list);
        if (style.Ticked(Yours, Throttle)) DrawYours(Line.Throttle, pen, theme.Throttle, goesOn, clock, theme, list);
        if (style.Ticked(Yours, Brake)) DrawYours(Line.Brake, pen, theme.Brake, goesOn, clock, theme, list);
    }

    private static float Pen(OverlayStyle style, string option, in Clockwork clock) => Math.Min(style.Number(option), clock.Field.Height / 5f);

    /// <summary>What his lines are compared with: as lines, and for a second one as an area behind them. A lap that was bought is not for viewers.</summary>
    private static (TargetLap? Line, TargetLap? Area) LapsFor(OverlayContext context, OverlayStyle style)
    {
        var (target, choice) = (context.Race.Target, style.Choice(Compare));
        if (choice == Nothing || !(style.Ticked(Its, Throttle) || style.Ticked(Its, Brake) || style.Ticked(Its, Steering))) return default;
        if (choice == "target") return (Allowed(target.Lap), null);
        target.Ask();
        var (best, file) = target.ByName;
        return choice switch { "own" => (Allowed(best), null), "file" => (Allowed(file), null), _ => Allowed(file) is { } line ? (line, Allowed(best)) : (Allowed(best), null) };

        TargetLap? Allowed(TargetLap? lap) => lap is { Bought: true } && context.ForViewers ? null : lap;
    }

    /// <summary>One line for every second, or for as many as there is room for. They stand still: against them it is easy to see how far away a braking point is.</summary>
    private static void DrawGrid(OverlayStyle style, DisplayList list, in Parts parts, in Clockwork clock)
    {
        var (graph, color, every) = (parts.Graph, Lighter(style, 0.13f), 0f);
        list.Fill(graph, Lighter(style, 0.05f), parts.Edge / 3f);
        foreach (var seconds in Paces)
            if ((every = seconds / clock.PerColumn) >= 4 * style.Unit) break;
        for (var line = -(int)(clock.Now / every); ; line++)
        {
            var x = clock.Now + (int)MathF.Round(line * every);
            if (x >= clock.Columns) break;
            if (x > 0) list.Fill(new Box(graph.X + x, graph.Y, 1, graph.Height), color);
        }
        if (style.Ticked(Yours, Steering)) list.Fill(new Box(graph.X, graph.Y + (graph.Height / 2), graph.Width, 1), color);
        if (clock.Now < clock.Columns) list.Fill(new Box(graph.X + clock.Now - (style.Hair / 2), graph.Y, style.Hair, graph.Height), Quiet(style, style.Theme.Key, 0.6f));
    }

    /// <summary>His own line up to now.</summary>
    /// <param name="hasTip">A round end, because the graph goes on behind it.</param>
    private void DrawYours(Line line, float pen, Rgba color, bool hasTip, in Clockwork clock, Theme theme, DisplayList list)
    {
        var pedals = clock.Race.Pedals;
        for (var x = 0; x < clock.Now; x++)
        {
            var sum = 0f;
            for (var part = 0; part < clock.Fine; part++) sum += ValueAt(clock.AtPart((x * clock.Fine) + part));
            Put(x, line, sum / clock.Fine);
        }
        if (line == Line.Brake) DrawAbs(pen, clock, theme.Caution, list);
        DrawShown(list, clock.Field, 0, clock.Now, line, pen, color);
        var tip = ValueAt(clock.At(clock.Now));
        if (!hasTip || !Shows(line, tip)) return;
        var size = pen * 2.4f;
        var (left, top, side) = (clock.Field.X + clock.Now - (size / 2), clock.Field.Bottom - (pen / 2) - (tip * (clock.Field.Height - pen)) - (size / 2), (int)MathF.Ceiling(size));
        list.Shift = (left - MathF.Floor(left), top - MathF.Floor(top));
        list.Shape(new Box((int)MathF.Floor(left), (int)MathF.Floor(top), side, side), Tip, color);
        list.Shift = default;

        float ValueAt((long Back, float Share) at)
        {
            var value = SmoothCurve.Between(Of(at.Back + 1), Of(at.Back), Of(at.Back - 1), Of(at.Back - 2), at.Share);
            return line == Line.Steering ? InGraph(value) : value;
        }

        float Of(long back)
        {
            var sample = pedals.At(Math.Max(0, back));
            return line switch { Line.Throttle => sample.Throttle, Line.Brake => sample.Brake, _ => sample.Wheel };
        }
    }

    /// <summary>What the other lap did where he was, and what it does next. Behind the line it is quiet, because his own lines lie over it; what comes is what he has to see.</summary>
    /// <param name="here">Where he is now, NaN in the pits: then nothing comes.</param>
    private void DrawOther(TargetLap lap, bool isArea, float here, Clockwork clock, OverlayStyle style, DisplayList list)
    {
        var (race, past, every) = (clock.Race, clock.Now * clock.Fine, clock.PerColumn / clock.Fine);
        for (var i = 0; i < past; i++)
        {
            var (back, share) = clock.AtPart(i);
            _places[i] = race.Target.PlaceThen(back, share);
        }
        var coming = _places.AsSpan(past, (clock.Columns * clock.Fine) - past);
        if (float.IsNaN(here)) coming.Fill(float.NaN);
        else lap.PlacesFrom(lap.SecondsAt(here) + (every / 2), every, coming);

        var (theme, pen, ruler) = (style.Theme, Pen(style, "its-line", clock), race.Pedals.Ruler);
        for (var line = Line.Throttle; line <= Line.Steering; line++)
        {
            if (!style.Ticked(Its, line switch { Line.Throttle => Throttle, Line.Brake => Brake, _ => Steering })) continue;
            for (var x = 0; x < clock.Columns; x++)
            {
                var sum = 0f;
                for (var part = 0; part < clock.Fine; part++) sum += ValueAt(line, _places[(x * clock.Fine) + part]);
                Put(x, line, sum / clock.Fine);
            }
            var color = line switch { Line.Throttle => theme.Throttle, Line.Brake => theme.Brake, _ => theme.Key };
            // A braking zone is seen from the corner of the eye when it is red to the ground.
            if (line == Line.Brake) Both(0, isArea ? (0.25f, 0.4f) : (0.12f, 0.3f));
            else if (line == Line.Throttle && isArea) Both(0, (0.1f, 0.16f));
            if (line == Line.Steering) Both(pen * 0.75f, isArea ? (0.2f, 0.3f) : (0.35f, 0.55f));
            else if (!isArea) Both(pen, (0.5f, 0.85f));

            void Both(float pen, (float Behind, float Ahead) share)
            {
                DrawShown(list, clock.Field, 0, clock.Now, line, pen, Quiet(style, color, share.Behind));
                DrawShown(list, clock.Field, clock.Now, clock.Columns, line, pen, Quiet(style, color, share.Ahead));
            }
        }

        float ValueAt(Line line, float place) =>
            float.IsNaN(place) ? float.NaN : line == Line.Steering ? InGraph(ruler.On(lap, place)) : lap.SmoothAt(line == Line.Throttle ? lap.Throttle : lap.Brake, place);
    }

    /// <summary>Straight on is the middle, up is to the left.</summary>
    private static float InGraph(float degrees) => Math.Clamp(0.5f + (MathF.Asinh(degrees / Quick) / Ends / 2), 0, 1);

    /// <summary>The brake is only there where it is pressed, or it would run along the ground with the throttle.</summary>
    private static bool Shows(Line line, float value) => line == Line.Brake ? value > Touch : !float.IsNaN(value);

    private void Put(int column, Line line, float value)
    {
        _shown[column] = Shows(line, value);
        _heights[column] = float.IsNaN(value) ? (ushort)0 : (ushort)((value * ushort.MaxValue) + 0.5f);
    }

    /// <summary>The line between two columns, wherever there is one. That of the brake has one column more at both ends, so that it comes from the ground and goes back there.</summary>
    private void DrawShown(DisplayList list, Box field, int from, int to, Line line, float pen, Rgba color)
    {
        var more = line == Line.Brake ? 1 : 0;
        for (var first = from; first < to; first++)
        {
            if (!_shown[first]) continue;
            var end = first + 1;
            while (end < to && _shown[end]) end++;
            var (left, right) = (Math.Max(from, first - more), Math.Min(to, end + more));
            list.Trace(field with { X = field.X + left, Width = right - left }, _heights.AsSpan(left, right - left), pen, color);
            first = end;
        }
    }

    /// <summary>An edge around the line of the brake that has just been worked out, where the ABS has worked: also without its colour the line is another one there.</summary>
    private void DrawAbs(float pen, in Clockwork clock, Rgba color, DisplayList list)
    {
        // As much more room above and below as the pen is thicker, so that both lines have the same middle.
        var edge = Math.Max(1, (int)MathF.Round(pen / 2));
        var field = Box.FromEdges(clock.Field.X, clock.Field.Y - edge, clock.Field.Right, clock.Field.Bottom + edge);
        for (var from = 0; from < clock.Now; from++)
        {
            var to = from;
            while (to < clock.Now && _shown[to] && clock.Race.Pedals.At(clock.At(to + 0.5).Back).Abs) to++;
            if (to == from) continue;
            list.Trace(field with { X = field.X + from, Width = to - from }, _heights.AsSpan(from, to - from), pen + (2 * edge), color);
            from = to;
        }
    }

    /// <summary>Every braking point as a line of full height that runs to the "now", and the gear for its corner until the slowest place.</summary>
    private void DrawBrakings(TargetLap lap, float here, in Clockwork clock, OverlayStyle style, DisplayList list, Box graph)
    {
        if (!ReferenceEquals(lap, _lap)) (_lap, _brakings) = (lap, TargetBraking.In(lap));
        var (first, font) = (lap.SecondsAt(here), style.Sized(graph.Height * 0.24f, 600));
        Span<char> gear = stackalloc char[4];
        foreach (var braking in _brakings)
        {
            var (begins, slowest) = (Until(braking.From), Until(braking.Slowest));
            var x = graph.X + clock.Now + (begins / clock.PerColumn);
            // He is on the brakes there already.
            if (slowest < begins) x = graph.X + clock.Now;
            else if (x < graph.Right - style.Hair)
            {
                list.Shift = (x - MathF.Floor(x), 0);
                list.Fill(new Box((int)x, graph.Y, style.Hair, graph.Height), Quiet(style, style.Theme.Brake.Mix(Rgba.White, 0.35f), 0.9f));
            }
            var place = new Box((int)x + (2 * style.Unit), graph.Y + (style.Unit / 2), (int)font.Measure("0") + 2, font.Size);
            if (place.Right <= graph.Right) list.Text(place, Format.Whole(gear, braking.Gear), font, style.Theme.Key);
            list.Shift = default;
        }

        float Until(float place) => lap.SecondsAt(place) - first is var wait && wait < 0 ? wait + lap.Time : wait;
    }
}
