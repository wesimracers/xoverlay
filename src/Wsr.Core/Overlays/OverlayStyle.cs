using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>A column with its place in the overlay.</summary>
public readonly record struct ColumnPlace(ColumnSpec Spec, string Header, int X, int Width);

/// <summary>
/// Fonts, colours, sizes and choices of one overlay, worked out once when a setting changes. Four text sizes only:
/// label, value, key number (one per overlay) and hero (alerts, laps left).
/// </summary>
public sealed class OverlayStyle
{
    private readonly ColumnPlace[] _columns;
    private readonly Dictionary<string, bool> _switches = [];
    private readonly Dictionary<string, float> _numbers = [];
    private readonly Dictionary<string, string> _choices = [];
    private readonly Dictionary<string, IReadOnlyList<string>> _orders = [];
    private readonly FontSet _fonts;

    /// <summary>Height in pixels of an ordinary value. A wrong number in the file must not make windows larger than the screen.</summary>
    /// <param name="valuePixels">See <see cref="Screen.ValuePixels"/>.</param>
    /// <param name="textSize">Of this overlay, beside that of all.</param>
    public static int SizeOf(float valuePixels, LookSettings look, float textSize = 1) => Math.Clamp((int)MathF.Round(valuePixels * look.TextSize * textSize), 11, 120);

    /// <param name="info">The session it is made for: columns of another game get no space, tables know the number of classes.</param>
    /// <param name="valuePixels">Height in pixels of an ordinary value at text size 1 on the monitor where it is shown.</param>
    public OverlayStyle(OverlaySpec spec, OverlaySettings settings, LookSettings look, RaceInfo info, FontSet fonts, float valuePixels)
    {
        (Look, _fonts, Density) = (look, fonts, valuePixels / 15);
        Units = new Units(look.MetricUnits, look.Celsius);
        Info = info;
        foreach (var option in spec.Options) Resolve(option, settings.Options.GetValueOrDefault(option.Id));
        Theme = look.Colors == ColorSet.ColorBlind ? Theme.ColorBlind : Theme.Standard;
        Plates = look.Plates;
        Millimetre = valuePixels / Screen.ValueMillimetres(look);
        var size = SizeOf(valuePixels, look, settings.TextSize);
        var start = spec.StartSize(settings.Options);
        Size = (settings.Width > 0 ? settings.Width : (int)(start.Width * size / 15f), settings.Height > 0 ? settings.Height : (int)(start.Height * size / 15f));
        Value = fonts.Get(look.Font, 500, size);
        ValueBold = fonts.Get(look.Font, 600, size);
        Label = fonts.Get(look.Font, 500, Math.Max(9, (int)MathF.Round(size * 0.76f)));
        Key = fonts.Get(look.Font, 600, (int)MathF.Round(size * 1.22f));
        Hero = fonts.Get(look.Font, 600, (int)MathF.Round(size * 1.85f));
        // Never less than two pixels: with one the last letters touch the edge, and the coloured part of a side bar is gone.
        Unit = Math.Max(2, (int)MathF.Round(size / 5f * look.Padding));
        var roomy = look.RowSpacing <= 0 ? 1.42f : look.RowSpacing;
        RowHeight = HeightOfRow(size * roomy, Key);
        HeaderHeight = HeightOfRow(Label.Size * roomy, Label);
        DigitWidth = WidthOfDigit(fonts);
        SeeThrough = settings.SeeThrough ?? spec.SeeThrough;
        _columns = [.. PlaceColumns(settings.ColumnsInOrder(spec))];
    }

    /// <summary>However close he wants the rows, two pixels of air stay above and below the largest letters in them.</summary>
    private static int HeightOfRow(float wanted, SizedFont largest) => Math.Max((largest.CapHeight + 5) / 2, (int)MathF.Round(wanted / 2)) * 2;

    /// <summary>General choices an overlay must respect, for example blinking.</summary>
    public LookSettings Look { get; }
    /// <summary>For overlays with a free size: what the driver chose, or the start size.</summary>
    public (int Width, int Height) Size { get; }
    public Theme Theme { get; }
    public PlateStyle Plates { get; }
    public SizedFont Value { get; }
    public SizedFont ValueBold { get; }
    public SizedFont Label { get; }
    public SizedFont Key { get; }
    public SizedFont Hero { get; }
    /// <summary>All spaces are one, two or three of these.</summary>
    public int Unit { get; }
    public int RowHeight { get; }
    public int HeaderHeight { get; }
    public float DigitWidth { get; }
    /// <summary>Pixels of a millimetre on the glass, whatever the text size. A guess, and rather too few, where the monitor does not tell how large it is.</summary>
    public float Millimetre { get; }
    public bool SeeThrough { get; }
    /// <summary>What the window starts from: a solid panel, or nothing.</summary>
    public Rgba Background => SeeThrough ? Rgba.Transparent : Theme.Panel;
    /// <summary>Visible columns from left to right.</summary>
    public ReadOnlySpan<ColumnPlace> Columns => _columns;
    /// <summary>Width of all columns with the borders.</summary>
    public int TableWidth => Columns.Length == 0 ? 0 : Columns[^1].X + Columns[^1].Width + (2 * Unit);
    /// <summary>Space for the class bar at the left edge.</summary>
    public int BarWidth => Unit;

    public int DigitsToPixels(float digits) => (int)MathF.Ceiling(digits * DigitWidth);

    /// <summary>Pixels of his monitor that look as large as one of an ordinary monitor, whatever text size he has chosen: for a picture whose parts grow with its window.</summary>
    public float Density { get; }

    /// <summary>A text whose size belongs to the size of a picture.</summary>
    public SizedFont Sized(float pixels, int weight = 500) => _fonts.Get(Look.Font, weight, Math.Max(9, (int)MathF.Round(pixels)));

    public Units Units { get; }
    /// <summary>The session this style was made for. A new style is made when a setting, the game or the session changes, never while driving.</summary>
    public RaceInfo Info { get; }

    public bool Switch(string id) => _switches[id];

    public float Number(string id) => _numbers[id];

    public string Choice(string id) => _choices[id];

    /// <summary>The ids that are switched on, in the driver's order. In the file a "-" before an id means off.</summary>
    public IReadOnlyList<string> Order(string id) => _orders[id];

    /// <summary>
    /// Columns are designed in digits of our own font. A font with wider letters or signs makes them wider, so that whatever
    /// fits in ours fits in every font.
    /// </summary>
    private float WidthOfDigit(FontSet fonts)
    {
        var wider = 0.8f;
        foreach (var (font, weight, text) in (ReadOnlySpan<(SizedFont, int, string)>)[(Key, 600, "+12.3"), (Value, 500, "1:41.4"), (Value, 500, "BMW"), (Label, 500, "POS")])
            wider = Math.Max(wider, font.Measure(text) / fonts.Get("", weight, font.Size).Measure(text));
        return fonts.Get("", 500, Value.Size).Measure("0") * wider;
    }

    private void Resolve(OptionSpec option, string? text)
    {
        switch (option)
        {
            case SwitchOption s: _switches[s.Id] = text is null ? s.Default : text == "on"; break;
            case NumberOption n: _numbers[n.Id] = float.TryParse(text, out var value) ? Math.Clamp(value, n.Min, n.Max) : n.Default; break;
            case ChoiceOption c: _choices[c.Id] = text is not null && c.Choices.Any(choice => choice.Value == text) ? text : c.Default; break;
            case OrderOption o:
                var written = (text ?? "").Split(',');
                var all = o.Items.Select(item => item.Value).ToList();
                _orders[o.Id] = [.. written.Where(all.Contains).Distinct(), .. all.Where(item => !written.Contains(item) && !written.Contains("-" + item))];
                break;
        }
    }

    private List<ColumnPlace> PlaceColumns(IReadOnlyList<ResolvedColumn> columns)
    {
        var places = new List<ColumnPlace>(columns.Count);
        var x = BarWidth + Unit;
        var space = Math.Max(2, (int)MathF.Round(Value.Size * 0.38f));
        foreach (var column in columns)
        {
            if (!column.On || !column.Spec.IsIn(Info.Sim) || !column.Spec.IsOn(Info.Track)) continue;
            var width = DigitsToPixels(column.Digits);
            places.Add(new ColumnPlace(column.Spec, column.Header, x, width));
            x += width + space;
        }
        return places;
    }
}
