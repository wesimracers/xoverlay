using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// Where the wind comes from, seen from the car: the arrow stands on that side and blows at the car, and a word says it too. Dim
/// as long as the wind is too weak to change a braking point.
/// </summary>
public sealed class WindOverlay : Overlay
{
    /// <summary>What is shown stays until the direction has moved by more than this (radians) or the speed by more than this (m/s).</summary>
    private const float Turns = MathF.PI / 18, Changes = 0.6f;
    private const float FromAhead = MathF.PI / 4;
    private static readonly int Car = Shapes.Add("M9 2 L15 2 Q17 2 17 5 L17 7 L18.5 7 L18.5 11 L17 11 L17 15 L18.5 15 L18.5 20 L17 20 L17 22 L7 22 L7 20 L5.5 20 L5.5 15 L7 15 L7 11 L5.5 11 L5.5 7 L7 7 L7 5 Q7 2 9 2 Z");
    private float _from = float.NaN, _speed = float.NaN;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "wind", Title = "Wind", Purpose = "Where does the wind push the car?", Rate = 2, SeeThrough = true,
        Options = [new ChoiceOption("look", "Look", "", "round", [("round", "Arrow"), ("line", "One line")])],
    };

    private static bool IsLine(OverlayStyle style) => style.Choice("look") == "line";

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        // An even height, so that the two round halves of the background meet without a seam.
        if (IsLine(style)) return ((int)(style.Value.Measure("FROM RIGHT") + style.ValueBold.Measure("  100 km/h")) + style.RowHeight + (5 * style.Unit), (style.RowHeight + style.Unit + 1) / 2 * 2);
        var words = Wide(style.Label, "RIGHT") + Wide(style.ValueBold, "100") + Wide(style.Label, "km/h");
        return (Math.Max(Radius(style) * 2, words) + (6 * style.Unit), (Radius(style) * 2) + style.RowHeight + (2 * style.Unit));
    }

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Weather.WindSpeed);

    private static int Radius(OverlayStyle style) => (int)(style.Value.Size * 2.4f);

    private static int Wide(SizedFont font, ReadOnlySpan<char> text) => (int)MathF.Ceiling(font.Measure(text));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, theme) = (context.Race, style.Theme);
        var whole = new Box(0, 0, list.Width, list.Height);
        if (style.SeeThrough) list.Fill(whole, theme.Glass, IsLine(style) ? list.Height / 2f : 3 * style.Unit);
        Remember(race.Weather.HeadWind, race.Weather.SideWind, race.Frame.Weather.WindSpeed);
        var strong = race.Weather.WindMatters;
        var (ink, quiet) = (strong ? theme.Key : theme.Label, strong ? theme.Text : theme.Label);
        var word = float.IsNaN(_from) ? "WIND" : MathF.Abs(_from) < FromAhead ? "HEAD" : MathF.Abs(_from) > MathF.PI - FromAhead ? "TAIL" : _from < 0 ? "FROM LEFT" : "FROM RIGHT";
        Span<char> buffer = stackalloc char[16], number = stackalloc char[8];
        var speed = float.IsNaN(_speed) ? Format.Missing : Format.Number(number, style.Units.Speed(_speed));
        if (IsLine(style))
        {
            speed = Format.Line(buffer, $"{speed} {style.Units.SpeedUnit}");
            var icon = new Box(style.Unit, 0, list.Height, list.Height).Inset(style.Unit);
            if (!float.IsNaN(_from)) list.Shape(icon, Shapes.ArrowUp, ink, _from + MathF.PI);
            list.Text(Box.FromEdges(icon.Right + style.Unit, 0, list.Width, list.Height), word, style.Value, quiet);
            list.Text(Box.FromEdges(0, 0, list.Width - (2 * style.Unit), list.Height), speed, style.ValueBold, ink, TextAlign.Right);
            return;
        }
        var radius = Radius(style);
        var (x, y) = (list.Width / 2, radius + style.Unit);
        var car = (int)(radius * 1.05f);
        list.Shape(new Box(x - (car / 2), y - (car / 2), car, car), Car, strong ? theme.Text : theme.Off);
        if (!float.IsNaN(_from))
        {
            // The arrow stands where the wind comes from and points at the car.
            var arrow = (int)(radius * 0.55f);
            var (sin, cos) = MathF.SinCos(_from);
            var reach = radius - (arrow / 2f);
            list.Shape(new Box((int)MathF.Round(x + (reach * sin) - (arrow / 2f)), (int)MathF.Round(y - (reach * cos) - (arrow / 2f)), arrow, arrow), Shapes.ArrowUp, ink, _from + MathF.PI);
        }
        // The arrow already shows the side: "LEFT" is enough.
        var side = word.AsSpan(word.StartsWith("FROM ", StringComparison.Ordinal) ? 5 : 0);
        int first = Wide(style.Label, side), second = Wide(style.ValueBold, speed), third = Wide(style.Label, style.Units.SpeedUnit);
        var row = new Box((list.Width - first - second - third - (2 * style.Unit)) / 2, (2 * radius) + (2 * style.Unit), list.Width, style.RowHeight - style.Unit);
        // Small letters stand on the same ground as the number.
        var drop = (style.ValueBold.CapHeight - style.Label.CapHeight) / 2;
        list.Text(row.Offset(0, drop), side, style.Label, quiet);
        list.Text(row.Offset(first + style.Unit, 0), speed, style.ValueBold, ink);
        list.Text(row.Offset(first + second + (2 * style.Unit), drop), style.Units.SpeedUnit, style.Label, quiet);
    }

    /// <summary>The car turns all the time and the wind wavers: only real changes reach the screen.</summary>
    private void Remember(float head, float side, float speed)
    {
        // Clockwise from straight ahead: a wind that pushes to the right comes from the left.
        var from = MathF.Atan2(-side, head);
        var moved = from - _from;
        if (float.IsNaN(from) || !(MathF.Abs(moved - (MathF.Tau * MathF.Round(moved / MathF.Tau))) <= Turns)) _from = from;
        if (!(MathF.Abs(speed - _speed) <= Changes)) _speed = speed;
    }
}
