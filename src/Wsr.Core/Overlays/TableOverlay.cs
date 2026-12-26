using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>A table that takes in overlays of one line, above or below its rows and as wide as itself: one window less to place each time. What they show is chosen on their own pages.</summary>
public abstract class TableOverlay : Overlay
{
    private const string Above = "above", Below = "below", Off = "off";
    private static readonly (string Value, string Title)[] Places = [(Above, "Above"), (Below, "Below"), (Off, "Off")];
    /// <summary>From top to bottom where several stand on the same side.</summary>
    private readonly Overlay[] _strips = [new WeatherOverlay(), new InfoOverlay(), new FuelOverlay()];
    private readonly DisplayList _part = new();

    /// <summary>For the options of the table.</summary>
    protected static IReadOnlyList<OptionSpec> Strips { get; } =
        [new ChoiceOption("weather", "Weather", "In this table, as you have set it on its own page.", Off, Places), new ChoiceOption("info", "Info", "", Off, Places), new ChoiceOption("fuel", "Fuel", "", Off, Places)];

    protected abstract (int Width, int Height) MeasureRows(OverlayContext context, OverlayStyle style);

    protected abstract void ComposeRows(OverlayContext context, OverlayStyle style, DisplayList list);

    protected virtual AppCommand ClickRows(OverlayContext context, OverlayStyle style, int x, int y) => default;

    public sealed override IReadOnlyList<string> Holds(OverlaySettings settings) => [.. _strips.Select(static strip => strip.Spec.Id).Where(id => settings.Options.GetValueOrDefault(id) is Above or Below)];

    public sealed override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        var (width, height) = MeasureRows(context, style);
        style.Guests.Clear();
        foreach (var strip in _strips)
            if (style.Choice(strip.Spec.Id) != Off && MaySee(context, strip)) width = Math.Max(width, As(strip, 1).Width);
        foreach (var strip in _strips)
        {
            if (style.Choice(strip.Spec.Id) == Off || !MaySee(context, strip)) continue;
            var wide = width / (float)As(strip, 1).Width;
            // Whole pixels are not exactly what they stand for.
            var guest = As(strip, wide) is var first && first.Width != width ? As(strip, wide * width / first.Width) : first;
            style.Guests[strip.Spec.Id] = guest;
            height += guest.Height + style.Hair;
        }
        return (width, height);

        OverlayGuest As(Overlay strip, float wide)
        {
            var own = style.ForGuest(strip.Spec, room => (room.Wide, room.High) = (wide, style.High));
            var size = strip.Measure(context, own);
            return new OverlayGuest(own, size.Width, size.Height);
        }
    }

    /// <summary>Rivals may be watching: then what is not for them is not there at all.</summary>
    private static bool MaySee(OverlayContext context, Overlay strip) => !context.HidesPlans || strip.Spec.Audience == Audience.Everybody;

    public sealed override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        if (style.Guests.Count == 0)
        {
            ComposeRows(context, style, list);
            return;
        }
        var (above, below) = (HeightOf(style, Above), HeightOf(style, Below));
        Side(context, style, list, Above, 0);
        var rows = Math.Max(1, list.Height - above - below);
        _part.Begin(list.Width, rows, Rgba.Transparent);
        ComposeRows(context, style, _part);
        list.Include(_part, 0, above);
        Side(context, style, list, Below, above + rows);
    }

    private void Side(OverlayContext context, OverlayStyle style, DisplayList list, string side, int y)
    {
        foreach (var strip in _strips)
        {
            if (style.Choice(strip.Spec.Id) != side || !style.Guests.TryGetValue(strip.Spec.Id, out var guest)) continue;
            if (side == Below) y += Line(y);
            _part.Begin(guest.Width, guest.Height, Rgba.Transparent);
            if (strip.HasData(context)) strip.Compose(context, guest.Style, _part);
            list.Include(_part, 0, y);
            y += guest.Height;
            if (side == Above) y += Line(y);
        }

        int Line(int at)
        {
            list.Fill(new Box(0, at, list.Width, style.Hair), style.Theme.Line);
            return style.Hair;
        }
    }

    private int HeightOf(OverlayStyle style, string side)
    {
        var height = 0;
        foreach (var strip in _strips)
            if (style.Choice(strip.Spec.Id) == side && style.Guests.TryGetValue(strip.Spec.Id, out var guest)) height += guest.Height + style.Hair;
        return height;
    }

    /// <summary>What stands above and below the rows is no row.</summary>
    public sealed override AppCommand Click(OverlayContext context, OverlayStyle style, int x, int y) =>
        y - HeightOf(style, Above) is >= 0 and var inRows && inRows < MeasureRows(context, style).Height ? ClickRows(context, style, x, inRows) : default;
}
