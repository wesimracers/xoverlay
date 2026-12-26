using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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
    // private float[] _heights = [];  // 261226-153942 CLA
    private Pen.Way[] _way = [];  // 261226-153942 CLA
    private const int MostShapes = 2000;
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
    /// A curve through points from left to right as a round pen would draw it, as thick where it is steep as where it is flat. With a thickness of 0 everything below it is filled. No pixel is blended twice.
    /// </summary>
    /// <remarks>
    /// Above and below each place the pen reaches as far as the nearest points and lines allow: that is exact, and all that is guessed is a straight edge from one border of a column to the next. Where the curve is steep
    /// that would be seen while it glides, so there a column is looked at in four parts.
    /// </remarks>
    // public void Trace(Box box, ReadOnlySpan<byte> values, float thickness, Rgba color)  // 261226-134130 CLA
    public void Trace(Box box, ReadOnlySpan<CurvePoint> points, float thickness, Rgba color)  // 261226-153942 CLA
    {
        // var (count, source, isArea) = (Math.Min(values.Length, box.Width), Premultiply(color), thickness <= 0);  // 261226-153942 CLA
        var (source, isArea) = (Premultiply(color), thickness <= 0);  // 261226-153942 CLA
        // var (from, until) = (Math.Max(0, _clip.X - box.X), Math.Min(count, _clip.Right - box.X));  // 261226-153942 CLA
        var (x, until) = (Math.Max(box.X, _clip.X), Math.Min(box.Right, _clip.Right));  // 261226-153942 CLA
        // if (from >= until) return;  // 261226-153942 CLA
        if (x >= until || points.Length < 2) return;  // 261226-153942 CLA
        thickness = isArea ? 0 : Math.Clamp(thickness, 1, box.Height);
        // var half = thickness * 0.5f;  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // Span<float> reach = stackalloc float[Math.Min(32, (int)(half + 0.5f))];  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // for (var i = 0; i < reach.Length; i++) reach[i] = MathF.Sqrt(Math.Max(0, (half * half) - ((i + 0.5f) * (i + 0.5f))));  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // var beside = reach.Length + 1;  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // var needed = until - from + (2 * beside);  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // if (_heights.Length < needed) _heights = new float[needed];  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // var heights = _heights.AsSpan(0, needed);  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // for (var i = 0; i < needed; i++) heights[i] = box.Bottom - half - (values[Math.Clamp(from + i - beside, 0, count - 1)] * (box.Height - thickness) / 255f);  // 261226-134130 CLA
        // removed  261226-140050 CLA
        var pen = new Pen(this, box, points, thickness);
        (x, until) = (Math.Max(x, (int)MathF.Floor(pen.Left)), Math.Min(until, (int)MathF.Ceiling(pen.Right)));

        // var (top, bottom) = Between(heights, beside, half, reach);  // 261226-153942 CLA
        // removed  261226-140050 CLA
        Span<float> tops = stackalloc float[Slices + 1], bottoms = stackalloc float[Slices + 1];
        (tops[0], bottoms[0]) = pen.At(x);
        // for (var i = 0; i < until - from; i++)  // 261226-153942 CLA
        for (; x < until; x++)  // 261226-153942 CLA
        {
            // var x = box.X + from + i;  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // A foot on the ground does not move for seconds. Whole rows are many times quicker than one column after the other.
            // var same = i + 1;  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // while (same < needed && heights[same] == heights[i]) same++;  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // if (same - i - (2 * beside) is > 0 and var level)  // 261226-153942 CLA
            if (Math.Min(until - x, pen.Level(x)) is > 0 and var level)  // 261226-153942 CLA
            {
                // Level(x, level, heights[i] - half, isArea ? box.Bottom : heights[i] + half, source);  // 261226-153942 CLA
                Level(x, level, tops[0], isArea ? box.Bottom : bottoms[0], source);  // 261226-153942 CLA
                // i += level - 1;  // 261226-153942 CLA
                x += level - 1;  // 261226-153942 CLA
                // (top, bottom) = Between(heights, beside + i + 1, half, reach);  // 261226-153942 CLA
                // removed  261226-140050 CLA
                (tops[0], bottoms[0]) = pen.At(x + 1);
                continue;
            }
            // var (nextTop, nextBottom) = Between(heights, beside + i + 1, half, reach);  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // if (isArea) nextBottom = bottom = box.Bottom;  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // var (first, last) = ((int)MathF.Floor(Math.Min(top, nextTop)), (int)MathF.Ceiling(Math.Max(bottom, nextBottom)));  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // var (solid, end) = ((int)MathF.Ceiling(Math.Max(top, nextTop)), (int)MathF.Floor(Math.Min(bottom, nextBottom)));  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // if (end > solid) Column(x, solid, end, source);  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // else solid = end = last;  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // Smooth(first, solid);  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // Smooth(end, last);  // 261226-153942 CLA
            // removed  261226-140050 CLA
            var before = pen;
            // (top, bottom) = (nextTop, nextBottom);  // 261226-153942 CLA
            var (top, bottom) = pen.At(x + 1);  // 261226-153942 CLA
            // void Smooth(int from, int to)  // 261226-153942 CLA
            // removed  261226-140050 CLA
            if (before.IsFlat(x + 1)) Smooth(x, tops[0], top, isArea ? box.Bottom : bottoms[0], isArea ? box.Bottom : bottom, source);
            else
            {
                // to = Math.Min(to, _clip.Bottom);  // 261226-153942 CLA
                // removed  261226-140050 CLA
                // for (var y = Math.Max(from, _clip.Y); y < to; y++)  // 261226-153942 CLA
                // removed  261226-140050 CLA
                // {  // 261226-153942 CLA
                // removed  261226-140050 CLA
                    // var coverage = Coverage(Below(top, nextTop, y) - Below(bottom, nextBottom, y));  // 261226-153942 CLA
                    // removed  261226-153942 CLA
                    // if (coverage != 0) Plot(x, y, source, coverage);  // 261226-153942 CLA
                    // removed  261226-153942 CLA
                // }  // 261226-153942 CLA
                // removed  261226-140050 CLA
                for (var slice = 1; slice < Slices; slice++) (tops[slice], bottoms[slice]) = before.At(x + (slice / (float)Slices));
                (tops[Slices], bottoms[Slices]) = (top, bottom);
                if (isArea) bottoms.Fill(box.Bottom);
                Steep(x, tops, bottoms, source);
            }
            (tops[0], bottoms[0]) = (top, bottom);
        }
    }

    private const int Slices = 4;

    /// <summary>How far a round pen reaches up and down that goes along a curve. It is asked from left to right.</summary>
    private ref struct Pen
    {
        private readonly ReadOnlySpan<Way> _way;
        private readonly float _half, _square;
        private int _first;

        /// <summary>A point, and the straight line from it to the next one.</summary>
        /// <param name="Rise">Pixels down for each to the right.</param>
        /// <param name="Beside">So far beside it the pen touches this line at its upper edge, and as far on the other side at its lower one.</param>
        /// <param name="Above">So far above the line that is, and below.</param>
        internal readonly record struct Way(float X, float Y, float Rise, float Beside, float Above);

        public Pen(Surface surface, Box box, ReadOnlySpan<CurvePoint> points, float thickness)
        {
            (_half, _square) = (thickness / 2, thickness * thickness / 4);
            if (surface._way.Length < points.Length) surface._way = new Way[points.Length * 2];
            var way = surface._way.AsSpan(0, points.Length);
            var (count, high) = (0, (box.Height - thickness) / ushort.MaxValue);
            foreach (var point in points)
            {
                var (x, y) = (box.X + point.X, box.Bottom - _half - (point.Height * high));
                if (count > 0)
                {
                    ref var last = ref way[count - 1];
                    // Two at one place are a step. A line that goes straight up has no slope.
                    var across = Math.Max(x - last.X, 0.001f);
                    var rise = (y - last.Y) / across;
                    var longer = MathF.Sqrt(1 + (rise * rise));
                    last = last with { Rise = rise, Beside = rise * _half / longer, Above = _half * longer };
                }
                way[count++] = new Way(x, y, 0, 0, _half);
            }
            _way = way;
        }

        public readonly float Left => _way[0].X - _half;
        public readonly float Right => _way[^1].X + _half;

        /// <summary>Its upper and its lower edge at this place. Where it does not get to, the upper one lies below the lower one.</summary>
        public (float Top, float Bottom) At(float x)
        {
            var (from, to) = (x - _half, x + _half);
            while (_first + 1 < _way.Length && _way[_first + 1].X < from) _first++;
            var (top, bottom) = (float.MaxValue, float.MinValue);
            for (var i = _first; i < _way.Length; i++)
            {
                ref readonly var way = ref _way[i];
                if (way.X > to) break;
                if (way.X >= from)
                {
                    // Its round end.
                    var beside = way.X - x;
                    var reach = MathF.Sqrt(Math.Max(0, _square - (beside * beside)));
                    (top, bottom) = (Math.Min(top, way.Y - reach), Math.Max(bottom, way.Y + reach));
                }
                if (i + 1 == _way.Length) break;
                var (next, line) = (_way[i + 1].X, way.Y + ((x - way.X) * way.Rise));
                if (x - way.Beside is var high && high >= way.X && high <= next) top = Math.Min(top, line - way.Above);
                if (x + way.Beside is var low && low >= way.X && low <= next) bottom = Math.Max(bottom, line + way.Above);
            }
            return (top, bottom);
        }

        /// <summary>From the place that was asked for last up to this one nothing is steep: then the edges are as good as straight.</summary>
        public readonly bool IsFlat(float until)
        {
            const float steep = 1.5f;
            if (_first == 0 && _way[0].X > until - 1 - _half) return false;
            for (var i = _first; i + 1 < _way.Length && _way[i].X <= until + _half; i++)
                if (Math.Abs(_way[i].Rise) > steep) return false;
            return _way[^1].X >= until + _half;
        }

        /// <summary>For so many columns from here on nothing changes.</summary>
        public readonly int Level(int x)
        {
            var i = _first;
            if (_way[i].X > x - _half) return 0;
            while (i + 1 < _way.Length && _way[i + 1].Y == _way[i].Y) i++;
            return i == _first ? 0 : (int)MathF.Floor(_way[i].X - _half) - x;
        }
    }

    /// <summary>A column in which both edges are straight lines.</summary>
    private void Smooth(int x, float top, float nextTop, float bottom, float nextBottom, uint premultiplied)
    {
        if (top > bottom || nextTop > nextBottom) return;
        var (first, last) = ((int)MathF.Floor(Math.Min(top, nextTop)), (int)MathF.Ceiling(Math.Max(bottom, nextBottom)));
        // Only the edges are smooth. What lies between them is much in a filled area, and whole pixels are quick.
        var (solid, end) = ((int)MathF.Ceiling(Math.Max(top, nextTop)), (int)MathF.Floor(Math.Min(bottom, nextBottom)));
        if (end > solid) Column(x, solid, end, premultiplied);
        else solid = end = last;
        Edge(first, solid);
        Edge(end, last);

        void Edge(int from, int to)
        {
            to = Math.Min(to, _clip.Bottom);
            for (var y = Math.Max(from, _clip.Y); y < to; y++)
            {
                var coverage = Coverage(Below(top, nextTop, y) - Below(bottom, nextBottom, y));
                if (coverage != 0) Plot(x, y, premultiplied, coverage);
            }
        }
    }

    /// <summary>A column in four parts, each with straight edges.</summary>
    private void Steep(int x, ReadOnlySpan<float> tops, ReadOnlySpan<float> bottoms, uint premultiplied)
    {
        var (upper, lower, isThere) = (Edges.Of(tops), Edges.Of(bottoms), Vector128<float>.AllBitsSet);
        var (first, last, solid, end) = (float.MaxValue, float.MinValue, float.MinValue, float.MaxValue);
        for (var slice = 0; slice < Slices; slice++)
        {
            // The pen does not get to there.
            if (tops[slice] > bottoms[slice] || tops[slice + 1] > bottoms[slice + 1])
            {
                isThere = isThere.WithElement(slice, 0);
                (solid, end) = (float.MaxValue, float.MinValue);
                continue;
            }
            (first, last) = (Math.Min(first, upper.High[slice]), Math.Max(last, lower.Low[slice]));
            (solid, end) = (Math.Max(solid, upper.Low[slice]), Math.Min(end, lower.High[slice]));
        }
        if (first > last) return;
        var (from, to) = ((int)MathF.Floor(first), (int)MathF.Ceiling(last));
        var (full, open) = solid < end ? ((int)MathF.Ceiling(solid), (int)MathF.Floor(end)) : (to, to);
        if (open > full) Column(x, full, open, premultiplied);
        else full = open = to;
        Edge(from, full);
        Edge(open, to);

        void Edge(int from, int to)
        {
            (from, to) = (Math.Max(from, _clip.Y), Math.Min(to, _clip.Bottom));
            if (from >= to) return;
            var before = Vector128.Sum((upper.Above(from) - lower.Above(from)) & isThere);
            for (var y = from; y < to; y++)
            {
                var here = Vector128.Sum((upper.Above(y + 1) - lower.Above(y + 1)) & isThere);
                var coverage = Coverage((here - before) / Slices);
                if (coverage != 0) Plot(x, y, premultiplied, coverage);
                before = here;
            }
        }
    }

    /// <summary>The straight edges of the four parts of a column.</summary>
    /// <param name="High">Where each comes to its highest point, and to its lowest.</param>
    private readonly record struct Edges(Vector128<float> High, Vector128<float> Low, Vector128<float> Way, Vector128<float> Share)
    {
        public static Edges Of(ReadOnlySpan<float> edge)
        {
            var (left, right) = (Vector128.Create(edge[0], edge[1], edge[2], edge[3]), Vector128.Create(edge[1], edge[2], edge[3], edge[4]));
            var (high, low) = (Vector128.Min(left, right), Vector128.Max(left, right));
            var way = low - high;
            return new Edges(high, low, way, Vector128.Create(0.5f) / Vector128.Max(way, Vector128.Create(1e-6f)));
        }

        /// <summary>How much lies between the edge and this line below it.</summary>
        public Vector128<float> Above(int line)
        {
            var y = Vector128.Create((float)line);
            var inside = Vector128.Min(Vector128.Max(y - High, Vector128<float>.Zero), Way);
            return (inside * inside * Share) + Vector128.Max(y - Low, Vector128<float>.Zero);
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

    // private static (float Top, float Bottom) Between(ReadOnlySpan<float> heights, int column, float half, ReadOnlySpan<float> reach)  // 261226-153942 CLA
    // removed  261226-153942 CLA
    // {  // 261226-153942 CLA
    // removed  261226-153942 CLA
        // float left = heights[column - 1], right = heights[column], middle = (left + right) / 2;  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // var (top, bottom) = (middle - half, middle + half);  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // if (half == 0) return (top, bottom);  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // for (var i = 0; i < reach.Length; i++)  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // {  // 261226-140050 CLA
        // removed  261226-140050 CLA
            // (left, right) = (heights[column - 1 - i], heights[column + i]);  // 261226-153942 CLA
            // removed  261226-140050 CLA
            // (top, bottom) = (Math.Min(top, Math.Min(left, right) - reach[i]), Math.Max(bottom, Math.Max(left, right) + reach[i]));  // 261226-153942 CLA
            // removed  261226-140050 CLA
        // }  // 261226-140050 CLA
        // removed  261226-140050 CLA
        // var rest = Math.Min(1, half + 0.5f - reach.Length);  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // left += (heights[column - 1 - reach.Length] - left) * rest;  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // right += (heights[column + reach.Length] - right) * rest;  // 261226-153942 CLA
        // removed  261226-140050 CLA
        // return (Math.Min(top, Math.Min(left, right)), Math.Max(bottom, Math.Max(left, right)));  // 261226-153942 CLA
        // removed  261226-140050 CLA
    // }  // 261226-153942 CLA
    // removed  261226-153942 CLA
    /// <summary>How much of a pixel lies below an edge that comes in at this height at its left side and goes out at that one at its right side.</summary>
    private static float Below(float left, float right, int y)
    {
        var (high, low) = (Math.Min(left, right), Math.Max(left, right));
        return Above(y + 1) - Above(y);

        float Above(float line) => line <= high ? 0 : line >= low ? line - ((high + low) / 2) : (line - high) * (line - high) / (2 * (low - high));
    }

    /// <param name="shiftX">Moves it by a part of a pixel to the right, and below. Eighths: what lies between them nobody sees, and each place has a mask that is kept.</param>
    public void DrawShape(Box box, Shape shape, Rgba color, float turn, float shiftX = 0, float shiftY = 0)
    {
        var (width, height) = (box.Width, box.Height);
        (shiftX, shiftY) = (MathF.Round(shiftX * 8) / 8, MathF.Round(shiftY * 8) / 8);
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
            if (_shapes.TryGetValue(key, out var ready)) return ready;
            // Never so many in a window that stays as it is.
            if (_shapes.Count >= MostShapes) _shapes.Clear();
            Render(_shapes[key] = ready = new byte[needed]);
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
