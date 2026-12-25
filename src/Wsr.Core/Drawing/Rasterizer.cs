namespace Wsr.Core.Drawing;

/// <summary>Receives an outline.</summary>
public interface IOutlineSink
{
    void MoveTo(float x, float y);
    void LineTo(float x, float y);
    void QuadTo(float cx, float cy, float x, float y);
    void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y);
    void Close();
}

/// <summary>Curves as short straight lines.</summary>
internal static class Bends
{
    public static void Quad(IOutlineSink sink, int steps, float x0, float y0, float cx, float cy, float x, float y)
    {
        for (var i = 1; i <= steps; i++)
        {
            float t = i / (float)steps, u = 1 - t;
            sink.LineTo((u * u * x0) + (2 * u * t * cx) + (t * t * x), (u * u * y0) + (2 * u * t * cy) + (t * t * y));
        }
    }

    public static void Cubic(IOutlineSink sink, int steps, float x0, float y0, float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        for (var i = 1; i <= steps; i++)
        {
            float t = i / (float)steps, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            sink.LineTo((a * x0) + (b * c1x) + (c * c2x) + (d * x), (a * y0) + (b * c1y) + (c * c2y) + (d * y));
        }
    }
}

/// <summary>
/// Turns outlines into 8-bit coverage with exact area anti-aliasing. Each edge adds the signed area it covers to an
/// accumulation buffer; a running sum along the row then gives the coverage of every pixel. One instance per thread.
/// </summary>
public sealed class Rasterizer : IOutlineSink
{
    private float[] _cells = [];
    private int _width, _height;
    private float _startX, _startY, _x, _y;

    /// <summary>Starts a new shape on a canvas of this size.</summary>
    public void Begin(int width, int height)
    {
        _width = width;
        _height = height;
        var needed = ((width + 1) * height) + 1;
        if (_cells.Length < needed) _cells = new float[Math.Max(needed, 4096)];
        Array.Clear(_cells, 0, needed);
        _startX = _startY = _x = _y = 0;
    }

    public void MoveTo(float x, float y)
    {
        Close();
        _startX = _x = x;
        _startY = _y = y;
    }

    public void LineTo(float x, float y)
    {
        Edge(_x, _y, x, y);
        _x = x;
        _y = y;
    }

    public void QuadTo(float cx, float cy, float x, float y)
    {
        var bend = MathF.Abs(_x - (2 * cx) + x) + MathF.Abs(_y - (2 * cy) + y);
        Bends.Quad(this, Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(bend * 2f)), 1, 24), _x, _y, cx, cy, x, y);
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        var bend = MathF.Abs(_x - (2 * c1x) + c2x) + MathF.Abs(_y - (2 * c1y) + c2y) + MathF.Abs(c1x - (2 * c2x) + x) + MathF.Abs(c1y - (2 * c2y) + y);
        Bends.Cubic(this, Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(bend * 2.5f)), 1, 32), _x, _y, c1x, c1y, c2x, c2y, x, y);
    }

    public void Close()
    {
        if (_x != _startX || _y != _startY) LineTo(_startX, _startY);
    }

    /// <summary>Writes the coverage, one byte per pixel, rows one after another.</summary>
    public void End(Span<byte> coverage)
    {
        Close();
        var cell = 0;
        for (var y = 0; y < _height; y++)
        {
            var sum = 0f;
            var row = coverage.Slice(y * _width, _width);
            for (var x = 0; x < _width; x++)
            {
                sum += _cells[cell++];
                row[x] = (byte)((Math.Min(MathF.Abs(sum), 1f) * 255f) + 0.5f);
            }
            cell++;
        }
    }

    private void Edge(float x0, float y0, float x1, float y1)
    {
        if (y0 == y1) return;
        var direction = 1f;
        if (y0 > y1)
        {
            (x0, x1) = (x1, x0);
            (y0, y1) = (y1, y0);
            direction = -1f;
        }
        if (y1 <= 0 || y0 >= _height) return;
        var slope = (x1 - x0) / (y1 - y0);
        if (y0 < 0)
        {
            x0 -= y0 * slope;
            y0 = 0;
        }
        var lastRow = Math.Min(_height, (int)MathF.Ceiling(y1));
        var x = x0;
        for (var row = (int)y0; row < lastRow; row++)
        {
            var cells = _cells.AsSpan(row * (_width + 1), _width + 1);
            var dy = Math.Min(row + 1, y1) - Math.Max(row, y0);
            var next = x + (slope * dy);
            var area = direction * dy;
            var left = Math.Clamp(Math.Min(x, next), 0, _width);
            var right = Math.Clamp(Math.Max(x, next), 0, _width);
            var first = (int)left;
            var last = (int)MathF.Ceiling(right);
            if (last <= first + 1)
            {
                var middle = ((left + right) * 0.5f) - first;
                cells[first] += area * (1 - middle);
                if (first < _width) cells[first + 1] += area * middle;
            }
            else
            {
                var perPixel = 1f / (right - left);
                var inFirst = 1 - (left - first);
                var a0 = 0.5f * perPixel * inFirst * inFirst;
                var inLast = right - last + 1;
                var aLast = 0.5f * perPixel * inLast * inLast;
                cells[first] += area * a0;
                if (last == first + 2)
                {
                    cells[first + 1] += area * (1 - a0 - aLast);
                }
                else
                {
                    var a1 = perPixel * (1.5f - (left - first));
                    cells[first + 1] += area * (a1 - a0);
                    for (var i = first + 2; i < last - 1; i++) cells[i] += area * perPixel;
                    var a2 = a1 + ((last - first - 3) * perPixel);
                    cells[last - 1] += area * (1 - a2 - aLast);
                }
                cells[last] += area * aLast;
            }
            x = next;
        }
    }
}
