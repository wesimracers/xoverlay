using System.Buffers.Binary;

namespace Wsr.Core.Drawing;

/// <summary>One typeface in one weight. Values are in font units; <see cref="UnitsPerEm"/> converts them.</summary>
public interface IFontFace
{
    string Family { get; }
    int Weight { get; }
    float UnitsPerEm { get; }
    float Ascent { get; }
    /// <summary>Positive: how far letters reach below the baseline.</summary>
    float Descent { get; }
    float CapHeight { get; }
    float XHeight { get; }
    /// <summary>0 when the font has no such letter.</summary>
    int GlyphIndex(int codepoint);
    float Advance(int glyph);
    /// <summary>Sends the outline in font units, y growing upwards.</summary>
    void Outline(int glyph, IOutlineSink sink);
}

/// <summary>Finds typefaces: the ones shipped inside the app, or those installed in Windows.</summary>
public interface IFontSource
{
    IFontFace? Find(string family, int weight);
}

/// <summary>The typeface shipped inside the app, so it looks the same on every PC. Fira Sans Condensed, SIL Open Font Licence.</summary>
public sealed class BuiltInFonts : IFontSource
{
    public const string Family = "Fira Sans Condensed";
    private IFontFace? _medium, _semiBold;

    public IFontFace? Find(string family, int weight)
    {
        if (!family.Equals(Family, StringComparison.OrdinalIgnoreCase)) return null;
        return weight >= 550 ? _semiBold ??= Load("FiraSansCondensed-SemiBold.ttf", 600) : _medium ??= Load("FiraSansCondensed-Medium.ttf", 500);
    }

    private static TrueTypeFont Load(string file, int weight)
    {
        using var stream = typeof(BuiltInFonts).Assembly.GetManifestResourceStream(file) ?? throw new InvalidOperationException($"{file} is missing from the app.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return new TrueTypeFont(data, Family, weight);
    }
}

/// <summary>Reads TrueType outlines from a font file in memory. Only what drawing text needs.</summary>
public sealed class TrueTypeFont : IFontFace
{
    private readonly byte[] _data;
    private readonly int _glyf, _loca, _hmtx, _cmap;
    private readonly int _glyphCount, _metricCount;
    private readonly bool _longLoca;
    private readonly int _cmapFormat;

    public TrueTypeFont(byte[] data, string family, int weight)
    {
        _data = data;
        Family = family;
        Weight = weight;
        var head = Table("head");
        UnitsPerEm = U16(head + 18);
        _longLoca = I16(head + 50) != 0;
        _glyphCount = U16(Table("maxp") + 4);
        var hhea = Table("hhea");
        Ascent = I16(hhea + 4);
        Descent = -I16(hhea + 6);
        _metricCount = U16(hhea + 34);
        _hmtx = Table("hmtx");
        _loca = Table("loca");
        _glyf = Table("glyf");
        (_cmap, _cmapFormat) = FindCharacterMap(Table("cmap"));
        var os2 = Table("OS/2", required: false);
        if (os2 != 0 && U16(os2) >= 2)
        {
            XHeight = I16(os2 + 86);
            CapHeight = I16(os2 + 88);
        }
        if (CapHeight <= 0) CapHeight = TopOf('H', 0.7f);
        if (XHeight <= 0) XHeight = TopOf('x', 0.5f);
    }

    public string Family { get; }
    public int Weight { get; }
    public float UnitsPerEm { get; }
    public float Ascent { get; }
    public float Descent { get; }
    public float CapHeight { get; }
    public float XHeight { get; }

    public int GlyphIndex(int codepoint) => _cmapFormat == 12 ? Lookup12(codepoint) : codepoint > 0xFFFF ? 0 : Lookup4(codepoint);

    public float Advance(int glyph) => (uint)glyph >= (uint)_glyphCount ? 0 : U16(_hmtx + (4 * Math.Min(glyph, _metricCount - 1)));

    public void Outline(int glyph, IOutlineSink sink) => Outline(glyph, sink, 1, 0, 0, 1, 0, 0, depth: 0);

    private void Outline(int glyph, IOutlineSink sink, float a, float b, float c, float d, float dx, float dy, int depth)
    {
        if ((uint)glyph >= (uint)_glyphCount || depth > 6) return;
        var start = Location(glyph);
        if (Location(glyph + 1) <= start) return;
        var at = _glyf + start;
        int contours = I16(at);
        if (contours >= 0) Simple(at, contours, sink, a, b, c, d, dx, dy);
        else Composite(at + 10, sink, a, b, c, d, dx, dy, depth);
    }

    private void Simple(int at, int contours, IOutlineSink sink, float a, float b, float c, float d, float dx, float dy)
    {
        if (contours == 0) return;
        var ends = at + 10;
        var points = U16(ends + (2 * (contours - 1))) + 1;
        var read = ends + (2 * contours);
        read += 2 + U16(read);
        Span<byte> flags = points <= 512 ? stackalloc byte[points] : new byte[points];
        Span<int> xs = points <= 512 ? stackalloc int[points] : new int[points];
        Span<int> ys = points <= 512 ? stackalloc int[points] : new int[points];
        for (var i = 0; i < points;)
        {
            var flag = _data[read++];
            flags[i++] = flag;
            if ((flag & 8) == 0) continue;
            for (var repeat = _data[read++]; repeat > 0 && i < points; repeat--) flags[i++] = flag;
        }
        Coordinates(flags, xs, ref read, shortBit: 2, sameBit: 16);
        Coordinates(flags, ys, ref read, shortBit: 4, sameBit: 32);

        var first = 0;
        for (var contour = 0; contour < contours; contour++)
        {
            int last = U16(ends + (2 * contour));
            Contour(flags, xs, ys, first, last, sink, a, b, c, d, dx, dy);
            first = last + 1;
        }
    }

    private void Coordinates(ReadOnlySpan<byte> flags, Span<int> values, ref int read, int shortBit, int sameBit)
    {
        var value = 0;
        for (var i = 0; i < flags.Length; i++)
        {
            if ((flags[i] & shortBit) != 0)
            {
                int step = _data[read++];
                value += (flags[i] & sameBit) != 0 ? step : -step;
            }
            else if ((flags[i] & sameBit) == 0)
            {
                value += I16(read);
                read += 2;
            }
            values[i] = value;
        }
    }

    /// <summary>TrueType contours may start on a control point and leave out the points between two control points.</summary>
    private static void Contour(ReadOnlySpan<byte> flags, ReadOnlySpan<int> xs, ReadOnlySpan<int> ys, int first, int last, IOutlineSink sink,
        float a, float b, float c, float d, float dx, float dy)
    {
        var count = last - first + 1;
        if (count < 2) return;
        var start = first;
        while (start <= last && (flags[start] & 1) == 0) start++;
        float startX, startY;
        if (start > last)
        {
            start = first;
            startX = (xs[first] + xs[last]) * 0.5f;
            startY = (ys[first] + ys[last]) * 0.5f;
        }
        else
        {
            startX = xs[start];
            startY = ys[start];
            start++;
        }
        sink.MoveTo((a * startX) + (c * startY) + dx, (b * startX) + (d * startY) + dy);
        var hasControl = false;
        float controlX = 0, controlY = 0;
        for (var i = 0; i < count; i++)
        {
            var index = first + ((start - first + i) % count);
            float x = xs[index], y = ys[index];
            var onCurve = (flags[index] & 1) != 0;
            if (onCurve)
            {
                if (hasControl) Quad(controlX, controlY, x, y);
                else sink.LineTo((a * x) + (c * y) + dx, (b * x) + (d * y) + dy);
                hasControl = false;
            }
            else
            {
                if (hasControl) Quad(controlX, controlY, (controlX + x) * 0.5f, (controlY + y) * 0.5f);
                controlX = x;
                controlY = y;
                hasControl = true;
            }
        }
        if (hasControl) Quad(controlX, controlY, startX, startY);
        sink.Close();

        void Quad(float cx, float cy, float x, float y) =>
            sink.QuadTo((a * cx) + (c * cy) + dx, (b * cx) + (d * cy) + dy, (a * x) + (c * y) + dx, (b * x) + (d * y) + dy);
    }

    private void Composite(int read, IOutlineSink sink, float a, float b, float c, float d, float dx, float dy, int depth)
    {
        const int wordArguments = 1, argumentsAreOffsets = 2, oneScale = 8, more = 32, twoScales = 64, matrix = 128;
        int flags;
        do
        {
            flags = U16(read);
            int glyph = U16(read + 2);
            read += 4;
            float moveX = 0, moveY = 0;
            if ((flags & wordArguments) != 0)
            {
                moveX = I16(read);
                moveY = I16(read + 2);
                read += 4;
            }
            else
            {
                moveX = (sbyte)_data[read];
                moveY = (sbyte)_data[read + 1];
                read += 2;
            }
            if ((flags & argumentsAreOffsets) == 0) moveX = moveY = 0;
            float xx = 1, xy = 0, yx = 0, yy = 1;
            if ((flags & oneScale) != 0)
            {
                xx = yy = F2Dot14(read);
                read += 2;
            }
            else if ((flags & twoScales) != 0)
            {
                xx = F2Dot14(read);
                yy = F2Dot14(read + 2);
                read += 4;
            }
            else if ((flags & matrix) != 0)
            {
                xx = F2Dot14(read);
                xy = F2Dot14(read + 2);
                yx = F2Dot14(read + 4);
                yy = F2Dot14(read + 6);
                read += 8;
            }
            Outline(glyph, sink, (a * xx) + (c * xy), (b * xx) + (d * xy), (a * yx) + (c * yy), (b * yx) + (d * yy),
                (a * moveX) + (c * moveY) + dx, (b * moveX) + (d * moveY) + dy, depth + 1);
        }
        while ((flags & more) != 0);
    }

    private float TopOf(char letter, float fallback)
    {
        var glyph = GlyphIndex(letter);
        if (glyph == 0) return UnitsPerEm * fallback;
        var start = Location(glyph);
        return Location(glyph + 1) > start ? I16(_glyf + start + 8) : UnitsPerEm * fallback;
    }

    private int Location(int glyph) => _longLoca ? (int)U32(_loca + (4 * glyph)) : 2 * U16(_loca + (2 * glyph));

    private int Lookup4(int codepoint)
    {
        var segments = U16(_cmap + 6) / 2;
        int low = 0, high = segments - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (U16(_cmap + 14 + (2 * middle)) < codepoint) low = middle + 1;
            else high = middle;
        }
        var starts = _cmap + 16 + (2 * segments);
        int start = U16(starts + (2 * low));
        if (codepoint < start || codepoint > U16(_cmap + 14 + (2 * low))) return 0;
        int delta = U16(starts + (2 * segments) + (2 * low));
        var rangeAt = starts + (4 * segments) + (2 * low);
        int range = U16(rangeAt);
        if (range == 0) return (codepoint + delta) & 0xFFFF;
        int glyph = U16(rangeAt + range + (2 * (codepoint - start)));
        return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
    }

    private int Lookup12(int codepoint)
    {
        int low = 0, high = (int)U32(_cmap + 12) - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var group = _cmap + 16 + (12 * middle);
            if (codepoint < U32(group)) high = middle - 1;
            else if (codepoint > U32(group + 4)) low = middle + 1;
            else return (int)(U32(group + 8) + (codepoint - U32(group)));
        }
        return 0;
    }

    private (int Offset, int Format) FindCharacterMap(int cmap)
    {
        int best = 0, bestFormat = 0;
        for (int i = 0, count = U16(cmap + 2); i < count; i++)
        {
            var record = cmap + 4 + (8 * i);
            int platform = U16(record), encoding = U16(record + 2);
            var at = cmap + (int)U32(record + 4);
            int format = U16(at);
            var unicode = platform == 0 || (platform == 3 && encoding is 0 or 1 or 10);
            if (!unicode || format is not (4 or 12) || format < bestFormat) continue;
            best = at;
            bestFormat = format;
        }
        return best != 0 ? (best, bestFormat) : throw new InvalidDataException("The font has no Unicode character map.");
    }

    private int Table(string name, bool required = true)
    {
        var start = U32(0) == 0x74746366 ? (int)U32(12) : 0;
        for (int i = 0, count = U16(start + 4); i < count; i++)
        {
            var record = start + 12 + (16 * i);
            if (_data[record] == name[0] && _data[record + 1] == name[1] && _data[record + 2] == name[2] && _data[record + 3] == name[3])
                return (int)U32(record + 8);
        }
        return required ? throw new InvalidDataException($"The font has no '{name}' table.") : 0;
    }

    private int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(at));
    private int I16(int at) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(at));
    private uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(at));
    private float F2Dot14(int at) => I16(at) / 16384f;
}
