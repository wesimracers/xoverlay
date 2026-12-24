using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>Pieces that every table overlay shares, so a class plate or a pit sign looks the same everywhere.</summary>
public static class TableParts
{
    /// <summary>The coloured bar at the left edge, cut into as many blocks as the class is steps away from the fastest.</summary>
    public static void ClassBar(DisplayList list, OverlayStyle style, int y, int height, in ClassPlate plate)
    {
        var gap = Math.Max(1, style.Unit / 2);
        var block = (height - 2 - (gap * (plate.Notches - 1))) / plate.Notches;
        for (var i = 0; i < plate.Notches; i++) list.Fill(new Box(0, y + 1 + (i * (block + gap)), style.BarWidth, block), plate.Plate);
    }

    /// <summary>A car number on its class colour.</summary>
    public static void Plate(DisplayList list, OverlayStyle style, Box cell, string number, in ClassPlate plate)
    {
        var inset = Math.Max(1, (cell.Height - style.Value.LineHeight) / 2);
        list.Fill(cell.Inset(0, inset), plate.Plate, style.Unit * 0.6f);
        list.Text(cell, number, style.ValueBold, plate.Ink, TextAlign.Center);
    }

    public static void Headers(DisplayList list, OverlayStyle style, int y)
    {
        foreach (var column in style.Columns)
            list.Text(new Box(column.X, y, column.Width, style.HeaderHeight), column.Header, style.Label, style.Theme.Label, column.Spec.Align);
    }

    /// <summary>
    /// The one state worth knowing about a car, in one place: a filled sign for what is happening now, an outlined one for
    /// what lies behind it (the lap of its last stop).
    /// </summary>
    public static void Status(DisplayList list, OverlayStyle style, Box cell, CarStatus status, int lastStopLap)
    {
        var theme = style.Theme;
        var (text, fill, ink) = status switch
        {
            CarStatus.Disqualified => ("DQ", theme.Critical, Rgba.White),
            CarStatus.Gone => ("OUT", theme.Line, theme.Label),
            CarStatus.Finished => ("FIN", theme.Line, theme.Key),
            CarStatus.Penalty => ("PEN", theme.Critical, Rgba.White),
            CarStatus.MustRepair => ("MEAT", theme.Meatball, theme.Panel),
            CarStatus.CutWarning => ("CUT", theme.Caution, theme.Panel),
            CarStatus.Stopped => ("STOP", theme.Critical, Rgba.White),
            CarStatus.InPitBox or CarStatus.InPitLane => ("PIT", theme.Key, theme.Panel),
            CarStatus.OffTrack => ("OFF", theme.Caution, theme.Panel),
            CarStatus.Slow => ("SLOW", theme.Caution, theme.Panel),
            CarStatus.OutLap => ("NEW", theme.Line, theme.Key),
            _ => ("", default, default),
        };
        var inset = Math.Max(1, (cell.Height - style.Value.LineHeight) / 2);
        var tag = cell.Inset(0, inset);
        if (text.Length > 0)
        {
            list.Fill(tag, fill, style.Unit * 0.6f);
            list.Text(cell, text, style.Label, ink, TextAlign.Center);
            return;
        }
        if (lastStopLap < 0) return;
        Span<char> buffer = stackalloc char[12], number = stackalloc char[10];
        list.Text(cell, Format.With(buffer, 'L', Format.Whole(number, lastStopLap)), style.Label, theme.Label, TextAlign.Center);
    }

    /// <summary>Compound as a letter: wet in blue, unknown as a dash, dry quiet. The game's own letter wins when it has one.</summary>
    public static void Tyre(DisplayList list, OverlayStyle style, Box cell, TyreKind kind, char mark = '\0')
    {
        if (mark == '\0' || kind == TyreKind.Unknown) mark = kind switch { TyreKind.Wet => 'W', TyreKind.Dry => 'D', _ => '-' };
        list.Text(cell, new ReadOnlySpan<char>(in mark), style.Value, kind switch { TyreKind.Wet => style.Theme.Wet, TyreKind.Dry => style.Theme.Text, _ => style.Theme.Off }, TextAlign.Center);
    }

    /// <summary>A number with its trust: "~" in front of estimates, old and unknown ones in grey.</summary>
    public static void Value(DisplayList list, OverlayStyle style, Box cell, scoped ReadOnlySpan<char> text, Trust trust, Rgba color, SizedFont? font = null, TextAlign align = TextAlign.Right)
    {
        Span<char> buffer = stackalloc char[24];
        if (trust == Trust.Estimated && text.Length < 23) text = Format.With(buffer, '~', text);
        list.Text(cell, trust == Trust.Unknown ? Format.Missing : text, font ?? style.Value, style.Theme.ForTrust(trust, color), align);
    }

    /// <summary>First letters of a car maker for the CAR column, from the car's name.</summary>
    public static ReadOnlySpan<char> Maker(Span<char> buffer, string carName)
    {
        var used = 0;
        foreach (var letter in carName)
        {
            if (!char.IsLetter(letter)) continue;
            buffer[used++] = char.ToUpperInvariant(letter);
            if (used == 3) break;
        }
        return buffer[..used];
    }
}
