using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>A column with its place in the overlay.</summary>
public readonly record struct ColumnPlace(ColumnSpec Spec, string Header, int X, int Width);

/// <summary>An overlay that another one shows in itself, and its size there.</summary>
internal sealed record OverlayGuest(OverlayStyle Style, int Width, int Height);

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
    private readonly Dictionary<string, string[]> _ticks = [];
    private readonly FontSet _fonts;
    private readonly OverlaySpec _spec;
    private readonly OverlaySettings _settings;
    private readonly float _valuePixels;
    private readonly Func<OverlaySpec, OverlaySettings>? _others;
    private (float Times, OverlayStyle Style) _scaled;
    /// <summary>Space between two columns, in heights of a value.</summary>
    private const float Designed = 0.38f;

    /// <summary>Height in pixels of an ordinary value. A wrong number in the file must not make windows larger than the screen.</summary>
    /// <param name="valuePixels">See <see cref="Screen.ValuePixels"/>.</param>
    /// <param name="textSize">See <see cref="OverlaySettings.TextSize"/>.</param>
    // public static int SizeOf(float valuePixels, float textSize) => Math.Clamp((int)MathF.Round(valuePixels * textSize), 11, 120);  // 261226-134130 CLA
    public static int SizeOf(float valuePixels, float textSize) => Math.Clamp((int)MathF.Round(valuePixels * textSize), SmallestText, 120);  // 261226-134130 CLA

    /// <summary>Pixels: smaller letters nobody can read.</summary>
    public const int SmallestText = 11;

    /// <param name="info">The session it is made for: columns of another game get no space, tables know the number of classes.</param>
    /// <param name="valuePixels">Height in pixels of an ordinary value at text size 1 on the monitor where it is shown.</param>
    /// <param name="others">How the driver has set another overlay, for one that shows others in itself. Null = as they start.</param>
    // public OverlayStyle(OverlaySpec spec, OverlaySettings settings, LookSettings look, RaceInfo info, FontSet fonts, float valuePixels)  // 261226-160929 CLA
    public OverlayStyle(OverlaySpec spec, OverlaySettings settings, LookSettings look, RaceInfo info, FontSet fonts, float valuePixels, Func<OverlaySpec, OverlaySettings>? others = null)  // 261226-160929 CLA
    {
        _others = others;
        (Look, _fonts, Density) = (look, fonts, valuePixels / 15);
        (_spec, _settings, _valuePixels) = (spec, settings, valuePixels);
        Units = new Units(look.MetricUnits, look.Celsius);
        Info = info;
        foreach (var option in spec.Options) Resolve(option, settings.Options.GetValueOrDefault(option.Id));
        Theme = look.Colors == ColorSet.ColorBlind ? Theme.ColorBlind : Theme.Standard;
        Plates = look.Plates;
        Millimetre = valuePixels / Screen.ValueMillimetres(look);
        var size = SizeOf(valuePixels, settings.TextSize);
        (Wide, High) = (Times(settings.Wide, spec.Least.Wide), Times(settings.High, spec.Least.High));
        var start = spec.StartSize(settings.Options);
        Size = (Stretched(settings.Width > 0 ? settings.Width : start.Width * size / 15f, Wide), Stretched(settings.Height > 0 ? settings.Height : start.Height * size / 15f, High));
        Value = fonts.Get(look.Font, 500, size);
        ValueBold = fonts.Get(look.Font, 600, size);
        Label = fonts.Get(look.Font, 500, Math.Max(9, (int)MathF.Round(size * 0.76f)));
        Key = fonts.Get(look.Font, 600, (int)MathF.Round(size * 1.22f));
        Hero = fonts.Get(look.Font, 600, (int)MathF.Round(size * 1.85f));
        // Never less than two pixels: with one the last letters touch the edge, and the coloured part of a side bar is gone.
        (Unit, SignUnit) = (Math.Max(2, (int)MathF.Round(size / 5f * look.Padding)), Math.Max(2, (int)MathF.Round(size / 5f)));
        var roomy = look.RowSpacing <= 0 ? 1.42f : look.RowSpacing;
        (ValueHeight, LabelHeight) = (HeightOfRow(size * roomy, Key), HeightOfRow(Label.Size * roomy, Label));
        // What fills any size has more rows in more room, and not higher ones.
        var higher = spec.FreeSize.Width > 0 ? 1 : High;
        (RowHeight, HeaderHeight) = ((int)(ValueHeight * higher), (int)(LabelHeight * higher));
        DigitWidth = WidthOfDigit(fonts);
        SeeThrough = settings.SeeThrough ?? spec.SeeThrough;
        Space = SpaceOf(size, settings.ColumnSpace);
        _columns = PlaceColumns(settings.ColumnsInOrder(spec));
    }

    /// <summary>Pixels between two columns. As designed it is never less than two; whoever wants it closer gets one, or two numbers would grow together.</summary>
    /// <param name="wish">See <see cref="OverlaySettings.ColumnSpace"/>.</param>
    private static int SpaceOf(int size, float wish) => wish is >= 0 and < 60 and not 1 ? Math.Max(1, (int)MathF.Round(size * Designed * wish)) : Math.Max(2, (int)MathF.Round(size * Designed));

    /// <summary>The wish that leads to so many pixels between two columns.</summary>
    public static float SpaceFor(int pixels, int size) => pixels / (size * Designed);

    /// <summary>What was written into the file by hand is held within what makes sense.</summary>
    private static float Times(float wish, float least) => wish is > 0 and < 20 ? Math.Max(wish, least) : 1;

    /// <summary>Whole pixels, and those that he has pulled it to, although a share of them is never exact.</summary>
    private static int Stretched(float pixels, float times) => (int)((pixels * times) + 0.01f);

    /// <summary>However close he wants the rows, two pixels of air stay above and below the largest letters in them.</summary>
    private static int HeightOfRow(float wanted, SizedFont largest) => Math.Max((largest.CapHeight + 5) / 2, (int)MathF.Round(wanted / 2)) * 2;

    /// <summary>The same with everything in it so many times as large, for a look that has the size of another overlay.</summary>
    public OverlayStyle Scaled(float times)
    {
        if (_scaled.Times == times) return _scaled.Style;
        var settings = _settings.Copy();
        settings.TextSize *= times;
        // _scaled = (times, new OverlayStyle(_spec, settings, Look, Info, _fonts, _valuePixels));  // 261226-160929 CLA
        _scaled = (times, new OverlayStyle(_spec, settings, Look, Info, _fonts, _valuePixels, _others));  // 261226-160929 CLA
        return _scaled.Style;
    }

    /// <summary>The same so many times as wide, for a table whose header or footer needs more room than its rows.</summary>
    internal OverlayStyle Wider(float times)
    {
        var settings = _settings.Copy();
        settings.Wide = Wide * times;
        return new OverlayStyle(_spec, settings, Look, Info, _fonts, _valuePixels, _others);
    }

    /// <summary>For the rows of a table, when that is another one. Found when its size is measured.</summary>
    internal OverlayStyle? Rows { get; set; }

    /// <summary>It belongs to an overlay that another one shows in itself: the panel behind it is that of the other one.</summary>
    public bool IsGuest { get; private init; }

    /// <summary>What it shows in itself, by the ids of those overlays. Found when its size is measured.</summary>
    internal Dictionary<string, OverlayGuest> Guests { get; } = [];

    /// <summary>The style of another overlay inside of this one: with everything that he has chosen for that one, and with the letters of this one unless it gets others.</summary>
    /// <param name="shape">Gives it its room.</param>
    internal OverlayStyle ForGuest(OverlaySpec spec, Action<OverlaySettings> shape)
    {
        var settings = (_others?.Invoke(spec) ?? new OverlaySettings()).Copy();
        settings.ForgetShape();
        (settings.TextSize, settings.SeeThrough) = (_settings.TextSize, SeeThrough);
        shape(settings);
        return new OverlayStyle(spec, settings, Look, Info, _fonts, _valuePixels) { IsGuest = true };
    }

    /// <summary>General choices an overlay must respect, for example blinking.</summary>
    public LookSettings Look { get; }
    /// <summary>For overlays with a free size: what the driver chose, or the start size.</summary>
    public (int Width, int Height) Size { get; }
    /// <summary>See <see cref="OverlaySize.Wide"/>. In columns, rows and <see cref="Size"/> it is contained already.</summary>
    public float Wide { get; }
    public float High { get; }
    public Theme Theme { get; }
    public PlateStyle Plates { get; }
    public SizedFont Value { get; }
    public SizedFont ValueBold { get; }
    public SizedFont Label { get; }
    public SizedFont Key { get; }
    public SizedFont Hero { get; }
    /// <summary>All spaces are one, two or three of these.</summary>
    public int Unit { get; }
    /// <summary>The same without the space that he wants around things: for signs that belong to a number. They would cover it.</summary>
    public int SignUnit { get; }
    /// <summary>The thinnest line, and the smallest gap. It grows with everything else: one pixel is a hair on a large overlay.</summary>
    public int Hair => Math.Max(1, SignUnit / 3);
    public int RowHeight { get; }
    public int HeaderHeight { get; }
    /// <summary>A row and a heading without the air that the driver has given them. What belongs to a number, like a line under it, stays close to it, and a sign with a word keeps its shape.</summary>
    public int ValueHeight { get; }
    public int LabelHeight { get; }
    public float DigitWidth { get; }
    /// <summary>Between two columns, at least.</summary>
    public int Space { get; }
    /// <summary>Pixels that long names have got in addition, because the overlay is wider than its columns need.</summary>
    public int LongerNames { get; private set; }
    /// <summary>Between two columns as it is: <see cref="Space"/>, and what is left of an overlay that he has pulled wider. 0 = it has fewer than two.</summary>
    public int Between { get; private set; }
    /// <summary>Pixels of a millimetre on the glass, whatever the text size. A guess, and rather too few, where the monitor does not tell how large it is.</summary>
    public float Millimetre { get; }
    public bool SeeThrough { get; }
    /// <summary>What the window starts from: a solid panel, or nothing.</summary>
    // public Rgba Background => SeeThrough ? Rgba.Transparent : Theme.Panel;  // 261226-134130 CLA
    public Rgba Background => SeeThrough || _spec.DrawsPanel ? Rgba.Transparent : Theme.Panel;  // 261226-153942 CLA
    /// <summary>For whoever draws the panel itself, see <see cref="OverlaySpec.DrawsPanel"/>.</summary>
    public Rgba Panel => SeeThrough ? Theme.Glass : Theme.Panel;
    /// <summary>Visible columns from left to right.</summary>
    public ReadOnlySpan<ColumnPlace> Columns => _columns;
    /// <summary>Width of all columns with the borders.</summary>
    public int TableWidth => Columns.Length == 0 ? 0 : Columns[^1].X + Columns[^1].Width + (2 * Unit);
    /// <summary>Space for the class bar at the left edge.</summary>
    public int BarWidth => Unit;

    /// <summary>For overlays that measure themselves: as wide as the driver has made them.</summary>
    public int Widened(int width) => Stretched(width, Wide);

    /// <summary>The same for their height.</summary>
    public int Raised(int height) => Stretched(height, High);

    /// <summary>
    /// So many rows and headings with the air that the driver has given them, to the pixel. All rows are equally high, and what is left after them stays empty: a window that ended with its last row would
    /// stop a little before the place to which he has pulled it, and with every further pull it would lose some more.
    /// </summary>
    public int HeightOf(int rows, int headings) => Raised((rows * ValueHeight) + (headings * LabelHeight));

    /// <summary>The middle of a high row, as high as the row would be by itself.</summary>
    public static Box Middle(Box row, int height) => row.Height <= height ? row : row with { Y = row.Y + ((row.Height - height) / 2), Height = height };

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

    /// <summary>He wants this one of a <see cref="TicksOption"/>.</summary>
    public bool Ticked(string id, string item) => Array.IndexOf(_ticks[id], item) >= 0;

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
            case TicksOption o: _ticks[o.Id] = [.. o.Items.Select(static item => item.Value).Where(item => text is null || text.Split(',').Contains(item))]; break;
            case OrderOption o:
                var written = (text ?? "").Split(',');
                var all = o.Items.Select(item => item.Value).ToList();
                _orders[o.Id] = [.. written.Where(all.Contains).Distinct(), .. all.Where(item => !written.Contains(item) && !written.Contains("-" + item))];
                break;
        }
    }

    /// <summary>One behind the other with a space between them. An overlay that is wider than that gives its room to names first, and then to the spaces: numbers and plates keep their shape.</summary>
    private ColumnPlace[] PlaceColumns(IReadOnlyList<ResolvedColumn> columns)
    {
        var places = new List<ColumnPlace>(columns.Count);
        var x = BarWidth + Unit;
        foreach (var column in columns)
        {
            if (!column.On || !column.Spec.IsIn(Info.Sim) || !column.Spec.IsOn(Info.Track)) continue;
            var isOwn = column.Digits != column.Spec.Digits;
            var width = DigitsToPixels(isOwn ? column.Digits : column.Digits + (column.Spec.More?.Invoke(Info) ?? 0));
            // The longest headings take a pixel or two of the space beside them. Where he leaves them none, their column gets it.
            if (!isOwn && column.Header == column.Spec.Header) width = Math.Max(width, (int)MathF.Ceiling(Label.Measure(column.Header)) - (Space / 2));
            places.Add(new ColumnPlace(column.Spec, column.Header, x, width));
            x += width + Space;
        }
        var natural = x - Space + (2 * Unit);
        Between = places.Count < 2 ? 0 : Space;
        if (Wide <= 1 || places.Count == 0) return [.. places];
        var (more, moved, names) = (Stretched(natural, Wide) - natural, 0, places.Count(static place => place.Spec.IsLong));
        var spread = new ColumnPlace[places.Count];
        for (var i = 0; i < spread.Length; i++)
        {
            var longer = places[i].Spec.IsLong ? Math.Min(places[i].Width, more / names) : 0;
            spread[i] = places[i] with { X = places[i].X + moved, Width = places[i].Width + longer };
            moved += longer;
        }
        // What is left stands between the columns, evenly; with a single one it is the column itself.
        var rest = more - moved;
        LongerNames = moved;
        if (spread.Length > 1) Between += (int)MathF.Round((float)rest / (spread.Length - 1));
        if (spread.Length == 1) spread[0] = spread[0] with { Width = spread[0].Width + rest };
        else
            for (var i = 1; i < spread.Length; i++) spread[i] = spread[i] with { X = spread[i].X + (rest * i / (spread.Length - 1)) };
        return spread;
    }
}
