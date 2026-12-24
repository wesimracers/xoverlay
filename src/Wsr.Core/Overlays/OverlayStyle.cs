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
    private readonly OverlaySettings _settings;
    private readonly OverlaySpec _spec;

    /// <param name="scale">Screen scale of Windows, 1 = 100%.</param>
    /// <param name="sim">The running game; columns that belong to another one get no space.</param>
    public OverlayStyle(OverlaySpec spec, OverlaySettings settings, LookSettings look, FontSet fonts, float scale, Sim sim = Sim.None)
    {
        Look = look;
        Scale = scale;
        _spec = spec;
        _settings = settings;
        Theme = look.Colors == ColorSet.ColorBlind ? Theme.ColorBlind : Theme.Standard;
        Plates = look.Plates;
        var size = Math.Max(9, (int)MathF.Round((settings.FontSize > 0 ? settings.FontSize : look.FontSize) * scale));
        Value = fonts.Get(look.Font, 500, size);
        ValueBold = fonts.Get(look.Font, 600, size);
        Label = fonts.Get(look.Font, 500, Math.Max(9, (int)MathF.Round(size * 0.76f)));
        Key = fonts.Get(look.Font, 600, (int)MathF.Round(size * 1.22f));
        Hero = fonts.Get(look.Font, 600, (int)MathF.Round(size * 1.85f));
        Unit = Math.Max(1, (int)MathF.Round(size / 5f * look.Padding));
        var roomy = look.RowSpacing <= 0 ? 1.42f : look.RowSpacing;
        RowHeight = (int)MathF.Round(size * roomy / 2f) * 2;
        HeaderHeight = (int)MathF.Round(Label.Size * roomy / 2f) * 2;
        DigitWidth = Value.Measure("0");
        SeeThrough = settings.SeeThrough ?? spec.SeeThrough;
        Columns = PlaceColumns(sim);
    }

    /// <summary>General choices an overlay must respect: units, blinking.</summary>
    public LookSettings Look { get; }
    public float Scale { get; }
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
    public bool SeeThrough { get; }
    /// <summary>What the window starts from: a solid panel, or nothing.</summary>
    public Rgba Background => SeeThrough ? Rgba.Transparent : Theme.Panel;
    /// <summary>Visible columns from left to right.</summary>
    public IReadOnlyList<ColumnPlace> Columns { get; }
    /// <summary>Width of all columns with the borders.</summary>
    public int TableWidth => Columns.Count == 0 ? 0 : Columns[^1].X + Columns[^1].Width + (2 * Unit);
    /// <summary>Space for the class bar at the left edge.</summary>
    public int BarWidth => Unit;

    public int DigitsToPixels(float digits) => (int)MathF.Ceiling(digits * DigitWidth);

    public bool Switch(string id) => _settings.Options.TryGetValue(id, out var text) ? text == "on" : Find<SwitchOption>(id).Default;

    public float Number(string id)
    {
        var option = Find<NumberOption>(id);
        return _settings.Options.TryGetValue(id, out var text) && float.TryParse(text, out var value)
            ? Math.Clamp(value, option.Min, option.Max) : option.Default;
    }

    public string Choice(string id)
    {
        var option = Find<ChoiceOption>(id);
        if (_settings.Options.TryGetValue(id, out var text))
            for (var i = 0; i < option.Choices.Count; i++)
                if (option.Choices[i].Value == text) return text;
        return option.Default;
    }

    public Rgba Color(string id) => _settings.Options.TryGetValue(id, out var text) && Rgba.TryParse(text, out var color) ? color : Rgba.Rgb(Find<ColorOption>(id).Default);

    /// <summary>The ids in the driver's order; new ones that the file does not know yet come last.</summary>
    public IReadOnlyList<string> Order(string id)
    {
        var all = Find<OrderOption>(id).Items.Select(item => item.Value).ToList();
        if (!_settings.Options.TryGetValue(id, out var text)) return all;
        var chosen = text.Split(',').Where(all.Contains).Distinct().ToList();
        return [.. chosen, .. all.Except(chosen)];
    }

    private T Find<T>(string id) where T : OptionSpec
    {
        for (var i = 0; i < _spec.Options.Count; i++)
            if (_spec.Options[i] is T option && option.Id == id) return option;
        throw new ArgumentException($"{_spec.Id} has no option '{id}'.");
    }

    private List<ColumnPlace> PlaceColumns(Sim sim)
    {
        var places = new List<ColumnPlace>(_spec.Columns.Count);
        var x = BarWidth + Unit;
        var space = Math.Max(2, (int)MathF.Round(Value.Size * 0.38f));
        foreach (var column in _settings.ColumnsInOrder(_spec))
        {
            if (!column.On || (column.Spec.Only != Sim.None && sim != Sim.None && column.Spec.Only != sim)) continue;
            var width = DigitsToPixels(column.Digits);
            places.Add(new ColumnPlace(column.Spec, column.Header, x, width));
            x += width + space;
        }
        return places;
    }
}
