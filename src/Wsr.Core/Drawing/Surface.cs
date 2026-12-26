using System.Runtime.InteropServices;

namespace Wsr.Core.Drawing;

/// <summary>
/// A block of 32-bit pixels (premultiplied 0xAARRGGBB, top row first) with the few drawing operations the app needs.
/// All drawing is done by the CPU. The pixels may belong to a Windows bitmap or to memory owned by this object.
/// Not thread-safe.
/// </summary>
public sealed unsafe class Surface : IDisposable
{
    private readonly Rasterizer _rasterizer = new();
    private byte[] _mask = new byte[1024];
    private float[] _heights = [];
    /// <summary>Icons that are not turned, ready to use: drawing one from its path costs as much as five numbers. What glides has one for every part of a pixel by which it is moved.</summary>
    private readonly Dictionary<(Shape Shape, int Width, int Height, float ShiftX, float ShiftY), byte[]> _shapes = [];
    /// <summary>The last few that are turned: a steering wheel stands still on every straight, and is painted with everything that moves around it.</summary>
    private readonly (Shape? Shape, int Width, int Height, float ShiftX, float ShiftY, float Turn, byte[] Mask)[] _turned = new (Shape?, int, int, float, float, float, byte[])[4];
    private int _nextTurned;
    private void* _owned;
    private Box _clip;

    public Surface(int width, int height)
    {
        _owned = NativeMemory.AllocZeroed((nuint)Math.Max(1, (long)width * height), sizeof(uint));
        Attach((uint*)_owned, width, height, width);
    }

    /// <summary>Draws into memory that somebody else owns.</summary>
    public Surface(uint* pixels, int width, int height, int stride) => Attach(pixels, width, height, stride);

    public uint* Pixels { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Pixels from one row to the next.</summary>
    public int Stride { get; private set; }
    public Box Bounds => new(0, 0, Width, Height);

    public Box Clip
    {
        get => _clip;
        set => _clip = value.Intersect(Bounds);
    }

    private void Attach(uint* pixels, int width, int height, int stride)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Stride = stride;
        _clip = Bounds;
    }

    public ReadOnlySpan<uint> Row(int y) => new(Pixels + ((long)y * Stride), Width);

    /// <summary>Replaces pixels, including their transparency.</summary>
    public void Erase(Box box, Rgba color)
    {
        box = box.Intersect(_clip);
        var value = Premultiply(color);
        for (var y = box.Y; y < box.Bottom; y++) new Span<uint>(Pixels + ((long)y * Stride) + box.X, Math.Max(0, box.Width)).Fill(value);
    }

    /// <summary>Takes over the pixels of a picture of the same size.</summary>
    public void Copy(Surface from, Box area)
    {
        area = area.Intersect(_clip);
        for (var y = area.Y; y < area.Bottom; y++) from.Row(y).Slice(area.X, area.Width).CopyTo(new Span<uint>(Pixels + ((long)y * Stride) + area.X, area.Width));
    }

    /// <summary>The whole picture goes back to four tenths of its strength. What is transparent stays so.</summary>
    public void Dim()
    {
        const uint keep = 102, odd = 0x00FF00FF;
        for (var y = 0; y < Height; y++)
            foreach (ref var pixel in new Span<uint>(Pixels + ((long)y * Stride), Width))
                pixel = ((((pixel & odd) * keep) >> 8) & odd) | (((pixel >> 8) & odd) * keep & ~odd);
    }

    public void Fill(Box box, Rgba color)
    {
        if (color.A == 255)
        {
            Erase(box, color);
            return;
        }
        if (color.A == 0) return;
        box = box.Intersect(_clip);
        var source = Premultiply(color);
        var keep = 255u - color.A;
        for (var y = box.Y; y < box.Bottom; y++)
        {
            var row = Pixels + ((long)y * Stride);
            for (var x = box.X; x < box.Right; x++) row[x] = source + Scale(row[x], keep);
        }
    }

    /// <summary>A box that lies a part of a pixel farther to the right and below: its edges are as strong as they cover their pixels.</summary>
    public void FillShifted(Box box, float shiftX, float shiftY, Rgba color)
    {
        var strength = color.A / 255f;
        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 3; x++)
            {
                var part = Box.FromEdges(box.X + (x switch { 0 => 0, 1 => 1, _ => box.Width }), box.Y + (y switch { 0 => 0, 1 => 1, _ => box.Height }),
                    box.X + (x switch { 0 => 1, 1 => box.Width, _ => box.Width + 1 }), box.Y + (y switch { 0 => 1, 1 => box.Height, _ => box.Height + 1 }));
                Fill(part, color.WithAlpha(strength * (x switch { 0 => 1 - shiftX, 1 => 1, _ => shiftX }) * (y switch { 0 => 1 - shiftY, 1 => 1, _ => shiftY })));
            }
        }
    }

    public void FillRound(Box box, float radius, Rgba color)
    {
        if (box.IsEmpty || color.A == 0) return;
        radius = Math.Min(radius, Math.Min(box.Width, box.Height) * 0.5f);
        var corner = (int)MathF.Ceiling(radius);
        if (corner <= 0)
        {
            Fill(box, color);
            return;
        }
        Fill(Box.FromEdges(box.X, box.Y + corner, box.Right, box.Bottom - corner), color);
        Fill(Box.FromEdges(box.X + corner, box.Y, box.Right - corner, box.Y + corner), color);
        // Half circles at both ends of an odd height share its middle row, and the piece above has painted it.
        Fill(Box.FromEdges(box.X + corner, Math.Max(box.Y + corner, box.Bottom - corner), box.Right - corner, box.Bottom), color);
        var source = Premultiply(color);
        for (var y = 0; y < corner; y++)
        {
            for (var x = 0; x < corner; x++)
            {
                var coverage = CornerCoverage(x, y, radius);
                if (coverage != 0) PlotCorners(box, x, y, source, coverage);
            }
        }
    }

    public void StrokeRound(Box box, float radius, int thickness, Rgba color)
    {
        if (box.IsEmpty || color.A == 0 || thickness <= 0) return;
        if (thickness * 2 >= Math.Min(box.Width, box.Height))
        {
            FillRound(box, radius, color);
            return;
        }
        radius = Math.Min(radius, Math.Min(box.Width, box.Height) * 0.5f);
        var corner = Math.Max((int)MathF.Ceiling(radius), thickness);
        Fill(Box.FromEdges(box.X + corner, box.Y, box.Right - corner, box.Y + thickness), color);
        Fill(Box.FromEdges(box.X + corner, box.Bottom - thickness, box.Right - corner, box.Bottom), color);
        Fill(Box.FromEdges(box.X, box.Y + corner, box.X + thickness, box.Bottom - corner), color);
        Fill(Box.FromEdges(box.Right - thickness, box.Y + corner, box.Right, box.Bottom - corner), color);
        var source = Premultiply(color);
        var inner = Math.Max(0, radius - thickness);
        for (var y = 0; y < corner; y++)
        {
            for (var x = 0; x < corner; x++)
            {
                var coverage = CornerCoverage(x, y, radius);
                if (x >= thickness && y >= thickness) coverage -= Math.Min(coverage, CornerCoverage(x - thickness, y - thickness, inner));
                if (coverage != 0) PlotCorners(box, x, y, source, coverage);
            }
        }
    }

    /// <summary>A straight line with round ends.</summary>
    public void Line(float x0, float y0, float x1, float y1, float thickness, Rgba color)
    {
        var half = thickness * 0.5f;
        var area = Box.FromEdges((int)MathF.Floor(Math.Min(x0, x1) - half - 1), (int)MathF.Floor(Math.Min(y0, y1) - half - 1),
            (int)MathF.Ceiling(Math.Max(x0, x1) + half + 1), (int)MathF.Ceiling(Math.Max(y0, y1) + half + 1)).Intersect(_clip);
        var source = Premultiply(color);
        // A long slanted line has a large box that is nearly empty: in every row only the pixels beside it are looked at.
        var (dx, dy) = (x1 - x0, y1 - y0);
        var reach = (half + 0.5f) * MathF.Sqrt((dx * dx) + (dy * dy)) / MathF.Abs(dy);
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var (from, to) = (area.X, area.Right);
            if (MathF.Abs(dy) > 0.01f)
            {
                var middle = x0 + ((y + 0.5f - y0) * dx / dy);
                (from, to) = ((int)Math.Max(from, middle - reach - 0.5f), (int)Math.Min(to, middle + reach + 0.5f));
            }
            // It has no dents: what lies in a row between two whole pixels is whole too, and only the edges need the slow way.
            while (from < to && !IsWhole(from, y)) from++;
            while (to > from && !IsWhole(to - 1, y)) to--;
            Fill(new Box(from, y, to - from, 1), color);
        }

        bool IsWhole(int x, int y)
        {
            var coverage = Coverage(half + 0.5f - Distance(x + 0.5f, y + 0.5f, x0, y0, x1, y1));
            if (coverage is > 0 and < 255) Plot(x, y, source, coverage);
            return coverage == 255;
        }
    }

    /// <summary>A line through many points. Every pixel gets the most that any piece of it covers, so where two pieces meet nothing is painted twice.</summary>
    /// <param name="points">x and y in turn, counted from <paramref name="x"/> and <paramref name="y"/>.</param>
    /// <param name="box">Where all of it lies.</param>
    public void Path(ReadOnlySpan<float> points, float x, float y, Box box, float thickness, Rgba color)
    {
        var area = box.Intersect(_clip);
        if (area.IsEmpty) return;
        if (_mask.Length < area.Area) _mask = new byte[area.Area];
        var mask = _mask.AsSpan(0, (int)area.Area);
        mask.Clear();
        var half = thickness * 0.5f;
        for (var i = 2; i < points.Length; i += 2)
        {
            float x0 = points[i - 2] + x, y0 = points[i - 1] + y, x1 = points[i] + x, y1 = points[i + 1] + y;
            var piece = Box.FromEdges((int)MathF.Floor(Math.Min(x0, x1) - half - 1), (int)MathF.Floor(Math.Min(y0, y1) - half - 1),
                (int)MathF.Ceiling(Math.Max(x0, x1) + half + 1), (int)MathF.Ceiling(Math.Max(y0, y1) + half + 1)).Intersect(area);
            for (var row = piece.Y; row < piece.Bottom; row++)
            {
                var line = mask.Slice(((row - area.Y) * area.Width) + piece.X - area.X, piece.Width);
                for (var column = 0; column < line.Length; column++)
                    if (line[column] < 255) line[column] = Math.Max(line[column], (byte)Coverage(half + 0.5f - Distance(piece.X + column + 0.5f, row + 0.5f, x0, y0, x1, y1)));
            }
        }
        BlendMask(area.X, area.Y, mask, area.Width, area.Height, area.Width, color, null);
    }

    /// <summary>
    /// A curve with one value per pixel column, 0 at the bottom and 65535 at the top of the box, newest value at the right, as a round pen would draw it: as thick where it is steep as where it is flat.
    /// With a thickness of 0 everything below it is filled. No pixel is blended twice.
    /// </summary>
    // public void Trace(Box box, ReadOnlySpan<byte> values, float thickness, Rgba color)  // 261226-134130 CLA
    public void Trace(Box box, ReadOnlySpan<ushort> values, float thickness, Rgba color)  // 261226-134130 CLA
    {
        var (count, source, isArea) = (Math.Min(values.Length, box.Width), Premultiply(color), thickness <= 0);
        var (from, until) = (Math.Max(0, _clip.X - box.X), Math.Min(count, _clip.Right - box.X));
        if (from >= until) return;
        thickness = isArea ? 0 : Math.Clamp(thickness, 1, box.Height);
        var half = thickness * 0.5f;
        // How far the pen reaches up and down while its middle is half a pixel away, one and a half, and so on.
        Span<float> reach = stackalloc float[Math.Min(32, (int)(half + 0.5f))];
        for (var i = 0; i < reach.Length; i++) reach[i] = MathF.Sqrt(Math.Max(0, (half * half) - ((i + 0.5f) * (i + 0.5f))));
        var beside = reach.Length + 1;
        var needed = until - from + (2 * beside);
        if (_heights.Length < needed) _heights = new float[needed];
        var heights = _heights.AsSpan(0, needed);
        // for (var i = 0; i < needed; i++) heights[i] = box.Bottom - half - (values[Math.Clamp(from + i - beside, 0, count - 1)] * (box.Height - thickness) / 255f);  // 261226-134130 CLA
        for (var i = 0; i < needed; i++) heights[i] = box.Bottom - half - (values[Math.Clamp(from + i - beside, 0, count - 1)] * (box.Height - thickness) / ushort.MaxValue);  // 261226-134130 CLA

        // Between two columns the pen reaches from here to there, and within one both edges are straight lines.
        var (top, bottom) = Between(heights, beside, half, reach);
        for (var i = 0; i < until - from; i++)
        {
            var x = box.X + from + i;
            // A foot on the ground does not move for seconds. Whole rows are many times quicker than one column after the other.
            var same = i + 1;
            while (same < needed && heights[same] == heights[i]) same++;
            if (same - i - (2 * beside) is > 0 and var level)
            {
                Level(x, level, heights[i] - half, isArea ? box.Bottom : heights[i] + half, source);
                i += level - 1;
                (top, bottom) = Between(heights, beside + i + 1, half, reach);
                continue;
            }
            var (nextTop, nextBottom) = Between(heights, beside + i + 1, half, reach);
            if (isArea) nextBottom = bottom = box.Bottom;
            var (first, last) = ((int)MathF.Floor(Math.Min(top, nextTop)), (int)MathF.Ceiling(Math.Max(bottom, nextBottom)));
            // Only the edges are smooth. What lies between them is much in a filled area, and whole pixels are quick.
            var (solid, end) = ((int)MathF.Ceiling(Math.Max(top, nextTop)), (int)MathF.Floor(Math.Min(bottom, nextBottom)));
            if (end > solid) Column(x, solid, end, source);
            else solid = end = last;
            Smooth(first, solid);
            Smooth(end, last);
            (top, bottom) = (nextTop, nextBottom);

            void Smooth(int from, int to)
            {
                to = Math.Min(to, _clip.Bottom);
                for (var y = Math.Max(from, _clip.Y); y < to; y++)
                {
                    var coverage = Coverage(Below(top, nextTop, y) - Below(bottom, nextBottom, y));
                    if (coverage != 0) Plot(x, y, source, coverage);
                }
            }
        }
    }

    /// <summary>A box whose upper and lower edge may lie within a pixel. The caller has looked whether its columns are visible.</summary>
    private void Level(int x, int width, float top, float bottom, uint premultiplied)
    {
        var until = Math.Min((int)MathF.Ceiling(bottom), _clip.Bottom);
        for (var y = Math.Max((int)MathF.Floor(top), _clip.Y); y < until; y++)
        {
            var source = Scale(premultiplied, Coverage(Math.Min(bottom, y + 1) - Math.Max(top, y)));
            var row = new Span<uint>(Pixels + ((long)y * Stride) + x, width);
            var keep = 255 - (source >> 24);
            if (keep == 0) row.Fill(source);
            else
                foreach (ref var pixel in row) pixel = source + Scale(pixel, keep);
        }
    }

    /// <summary>The highest and the lowest point that a round pen reaches between this column and the one before it.</summary>
    private static (float Top, float Bottom) Between(ReadOnlySpan<float> heights, int column, float half, ReadOnlySpan<float> reach)
    {
        float left = heights[column - 1], right = heights[column], middle = (left + right) / 2;
        var (top, bottom) = (middle - half, middle + half);
        if (half == 0) return (top, bottom);
        for (var i = 0; i < reach.Length; i++)
        {
            (left, right) = (heights[column - 1 - i], heights[column + i]);
            (top, bottom) = (Math.Min(top, Math.Min(left, right) - reach[i]), Math.Max(bottom, Math.Max(left, right) + reach[i]));
        }
        // Its two ends lie between the last one of these columns and the next.
        var rest = Math.Min(1, half + 0.5f - reach.Length);
        left += (heights[column - 1 - reach.Length] - left) * rest;
        right += (heights[column + reach.Length] - right) * rest;
        return (Math.Min(top, Math.Min(left, right)), Math.Max(bottom, Math.Max(left, right)));
    }

    /// <summary>How much of a pixel lies below an edge that comes in at this height at its left side and goes out at that one at its right side.</summary>
    private static float Below(float left, float right, int y)
    {
        var (high, low) = (Math.Min(left, right), Math.Max(left, right));
        return Above(y + 1) - Above(y);

        float Above(float line) => line <= high ? 0 : line >= low ? line - ((high + low) / 2) : (line - high) * (line - high) / (2 * (low - high));
    }

    /// <param name="shiftX">Moves it by a part of a pixel to the right, and below.</param>
    public void DrawShape(Box box, Shape shape, Rgba color, float turn, float shiftX = 0, float shiftY = 0)
    {
        var (width, height) = (box.Width, box.Height);
        if (shiftX + shiftY > 0) box = box with { Width = width + 1, Height = height + 1 };
        if (width <= 0 || height <= 0 || !box.Overlaps(_clip)) return;
        var needed = box.Width * box.Height;
        // var key = (shape, width, height, shiftX, shiftY);  // 261226-140050 CLA
        // removed  261226-140050 CLA
        // if (turn != 0 || !_shapes.TryGetValue(key, out var mask))  // 261226-140050 CLA
        // removed  261226-140050 CLA
        // {  // 261226-140050 CLA
        // removed  261226-140050 CLA
            // if (turn == 0) _shapes[key] = mask = new byte[needed];  // 261226-140050 CLA
            // removed  261226-140050 CLA
            // else  // 261226-140050 CLA
            // removed  261226-140050 CLA
            // {  // 261226-140050 CLA
            // removed  261226-140050 CLA
                // if (_mask.Length < needed) _mask = new byte[needed];  // 261226-140050 CLA
                // removed  261226-140050 CLA
                // mask = _mask;  // 261226-140050 CLA
                // removed  261226-140050 CLA
            // }  // 261226-140050 CLA
            // removed  261226-140050 CLA
            // shape.Render(_rasterizer, mask, box.Width, box.Height, turn, Math.Min(width, height), (width * 0.5f) + shiftX, (height * 0.5f) + shiftY);  // 261226-140050 CLA
            // removed  261226-140050 CLA
        // }  // 261226-140050 CLA
        // removed  261226-140050 CLA
        var mask = turn == 0 ? Straight() : Turned();
        BlendMask(box.X, box.Y, mask.AsSpan(0, needed), box.Width, box.Height, box.Width, color, null);

        byte[] Straight()
        {
            var key = (shape, width, height, shiftX, shiftY);
            if (!_shapes.TryGetValue(key, out var ready)) Render(_shapes[key] = ready = new byte[needed]);
            return ready;
        }

        byte[] Turned()
        {
            foreach (var one in _turned)
                if (one.Shape == shape && one.Turn == turn && (one.Width, one.Height, one.ShiftX, one.ShiftY) == (width, height, shiftX, shiftY)) return one.Mask;
            // The oldest one makes room, and its memory is used again.
            ref var place = ref _turned[_nextTurned++ % _turned.Length];
            var fresh = place.Mask is { } old && old.Length >= needed ? old : new byte[needed];
            place = (shape, width, height, shiftX, shiftY, turn, fresh);
            Render(fresh);
            return fresh;
        }

        void Render(byte[] into) => shape.Render(_rasterizer, into, box.Width, box.Height, turn, Math.Min(width, height), (width * 0.5f) + shiftX, (height * 0.5f) + shiftY);
    }

    /// <summary>Lays a coverage mask in one colour over the picture.</summary>
    public void BlendMask(int left, int top, ReadOnlySpan<byte> mask, int width, int height, int maskStride, Rgba color, byte[]? curve)
    {
        var area = new Box(left, top, width, height).Intersect(_clip);
        if (area.IsEmpty) return;
        var opaque = Premultiply(color.WithAlpha(1f));
        uint alpha = color.A;
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var row = Pixels + ((long)y * Stride);
            var line = mask.Slice(((y - top) * maskStride) + area.X - left, area.Width);
            for (var i = 0; i < line.Length; i++)
            {
                uint coverage = line[i];
                if (coverage == 0) continue;
                if (curve is not null) coverage = curve[coverage];
                if (alpha != 255) coverage = Div255(coverage * alpha);
                var target = row + area.X + i;
                *target = coverage == 255 ? opaque : Scale(opaque, coverage) + Scale(*target, 255 - coverage);
            }
        }
    }

    /// <summary>The same pixel in all four corners. In a box of odd size the middle row or column belongs to both sides and is painted once.</summary>
    private void PlotCorners(Box box, int x, int y, uint source, uint coverage)
    {
        int left = box.X + x, right = box.Right - 1 - x, top = box.Y + y, bottom = box.Bottom - 1 - y;
        Plot(left, top, source, coverage);
        if (right != left) Plot(right, top, source, coverage);
        if (bottom == top) return;
        Plot(left, bottom, source, coverage);
        if (right != left) Plot(right, bottom, source, coverage);
    }

    /// <summary>Whole pixels one below the other. The caller has looked whether the column is visible.</summary>
    private void Column(int x, int from, int until, uint premultiplied)
    {
        (from, until) = (Math.Max(from, _clip.Y), Math.Min(until, _clip.Bottom));
        var target = Pixels + ((long)from * Stride) + x;
        var keep = 255 - (premultiplied >> 24);
        if (keep == 0)
            for (; from < until; from++, target += Stride) *target = premultiplied;
        else
            for (; from < until; from++, target += Stride) *target = premultiplied + Scale(*target, keep);
    }

    private void Plot(int x, int y, uint premultiplied, uint coverage)
    {
        if (!_clip.Contains(x, y)) return;
        var target = Pixels + ((long)y * Stride) + x;
        var source = coverage == 255 ? premultiplied : Scale(premultiplied, coverage);
        *target = source + Scale(*target, 255 - (source >> 24));
    }

    internal static float Distance(float px, float py, float x0, float y0, float x1, float y1)
    {
        float dx = x1 - x0, dy = y1 - y0, length = (dx * dx) + (dy * dy);
        var t = length <= 0 ? 0 : Math.Clamp((((px - x0) * dx) + ((py - y0) * dy)) / length, 0f, 1f);
        float ox = px - x0 - (t * dx), oy = py - y0 - (t * dy);
        return MathF.Sqrt((ox * ox) + (oy * oy));
    }

    private static uint CornerCoverage(int x, int y, float radius)
    {
        float dx = radius - x - 0.5f, dy = radius - y - 0.5f;
        return dx <= 0 || dy <= 0 ? 255 : Coverage(radius - MathF.Sqrt((dx * dx) + (dy * dy)) + 0.5f);
    }

    internal static uint Coverage(float amount) => (uint)(Math.Clamp(amount, 0f, 1f) * 255f + 0.5f);

    private static uint Div255(uint value) => (value + 128 + ((value + 128) >> 8)) >> 8;

    /// <summary>Multiplies all four channels by factor/255, two at a time.</summary>
    private static uint Scale(uint pixel, uint factor)
    {
        var even = ((pixel & 0x00FF00FF) * factor) + 0x00800080;
        even = ((even + ((even >> 8) & 0x00FF00FF)) >> 8) & 0x00FF00FF;
        var odd = (((pixel >> 8) & 0x00FF00FF) * factor) + 0x00800080;
        odd = (odd + ((odd >> 8) & 0x00FF00FF)) & 0xFF00FF00;
        return even | odd;
    }

    private static uint Premultiply(Rgba color) => color.A == 255 ? color.Value : Scale(color.Value | 0xFF000000, color.A);

    public void Dispose()
    {
        if (_owned != null) NativeMemory.Free(_owned);
        _owned = null;
        Pixels = null;
        Width = Height = 0;
        _clip = default;
    }
}
