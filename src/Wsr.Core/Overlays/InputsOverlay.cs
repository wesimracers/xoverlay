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
    private const int MostColumns = CurvePoint.Widest;
    private const float MostBehind = 40;
    /// <summary>Samples before the left edge, from where a thick pen still reaches in.</summary>
    private const int Beside = 64;
    /// <summary>Choices of <see cref="Compare"/> that show a lap file.</summary>
    public const string File = "file", Both = "both";
    /// <summary>A foot that is lighter than this is beside the pedal.</summary>
    private const float Touch = 0.01f;
    /// <summary>The valves of an ABS open and close many times a second. So many samples between two of them, a fifteenth of a second, still belong to it.</summary>
    private const int Pulse = 4;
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
    /// <summary>Of the driver, one for each sample of the graph, and some more beside it.</summary>
    private readonly float[] _samples = new float[(int)(MostBehind * PedalTrace.PerSecond) + Beside + 16];
    /// <summary>
    /// The points of the line that is being worked out, from left to right: pixels from the left end of the graph, height from 0 to 1, and for those up to now their moment, counted in samples, and the place on the
    /// road. Each belongs to a moment that never changes. So all of a line glides and nothing in it trembles; with one value for each pixel column the height of a short press was another one in every picture.
    /// </summary>
    private float[] _at = [], _values = [], _when = [], _places = [];
    private CurvePoint[] _points = [];
    private readonly LapLines _line = new(), _area = new();

    public override OverlaySpec Spec { get; } = new()
    {
        Id = Id, Title = "Inputs", Purpose = "Your pedals and your steering wheel, beside your best lap or a lap file.", Rate = WithTheGame, FreeSize = (420, 76), HoldsWhenBusy = false, DrawsPanel = true,
        Options =
        [
            new TicksOption(Yours, "Your lines", "While the ABS works the line of the brake has a yellow edge.", Lines),
            new ChoiceOption(Compare, "Compare with", "What that lap did at the same place. The optimum is made of your best sectors. Of this session there is one as soon as you have driven a clean lap. With both, your best lap is an area behind the lines.", "target",
                [("target", "The lap that is chosen below"), ("session", "Your best lap of this session"), ("optimum", "Your optimum of this session"), ("own", "Your best lap here"), (File, "A lap file (VRS and others)"), (Both, "Your best lap here and a lap file"), (Nothing, "Nothing")]),
            new TicksOption(Its, "Lines of that lap", "There is no steering wheel in a lap file. Its line shows where yours would be.", Lines) { MeansNothingWhile = (Compare, Nothing) },
            new NumberOption("line", "Thickness of your lines", "", 3, 1, 12, 0.5f, "px"),
            new NumberOption("its-line", "Thickness of its lines", "", 2, 1, 12, 0.5f, "px") { MeansNothingWhile = (Compare, Nothing) },
            new NumberOption("seconds", "Seconds behind you", "", 6, 2, MostBehind, 1, "s"),
            new NumberOption("ahead", "Seconds ahead", "What that lap does next: its braking points run towards you, with the gear for the corner. 0 = only what is behind you.", 3, 0, 10, 0.5f, "s") { MeansNothingWhile = (Compare, Nothing) },
            new SwitchOption("gear", "Gear and speed", "", true),
            new SwitchOption("wheel", "Steering wheel", "It turns as yours does.", true),
        ],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Throttle);

    /// <summary>The car stands, and all that he has done before has left the graph.</summary>
    public override bool Moves(OverlayContext context, OverlayStyle style) => context.Race.Frame.Player.Speed > 0.1f || context.Race.Now - context.Race.Pedals.MovedAt < style.Number("seconds") + 1;

    // ---- where everything stands ----

    /// <param name="Size">Of the parts beside the graph: they are as high as the overlay, unless that is very high.</param>
    /// <param name="Edge">Air around everything.</param>
    internal readonly record struct Parts(Box Graph, Box Gear, Box Speed, Box Wheel, int Size, int Edge);

    /// <summary>
    /// The graph gets what the others leave, and never less than half. The gear stands above the speed, with some air between them: so both take one column. Where there is little room the speed goes first, then the
    /// gear, and the wheel at last.
    /// </summary>
    internal static Parts PartsOf(OverlayStyle style, int width, int height)
    {
        var size = Math.Min(height, width * 27 / 100);
        var edge = Math.Max(2, (int)MathF.Round(size * 0.11f));
        // Inside of another overlay that one has the air above and below it.
        var rim = style.IsGuest ? 0 : edge;
        var (side, top) = (size - (2 * rim), (height - size) / 2);
        var (right, room) = (width - edge, (width / 2) - (2 * edge));
        // Letters do not get as small as that.
        const int readable = 20;
        var (gear, speed) = style.Switch("gear") && size >= readable ? ((int)MathF.Round(size * 0.44f), WidthOfSpeed(style, size)) : (0, 0);
        var wheel = Fits(style.Switch("wheel") ? side : 0);
        speed = Fits(speed);
        gear = speed > 0 ? 0 : Fits(gear);
        var (wheelBox, speedBox, gearBox) = (Next(wheel), Next(speed), Next(gear));
        if (speed > 0)
        {
            var (air, below) = (Math.Max(3, edge), HeightOfSpeed(style, size, side));
            (gearBox, speedBox) = (speedBox with { Height = side - air - below }, speedBox with { Y = speedBox.Bottom - below, Height = below });
        }
        var graph = Box.FromEdges(edge, rim, Math.Min(right, edge + MostColumns), height - rim);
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
            var box = new Box(right - wide, top + rim, wide, side);
            right -= wide + edge;
            return box;
        }
    }

    private static SizedFont NumberOf(OverlayStyle style, int size) => style.Sized(size * 0.27f, 600);

    private static SizedFont UnitOf(OverlayStyle style, int size) => style.Sized(size * 0.14f);

    /// <summary>Between the number and its unit.</summary>
    private static int AirOf(int size) => Math.Max(2, size / 25);

    /// <summary>The number with its unit, or alone where the gear would get too low above both.</summary>
    private static int HeightOfSpeed(OverlayStyle style, int size, int side)
    {
        var (number, unit) = (NumberOf(style, size).CapHeight, UnitOf(style, size).CapHeight);
        var both = (int)MathF.Ceiling(number + AirOf(size) + unit);
        return both <= side * 0.45f ? both : (int)MathF.Ceiling(number);
    }

    private static int WidthOfSpeed(OverlayStyle style, int size) => (int)MathF.Ceiling(Math.Max(NumberOf(style, size).Measure("300"), UnitOf(style, size).Measure(style.Units.SpeedUnit))) + 2;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (theme, player, parts, (line, area)) = (style.Theme, context.Race.Frame.Player, PartsOf(style, list.Width, list.Height), LapsFor(context, style));
        var clock = ClockFor(context, style, parts.Graph, (line ?? area) is not null);
        DrawPanel(style, list, parts);
        if (!parts.Graph.IsEmpty) list.Fill(parts.Graph, Lighter(style, 0.05f), parts.Edge / 3f);
        if (!parts.Graph.IsEmpty && (line ?? area) is null) DrawSeconds(style, list, parts.Graph, clock);
        if (!parts.Gear.IsEmpty) list.Fill(parts.Gear, Lighter(style, 0.06f), parts.Edge / 3f);
        // Everything from here on moves, and is painted alone over what stands still.
        list.StandStill();
        if (!parts.Graph.IsEmpty) DrawGraph(line, area, clock, style, list, parts.Graph);
        if (!parts.Gear.IsEmpty)
        {
            Span<char> buffer = stackalloc char[4];
            list.Text(parts.Gear, player.Gear switch { < 0 => "R", 0 => "N", var gear => Format.Whole(buffer, gear) }, style.Sized(Math.Min(parts.Size * 0.48f, parts.Gear.Height * 1.05f), 600), theme.Caution, TextAlign.Center);
        }
        if (!parts.Speed.IsEmpty)
        {
            Span<char> buffer = stackalloc char[8];
            var (number, unit) = (NumberOf(style, parts.Size), UnitOf(style, parts.Size));
            var (gap, top) = (AirOf(parts.Size), parts.Speed.Y);
            list.Text(new Box(parts.Speed.X, top - 2, parts.Speed.Width, number.CapHeight + 4), float.IsNaN(player.Speed) ? Format.Missing : Format.Whole(buffer, (int)MathF.Round(style.Units.Speed(player.Speed))), number, theme.Key, TextAlign.Center);
            if (parts.Speed.Height >= number.CapHeight + gap + unit.CapHeight) list.Text(new Box(parts.Speed.X, top + number.CapHeight + gap - 2, parts.Speed.Width, unit.CapHeight + 4), style.Units.SpeedUnit, unit, theme.Label, TextAlign.Center);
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
        if (style.IsGuest) return;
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
    /// <param name="Lift">Pixels between the ground of the throttle and that of the brake: as much as his own line is thick.</param>
    private readonly record struct Clockwork(RaceState Race, Box Field, int Columns, int Now, float PerColumn, float Behind, int Lift)
    {
        /// <summary>Pixels from one sample to the next.</summary>
        public float Step => 1 / (PerColumn * PedalTrace.PerSecond);
        /// <summary>So many samples back lies the oldest one that is needed.</summary>
        public int Oldest => (int)MathF.Ceiling(Behind + (Now / Step) + Math.Min(CurvePoint.Beside / Step, Beside)) + 1;
        /// <summary>The "now", counted from the oldest sample.</summary>
        public float Last => Oldest - Behind;
        /// <summary>Where a line runs. That of the brake lies on the one of the throttle: with both feet off the pedals he sees two lines and not one.</summary>
        public Box Of(Line line) => line == Line.Brake ? Field with { Height = Field.Height - Lift } : Field;
    }

    private static Clockwork ClockFor(OverlayContext context, OverlayStyle style, Box graph, bool compares)
    {
        var (race, columns) = (context.Race, Math.Max(1, graph.Width));
        var (behind, ahead) = (style.Number("seconds"), compares ? style.Number("ahead") : 0);
        var now = Math.Max(1, (int)MathF.Round(columns * behind / (behind + ahead)));
        // One sample late: so it lies between two that are known, and nothing has to be guessed. When the game has no news the newest one counts.
        var field = graph.Inset(0, 1);
        return new Clockwork(race, field, columns, now, behind / now, Math.Clamp((float)((race.Pedals.NextAt - race.Now - context.Late) * PedalTrace.PerSecond), 0, 2), (int)MathF.Round(Pen(style, "line", field)));
    }

    private void DrawGraph(TargetLap? line, TargetLap? area, in Clockwork clock, OverlayStyle style, DisplayList list, Box graph)
    {
        var (theme, goesOn, room) = (style.Theme, clock.Now < clock.Columns, clock.Oldest + (2 * clock.Columns) + 1200);
        if (_at.Length < room) (_at, _values, _when, _places, _points) = (new float[room], new float[room], new float[room], new float[room], new CurvePoint[room]);
        var past = Moments(clock);
        if ((line ?? area) is { } lap)
        {
            var here = Places(clock, past);
            DrawLaps(line, area, here, past, clock, style, list, graph);
            if (goesOn && !float.IsNaN(here)) DrawBrakings(line is null ? _area : _line, lap, here, clock, style, list, graph);
        }
        var pen = Pen(style, "line", clock.Field);
        if (style.Ticked(Yours, Steering)) DrawYours(Line.Steering, pen * 0.75f, theme.Key, goesOn, clock, past, theme, list);
        if (style.Ticked(Yours, Throttle)) DrawYours(Line.Throttle, pen, theme.Throttle, goesOn, clock, past, theme, list);
        if (style.Ticked(Yours, Brake)) DrawYours(Line.Brake, pen, theme.Brake, goesOn, clock, past, theme, list);
    }

    private static float Pen(OverlayStyle style, string option, Box field) => Math.Min(style.Number(option), field.Height / 5f);

    /// <summary>What his lines are compared with: as lines, and for a second one as an area behind them. A lap that was bought is not for viewers.</summary>
    private static (TargetLap? Line, TargetLap? Area) LapsFor(OverlayContext context, OverlayStyle style)
    {
        var (target, choice) = (context.Race.Target, style.Choice(Compare));
        if (choice == Nothing || !(style.Ticked(Its, Throttle) || style.Ticked(Its, Brake) || style.Ticked(Its, Steering))) return default;
        if (choice == "target") return (Allowed(target.Lap), null);
        if (choice == "session") return (target.SessionBest, null);
        if (choice == "optimum") return (target.Optimum, null);
        target.Ask();
        var (best, file) = target.ByName;
        return choice switch { "own" => (Allowed(best), null), File => (Allowed(file), null), _ => Allowed(file) is { } line ? (line, Allowed(best)) : (Allowed(best), null) };

        TargetLap? Allowed(TargetLap? lap) => lap is { Bought: true } && context.ForViewers ? null : lap;
    }

    /// <summary>One line for every second, or for as many as there is room for. They stand still: against them it is easy to see how far away a braking point is.</summary>
    private static void DrawSeconds(OverlayStyle style, DisplayList list, Box graph, in Clockwork clock)
    {
        var (color, every) = (Lighter(style, 0.13f), 0f);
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

    /// <summary>The moments up to now at which a line has a point: the samples, and some between them where two are more than a pixel apart. Returns how many.</summary>
    private int Moments(in Clockwork clock)
    {
        var (step, last, count) = (clock.Step, clock.Last, 0);
        var parts = Math.Max(1, (int)MathF.Ceiling(step));
        for (; count < _at.Length - 1 && count / (float)parts is var when && when < last; count++) (_when[count], _at[count]) = (when, clock.Now - ((last - when) * step));
        (_when[count], _at[count]) = (last, clock.Now);
        return count + 1;
    }

    /// <summary>His own line up to now.</summary>
    /// <param name="hasTip">A round end, because the graph goes on behind it.</param>
    private void DrawYours(Line line, float pen, Rgba color, bool hasTip, in Clockwork clock, int past, Theme theme, DisplayList list)
    {
        var (pedals, oldest) = (clock.Race.Pedals, clock.Oldest);
        var samples = _samples.AsSpan(0, oldest + 1);
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = pedals.At(oldest - i);
            samples[i] = line switch { Line.Throttle => sample.Throttle, Line.Brake => sample.Brake, _ => InGraph(sample.Wheel) };
        }
        for (var i = 0; i < past; i++) _values[i] = SmoothCurve.At(samples, _when[i]);
        if (line == Line.Brake) DrawAbs(pen, clock, past, theme.Caution, list);
        DrawShown(list, clock, past, 0, clock.Now, line, pen, color);
        var (tip, field) = (_values[past - 1], clock.Of(line));
        if (!hasTip || float.IsNaN(tip)) return;
        var side = (int)MathF.Ceiling(pen * 2.4f);
        var (left, top) = (clock.Field.X + clock.Now - (side / 2f), field.Bottom - (pen / 2) - (tip * (field.Height - pen)) - (side / 2f));
        list.Shift = (left - MathF.Floor(left), top - MathF.Floor(top));
        list.Shape(new Box((int)MathF.Floor(left), (int)MathF.Floor(top), side, side), Tip, color);
        list.Shift = default;
    }

    /// <summary>Where he was at each of these moments, as lap fractions, NaN in the pits and older than known. Returns where he is now.</summary>
    private float Places(in Clockwork clock, int past)
    {
        var (target, oldest) = (clock.Race.Target, clock.Oldest);
        // Across the line it goes on counting: between two samples lies the short way.
        for (var i = 0; i <= oldest; i++)
        {
            var place = target.PlaceThen(oldest - i);
            _samples[i] = i > 0 && !float.IsNaN(_samples[i - 1]) ? _samples[i - 1] + LapPlace.Way(_samples[i - 1], place) : place;
        }
        // Right at the newest one its neighbour is asked for too.
        _samples[oldest + 1] = _samples[oldest];
        for (var i = 0; i < past; i++)
        {
            var from = (int)_when[i];
            _places[i] = LapPlace.Within(_samples[from] + ((_samples[from + 1] - _samples[from]) * (_when[i] - from)));
        }
        return _places[past - 1];
    }

    /// <summary>Behind "now" the points are the steps of the lap itself, and some between them where two are more than a pixel apart. Returns how many there are with those of the past.</summary>
    private int Coming(TargetLap lap, float here, in Clockwork clock, int past)
    {
        if (float.IsNaN(here)) return past;
        var (count, steps, begins) = (past, lap.Steps, lap.SecondsAt(here));
        var seconds = lap.Seconds;
        for (var (step, passed) = (Math.Min((int)(here * steps), steps - 1), 0); passed < 3 * steps; passed++)
        {
            var (from, to) = ((seconds[step] - begins) / clock.PerColumn, (seconds[step + 1] - begins) / clock.PerColumn);
            var parts = Math.Clamp((int)MathF.Ceiling(to - from), 1, 256);
            for (var part = 0; part < parts; part++)
            {
                var share = part / (float)parts;
                var x = clock.Now + from + ((to - from) * share);
                if (x <= clock.Now) continue;
                if (count == _at.Length) return count;
                (_at[count], _places[count]) = (x, (step + share) / steps);
                count++;
                if (x > clock.Columns + CurvePoint.Beside) return count;
            }
            if (++step == steps) (step, begins) = (0, begins - lap.Time);
        }
        return count;
    }

    /// <summary>
    /// What the other laps did where he was, and what they do next. Behind the line it is quiet, because his own lines lie over it; what comes is what he has to see. First all areas: the seconds, the "now" and every
    /// line lie over them.
    /// </summary>
    /// <param name="here">Where he is now, NaN in the pits: then nothing comes.</param>
    private void DrawLaps(TargetLap? line, TargetLap? area, float here, int past, Clockwork clock, OverlayStyle style, DisplayList list, Box graph)
    {
        var (theme, pen, count) = (style.Theme, Pen(style, "its-line", clock.Field), 0);
        if (area is not null)
        {
            var lines = _area.Of(area, clock.Race);
            count = Coming(area, here, clock, past);
            if (Has(lines, Line.Throttle)) Both(Line.Throttle, 0, theme.Throttle, 0.1f, 0.16f);
            if (Has(lines, Line.Brake)) Both(Line.Brake, 0, theme.Brake, 0.25f, 0.4f);
            DrawSeconds(style, list, graph, clock);
            if (Has(lines, Line.Steering)) Both(Line.Steering, pen * 0.75f, theme.Key, 0.2f, 0.3f);
        }
        if (line is not null)
        {
            var lines = _line.Of(line, clock.Race);
            count = Coming(line, here, clock, past);
            var brakes = Has(lines, Line.Brake);
            if (area is null)
            {
                // A braking zone is seen from the corner of the eye when it is red to the ground. With two laps that belongs to the other one.
                if (brakes) Both(Line.Brake, 0, theme.Brake, 0.12f, 0.3f);
                DrawSeconds(style, list, graph, clock);
            }
            if (brakes) Both(Line.Brake, pen, theme.Brake, 0.5f, 0.85f);
            if (Has(lines, Line.Throttle)) Both(Line.Throttle, pen, theme.Throttle, 0.5f, 0.85f);
            if (Has(lines, Line.Steering)) Both(Line.Steering, pen * 0.75f, theme.Key, 0.35f, 0.55f);
        }

        // Works the line out when he wants to see it.
        bool Has(LapLines lines, Line line)
        {
            if (!style.Ticked(Its, line switch { Line.Throttle => Throttle, Line.Brake => Brake, _ => Steering })) return false;
            var (steps, heights) = (lines.Lap!.Steps, lines.Of(line));
            for (var i = 0; i < count; i++) _values[i] = float.IsNaN(_places[i]) ? float.NaN : SmoothCurve.At(heights, _places[i] * steps);
            return true;
        }

        void Both(Line line, float pen, Rgba color, float before, float after)
        {
            DrawShown(list, clock, count, 0, clock.Now, line, pen, Quiet(style, color, before));
            DrawShown(list, clock, count, clock.Now, clock.Columns, line, pen, Quiet(style, color, after));
        }
    }

    /// <summary>One lap as it stands in the graph, at every step of the road. It is worked out once, because it is asked for thousands of times in every picture.</summary>
    private sealed class LapLines
    {
        /// <summary>Seconds after which the steering is worked out anew: meanwhile the app has learned more about his wheel.</summary>
        private const double Every = 5;
        private readonly float[][] _heights = [[], [], []];
        private double _at;

        public TargetLap? Lap { get; private set; }
        public TargetBraking[] Brakings { get; private set; } = [];

        public float[] Of(Line line) => _heights[(int)line];

        public LapLines Of(TargetLap lap, RaceState race)
        {
            var isNew = !ReferenceEquals(lap, Lap);
            if (isNew)
            {
                (Lap, Brakings) = (lap, TargetBraking.In(lap));
                for (var line = 0; line < _heights.Length; line++) _heights[line] = new float[lap.Steps + 1];
                for (var step = 0; step <= lap.Steps; step++) (_heights[(int)Line.Throttle][step], _heights[(int)Line.Brake][step]) = (lap.Throttle[step] / 255f, lap.Brake[step] / 255f);
            }
            if (!isNew && race.Now - _at is >= 0 and < Every) return this;
            _at = race.Now;
            var steering = _heights[(int)Line.Steering];
            for (var step = 0; step < steering.Length; step++) steering[step] = InGraph(race.Pedals.Ruler.On(lap, step / (float)lap.Steps));
            return this;
        }
    }

    /// <summary>Straight on is the middle, up is to the left.</summary>
    private static float InGraph(float degrees) => Math.Clamp(0.5f + (MathF.Asinh(degrees / Quick) / Ends / 2), 0, 1);

    /// <summary>A line is there wherever something is known. The red below a braking zone only where it is braked.</summary>
    private static bool Shows(Line line, float pen, float value) => line == Line.Brake && pen == 0 ? value > Touch : !float.IsNaN(value);

    /// <summary>The line between two columns, wherever there is one. The red of a braking zone has one point more at both ends, so that it comes from the ground and goes back there.</summary>
    private void DrawShown(DisplayList list, in Clockwork clock, int count, int from, int to, Line line, float pen, Rgba color)
    {
        var (more, field) = (line == Line.Brake && pen == 0 ? 1 : 0, clock.Of(line));
        for (var first = 0; first < count; first++)
        {
            if (!Shows(line, pen, _values[first])) continue;
            var end = first + 1;
            while (end < count && Shows(line, pen, _values[end])) end++;
            DrawPiece(list, field, from, to, Math.Max(0, first - more), Math.Min(count, end + more), pen, color);
            first = end;
        }
    }

    /// <summary>The points from this one until before that one, as far as they are seen between two columns.</summary>
    private void DrawPiece(DisplayList list, Box field, int from, int to, int first, int end, float pen, Rgba color)
    {
        // So far the pen reaches, and one pixel more has a soft edge.
        var reach = (pen / 2) + 1;
        while (first + 1 < end && _at[first + 1] < from - reach) first++;
        while (end - 2 > first && _at[end - 2] > to + reach) end--;
        if (end - first < 2) return;
        var (left, right) = (Math.Max(from, (int)MathF.Floor(_at[first] - reach)), Math.Min(to, (int)MathF.Ceiling(_at[end - 1] + reach)));
        if (left >= right) return;
        for (var i = first; i < end; i++) _points[i - first] = new CurvePoint(_at[i] - left, _values[i]);
        list.Trace(field with { X = field.X + left, Width = right - left }, _points.AsSpan(0, end - first), pen, color);
    }

    /// <summary>An edge around the line of the brake that has just been worked out, where the ABS has worked: also without its colour the line is another one there.</summary>
    private void DrawAbs(float pen, in Clockwork clock, int past, Rgba color, DisplayList list)
    {
        // As much more room above and below as the pen is thicker, so that both lines have the same middle.
        var edge = Math.Max(1, (int)MathF.Round(pen / 2));
        var brake = clock.Of(Line.Brake);
        var field = Box.FromEdges(brake.X, brake.Y - edge, brake.Right, brake.Bottom + edge);
        var (from, last) = (-1, -1);
        for (var i = 0; i <= past; i++)
        {
            var isThere = i < past && _values[i] > Touch;
            if (isThere && clock.Race.Pedals.At(clock.Oldest - (int)_when[i]).Abs)
            {
                if (from < 0) from = i;
                last = i;
            }
            else if (from >= 0 && (!isThere || _when[i] - _when[last] > Pulse))
            {
                // Until the next sample it has worked.
                DrawPiece(list, field, 0, clock.Now, from, Math.Min(past, last + 2), pen + (2 * edge), color);
                from = -1;
            }
        }
    }

    /// <summary>Every braking point as a line of full height that runs to the "now", and the gear for its corner until the slowest place.</summary>
    private static void DrawBrakings(LapLines lines, TargetLap lap, float here, in Clockwork clock, OverlayStyle style, DisplayList list, Box graph)
    {
        var (first, font) = (lap.SecondsAt(here), style.Sized(graph.Height * 0.24f, 600));
        Span<char> gear = stackalloc char[4];
        foreach (var braking in lines.Brakings)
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
