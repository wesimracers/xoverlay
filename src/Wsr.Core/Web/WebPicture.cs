using System.Runtime.InteropServices;
using System.Text.Json;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Web;

/// <summary>
/// One overlay as somebody else sees it, with a memory of what changed when: every page gets what it has not seen yet,
/// however slow it is. Belongs to the race thread.
/// </summary>
internal sealed class WebPicture(Overlay overlay)
{
    private DisplayList _now = new(), _before = new();
    private (int Width, int Height) _size;
    private long[] _changedIn = new long[64];
    private long _wholeSince;

    public Overlay Overlay { get; } = overlay;
    public string Id => Overlay.Spec.Id;
    /// <summary>With only the columns this audience may see.</summary>
    public OverlaySpec Spec { get; set; } = overlay.Spec;
    public OverlaySettings Settings { get; set; } = new();
    public bool On { get; set; }
    /// <summary>Null = to be made again: the settings or the session changed.</summary>
    public OverlayStyle? Style { get; private set; }
    public RaceInfo? Info { get; private set; }
    /// <summary>See <see cref="OverlayContext.Garage"/>: the size belongs to it.</summary>
    public bool Garage { get; private set; }
    /// <summary>The next step in which it may be drawn.</summary>
    public long Due { get; set; }
    /// <summary>Goes up with every difference. 0 = never showed anything.</summary>
    public long Version { get; private set; }

    public void Dress(OverlayStyle style, OverlayContext context)
    {
        _size = Overlay.Measure(context, style);
        (Style, Info, Garage) = (style, context.Race.Info, context.Garage);
    }

    public void Undress() => (Style, Due) = (null, 0);

    /// <param name="context">Null = there is nothing to show.</param>
    public void Draw(OverlayContext? context)
    {
        (_now, _before) = (_before, _now);
        _now.Begin(0, 0, Rgba.Transparent);
        try
        {
            if (context is null || Style is not { } style) return;
            // In the garage a table grows with the field.
            if (Garage) _size = Overlay.Measure(context, style);
            _now.Begin(_size.Width, _size.Height, style.Background);
            Overlay.Compose(context, style, _now);
        }
        catch
        {
            // Better no picture than half of one.
            _now.Begin(0, 0, Rgba.Transparent);
            throw;
        }
        finally
        {
            Compare();
        }
    }

    private void Compare()
    {
        var version = Version + 1;
        var changed = _now.Width != _before.Width || _now.Height != _before.Height || _now.Background != _before.Background;
        if (changed) _wholeSince = version;
        changed |= _now.Count != _before.Count;
        if (_changedIn.Length < _now.Count) Array.Resize(ref _changedIn, _now.Count * 2);
        ReadOnlySpan<DrawCommand> now = _now.Commands, before = _before.Commands;
        for (var i = 0; i < now.Length; i++)
        {
            if (i < before.Length && now[i].Hash == before[i].Hash) continue;
            _changedIn[i] = version;
            changed = true;
        }
        if (changed) Version = version;
    }

    /// <summary>
    /// Everything that changed after the version the page has: {"id", "n": number of commands, "w", "h", "ground" when it starts anew, "c": commands}.
    /// A command is [place in the list, kind, x, y, width, height, colour, clip or 0, and what its kind needs].
    /// </summary>
    public void Write(Utf8JsonWriter json, long seen, FontSet fonts)
    {
        var whole = seen < _wholeSince;
        json.WriteStartObject();
        json.WriteString("id", Id);
        json.WriteNumber("n", _now.Count);
        if (whole)
        {
            json.WriteNumber("w", _now.Width);
            json.WriteNumber("h", _now.Height);
            json.WritePropertyName("ground");
            Write(json, _now.Background);
        }
        json.WriteStartArray("c");
        var commands = _now.Commands;
        for (var i = 0; i < commands.Length; i++)
            if (whole || _changedIn[i] > seen) Write(json, i, commands[i], fonts);
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private void Write(Utf8JsonWriter json, int place, in DrawCommand command, FontSet fonts)
    {
        json.WriteStartArray();
        json.WriteNumberValue(place);
        json.WriteNumberValue((int)command.Kind);
        if (command.IsShifted)
        {
            Write(json, command.Box.X + command.X0);
            Write(json, command.Box.Y + command.Y0);
            json.WriteNumberValue(command.Box.Width);
            json.WriteNumberValue(command.Box.Height);
        }
        else Write(json, command.Box);
        Write(json, command.Color);
        if (command.Clip == new Box(0, 0, _now.Width, _now.Height)) json.WriteNumberValue(0);
        else
        {
            json.WriteStartArray();
            Write(json, command.Clip);
            json.WriteEndArray();
        }
        switch (command.Kind)
        {
            case DrawKind.Fill:
                Write(json, command.Size);
                break;
            case DrawKind.Stroke:
                Write(json, command.Size);
                json.WriteNumberValue(command.Thickness);
                break;
            case DrawKind.Text:
                var font = fonts.ById(command.Resource);
                json.WriteNumberValue((int)command.Align);
                json.WriteNumberValue(font.Weight);
                json.WriteNumberValue(font.Size);
                json.WriteStringValue(_now.TextOf(command));
                break;
            case DrawKind.Shape:
                var shape = Shapes.ById(command.Resource);
                Write(json, command.Size);
                Write(json, shape.PenWidth);
                json.WriteStringValue(shape.Path);
                break;
            case DrawKind.Line:
                Write(json, command.Size);
                Write(json, command.X0);
                Write(json, command.Y0);
                Write(json, command.X1);
                Write(json, command.Y1);
                break;
            case DrawKind.Trace:
                Write(json, command.Size);
                // json.WriteBase64StringValue(_now.ValuesOf(command));  // 261226-134130 CLA
                json.WriteBase64StringValue(MemoryMarshal.AsBytes(_now.ValuesOf(command)));  // 261226-134130 CLA
                break;
            case DrawKind.Path:
                Write(json, command.Size);
                json.WriteStartArray();
                var points = _now.PointsOf(command);
                for (var i = 0; i < points.Length; i++) Write(json, MathF.Round(points[i] + (i % 2 == 0 ? command.X0 : command.Y0), 2));
                json.WriteEndArray();
                break;
        }
        json.WriteEndArray();
    }

    private static void Write(Utf8JsonWriter json, Box box)
    {
        json.WriteNumberValue(box.X);
        json.WriteNumberValue(box.Y);
        json.WriteNumberValue(box.Width);
        json.WriteNumberValue(box.Height);
    }

    /// <summary>JSON has no word for "not a number", and one odd value must not spoil the whole letter.</summary>
    private static void Write(Utf8JsonWriter json, float number) => json.WriteNumberValue(float.IsFinite(number) ? number : 0);

    /// <summary>"#RRGGBBAA", as a browser wants it.</summary>
    private static void Write(Utf8JsonWriter json, Rgba color)
    {
        Span<byte> text = stackalloc byte[9];
        text[0] = (byte)'#';
        ((color.Value << 8) | color.A).TryFormat(text[1..], out _, "X8");
        json.WriteStringValue(text);
    }
}
