using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The four tyres as seen from above: three temperatures each, outer edge outside, and the tread that is left. A good
/// temperature has no colour, so one hot shoulder stands out at once. iRacing measures only in the pits: the age is always there.
/// </summary>
public sealed class TyresOverlay : Overlay
{
    /// <summary>Limits in Celsius for a tyre that works best at 85: ice cold, cold, hot, too hot. A colour goes back only two degrees behind the limit.</summary>
    private static readonly float[] Limits = [60, 75, 95, 105];
    private const float Best = 85, Hold = 2;
    /// <summary>With less than a third of its tread a tyre is near its end.</summary>
    private const float NearlyGone = 0.3f;
    /// <summary>Laps after which a reading is only a memory.</summary>
    private const int Old = 3;
    /// <summary>While the driver arranges his overlays and nothing is measured yet: a car with one hot shoulder and one cold edge, seen two laps ago.</summary>
    private static readonly float[] ExampleHeat = [97, 91, 88, 84, 86, 92, 83, 85, 84, 84, 82, 73], ExampleTread = [0.74f, 0.81f, 0.88f, 0.9f];
    private const int ExampleAge = 2;
    private readonly sbyte[] _heat = new sbyte[PlayerSample.Zones];

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "tyres", Title = "Tyres", Purpose = "Are your tyres hot, cold or worn?", Rate = 1, HundredPercent = 1.2f, InGarageByDefault = true, Audience = Audience.NotRivals,
        Options = [new SwitchOption("pressure", "Pressures", "LMU and rFactor 2 only. iRacing does not tell them while you drive.", false)],
    };

    public override bool HasData(OverlayContext context) => !context.Race.IsFilm;

    // ---- sizes ----

    /// <summary>Everything between the six temperatures of an axle, and beside them.</summary>
    private static int Between(OverlayStyle style) => (7 * style.Unit) + (4 * style.Hair);
    private static int CellWidth(OverlayStyle style, DisplayList list) => (list.Width - Between(style)) / 6;
    private static int TyreWidth(OverlayStyle style, DisplayList list) => (3 * CellWidth(style, list)) + (2 * style.Hair);
    private static int BarHeight(OverlayStyle style) => Math.Max(2, style.Unit * 3 / 4);
    private static int TyreHeight(OverlayStyle style) => style.RowHeight + style.HeaderHeight + BarHeight(style);

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (style.Widened((6 * style.DigitsToPixels(3.6f)) + Between(style)), style.HeightOf(2, 3) + (2 * BarHeight(style)) + (6 * style.Unit));

    // ---- picture ----

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var isExample = context.Example && race.Tyres.LapsSinceReading < 0;
        var since = isExample ? ExampleAge : race.Tyres.LapsSinceReading;
        var right = list.Width - (2 * style.Unit) - TyreWidth(style, list);
        for (var wheel = Wheel.LeftFront; wheel <= Wheel.RightRear; wheel++)
        {
            var isLeft = wheel is Wheel.LeftFront or Wheel.LeftRear;
            var y = style.Unit + (wheel >= Wheel.LeftRear ? TyreHeight(style) + (2 * style.Unit) : 0);
            Tyre(style, list, isLeft ? 2 * style.Unit : right, y, race, wheel, isLeft, since > Old, isExample);
        }
        Foot(style, list, race, since);
    }

    private void Tyre(OverlayStyle style, DisplayList list, int x, int y, RaceState race, Wheel wheel, bool isLeft, bool isOld, bool isExample)
    {
        var (theme, wide, all) = (style.Theme, CellWidth(style, list), TyreWidth(style, list));
        var player = race.Frame.Player;
        for (var zone = TyreZone.Left; zone <= TyreZone.Right; zone++)
        {
            var cell = new Box(x + ((int)zone * (wide + style.Hair)), y, wide, style.RowHeight);
            var at = ((int)wheel * 3) + (int)zone;
            Zone(style, list, cell, isExample ? Reading.Measured(ExampleHeat[at]) : race.Tyres.Temperature(wheel, zone), ref _heat[at], isOld, player.OptimalTyreTemp);
        }
        y += style.RowHeight;
        Span<char> buffer = stackalloc char[14], number = stackalloc char[12];
        var line = new Box(x, y, all, style.HeaderHeight + (style.Unit / 2));
        var pressure = player.TyrePressure[(int)wheel];
        var hasPressure = style.Switch("pressure") && !float.IsNaN(pressure);
        var tread = isExample ? Reading.Estimated(ExampleTread[(int)wheel]) : race.Tyres.Tread(wheel);
        var color = tread.Value < NearlyGone ? theme.Loss : tread.Value < TyreBook.Worn ? theme.Caution : theme.Text;
        TableParts.Value(list, style, line with { X = line.X + (style.Unit / 2), Width = line.Width - style.Unit }, tread.IsKnown ? Format.Line(buffer, $"{Format.Number(number, tread.Value * 100)}%") : Format.Missing,
            tread.Trust, color, style.Label, !hasPressure ? TextAlign.Center : isLeft ? TextAlign.Left : TextAlign.Right);
        if (hasPressure)
        {
            var text = style.Units.Metric ? Format.Line(buffer, $"{Format.Number(number, pressure)} kPa") : Format.Line(buffer, $"{Format.Number(number, pressure * 0.14503774f, 1)} psi");
            list.Text(line with { X = line.X + (style.Unit / 2), Width = line.Width - style.Unit }, text, style.Label, theme.Label, isLeft ? TextAlign.Right : TextAlign.Left);
        }
        var bar = new Box(x, line.Bottom, all, BarHeight(style));
        list.Fill(bar, theme.Line);
        if (!tread.IsKnown) return;
        // Tread goes from the outside to the middle of the car on both sides, like the picture of the car itself.
        var left = (int)MathF.Round(bar.Width * Math.Clamp(tread.Value, 0, 1));
        list.Fill(bar with { X = isLeft ? bar.X : bar.Right - left, Width = left }, tread.Value < TyreBook.Worn ? color : theme.Label);
    }

    /// <summary>The number on the colour of its state, with one or two small arrows: above it for hot, below it for cold.</summary>
    private static void Zone(OverlayStyle style, DisplayList list, Box cell, in Reading celsius, ref sbyte heat, bool isOld, float best)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[12];
        if (!celsius.IsKnown)
        {
            heat = 0;
            list.Fill(cell, theme.PanelAlt, style.Unit * 0.4f);
            list.Text(cell, Format.Missing, style.Value, theme.Off, TextAlign.Center);
            return;
        }
        var shift = float.IsNaN(best) ? 0 : best - Best;
        var now = HeatOf(celsius.Value - shift);
        // Away from good at once, back only when it is clear.
        if (Math.Abs(now) >= Math.Abs(heat) || (HeatOf(celsius.Value - shift - Hold) != heat && HeatOf(celsius.Value - shift + Hold) != heat)) heat = now;
        var text = Format.Number(buffer, style.Units.Temperature(celsius.Value));
        if (isOld)
        {
            list.Fill(cell, theme.PanelAlt, style.Unit * 0.4f);
            list.Text(cell, text, style.Value, theme.Off, TextAlign.Center);
            return;
        }
        list.Fill(cell, Rgba.Rgb(heat switch { -2 => 0x1F5FBF, -1 => 0x1E3A5C, 1 => 0x8A5A00, 2 => 0xC62828, _ => 0x1F2630 }), style.Unit * 0.4f);
        list.Text(cell, text, heat == 0 ? style.Value : style.ValueBold, theme.Key, TextAlign.Center);
        if (heat == 0) return;
        var (size, count) = (Math.Max(5, style.SignUnit * 2), Math.Abs(heat));
        var left = cell.X + ((cell.Width - (count * size)) / 2);
        for (var i = 0; i < count; i++)
            list.Shape(new Box(left + (i * size), heat > 0 ? cell.Y - (size / 4) : cell.Bottom - (size * 3 / 4), size, size), heat > 0 ? Shapes.TriangleUp : Shapes.TriangleDown, theme.Key);
    }

    private static sbyte HeatOf(float celsius) => celsius < Limits[0] ? (sbyte)-2 : celsius < Limits[1] ? (sbyte)-1 : celsius <= Limits[2] ? (sbyte)0 : celsius <= Limits[3] ? (sbyte)1 : (sbyte)2;

    /// <summary>What is fitted and for how long, and how old the readings are, or how long the tyres will last where the game measures all the time.</summary>
    private static void Foot(OverlayStyle style, DisplayList list, RaceState race, int since)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[24];
        var line = new Box(2 * style.Unit, list.Height - style.HeaderHeight - style.Unit, list.Width - (4 * style.Unit), style.HeaderHeight);
        var laps = race.Tyres.Laps;
        var mark = race.Me < 0 ? TyreMark.Unknown : race.Tyres.Mark(race.Me);
        var name = mark switch { 'S' => "SOFT", 'M' => "MEDIUM", 'H' => "HARD", 'W' => "WET", 'D' => "DRY", _ => "" };
        list.Text(line, name, style.Label, mark == 'W' ? theme.Wet : theme.Text);
        var end = line.X + (name.Length == 0 ? 0 : (int)MathF.Ceiling(style.Label.Measure(name)) + style.Unit);
        if (laps >= 0)
        {
            var driven = Format.Line(buffer, $"{laps}{(laps == 1 ? " LAP" : " LAPS")}");
            list.Text(Box.FromEdges(end, line.Y, line.Right, line.Bottom), driven, style.Label, theme.Label);
            end += (int)MathF.Ceiling(style.Label.Measure(driven)) + (2 * style.Unit);
        }
        if (race.Info.Sim != Sim.IRacing)
        {
            if (race.Tyres.LapsLeft.IsKnown) Note(Format.Line(buffer, $"~{(int)race.Tyres.LapsLeft.Value} LEFT"), theme.Text);
        }
        else if (since < 0) Note("MEASURED IN THE PITS", theme.Off);
        else if (since == 0) Note("THIS LAP", theme.Label);
        else Note(Format.Line(buffer, $"{since}{(since == 1 ? " LAP AGO" : " LAPS AGO")}"), since > Old ? theme.Off : theme.Text);

        // At the right, as long as a long stint on the left leaves room for it.
        void Note(ReadOnlySpan<char> text, Rgba color)
        {
            if (style.Label.Measure(text) <= line.Right - end) list.Text(line, text, style.Label, color, TextAlign.Right);
        }
    }
}
