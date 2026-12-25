using System.Runtime.InteropServices;

namespace Wsr.Core.Drawing;

public enum DrawKind : byte { Fill, Stroke, Text, Shape, Line, Trace }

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
    /// <summary>Text or trace values in the pools of the list.</summary>
    public int Start, Length;
    public float X0, Y0, X1, Y1;
    public ulong Hash;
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
    public ReadOnlySpan<DrawCommand> Commands => _commands.AsSpan(0, Count);

    public ReadOnlySpan<char> TextOf(in DrawCommand command) => _text.AsSpan(command.Start, command.Length);

    public ReadOnlySpan<byte> ValuesOf(in DrawCommand command) => _values.AsSpan(command.Start, command.Length);

    public void Begin(int width, int height, Rgba background)
    {
        Width = width;
        Height = height;
        Background = background;
        Count = _textUsed = _valuesUsed = 0;
        Clip = new Box(0, 0, width, height);
    }

    /// <summary>Keeps a place for a rectangle whose size is only known later: the card behind the rows written next.</summary>
    public int FillLater()
    {
        Seal(ref Add(DrawKind.Fill, default, default));
        return Count - 1;
    }

    public void Complete(int place, Box box, Rgba color, float radius = 0)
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
        var frame = new Box(x, y, other.Width, other.Height);
        Fill(frame, other.Background);
        var clip = Clip;
        foreach (ref readonly var command in other.Commands)
        {
            Clip = clip.Intersect(command.Clip.Offset(x, y));
            var box = command.Box.Offset(x, y);
            switch (command.Kind)
            {
                case DrawKind.Fill: Fill(box, command.Color, command.Size); break;
                case DrawKind.Stroke: Stroke(box, command.Color, command.Thickness, command.Size); break;
                case DrawKind.Text: Text(box, other.TextOf(command), command.Resource, command.Color, command.Align); break;
                case DrawKind.Shape: Shape(box, command.Resource, command.Color, command.Size); break;
                case DrawKind.Trace: Trace(box, other.ValuesOf(command), command.Size, command.Color); break;
                case DrawKind.Line: Line(command.X0 + x, command.Y0 + y, command.X1 + x, command.Y1 + y, command.Size, command.Color); break;
            }
        }
        Clip = clip;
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

    /// <summary>A curve with one value per pixel column: 0 is the bottom of the box, 255 the top.</summary>
    public void Trace(Box box, ReadOnlySpan<byte> values, float thickness, Rgba color)
    {
        if (box.IsEmpty || values.IsEmpty) return;
        if (_valuesUsed + values.Length > _values.Length) Array.Resize(ref _values, Math.Max(_values.Length * 2, _valuesUsed + values.Length));
        values.CopyTo(_values.AsSpan(_valuesUsed));
        ref var command = ref Add(DrawKind.Trace, box, color);
        command.Size = thickness;
        command.Start = _valuesUsed;
        command.Length = values.Length;
        _valuesUsed += values.Length;
        Seal(ref command, values);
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
        if (c.Kind == DrawKind.Line)
        {
            hash = Stir(hash, ((ulong)BitConverter.SingleToUInt32Bits(c.X0) << 32) | BitConverter.SingleToUInt32Bits(c.Y0));
            hash = Stir(hash, ((ulong)BitConverter.SingleToUInt32Bits(c.X1) << 32) | BitConverter.SingleToUInt32Bits(c.Y1));
        }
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
    private readonly Box[] _boxes = new Box[Most + 1];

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
            for (var end = i + gone; i < end; i++) Add(old[i].Box.Intersect(old[i].Clip));
            for (var end = j + added; j < end; j++) Add(now[j].Box.Intersect(now[j].Clip));
        }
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

/// <summary>Paints a display list, or only the changed parts of it, into a surface.</summary>
public static class Painter
{
    private const string Ellipsis = "\u2026";

    public static void Paint(Surface surface, DisplayList list, FontSet fonts, ReadOnlySpan<Box> areas)
    {
        foreach (var area in areas)
        {
            surface.Clip = area;
            surface.Erase(area, list.Background);
            foreach (ref readonly var command in list.Commands)
            {
                var visible = command.Clip.Intersect(area);
                if (!command.Box.Overlaps(visible)) continue;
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
            case DrawKind.Fill: surface.FillRound(command.Box, command.Size, command.Color); break;
            case DrawKind.Stroke: surface.StrokeRound(command.Box, command.Size, command.Thickness, command.Color); break;
            case DrawKind.Shape: surface.DrawShape(command.Box, Shapes.ById(command.Resource), command.Color, command.Size); break;
            case DrawKind.Line: surface.Line(command.X0, command.Y0, command.X1, command.Y1, command.Size, command.Color); break;
            case DrawKind.Trace: surface.Trace(command.Box, list.ValuesOf(command), command.Size, command.Color); break;
            case DrawKind.Text: DrawText(surface, list.TextOf(command), fonts.ById(command.Resource), command); break;
        }
    }

    private static void DrawText(Surface surface, ReadOnlySpan<char> text, SizedFont font, in DrawCommand command)
    {
        var box = command.Box;
        var clip = surface.Clip;
        surface.Clip = clip.Intersect(box);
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
        x = MathF.Round(Math.Max(box.X, x) * 4) / 4;
        var baseline = box.Y + ((box.Height + font.CapHeight + 1) / 2);
        x = font.Draw(surface, x, baseline, text, command.Color);
        if (tooLong) font.Draw(surface, x, baseline, Ellipsis, command.Color);
        surface.Clip = clip;
    }
}
