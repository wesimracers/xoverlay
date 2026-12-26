using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>
/// The driver gives an overlay a room, by pulling its edges on the screen or with numbers on its page. This finds the settings with which everything in it fills that room: the text as large as it
/// fits, and what is left between the columns and the rows. Nothing is stretched, the overlay is drawn anew for its size.
/// </summary>
public sealed class Sizing
{
    private const int Smallest = 11, Largest = 120;
    private readonly Overlay _overlay;
    private readonly OverlayContext _context;
    private readonly LookSettings _look;
    private readonly FontSet _fonts;
    private readonly float _valuePixels;
    private readonly Func<OverlaySpec, OverlaySettings>? _others;
    private readonly OverlaySettings _trial;
    /// <summary>What fills any size keeps its text when an edge is pulled. Everything else has as large a text as the room allows.</summary>
    private readonly bool _isFree;
    private readonly float _textSize;
    /// <summary>The same in pixels.</summary>
    private readonly int _size;
    private readonly (float Wide, float High) _shape;
    /// <summary>What its names have got of the room, in pixels.</summary>
    private readonly int _longer;

    /// <param name="settings">As it is now.</param>
    /// <param name="valuePixels">See <see cref="Screen.ValuePixels"/>.</param>
    /// <param name="others">See <see cref="OverlayStyle"/>.</param>
    // public Sizing(Overlay overlay, OverlayContext context, OverlaySettings settings, LookSettings look, FontSet fonts, float valuePixels)  // 261226-160929 CLA
    public Sizing(Overlay overlay, OverlayContext context, OverlaySettings settings, LookSettings look, FontSet fonts, float valuePixels, Func<OverlaySpec, OverlaySettings>? others = null)  // 261226-160929 CLA
    {
        _others = others;
        (_overlay, _context, _look, _fonts, _valuePixels, _trial, _textSize) = (overlay, context, look, fonts, valuePixels, settings.Copy(), settings.TextSize);
        (_isFree, _size) = (overlay.Spec.FreeSize.Width > 0, OverlayStyle.SizeOf(valuePixels, settings.TextSize));
        // var style = new OverlayStyle(overlay.Spec, settings, look, context.Race.Info, fonts, valuePixels);  // 261226-160929 CLA
        var style = new OverlayStyle(overlay.Spec, settings, look, context.Race.Info, fonts, valuePixels, others);  // 261226-160929 CLA
        Now = overlay.Measure(context, style);
        (Between, _longer) = (style.Between, style.LongerNames);
        // A round picture has one shape in every room.
        KeepsShape = Measure(_size, 2, 1).Width == Measure(_size, 1, 1).Width;
        // Pixels from an earlier version are a shape too, as soon as somebody touches it.
        var (width, height) = overlay.Spec.StartSize(settings.Options);
        _shape = _isFree ? (style.Size.Width * 15f / (width * _size), style.Size.Height * 15f / (height * _size)) : (style.Wide, style.High);
    }

    public (int Width, int Height) Now { get; }

    /// <summary>Pixels between two of its columns, 0 = it has fewer than two.</summary>
    public int Between { get; }

    /// <summary>It can only be made larger or smaller as a whole.</summary>
    public bool KeepsShape { get; }

    /// <summary>The smallest one in which everything can still be read.</summary>
    public (int Width, int Height) Least => Measure(Smallest, _overlay.Spec.Least.Wide, _overlay.Spec.Least.High);

    /// <summary>Of the size it starts with. Below it the letters would not get smaller any more.</summary>
    public int LeastPercent => Math.Clamp((int)MathF.Ceiling(100 * (Smallest - 0.5f) / (_valuePixels * _overlay.Spec.HundredPercent)), 1, 100);

    /// <summary>As it starts, for the ends of a slider.</summary>
    public (int Width, int Height) Start => Measure(OverlayStyle.SizeOf(_valuePixels, _overlay.Spec.HundredPercent), 1, 1);

    /// <summary>The settings with everything in it as large as this. The room grows with it.</summary>
    /// <param name="textSize">See <see cref="OverlaySize.TextSize"/>.</param>
    public OverlaySettings Drawn(float textSize)
    {
        Try(_size, _shape.Wide, _shape.High);
        _trial.TextSize = textSize;
        return _trial.Copy();
    }

    /// <summary>The settings with its columns so many pixels apart: all of it gets as wide as that makes it. Only long names keep what they have got of the room.</summary>
    public OverlaySettings Spaced(int pixels)
    {
        _trial.ColumnSpace = OverlayStyle.SpaceFor(Math.Max(1, pixels), _size);
        var width = Measure(_size, 1, _shape.High).Width;
        Try(_size, _longer == 0 ? 1 : (float)(width + _longer) / width, _shape.High);
        return _trial.Copy();
    }

    /// <summary>The settings for a room of this size. What cannot be that small gets its smallest size.</summary>
    /// <param name="held">What he pulls. With a corner everything grows, with an edge only the room.</param>
    /// <param name="got">How large it is then: as he has asked for it, unless it cannot be so small.</param>
    public OverlaySettings To(int width, int height, Edges held, out (int Width, int Height) got)
    {
        var isSide = (held & (Edges.Left | Edges.Right)) != 0;
        var isCorner = isSide && (held & (Edges.Top | Edges.Bottom)) != 0;
        var times = isSide ? (float)width / Now.Width : (float)height / Now.Height;
        var least = Least;
        if (KeepsShape)
        {
            (width, height) = (Math.Max(least.Width, (int)MathF.Round(Now.Width * times)), Math.Max(least.Height, (int)MathF.Round(Now.Height * times)));
            got = Measure(Fitting(width, height, Largest), 1, 1);
            return _trial.Copy();
        }
        if (isCorner) (width, height) = ((int)MathF.Round(Now.Width * times), (int)MathF.Round(Now.Height * times));
        (width, height) = (Math.Max(least.Width, width), Math.Max(least.Height, height));
        var size = Fitting(width, height, !_isFree ? Largest : isCorner ? Math.Max(Smallest, (int)MathF.Round(_size * times)) : _size);
        var wide = (float)width / Measure(size, 1, 1).Width;
        // Whole pixels are not exactly what they stand for.
        wide *= (float)width / Measure(size, wide, 1).Width;
        got = Measure(size, wide, Higher(size, wide, height));
        return _trial.Copy();
    }

    /// <summary>The largest text with which it finds room in there.</summary>
    private int Fitting(int width, int height, int most)
    {
        var (wide, high) = _overlay.Spec.Least;
        var (w, h) = Measure(_size, wide, high);
        var size = Math.Clamp((int)(_size * Math.Min((float)width / w, (float)height / h)), Smallest, most);
        while (size < most && Fits(size + 1)) size++;
        while (size > Smallest && !Fits(size)) size--;
        return size;

        bool Fits(int trial) => Measure(trial, wide, high) is var (needs, tall) && needs <= width && tall <= height;
    }

    /// <summary>The air with which the rows fill the height.</summary>
    private float Higher(int size, float wide, int height)
    {
        var (low, high) = (_overlay.Spec.Least.High, 1f);
        while (high < 20 && Measure(size, wide, high).Height <= height) (low, high) = (high, high * 2);
        if (Measure(size, wide, low).Height > height) return low;
        for (var i = 0; i < 16; i++)
        {
            var middle = (low + high) / 2;
            if (Measure(size, wide, middle).Height <= height) low = middle;
            else high = middle;
        }
        // As designed, when that is as good.
        return low > 1 && Measure(size, wide, 1).Height == Measure(size, wide, low).Height ? 1 : low;
    }

    private (int Width, int Height) Measure(int size, float wide, float high)
    {
        Try(size, wide, high);
        // return _overlay.Measure(_context, new OverlayStyle(_overlay.Spec, _trial, _look, _context.Race.Info, _fonts, _valuePixels));  // 261226-160929 CLA
        return _overlay.Measure(_context, new OverlayStyle(_overlay.Spec, _trial, _look, _context.Race.Info, _fonts, _valuePixels, _others));  // 261226-160929 CLA
    }

    private void Try(int size, float wide, float high)
    {
        _trial.ForgetShape();
        // The number he has chosen stays when it leads to the same letters.
        (_trial.TextSize, _trial.Wide, _trial.High) = (size == _size ? _textSize : size / _valuePixels, wide, high);
    }
}
