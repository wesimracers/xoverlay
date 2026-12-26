using System.Runtime.InteropServices;

namespace Wsr.Core.Drawing;

public enum DrawKind : byte { Fill, Stroke, Text, Shape, Line, Trace, Path }

/// <summary>One thing to draw. Everything it needs is in here or in the pools of its list, so two lists can be compared.</summary>
[StructLayout(LayoutKind.Auto)]
public struct DrawCommand
{
    public DrawKind Kind;
    public TextAlign Align;
    /// <summary>Where it is drawn.</summary>
    public Box Box;
    /// <summary>The part of it that is visible.</summary>
    public Box Clip;
    public Rgba Color;
    /// <summary>Corner radius, line thickness or shape turn, depending on the kind.</summary>
    public float Size;
    public int Thickness;
    /// <summary>Font id or shape id.</summary>
    public int Resource;
    /// <summary>Text, trace values or points in the pools of the list.</summary>
    public int Start, Length;
    /// <summary>The ends of a line; where the points of a path are counted from; the part of a pixel by which a shape, a text or a square fill is moved, see <see cref="DisplayList.Shift"/>.</summary>
    public float X0, Y0, X1, Y1;
    public ulong Hash;

    internal static bool CanShift(DrawKind kind) => kind is DrawKind.Shape or DrawKind.Text or DrawKind.Fill;

    internal readonly bool IsShifted => CanShift(Kind) && X0 + Y0 > 0;

    /// <summary>All pixels it can touch. What is moved by a part of a pixel reaches into the next one.</summary>
    internal readonly Box Reach => IsShifted ? Box with { Width = Box.Width + 1, Height = Box.Height + 1 } : Box;
}

/// <summary>
/// The full picture of one window as a list of commands. An overlay writes the whole list every time; comparing it with
/// the previous one tells which few rectangles really changed. No allocation once the pools have grown.
/// </summary>
public sealed class DisplayList
{
    private DrawCommand[] _commands = new DrawCommand[64];
    private char[] _text = new char[512];
    private byte[] _values = new byte[256];
    private int _textUsed, _valuesUsed;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public Rgba Background { get; private set; }
    public int Count { get; private set; }
    /// <summary>Everything added from now on is only visible inside this area.</summary>
    public Box Clip { get; set; }
    /// <summary>Shapes, texts and square fills added from now on lie this part of a pixel farther to the right and below: whatever glides would jump from pixel to pixel without it. From 0 to just under 1.</summary>
    public (float X, float Y) Shift { get; set; }
    /// <summary>So many of the first commands stand still, see <see cref="StandStill"/>.</summary>
    public int Still { get; private set; }
    /// <summary>Another number when what stands still looks different.</summary>
    internal ulong StillHash { get; private set; }
    public ReadOnlySpan<DrawCommand> Commands => _commands.AsSpan(0, Count);

    public ReadOnlySpan<char> TextOf(in DrawCommand command) => _text.AsSpan(command.Start, command.Length);

    /// <summary>From left to right.</summary>
    // public ReadOnlySpan<byte> ValuesOf(in DrawCommand command) => _values.AsSpan(command.Start, command.Length);  // 261226-134130 CLA
    public ReadOnlySpan<CurvePoint> CurveOf(in DrawCommand command) => MemoryMarshal.Cast<byte, CurvePoint>(BytesOf(command));  // 261226-153942 CLA

    /// <summary>x and y in turn, counted from X0 and Y0 of the command.</summary>
    // public ReadOnlySpan<float> PointsOf(in DrawCommand command) => MemoryMarshal.Cast<byte, float>(ValuesOf(command));  // 261226-134130 CLA
    public ReadOnlySpan<float> PointsOf(in DrawCommand command) => MemoryMarshal.Cast<byte, float>(BytesOf(command));  // 261226-134130 CLA

    private ReadOnlySpan<byte> BytesOf(in DrawCommand command) => _values.AsSpan(command.Start, command.Length);

    public void Begin(int width, int height, Rgba background)
    {
        Width = width;
        Height = height;
        Background = background;
        Count = _textUsed = _valuesUsed = Still = 0;
        Clip = new Box(0, 0, width, height);
        Shift = default;
    }

    /// <summary>
    /// What has been written so far is the ground on which the rest moves, and rarely looks different. A painter with a <see cref="Backdrop"/> keeps it ready as pixels, so
    /// what is written from now on costs only itself. Everybody else sees one list as always.
    /// </summary>
    public void StandStill()
    {
        (Still, StillHash) = (Count, Background.Value);
        foreach (ref readonly var command in Commands) StillHash = Stir(StillHash, command.Hash);
    }

    /// <summary>Both are something that moves over the same ground.</summary>
    public bool StandsOnSame(DisplayList other) => Still > 0 && Still == other.Still && StillHash == other.StillHash && Width == other.Width && Height == other.Height;

    /// <summary>Keeps a place for a rectangle whose size is only known later: the card behind the rows written next.</summary>
    public int FillLater()
    {
        Seal(ref Add(DrawKind.Fill, default, default));
        return Count - 1;
    }

    public void Complete(int place, Box box, Rgba color, float radius)
    {
        ref var command = ref _commands[place];
        command.Box = box;
        command.Color = color;
        command.Size = radius;
        Seal(ref command);
    }

    /// <summary>Puts another picture into this one.</summary>
    public void Include(DisplayList other, int x, int y)
    {
        // var frame = new Box(x, y, other.Width, other.Height);  // 261226-160929 CLA
        Fill(new Box(x, y, other.Width, other.Height), other.Background);  // 261226-160929 CLA
        // Fill(frame, other.Background);  // 261226-160929 CLA
        // removed  261226-153942 CLA
        Include(other, x, y, 0, other.Count);
    }

    /// <summary>Only what stands still in the other one, or only what moves over that: then all of it can be the ground or the rest of this one too, see <see cref="StandStill"/>.</summary>
    public void Include(DisplayList other, int x, int y, bool still) => Include(other, x, y, still ? 0 : other.Still, still ? other.Still : other.Count);

    private void Include(DisplayList other, int x, int y, int from, int to)
    {
        var clip = Clip;
        // foreach (ref readonly var command in other.Commands)  // 261226-160929 CLA
        foreach (ref readonly var command in other.Commands[from..to])  // 261226-160929 CLA
        {
            Clip = clip.Intersect(command.Clip.Offset(x, y));
            Shift = command.IsShifted ? (command.X0, command.Y0) : default;
            var box = command.Box.Offset(x, y);
            switch (command.Kind)
            {
                case DrawKind.Fill: Fill(box, command.Color, command.Size); break;
                case DrawKind.Stroke: Stroke(box, command.Color, command.Thickness, command.Size); break;
                case DrawKind.Text: Text(box, other.TextOf(command), command.Resource, command.Color, command.Align); break;
                case DrawKind.Shape: Shape(box, command.Resource, command.Color, command.Size); break;
                // case DrawKind.Trace: Trace(box, other.ValuesOf(command), command.Size, command.Color); break;  // 261226-153942 CLA
                case DrawKind.Trace: Trace(box, other.CurveOf(command), command.Size, command.Color); break;  // 261226-153942 CLA
                case DrawKind.Line: Line(command.X0 + x, command.Y0 + y, command.X1 + x, command.Y1 + y, command.Size, command.Color); break;
                case DrawKind.Path: Path(other.PointsOf(command), command.Size, command.Color, command.X0 + x, command.Y0 + y); break;
            }
        }
        (Clip, Shift) = (clip, default);
    }

    public void Fill(Box box, Rgba color, float radius = 0)
    {
        if (box.IsEmpty || color.A == 0) return;
        ref var command = ref Add(DrawKind.Fill, box, color);
        command.Size = radius;
        Seal(ref command);
    }

    public void Stroke(Box box, Rgba color, int thickness = 1, float radius = 0)
    {
        if (box.IsEmpty || color.A == 0) return;
        ref var command = ref Add(DrawKind.Stroke, box, color);
        command.Size = radius;
        command.Thickness = thickness;
        Seal(ref command);
    }

    /// <summary>One line of text, centred on its capitals from top to bottom and cut off with an ellipsis when too long.</summary>
    public void Text(Box box, ReadOnlySpan<char> text, SizedFont font, Rgba color, TextAlign align = TextAlign.Left) => Text(box, text, font.Id, color, align);

    private void Text(Box box, ReadOnlySpan<char> text, int font, Rgba color, TextAlign align)
    {
        if (box.IsEmpty || text.IsEmpty || color.A == 0) return;
        if (_textUsed + text.Length > _text.Length) Array.Resize(ref _text, Math.Max(_text.Length * 2, _textUsed + text.Length));
        text.CopyTo(_text.AsSpan(_textUsed));
        ref var command = ref Add(DrawKind.Text, box, color);
        command.Align = align;
        command.Resource = font;
        command.Start = _textUsed;
        command.Length = text.Length;
        _textUsed += text.Length;
        Seal(ref command, MemoryMarshal.AsBytes(text));
    }

    public void Shape(Box box, int shape, Rgba color, float turn = 0)
    {
        if (box.IsEmpty || color.A == 0) return;
        ref var command = ref Add(DrawKind.Shape, box, color);
        command.Resource = shape;
        command.Size = turn;
        Seal(ref command);
    }

    public void Line(float x0, float y0, float x1, float y1, float thickness, Rgba color)
    {
        var reach = (thickness * 0.5f) + 1;
        var box = Box.FromEdges((int)MathF.Floor(Math.Min(x0, x1) - reach), (int)MathF.Floor(Math.Min(y0, y1) - reach),
            (int)MathF.Ceiling(Math.Max(x0, x1) + reach), (int)MathF.Ceiling(Math.Max(y0, y1) + reach));
        ref var command = ref Add(DrawKind.Line, box, color);
        command.Size = thickness;
        (command.X0, command.Y0, command.X1, command.Y1) = (x0, y0, x1, y1);
        Seal(ref command);
    }

    /// <summary>A line through many points, equally thick everywhere and round at its joints and ends: unlike many short lines it covers no pixel twice, so its edges stay smooth.</summary>
    /// <param name="points">x and y in turn. The first point once more at the end closes it.</param>
    /// <param name="x">Moves all of them.</param>
    public void Path(ReadOnlySpan<float> points, float thickness, Rgba color, float x = 0, float y = 0)
    {
        if (points.Length < 4) return;
        float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue, reach = (thickness * 0.5f) + 1;
        for (var i = 0; i < points.Length; i += 2) (left, right, top, bottom) = (Math.Min(left, points[i]), Math.Max(right, points[i]), Math.Min(top, points[i + 1]), Math.Max(bottom, points[i + 1]));
        var box = Box.FromEdges((int)MathF.Floor(left + x - reach), (int)MathF.Floor(top + y - reach), (int)MathF.Ceiling(right + x + reach), (int)MathF.Ceiling(bottom + y + reach));
        ref var command = ref Add(DrawKind.Path, box, color);
        command.Size = thickness;
        (command.X0, command.Y0) = (x, y);
        var bytes = MemoryMarshal.AsBytes(points);
        Keep(ref command, bytes);
        Seal(ref command, bytes);
    }

    /// <summary>A curve through these points, from left to right. What of it lies outside of the box is not seen.</summary>
    /// <param name="thickness">0 = no line, but everything below it.</param>
    // public void Trace(Box box, ReadOnlySpan<byte> values, float thickness, Rgba color)  // 261226-134130 CLA
    public void Trace(Box box, ReadOnlySpan<CurvePoint> points, float thickness, Rgba color)  // 261226-153942 CLA
    {
        // if (box.IsEmpty || values.IsEmpty) return;  // 261226-153942 CLA
        if (box.IsEmpty || points.Length < 2) return;  // 261226-153942 CLA
        ref var command = ref Add(DrawKind.Trace, box, color);
        command.Size = thickness;
        var bytes = MemoryMarshal.AsBytes(points);
        // Keep(ref command, values);  // 261226-134130 CLA
        Keep(ref command, bytes);  // 261226-134130 CLA
        // Seal(ref command, values);  // 261226-134130 CLA
        Seal(ref command, bytes);  // 261226-134130 CLA
    }

    private void Keep(ref DrawCommand command, ReadOnlySpan<byte> values)
    {
        if (_valuesUsed + values.Length > _values.Length) Array.Resize(ref _values, Math.Max(_values.Length * 2, _valuesUsed + values.Length));
        values.CopyTo(_values.AsSpan(_valuesUsed));
        (command.Start, command.Length) = (_valuesUsed, values.Length);
        // Points are read as numbers of four bytes.
        _valuesUsed += (values.Length + 3) & ~3;
    }

    private ref DrawCommand Add(DrawKind kind, Box box, Rgba color)
    {
        if (Count == _commands.Length) Array.Resize(ref _commands, _commands.Length * 2);
        ref var command = ref _commands[Count++];
        command = default;
        command.Kind = kind;
        command.Box = box;
        command.Clip = Clip;
        command.Color = color;
        if (DrawCommand.CanShift(kind)) (command.X0, command.Y0) = Shift;
        return ref command;
    }

    private static void Seal(ref DrawCommand c, ReadOnlySpan<byte> payload = default)
    {
        var hash = 0x9E3779B97F4A7C15UL;
        hash = Stir(hash, ((ulong)c.Kind << 56) | ((ulong)c.Align << 48) | c.Color.Value);
        hash = Stir(hash, ((ulong)(uint)c.Box.X << 32) | (uint)c.Box.Y);
        hash = Stir(hash, ((ulong)(uint)c.Box.Width << 32) | (uint)c.Box.Height);
        hash = Stir(hash, ((ulong)(uint)c.Clip.X << 32) | (uint)c.Clip.Y);
        hash = Stir(hash, ((ulong)(uint)c.Clip.Width << 32) | (uint)c.Clip.Height);
        hash = Stir(hash, ((ulong)BitConverter.SingleToUInt32Bits(c.Size) << 32) | (uint)(c.Resource * 397) ^ (uint)c.Thickness);
        if (c.Kind == DrawKind.Path || c.X0 != 0 || c.Y0 != 0) hash = Stir(hash, ((ulong)BitConverter.SingleToUInt32Bits(c.X0) << 32) | BitConverter.SingleToUInt32Bits(c.Y0));
        if (c.Kind == DrawKind.Line) hash = Stir(hash, ((ulong)BitConverter.SingleToUInt32Bits(c.X1) << 32) | BitConverter.SingleToUInt32Bits(c.Y1));
        for (; payload.Length >= 8; payload = payload[8..]) hash = Stir(hash, MemoryMarshal.Read<ulong>(payload));
        ulong rest = (ulong)payload.Length << 56;
        for (var i = 0; i < payload.Length; i++) rest |= (ulong)payload[i] << (8 * i);
        c.Hash = Stir(hash, rest);
    }

    private static ulong Stir(ulong hash, ulong value)
    {
        hash = (hash ^ value) * 0xFF51AFD7ED558CCDUL;
        return hash ^ (hash >> 32);
    }
}

/// <summary>The rectangles of a window that must be painted again.</summary>
public sealed class DirtyRegion
{
    private const int Most = 12;
    private readonly Box[] _boxes = new Box[Most + 1], _joined = new Box[Most];

    public int Count { get; private set; }
    public ReadOnlySpan<Box> Boxes => _boxes.AsSpan(0, Count);
    public bool IsEmpty => Count == 0;

    public long Area
    {
        get
        {
            var sum = 0L;
            foreach (var box in Boxes) sum += box.Area;
            return sum;
        }
    }

    public void Clear() => Count = 0;

    public void Add(Box box)
    {
        if (box.IsEmpty) return;
        for (var i = 0; i < Count; i++)
        {
            var union = _boxes[i].Union(box);
            if (union.Area > (_boxes[i].Area + box.Area) * 13 / 10) continue;
            _boxes[i] = _boxes[--Count];
            Add(union);
            return;
        }
        _boxes[Count++] = box;
        if (Count > Most) JoinClosest();
    }

    /// <summary>Finds everything that differs between two pictures of the same window.</summary>
    public void Compare(DisplayList before, DisplayList after)
    {
        Clear();
        var whole = new Box(0, 0, after.Width, after.Height);
        if (before.Width != after.Width || before.Height != after.Height || before.Background != after.Background)
        {
            Add(whole);
            return;
        }
        if (after.StandsOnSame(before))
        {
            CompareMoving(before, after);
            return;
        }
        var old = before.Commands;
        var now = after.Commands;
        int i = 0, j = 0;
        while (i < old.Length || j < now.Length)
        {
            if (i < old.Length && j < now.Length && old[i].Hash == now[j].Hash)
            {
                i++;
                j++;
                continue;
            }
            var (gone, added) = NextCommon(old[i..], now[j..]);
            for (var end = i + gone; i < end; i++) Add(old[i].Reach.Intersect(old[i].Clip));
            for (var end = j + added; j < end; j++) Add(now[j].Reach.Intersect(now[j].Clip));
        }
    }

    /// <summary>
    /// Of a field of cars nearly every one has moved a little, and each is painted by itself, see <see cref="Painter.PaintMoving"/>. Here it only counts what has to be handed to
    /// the screen: a rectangle for each sixteenth of the window in which something has moved.
    /// </summary>
    private void CompareMoving(DisplayList before, DisplayList after)
    {
        const int side = 4;
        ReadOnlySpan<DrawCommand> old = before.Commands, now = after.Commands;
        Span<Box> parts = stackalloc Box[side * side];
        parts.Clear();
        for (var i = after.Still; i < Math.Max(old.Length, now.Length); i++)
        {
            if (i < old.Length && i < now.Length && old[i].Hash == now[i].Hash) continue;
            if (i < old.Length) Take(old[i], parts);
            if (i < now.Length) Take(now[i], parts);
        }
        foreach (var part in parts) Add(part);

        void Take(in DrawCommand command, Span<Box> parts)
        {
            var box = command.Reach.Intersect(command.Clip);
            if (box.IsEmpty) return;
            ref var part = ref parts[((box.X + (box.Width / 2)) * side / after.Width) + (side * ((box.Y + (box.Height / 2)) * side / after.Height))];
            part = part.Union(box);
        }
    }

    /// <summary>The same in fewer pieces: two become one where that adds fewer pixels than this.</summary>
    public ReadOnlySpan<Box> Joined(int fewer)
    {
        Boxes.CopyTo(_joined);
        var count = Count;
        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                var union = _joined[i].Union(_joined[j]);
                if (union.Area - _joined[i].Area - _joined[j].Area >= fewer) continue;
                (_joined[i], _joined[j]) = (union, _joined[--count]);
                // It is larger now, and may reach one that was looked at before.
                i = -1;
                break;
            }
        }
        return _joined.AsSpan(0, count);
    }

    /// <summary>How many commands each list must skip until both go on with the same one, so that one extra marker does not repaint everything after it.</summary>
    private static (int Gone, int Added) NextCommon(ReadOnlySpan<DrawCommand> old, ReadOnlySpan<DrawCommand> now)
    {
        for (var ahead = 1; ahead <= 24; ahead++)
        {
            if (!now.IsEmpty && ahead < old.Length && old[ahead].Hash == now[0].Hash) return (ahead, 0);
            if (!old.IsEmpty && ahead < now.Length && now[ahead].Hash == old[0].Hash) return (0, ahead);
        }
        return (Math.Min(1, old.Length), Math.Min(1, now.Length));
    }

    private void JoinClosest()
    {
        int first = 0, second = 1;
        var least = long.MaxValue;
        for (var i = 0; i < Count; i++)
        {
            for (var j = i + 1; j < Count; j++)
            {
                var waste = _boxes[i].Union(_boxes[j]).Area - _boxes[i].Area - _boxes[j].Area;
                if (waste >= least) continue;
                (least, first, second) = (waste, i, j);
            }
        }
        var union = _boxes[first].Union(_boxes[second]);
        _boxes[second] = _boxes[--Count];
        _boxes[first] = _boxes[--Count];
        Add(union);
    }
}

/// <summary>The part of a picture that stands still, see <see cref="DisplayList.StandStill"/>, as pixels: painted when it has changed, and copied from then on. One for each window.</summary>
public sealed class Backdrop : IDisposable
{
    private Surface? _picture;
    private ulong _holds;

    internal Surface Of(DisplayList list, FontSet fonts)
    {
        if (_picture is { } old && (old.Width != list.Width || old.Height != list.Height)) Dispose();
        if (_picture is { } ready && _holds == list.StillHash) return ready;
        _picture ??= new Surface(list.Width, list.Height);
        Painter.Paint(_picture, list, list.Commands[..list.Still], fonts, [_picture.Bounds], ground: null);
        _holds = list.StillHash;
        return _picture;
    }

    public void Dispose()
    {
        _picture?.Dispose();
        _picture = null;
    }
}

/// <summary>Paints a display list, or only the changed parts of it, into a surface.</summary>
public static class Painter
{
    private const string Ellipsis = "\u2026";

    /// <param name="backdrop">Keeps what stands still in this window. Without one everything is painted anew.</param>
    public static void Paint(Surface surface, DisplayList list, FontSet fonts, ReadOnlySpan<Box> areas, Backdrop? backdrop = null)
    {
        if (list.Still > 0 && backdrop is not null) Paint(surface, list, list.Commands[list.Still..], fonts, areas, backdrop.Of(list, fonts));
        else Paint(surface, list, list.Commands, fonts, areas, ground: null);
    }

    /// <summary>
    /// Paints everything that moves anew over the ground on which it moves: where it was the ground comes back, and then all of it is painted where it is now. For a window that
    /// shows the picture before, on the same ground (<see cref="DisplayList.StandsOnSame"/>).
    /// </summary>
    public static void PaintMoving(Surface surface, DisplayList before, DisplayList list, FontSet fonts, Backdrop backdrop)
    {
        var ground = backdrop.Of(list, fonts);
        surface.Clip = surface.Bounds;
        // var last = default(Box);  // 261226-153942 CLA
        // removed  261226-153942 CLA
        // foreach (ref readonly var gone in before.Commands[before.Still..])  // 261226-153942 CLA
        // removed  261226-153942 CLA
        // From the last one to the first: what lies on top is mostly the largest, and brings the ground of all others back.
        Span<Box> back = stackalloc Box[8];
        for (var (i, count) = (before.Count - 1, 0); i >= before.Still; i--)
        {
            ref readonly var gone = ref before.Commands[i];
            var box = gone.Reach.Intersect(gone.Clip);
            var isBack = box.IsEmpty;
            foreach (var one in back) isBack |= box.Intersect(one) == box;
            // if (box.Intersect(last) != box) surface.Copy(ground, last = box);  // 261226-153942 CLA
            if (!isBack) surface.Copy(ground, back[count++ % back.Length] = box);  // 261226-153942 CLA
        }
        foreach (ref readonly var command in list.Commands[list.Still..])
        {
            surface.Clip = command.Clip;
            Draw(surface, list, fonts, command);
        }
        surface.Clip = surface.Bounds;
    }

    internal static void Paint(Surface surface, DisplayList list, ReadOnlySpan<DrawCommand> commands, FontSet fonts, ReadOnlySpan<Box> areas, Surface? ground)
    {
        foreach (var area in areas)
        {
            surface.Clip = area;
            if (ground is null) surface.Erase(area, list.Background);
            else surface.Copy(ground, area);
            foreach (ref readonly var command in commands)
            {
                var visible = command.Clip.Intersect(area);
                if (!command.Reach.Overlaps(visible)) continue;
                surface.Clip = visible;
                Draw(surface, list, fonts, command);
            }
        }
        surface.Clip = surface.Bounds;
    }

    public static void PaintAll(Surface surface, DisplayList list, FontSet fonts) => Paint(surface, list, fonts, [surface.Bounds]);

    private static void Draw(Surface surface, DisplayList list, FontSet fonts, in DrawCommand command)
    {
        switch (command.Kind)
        {
            case DrawKind.Fill when command.IsShifted: surface.FillShifted(command.Box, command.X0, command.Y0, command.Color); break;
            case DrawKind.Fill: surface.FillRound(command.Box, command.Size, command.Color); break;
            case DrawKind.Stroke: surface.StrokeRound(command.Box, command.Size, command.Thickness, command.Color); break;
            case DrawKind.Shape: surface.DrawShape(command.Box, Shapes.ById(command.Resource), command.Color, command.Size, command.X0, command.Y0); break;
            case DrawKind.Line: surface.Line(command.X0, command.Y0, command.X1, command.Y1, command.Size, command.Color); break;
            case DrawKind.Path: surface.Path(list.PointsOf(command), command.X0, command.Y0, command.Box, command.Size, command.Color); break;
            // case DrawKind.Trace: surface.Trace(command.Box, list.ValuesOf(command), command.Size, command.Color); break;  // 261226-153942 CLA
            case DrawKind.Trace: surface.Trace(command.Box, list.CurveOf(command), command.Size, command.Color); break;  // 261226-153942 CLA
            case DrawKind.Text: DrawText(surface, list.TextOf(command), fonts.ById(command.Resource), command); break;
        }
    }

    private static void DrawText(Surface surface, ReadOnlySpan<char> text, SizedFont font, in DrawCommand command)
    {
        var box = command.Box;
        var clip = surface.Clip;
        surface.Clip = clip.Intersect(command.Reach);
        var width = font.Measure(text);
        var tooLong = width > box.Width + 0.5f;
        if (tooLong)
        {
            var dots = font.Measure(Ellipsis);
            text = text[..font.Fit(text, Math.Max(0, box.Width - dots))].TrimEnd();
            width = font.Measure(text) + dots;
        }
        var x = command.Align switch
        {
            TextAlign.Center => box.X + ((box.Width - width) * 0.5f),
            TextAlign.Right => box.Right - width,
            _ => box.X,
        };
        x = MathF.Round((Math.Max(box.X, x) + command.X0) * 4) / 4;
        var baseline = box.Y + ((box.Height + font.CapHeight + 1) / 2);
        x = font.Draw(surface, x, baseline, text, command.Color, command.Y0);
        if (tooLong) font.Draw(surface, x, baseline, Ellipsis, command.Color, command.Y0);
        surface.Clip = clip;
    }
}
