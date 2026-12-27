using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// A table that takes in overlays of one line, above or below its rows and as wide as itself: one window less to place each time. Several on the same side stand beside each other, or one below the other. What they
/// show is chosen on their own pages, how large their letters are for each of them here.
/// </summary>
public abstract class TableOverlay : Overlay
{
    private const string Above = "above", Below = "below", Off = "off", Several = "strips", Beside = "beside", Stacked = "stacked", Size = "-size";
    private static readonly (string Value, string Title)[] Places = [(Above, "Above"), (Below, "Below"), (Off, "Off")];
    /// <summary>From left to right, or from top to bottom, where several stand on the same side.</summary>
    private readonly Overlay[] _strips = [new FuelOverlay(), new InfoOverlay(), new WeatherOverlay()];
    private readonly DisplayList _part = new();

    /// <summary>For the options of the table.</summary>
    protected static IReadOnlyList<OptionSpec> Strips { get; } =
    [
        .. Strip("fuel", "Fuel", "In this table, as you have set it on its own page."), .. Strip("info", "Info", ""), .. Strip("weather", "Weather", ""),
        new ChoiceOption(Several, "Two or more on one side", "Side by side the table gets as wide as they need.", Beside, [(Beside, "Side by side"), (Stacked, "One below the other")]),
    ];

    private static OptionSpec[] Strip(string id, string title, string hint) =>
        [new ChoiceOption(id, title, hint, Off, Places), new NumberOption(id + Size, title + ": size of its letters", "100 % = as large as those of the table.", 100, 50, 250, 5, "%") { MeansNothingWhile = (id, Off) }];

    protected abstract (int Width, int Height) MeasureRows(OverlayContext context, OverlayStyle style);

    protected abstract void ComposeRows(OverlayContext context, OverlayStyle style, DisplayList list);

    protected virtual AppCommand ClickRows(OverlayContext context, OverlayStyle style, int x, int y) => default;

    public sealed override IReadOnlyList<string> Holds(OverlaySettings settings) => [.. _strips.Select(static strip => strip.Spec.Id).Where(id => settings.Options.GetValueOrDefault(id) is Above or Below)];

    public sealed override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        var (width, height) = MeasureRows(context, style);
        style.Guests.Clear();
        style.Rows = null;
        var least = width;
        foreach (var side in (ReadOnlySpan<string>)[Above, Below])
        {
            var (needed, isFirst) = (0, true);
            foreach (var strip in _strips)
            {
                if (style.Choice(strip.Spec.Id) != side || !MaySee(context, strip)) continue;
                var wide = As(strip, 1, 1).Width;
                needed = IsBeside(style) ? needed + wide + (isFirst ? 0 : style.Hair) : Math.Max(needed, wide);
                isFirst = false;
            }
            width = Math.Max(width, needed);
        }
        // The rows spread over all of it: nothing stays empty at their end.
        if (width > least)
        {
            style.Rows = style.Wider(width / (float)least);
            if (MeasureRows(context, style.Rows).Width is var first && first != width) style.Rows = style.Wider(width / (float)least * width / first);
        }
        foreach (var side in (ReadOnlySpan<string>)[Above, Below]) Share(side);
        return (width, height + HeightOf(style, Above) + HeightOf(style, Below));

        // The width of the table goes to those of one line by what each of them needs, and all of them get the height of the highest one.
        void Share(string side)
        {
            var (needed, highest, count) = (0, 0, 0);
            foreach (var strip in _strips)
            {
                if (style.Choice(strip.Spec.Id) != side || !MaySee(context, strip)) continue;
                var guest = As(strip, 1, 1);
                (needed, highest, count) = (needed + guest.Width, Math.Max(highest, guest.Height), count + 1);
            }
            var isBeside = IsBeside(style) && count > 1;
            var room = width - ((count - 1) * style.Hair);
            foreach (var strip in _strips)
            {
                if (style.Choice(strip.Spec.Id) != side || !MaySee(context, strip)) continue;
                var usual = As(strip, 1, 1);
                // The last one gets all that is left, so that nothing is lost by rounding.
                var goal = !isBeside ? width : --count == 0 ? room : (int)(usual.Width * (width / (float)Math.Max(1, needed)));
                room -= goal;
                var (wide, high) = (goal / (float)usual.Width, isBeside ? highest / (float)usual.Height : 1);
                // Whole pixels are not exactly what they stand for.
                var guest = As(strip, wide, high) is var first && first.Width != goal ? As(strip, wide * goal / first.Width, high) : first;
                style.Guests[strip.Spec.Id] = guest with { Width = goal };
            }
        }

        OverlayGuest As(Overlay strip, float wide, float high)
        {
            var own = style.ForGuest(strip.Spec, room => (room.TextSize, room.Wide, room.High) = (room.TextSize * style.Number(strip.Spec.Id + Size) / 100, wide, style.High * high));
            var size = strip.Measure(context, own);
            return new OverlayGuest(own, size.Width, size.Height);
        }
    }

    private static bool IsBeside(OverlayStyle style) => style.Choice(Several) == Beside;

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
        ComposeRows(context, style.Rows ?? style, _part);
        list.Include(_part, 0, above);
        Side(context, style, list, Below, above + rows);
    }

    private void Side(OverlayContext context, OverlayStyle style, DisplayList list, string side, int y)
    {
        var (x, isBeside, whole) = (0, IsBeside(style), HeightOf(style, side));
        if (whole == 0) return;
        if (isBeside) list.Fill(new Box(0, side == Below ? y : y + whole - style.Hair, list.Width, style.Hair), style.Theme.Line);
        if (isBeside && side == Below) y += style.Hair;
        foreach (var strip in _strips)
        {
            if (style.Choice(strip.Spec.Id) != side || !style.Guests.TryGetValue(strip.Spec.Id, out var guest)) continue;
            if (!isBeside && side == Below) y += Line(y);
            if (x > 0) list.Fill(new Box(x - style.Hair, y, style.Hair, whole - style.Hair), style.Theme.Line);
            _part.Begin(guest.Width, guest.Height, Rgba.Transparent);
            if (strip.HasData(context)) strip.Compose(context, guest.Style, _part);
            list.Include(_part, x, y);
            if (isBeside)
            {
                x += guest.Width + style.Hair;
                continue;
            }
            y += guest.Height;
            if (side == Above) y += Line(y);
        }

        int Line(int at)
        {
            list.Fill(new Box(0, at, list.Width, style.Hair), style.Theme.Line);
            return style.Hair;
        }
    }

    /// <summary>With the lines between them and the rows.</summary>
    private int HeightOf(OverlayStyle style, string side)
    {
        var (all, highest) = (0, 0);
        foreach (var strip in _strips)
            if (style.Choice(strip.Spec.Id) == side && style.Guests.TryGetValue(strip.Spec.Id, out var guest)) (all, highest) = (all + guest.Height + style.Hair, Math.Max(highest, guest.Height + style.Hair));
        return IsBeside(style) ? highest : all;
    }

    /// <summary>What stands above and below the rows is no row.</summary>
    public sealed override AppCommand Click(OverlayContext context, OverlayStyle style, int x, int y) =>
        y - HeightOf(style, Above) is >= 0 and var inRows && inRows < MeasureRows(context, style.Rows ?? style).Height ? ClickRows(context, style.Rows ?? style, x, inRows) : default;
}
