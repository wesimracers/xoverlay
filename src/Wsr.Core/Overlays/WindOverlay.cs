using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// Where the wind comes from, seen from the car: the pointer stands on that side and blows at it. Quiet in a light wind, yellow
/// above 10 km/h, red above 15, and each of the three has a shape of its own. No words, and a number only for whoever wants it.
/// </summary>
public sealed class WindOverlay : Overlay
{
    /// <summary>What is shown stays until the direction has moved by more than this (radians) or the speed by more than this (m/s).</summary>
    private const float Turns = MathF.PI / 18, Changes = 0.6f;
    /// <summary>km/h, also for whoever reads miles. Back it goes a little below the border: iRacing's wind comes in gusts, and right at the border the colour would flicker.</summary>
    private const float Fresh = 10, Strong = 15, Play = 1;
    /// <summary>Shares of a shape, which has 24 units: from the middle of a pointer to its tip, and from the middle of the car to its rear corners, which stick out further than nose and tail.</summary>
    private const float Tip = 10 / 24f, Corner = 11.2f / 24;
    private static readonly int Car = Shapes.Add("M9 2 L15 2 Q17 2 17 5 L17 7 L18.5 7 L18.5 11 L17 11 L17 15 L18.5 15 L18.5 20 L17 20 L17 22 L7 22 L7 20 L5.5 20 L5.5 15 L7 15 L7 11 L5.5 11 L5.5 7 L7 7 L7 5 Q7 2 9 2 Z");
    /// <summary>By strength: slim, broad, double. No corner is more than 12 units from the middle, or it would be cut off when the pointer is turned.</summary>
    private static readonly int[] Pointers = [Shapes.Add("M12 2 L17 20 L12 16.5 L7 20 Z"), Shapes.ArrowUp, Shapes.Add("M12 2 L20.6 11.8 L12 8.7 L3.4 11.8 Z M12 9.5 L20.6 19.3 L12 16.5 L3.4 19.3 Z")];
    private float _from = float.NaN, _speed = float.NaN;
    private int _strength;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "wind", Title = "Wind", Purpose = "Where does the wind push the car? Yellow above 10 km/h, red above 15.", Rate = 2, SeeThrough = true,
        Options =
        [
            // "line" was one line with words. Whoever has chosen it keeps something flat in the same place.
            new ChoiceOption("look", "Look", "", "round", [("round", "With the car"), ("line", "Pointer only")]),
            new SwitchOption("number", "Speed as a number", "", false),
        ],
    };

    /// <summary>A car without a pointer means that no air moves, so where nobody knows that there is nothing.</summary>
    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Weather.HeadWind);

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        var number = style.Switch("number") ? Wide(style.ValueBold, "100") + Wide(style.Label, style.Units.SpeedUnit) + (3 * style.Unit) : 0;
        if (IsFlat(style))
        {
            // Even, so that the two round halves of the background meet without a seam.
            var high = (style.RowHeight + style.Unit + 1) / 2 * 2;
            return (high + number, high);
        }
        var whole = 2 * SizesOf(style).Half;
        return (Math.Max(whole, number), whole + (number > 0 ? style.RowHeight - style.Unit : 0));
    }

    /// <summary>The box with the car and the speed under it, as large as it is in this text size, and where the line under the picture stands. For a neighbour that shall look like it.</summary>
    internal static (int Width, int Height, Box Line) TwinOf(OverlayStyle style)
    {
        var whole = 2 * SizesOf(style).Half;
        return (whole, whole + style.RowHeight - style.Unit, new Box(0, whole - style.Unit, whole, style.RowHeight - style.Unit));
    }

    private static bool IsFlat(OverlayStyle style) => style.Choice("look") == "line";

    private static int Wide(SizedFont font, ReadOnlySpan<char> text) => (int)MathF.Ceiling(font.Measure(text));

    /// <returns>The two shapes, the way from the middle of the one to that of the other, and half of the whole picture.</returns>
    private static (int Car, int Pointer, float Way, int Half) SizesOf(OverlayStyle style)
    {
        var size = style.Value.Size;
        // Never less than 0.2 cm on the glass, or the pointer looks like a part of the car. On a dense monitor that is 11 pixels. A quarter more, and never less than 12, because
        // one that does not say how dense it is may be denser than we think. Beside large letters it is more, so that the picture stays the same.
        var gap = MathF.Ceiling(Math.Max(Math.Max(12, 2.5f * style.Millimetre), size * 0.5f));
        // Even, so that the middle of both lies between two pixels and none of the gap is lost.
        var (car, pointer) = ((int)(size * 1.05f) * 2, (int)(size * 0.8f) * 2);
        var way = (car * Corner) + gap + (pointer * Tip);
        return (car, pointer, way, (int)MathF.Ceiling(way + (pointer / 2f)));
    }

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (weather, theme) = (context.Race.Weather, style.Theme);
        Remember(weather.HeadWind, weather.SideWind, context.Race.Frame.Weather.WindSpeed);
        var (isFlat, hasNumber) = (IsFlat(style), style.Switch("number"));
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), theme.Glass, isFlat || !hasNumber ? list.Height / 2f : 3 * style.Unit);
        if (isFlat)
        {
            Point(style, list, new Box(0, 0, list.Height, list.Height).Inset(style.Unit));
            if (hasNumber) Speed(style, list, Box.FromEdges(list.Height - style.Unit, 0, list.Width - style.Unit, list.Height));
            return;
        }
        var (car, pointer, way, half) = SizesOf(style);
        var x = list.Width / 2;
        list.Shape(new Box(x - (car / 2), half - (car / 2), car, car), Car, theme.Label);
        // It stands where the wind comes from.
        var (sin, cos) = MathF.SinCos(_from);
        Point(style, list, new Box(x + (int)MathF.Round(way * sin) - (pointer / 2), half - (int)MathF.Round(way * cos) - (pointer / 2), pointer, pointer));
        if (hasNumber) Speed(style, list, new Box(0, (2 * half) - style.Unit, list.Width, style.RowHeight - style.Unit));
    }

    /// <summary>Shows where it blows, when anything does.</summary>
    private void Point(OverlayStyle style, DisplayList list, Box place)
    {
        if (float.IsNaN(_from)) return;
        // The dark red would be next to nothing on dark glass for whoever does not see red: he gets the orange that means "bad" everywhere else.
        var strong = style.Look.Colors == ColorSet.ColorBlind ? style.Theme.Loss : style.Theme.Critical;
        list.Shape(place, Pointers[_strength], _strength switch { 0 => style.Theme.Text, 1 => style.Theme.Caution, _ => strong }, _from + MathF.PI);
    }

    private void Speed(OverlayStyle style, DisplayList list, Box room)
    {
        Span<char> buffer = stackalloc char[8];
        var speed = Format.Number(buffer, style.Units.Speed(_speed));
        var first = Wide(style.ValueBold, speed) + style.Unit;
        var row = room with { X = room.X + ((room.Width - first - Wide(style.Label, style.Units.SpeedUnit)) / 2) };
        list.Text(row, speed, style.ValueBold, style.Theme.Key);
        // Small letters stand on the same ground as the number.
        list.Text(row.Offset(first, (style.ValueBold.CapHeight - style.Label.CapHeight) / 2), style.Units.SpeedUnit, style.Label, style.Theme.Label);
    }

    /// <summary>The car turns all the time and the wind wavers: only real changes reach the screen.</summary>
    private void Remember(float head, float side, float speed)
    {
        // Clockwise from straight ahead: a wind that pushes to the right comes from the left. Where no air moves there is no direction.
        var from = speed > 0 ? MathF.Atan2(-side, head) : float.NaN;
        var moved = from - _from;
        if (float.IsNaN(from) || !(MathF.Abs(moved - (MathF.Tau * MathF.Round(moved / MathF.Tau))) <= Turns)) _from = from;
        var (kmh, before) = (speed * 3.6f, _strength);
        _strength = kmh > (before > 1 ? Strong - Play : Strong) ? 2 : kmh > (before > 0 ? Fresh - Play : Fresh) ? 1 : 0;
        // A number that does not fit to its colour would look like a fault.
        if (_strength != before || !(MathF.Abs(speed - _speed) <= Changes)) _speed = speed;
    }
}
