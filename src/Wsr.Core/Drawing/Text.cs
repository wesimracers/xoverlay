using System.Text;

namespace Wsr.Core.Drawing;

/// <summary>
/// One typeface at one pixel size, with its letters already turned into coverage. Capitals, digits and small letters are
/// fitted to whole pixel rows, so numbers stay sharp at small sizes. Digits all get the same width, so values never jiggle.
/// Belongs to one thread.
/// </summary>
public sealed class SizedFont
{
    private const int Phases = 4, DirectCount = 0x250;
    private readonly IFontFace _face;
    private readonly IFontFace? _fallback;
    private readonly Glyph[] _direct = new Glyph[DirectCount * Phases];
    private readonly Dictionary<int, Glyph> _others = [];
    private readonly Rasterizer _rasterizer = new();
    private readonly float _digitWidth;
    private byte[] _pixels = new byte[8192], _lowered = [];
    private int _used;

    internal SizedFont(int id, IFontFace face, IFontFace? fallback, int size)
    {
        Id = id;
        Size = size;
        _face = face;
        _fallback = fallback;
        var scale = size / face.UnitsPerEm;
        Ascent = (int)MathF.Ceiling(face.Ascent * scale);
        Descent = (int)MathF.Ceiling(face.Descent * scale);
        CapHeight = Math.Max(1, (int)MathF.Round(face.CapHeight * scale));
        for (var digit = '0'; digit <= '9'; digit++) _digitWidth = Math.Max(_digitWidth, face.Advance(face.GlyphIndex(digit)) * scale);
    }

    /// <summary>Number that identifies this font in a display list.</summary>
    public int Id { get; }
    public string Family => _face.Family;
    public int Weight => _face.Weight;
    public int Size { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public int LineHeight => Ascent + Descent;
    /// <summary>Height of capitals and digits in whole pixels.</summary>
    public int CapHeight { get; }

    /// <summary>The letter at this place, and on to the next one. Half a letter becomes a question mark.</summary>
    private static int Next(ReadOnlySpan<char> text, ref int at)
    {
        if (Rune.DecodeFromUtf16(text[at..], out var letter, out var used) != System.Buffers.OperationStatus.Done) letter = Rune.ReplacementChar;
        at += Math.Max(1, used);
        return letter.Value;
    }

    /// <summary>Width of the text in pixels.</summary>
    public float Measure(ReadOnlySpan<char> text)
    {
        var width = 0f;
        for (var i = 0; i < text.Length;)
        {
            width += Find(Next(text, ref i), 0).Advance;
        }
        return width;
    }

    /// <summary>How many characters fit into this width.</summary>
    public int Fit(ReadOnlySpan<char> text, float width)
    {
        var sum = 0f;
        for (var i = 0; i < text.Length;)
        {
            var here = i;
            sum += Find(Next(text, ref i), 0).Advance;
            if (sum > width + 0.01f) return here;
        }
        return text.Length;
    }

    /// <summary>
    /// Breaks a text into rows at spaces and line ends, and writes where each row ends. What does not fit any more stays in
    /// the last row and is cut off there. Returns the number of rows.
    /// </summary>
    public int Rows(ReadOnlySpan<char> text, int width, Span<int> ends)
    {
        var from = 0;
        for (var row = 0; row < ends.Length; row++)
        {
            if (from >= text.Length) return row;
            from = ends[row] = row == ends.Length - 1 ? text.Length : from + Row(text[from..], width);
        }
        return ends.Length;
    }

    /// <summary>In how many rows the whole text stands. 0 = it needs more than <paramref name="most"/>.</summary>
    /// <param name="less">So much narrower is the last row.</param>
    public int RowsFor(ReadOnlySpan<char> text, int width, int most, int less = 0)
    {
        Span<int> ends = stackalloc int[most];
        var rows = Rows(text, width, ends);
        return Measure(text[(rows < 2 ? 0 : ends[rows - 2])..]) <= width - less ? rows : 0;
    }

    /// <summary>How many characters fit into one row, up to a space or a line end when there is one.</summary>
    public int Row(ReadOnlySpan<char> text, int width)
    {
        var fits = Fit(text, width);
        if (text[..fits].IndexOf('\n') is >= 0 and var end) return end + 1;
        if (fits >= text.Length) return text.Length;
        var space = text[..fits].LastIndexOf(' ');
        return space > 0 ? space + 1 : Math.Max(1, fits);
    }

    /// <summary>Draws with the baseline at <paramref name="baseline"/> and returns the end position.</summary>
    /// <param name="lower">Letters stand on whole rows, that keeps them sharp. One that glides lies this part of a pixel lower.</param>
    public float Draw(Surface surface, float x, int baseline, ReadOnlySpan<char> text, Rgba color, float lower = 0)
    {
        var curve = color.Luminance > 0.18f ? TextContrast.Light : TextContrast.Dark;
        for (var i = 0; i < text.Length;)
        {
            var letter = Next(text, ref i);
            var whole = (int)MathF.Floor(x);
            ref readonly var glyph = ref Find(letter, (int)((x - whole) * Phases));
            if (glyph.Width != 0)
            {
                ReadOnlySpan<byte> mask = _pixels.AsSpan(glyph.Offset, glyph.Width * glyph.Height);
                if (lower > 0) mask = Lowered(mask, glyph.Width, lower);
                surface.BlendMask(whole + glyph.Left, baseline - glyph.Top, mask, glyph.Width, mask.Length / glyph.Width, glyph.Width, color, curve);
            }
            x += glyph.Advance;
        }
        return x;
    }

    /// <summary>Every row shows a part of the one above it, and there is one more.</summary>
    private ReadOnlySpan<byte> Lowered(ReadOnlySpan<byte> mask, int width, float lower)
    {
        var length = mask.Length + width;
        if (_lowered.Length < length) _lowered = new byte[length * 2];
        var share = (int)(lower * 256);
        for (var i = 0; i < length; i++)
        {
            var (here, above) = (i < mask.Length ? mask[i] : 0, i >= width ? mask[i - width] : 0);
            _lowered[i] = (byte)(((here * (256 - share)) + (above * share)) >> 8);
        }
        return _lowered.AsSpan(0, length);
    }

    private ref readonly Glyph Find(int codepoint, int phase)
    {
        if (codepoint < DirectCount)
        {
            ref var slot = ref _direct[(codepoint * Phases) + phase];
            if (!slot.Ready) slot = Build(codepoint, phase);
            return ref slot;
        }
        ref var other = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_others, (codepoint * Phases) + phase, out var known);
        if (!known) other = Build(codepoint, phase);
        return ref other;
    }

    private Glyph Build(int codepoint, int phase)
    {
        var face = _face;
        var index = face.GlyphIndex(codepoint);
        if (index == 0 && _fallback is not null && _fallback.GlyphIndex(codepoint) is var other and not 0) (face, index) = (_fallback, other);
        var scale = Size / face.UnitsPerEm;
        var advance = face.Advance(index) * scale;
        var shift = phase / (float)Phases;
        if (codepoint is >= '0' and <= '9' && ReferenceEquals(face, _face))
        {
            shift += (_digitWidth - advance) * 0.5f;
            advance = _digitWidth;
        }
        if (codepoint <= ' ' || codepoint == 0xA0) return new Glyph { Ready = true, Advance = advance };

        var fit = new Fitter(face, scale, shift);
        face.Outline(index, fit);
        if (!fit.HasInk) return new Glyph { Ready = true, Advance = advance };
        int left = (int)MathF.Floor(fit.MinX), right = (int)MathF.Ceiling(fit.MaxX);
        int top = (int)MathF.Ceiling(fit.MaxY), bottom = (int)MathF.Floor(fit.MinY);
        int width = Math.Max(1, right - left), height = Math.Max(1, top - bottom);
        _rasterizer.Begin(width, height);
        fit.Target(_rasterizer, left, top);
        face.Outline(index, fit);
        if (_used + (width * height) > _pixels.Length) Array.Resize(ref _pixels, Math.Max(_pixels.Length * 2, _used + (width * height)));
        _rasterizer.End(_pixels.AsSpan(_used, width * height));
        var glyph = new Glyph
        {
            Ready = true, Advance = advance, Offset = _used, Left = (short)left, Top = (short)top, Width = (ushort)width, Height = (ushort)height,
        };
        _used += width * height;
        return glyph;
    }

    private struct Glyph
    {
        public bool Ready;
        public ushort Width, Height;
        public short Left, Top;
        public int Offset;
        public float Advance;
    }

    /// <summary>
    /// Moves an outline from font units to pixels. The baseline, the top of small letters and the top of capitals land on
    /// whole rows. Round letters reach over them a little: in small text that would only be a grey row, so it is flattened,
    /// and in large text they would look cut off without it. First pass measures, second pass draws.
    /// </summary>
    private sealed class Fitter(IFontFace face, float scale, float shift) : IOutlineSink
    {
        private const float LargeText = 27.5f;
        private readonly float _xHeight = face.XHeight, _capHeight = face.CapHeight, _overshoot = face.UnitsPerEm * scale < LargeText ? face.UnitsPerEm * 0.022f : 0;
        private readonly float _xRows = Math.Max(1, MathF.Round(face.XHeight * scale)), _capRows = Math.Max(1, MathF.Round(face.CapHeight * scale));
        private Rasterizer? _target;
        private int _left, _top;

        public float MinX = float.MaxValue, MinY = float.MaxValue, MaxX = float.MinValue, MaxY = float.MinValue;

        public bool HasInk => MaxX > MinX && MaxY > MinY;

        public void Target(Rasterizer target, int left, int top) => (_target, _left, _top) = (target, left, top);

        public void MoveTo(float x, float y)
        {
            (x, y) = Place(x, y);
            _target?.MoveTo(x - _left, _top - y);
        }

        public void LineTo(float x, float y)
        {
            (x, y) = Place(x, y);
            _target?.LineTo(x - _left, _top - y);
        }

        public void QuadTo(float cx, float cy, float x, float y)
        {
            (cx, cy) = Place(cx, cy);
            (x, y) = Place(x, y);
            _target?.QuadTo(cx - _left, _top - cy, x - _left, _top - y);
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
            (c1x, c1y) = Place(c1x, c1y);
            (c2x, c2y) = Place(c2x, c2y);
            (x, y) = Place(x, y);
            _target?.CubicTo(c1x - _left, _top - c1y, c2x - _left, _top - c2y, x - _left, _top - y);
        }

        public void Close() => _target?.Close();

        private (float X, float Y) Place(float x, float y)
        {
            x = (x * scale) + shift;
            y = Rows(y);
            MinX = Math.Min(MinX, x);
            MaxX = Math.Max(MaxX, x);
            MinY = Math.Min(MinY, y);
            MaxY = Math.Max(MaxY, y);
            return (x, y);
        }

        private float Rows(float y)
        {
            if (y < -_overshoot) return (y + _overshoot) * scale;
            if (y <= 0) return 0;
            if (y <= _xHeight) return y / _xHeight * _xRows;
            if (y <= _xHeight + _overshoot && _xHeight + _overshoot < _capHeight) return _xRows;
            var from = _xHeight + _overshoot;
            if (y <= _capHeight && from < _capHeight) return _xRows + ((y - from) / (_capHeight - from) * (_capRows - _xRows));
            return y <= _capHeight + _overshoot ? _capRows : _capRows + ((y - _capHeight - _overshoot) * scale);
        }
    }
}

/// <summary>Light text on dark looks thinner than it is, so its edges are made slightly stronger.</summary>
internal static class TextContrast
{
    public static readonly byte[] Light = Curve(1.30f), Dark = Curve(1.05f);

    private static byte[] Curve(float gamma)
    {
        var curve = new byte[256];
        for (var i = 0; i < 256; i++) curve[i] = (byte)((MathF.Pow(i / 255f, 1f / gamma) * 255f) + 0.5f);
        return curve;
    }
}

/// <summary>Hands out sized fonts and keeps each one once. Belongs to one thread.</summary>
public sealed class FontSet(IReadOnlyList<IFontSource> sources, string defaultFamily)
{
    private readonly Dictionary<(string Family, int Weight, int Size), SizedFont> _fonts = [];
    private readonly List<SizedFont> _byId = [];

    public SizedFont Get(string family, int weight, int size)
    {
        if (family.Length == 0) family = defaultFamily;
        size = Math.Clamp(size, 6, 200);
        if (_fonts.TryGetValue((family, weight, size), out var known)) return known;
        var face = Find(family, weight) ?? Find(defaultFamily, weight) ?? throw new InvalidOperationException("The built-in font is missing.");
        var font = new SizedFont(_byId.Count, face, Find("", weight), size);
        _byId.Add(font);
        return _fonts[(family, weight, size)] = font;
    }

    public SizedFont ById(int id) => _byId[id];

    /// <summary>Each one needs about 70 KB.</summary>
    public int Count => _byId.Count;

    /// <summary>For whoever has gone through many sizes. Everything that was made with these fonts has to be made again, pictures too.</summary>
    public void Clear()
    {
        _fonts.Clear();
        _byId.Clear();
    }

    private IFontFace? Find(string family, int weight)
    {
        foreach (var source in sources)
            if (source.Find(family, weight) is { } face) return face;
        return null;
    }
}
