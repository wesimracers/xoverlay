
namespace Wsr.Core.Drawing;

/// <summary>
/// A small picture made of lines and curves, written like an SVG path in a 24 x 24 field (M L H V C Q Z, absolute).
/// Filled shapes are painted inside their outline; stroked shapes follow the outline with a round pen.
/// </summary>
public sealed class Shape
{
    private const float Field = 24f;
    private readonly List<(char Command, float A, float B, float C, float D, float E, float F)> _steps = [];
    private readonly float _pen;

    /// <param name="path">The outline.</param>
    /// <param name="pen">Pen width for a stroked shape, 0 for a filled one.</param>
    public Shape(string path, float pen = 0)
    {
        _pen = pen;
        Path = path;
        Parse(path);
    }

    /// <summary>The outline as it was written. With the pen width it is all a browser needs to draw it too.</summary>
    public string Path { get; }
    public float PenWidth => _pen;

    /// <summary>Writes the coverage of the shape, turned clockwise by <paramref name="turn"/> radians.</summary>
    internal void Render(Rasterizer rasterizer, byte[] mask, int width, int height, float turn)
    {
        var scale = Math.Min(width, height) / Field;
        var (sin, cos) = MathF.SinCos(turn);
        float middleX = width * 0.5f, middleY = height * 0.5f;
        IOutlineSink sink = rasterizer;
        if (_pen > 0)
        {
            Array.Clear(mask, 0, width * height);
            sink = new Pen(mask, width, height, _pen * scale * 0.5f);
        }
        else
        {
            rasterizer.Begin(width, height);
        }
        foreach (var (command, a, b, c, d, e, f) in _steps)
        {
            switch (command)
            {
                case 'M': sink.MoveTo(X(a, b), Y(a, b)); break;
                case 'L': sink.LineTo(X(a, b), Y(a, b)); break;
                case 'Q': sink.QuadTo(X(a, b), Y(a, b), X(c, d), Y(c, d)); break;
                case 'C': sink.CubicTo(X(a, b), Y(a, b), X(c, d), Y(c, d), X(e, f), Y(e, f)); break;
                default: sink.Close(); break;
            }
        }
        if (_pen <= 0) rasterizer.End(mask.AsSpan(0, width * height));

        float X(float x, float y) => middleX + ((((x - 12f) * cos) - ((y - 12f) * sin)) * scale);
        float Y(float x, float y) => middleY + ((((x - 12f) * sin) + ((y - 12f) * cos)) * scale);
    }

    private void Parse(string path)
    {
        var at = 0;
        float x = 0, y = 0;
        var command = 'M';
        Span<float> n = stackalloc float[6];
        while (Skip())
        {
            if (char.IsLetter(path[at])) command = path[at++];
            var count = char.ToUpperInvariant(command) switch { 'M' or 'L' => 2, 'H' or 'V' => 1, 'Q' => 4, 'C' => 6, 'Z' => 0, _ => throw new FormatException($"Unknown path command '{command}'.") };
            for (var i = 0; i < count; i++) n[i] = Number();
            switch (command)
            {
                case 'Z': _steps.Add(('Z', 0, 0, 0, 0, 0, 0)); break;
                case 'H': x = n[0]; _steps.Add(('L', x, y, 0, 0, 0, 0)); break;
                case 'V': y = n[0]; _steps.Add(('L', x, y, 0, 0, 0, 0)); break;
                case 'Q': (x, y) = (n[2], n[3]); _steps.Add(('Q', n[0], n[1], x, y, 0, 0)); break;
                case 'C': (x, y) = (n[4], n[5]); _steps.Add(('C', n[0], n[1], n[2], n[3], x, y)); break;
                default: (x, y) = (n[0], n[1]); _steps.Add((command, x, y, 0, 0, 0, 0)); if (command == 'M') command = 'L'; break;
            }
        }

        bool Skip()
        {
            while (at < path.Length && (path[at] is ' ' or ',')) at++;
            return at < path.Length;
        }

        float Number()
        {
            Skip();
            var start = at;
            while (at < path.Length && (char.IsDigit(path[at]) || path[at] == '.' || (path[at] == '-' && at == start))) at++;
            return float.Parse(path.AsSpan(start, at - start));
        }
    }

    /// <summary>Paints along the outline, keeping the strongest coverage so joints stay clean.</summary>
    private sealed class Pen(byte[] mask, int width, int height, float half) : IOutlineSink
    {
        private float _x, _y, _startX, _startY;

        public void MoveTo(float x, float y) => (_startX, _startY) = (_x, _y) = (x, y);

        public void LineTo(float x, float y)
        {
            var left = Math.Max(0, (int)MathF.Floor(Math.Min(_x, x) - half - 1));
            var top = Math.Max(0, (int)MathF.Floor(Math.Min(_y, y) - half - 1));
            var right = Math.Min(width, (int)MathF.Ceiling(Math.Max(_x, x) + half + 1));
            var bottom = Math.Min(height, (int)MathF.Ceiling(Math.Max(_y, y) + half + 1));
            for (var row = top; row < bottom; row++)
            {
                for (var column = left; column < right; column++)
                {
                    var coverage = Surface.Coverage(half + 0.5f - Surface.Distance(column + 0.5f, row + 0.5f, _x, _y, x, y));
                    ref var cell = ref mask[(row * width) + column];
                    if (coverage > cell) cell = (byte)coverage;
                }
            }
            (_x, _y) = (x, y);
        }

        public void QuadTo(float cx, float cy, float x, float y)
        {
            float x0 = _x, y0 = _y;
            for (var i = 1; i <= 10; i++)
            {
                float t = i / 10f, u = 1 - t;
                LineTo((u * u * x0) + (2 * u * t * cx) + (t * t * x), (u * u * y0) + (2 * u * t * cy) + (t * t * y));
            }
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
            float x0 = _x, y0 = _y;
            for (var i = 1; i <= 14; i++)
            {
                float t = i / 14f, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
                LineTo((a * x0) + (b * c1x) + (c * c2x) + (d * x), (a * y0) + (b * c1y) + (c * c2y) + (d * y));
            }
        }

        public void Close() => LineTo(_startX, _startY);
    }
}
