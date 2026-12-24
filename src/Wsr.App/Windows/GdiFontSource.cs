using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Drawing;

namespace Wsr.App.Windows;

/// <summary>Reads letter outlines of any font installed in Windows. The empty family name gives a mix of system fonts for rare scripts.</summary>
internal sealed class GdiFontSource : IFontSource, IDisposable
{
    private static readonly string[] Fallbacks = ["Segoe UI", "Segoe UI Symbol", "Yu Gothic UI", "Malgun Gothic", "Microsoft YaHei UI", "Microsoft JhengHei UI", "Leelawadee UI", "Nirmala UI", "Ebrima", "Segoe UI Emoji"];
    private readonly nint _dc = Gdi32.CreateCompatibleDC(0);
    private readonly Dictionary<(string, int), IFontFace?> _faces = [];

    public IFontFace? Find(string family, int weight)
    {
        if (_faces.TryGetValue((family, weight), out var known)) return known;
        return _faces[(family, weight)] = family.Length == 0 ? new Mixed(this, weight) : Face.Open(_dc, family, weight);
    }

    public void Dispose()
    {
        foreach (var face in _faces.Values) (face as IDisposable)?.Dispose();
        Gdi32.DeleteDC(_dc);
    }

    private sealed class Mixed(GdiFontSource owner, int weight) : IFontFace
    {
        private readonly IFontFace?[] _parts = new IFontFace?[Fallbacks.Length];
        private readonly bool[] _tried = new bool[Fallbacks.Length];

        public string Family => "";
        public int Weight => weight;
        public float UnitsPerEm => 2048;
        public float Ascent => 2048;
        public float Descent => 512;
        public float CapHeight => 1434;
        public float XHeight => 1024;

        public int GlyphIndex(int codepoint)
        {
            for (var i = 0; i < Fallbacks.Length; i++)
                if (Part(i) is { } part && part.GlyphIndex(codepoint) is var glyph and not 0) return ((i + 1) << 16) | glyph;
            return 0;
        }

        public float Advance(int glyph) => glyph == 0 ? 1024 : Part((glyph >> 16) - 1) is { } part ? part.Advance(glyph & 0xFFFF) * UnitsPerEm / part.UnitsPerEm : 1024;

        public void Outline(int glyph, IOutlineSink sink)
        {
            if (glyph != 0 && Part((glyph >> 16) - 1) is { } part) part.Outline(glyph & 0xFFFF, sink);
        }

        private IFontFace? Part(int index)
        {
            if (_tried[index]) return _parts[index];
            _tried[index] = true;
            return _parts[index] = owner.Find(Fallbacks[index], weight);
        }
    }

    private sealed unsafe class Face : IFontFace, IDisposable
    {
        private const uint GlyphNumber = 0x80, Native = 2, Unhinted = 0x100, MarkMissing = 1, Failed = uint.MaxValue;
        private static readonly Matrix2 Identity = new() { M11 = 0x10000, M22 = 0x10000 };
        private readonly nint _dc, _font;
        private byte[] _buffer = new byte[4096];

        private Face(nint dc, nint font, string family, int weight, float unitsPerEm, float ascent, float descent)
        {
            (_dc, _font, Family, Weight, UnitsPerEm, Ascent, Descent) = (dc, font, family, weight, unitsPerEm, ascent, descent);
            CapHeight = Top('H', 0.7f);
            XHeight = Top('x', 0.5f);
        }

        public string Family { get; }
        public int Weight { get; }
        public float UnitsPerEm { get; }
        public float Ascent { get; }
        public float Descent { get; }
        public float CapHeight { get; }
        public float XHeight { get; }

        public static Face? Open(nint dc, string family, int weight)
        {
            var probe = Gdi32.CreateFont(-100, 0, 0, 0, weight, 0, 0, 0, 1, 7, 0, 4, 0, family);
            if (probe == 0) return null;
            var previous = Gdi32.SelectObject(dc, probe);
            try
            {
                var name = stackalloc char[64];
                var length = Gdi32.GetTextFace(dc, 64, name);
                if (length <= 1 || !new ReadOnlySpan<char>(name, length - 1).Equals(family, StringComparison.OrdinalIgnoreCase)) return null;
                // OUTLINETEXTMETRICW: otmEMSquare at 92, otmAscent at 96, otmDescent at 100 (4-byte packing after the 60-byte text metrics).
                var size = Gdi32.GetOutlineTextMetrics(dc, 0, null);
                if (size < 140) return null;
                var metrics = new byte[size];
                fixed (byte* at = metrics)
                    if (Gdi32.GetOutlineTextMetrics(dc, size, at) == 0) return null;
                var em = (int)MemoryMarshal.Read<uint>(metrics.AsSpan(92));
                var font = Gdi32.CreateFont(-em, 0, 0, 0, weight, 0, 0, 0, 1, 7, 0, 4, 0, family);
                Gdi32.SelectObject(dc, font);
                fixed (byte* at = metrics) Gdi32.GetOutlineTextMetrics(dc, size, at);
                return new Face(dc, font, family, weight, em, MemoryMarshal.Read<int>(metrics.AsSpan(4)), MemoryMarshal.Read<int>(metrics.AsSpan(8)));
            }
            finally
            {
                Gdi32.SelectObject(dc, previous);
                Gdi32.DeleteObject(probe);
            }
        }

        public int GlyphIndex(int codepoint)
        {
            if (codepoint > 0xFFFF) return 0;
            var letter = (char)codepoint;
            ushort glyph = 0;
            var previous = Gdi32.SelectObject(_dc, _font);
            Gdi32.GetGlyphIndices(_dc, &letter, 1, &glyph, MarkMissing);
            Gdi32.SelectObject(_dc, previous);
            return glyph == 0xFFFF ? 0 : glyph;
        }

        public float Advance(int glyph)
        {
            Load(glyph, out var metrics);
            return metrics.CellX;
        }

        public void Outline(int glyph, IOutlineSink sink)
        {
            var length = Load(glyph, out _);
            var data = _buffer.AsSpan(0, length);
            while (data.Length >= 16)
            {
                var size = (int)MemoryMarshal.Read<uint>(data);
                var contour = data[..Math.Min(size, data.Length)];
                sink.MoveTo(Fixed(contour[8..]), Fixed(contour[12..]));
                var rest = contour[16..];
                while (rest.Length >= 4)
                {
                    var kind = MemoryMarshal.Read<ushort>(rest);
                    int count = MemoryMarshal.Read<ushort>(rest[2..]);
                    Curve(kind, rest.Slice(4, count * 8), count, sink);
                    rest = rest[(4 + (count * 8))..];
                }
                sink.Close();
                data = data[Math.Min(size, data.Length)..];
            }
        }

        private static void Curve(int kind, ReadOnlySpan<byte> points, int count, IOutlineSink sink)
        {
            const int quadratic = 2, cubic = 3;
            if (kind == cubic)
            {
                for (var i = 0; i + 2 < count; i += 3) sink.CubicTo(X(points, i), Y(points, i), X(points, i + 1), Y(points, i + 1), X(points, i + 2), Y(points, i + 2));
                return;
            }
            if (kind != quadratic)
            {
                for (var i = 0; i < count; i++) sink.LineTo(X(points, i), Y(points, i));
                return;
            }
            for (var i = 0; i + 1 < count; i++)
            {
                float cx = X(points, i), cy = Y(points, i), x = X(points, i + 1), y = Y(points, i + 1);
                if (i + 2 < count) (x, y) = ((cx + x) * 0.5f, (cy + y) * 0.5f);
                sink.QuadTo(cx, cy, x, y);
            }
        }

        private static float X(ReadOnlySpan<byte> points, int index) => Fixed(points[(index * 8)..]);

        private static float Y(ReadOnlySpan<byte> points, int index) => Fixed(points[((index * 8) + 4)..]);

        private static float Fixed(ReadOnlySpan<byte> value) => MemoryMarshal.Read<int>(value) / 65536f;

        private int Load(int glyph, out GlyphMetrics metrics)
        {
            var previous = Gdi32.SelectObject(_dc, _font);
            try
            {
                const uint format = Native | GlyphNumber | Unhinted;
                var size = Gdi32.GetGlyphOutline(_dc, (uint)glyph, format, out metrics, 0, null, Identity);
                if (size is Failed or 0) return 0;
                if (_buffer.Length < size) _buffer = new byte[size];
                fixed (byte* at = _buffer) size = Gdi32.GetGlyphOutline(_dc, (uint)glyph, format, out metrics, size, at, Identity);
                return size == Failed ? 0 : (int)size;
            }
            finally
            {
                Gdi32.SelectObject(_dc, previous);
            }
        }

        private float Top(char letter, float fallback)
        {
            var glyph = GlyphIndex(letter);
            if (glyph == 0) return UnitsPerEm * fallback;
            Load(glyph, out var metrics);
            return metrics.Origin.Y > 0 ? metrics.Origin.Y : UnitsPerEm * fallback;
        }

        public void Dispose() => Gdi32.DeleteObject(_font);
    }
}
