using Wsr.Core.Drawing;

namespace Wsr.Core.Overlays;

/// <summary>
/// The last messages of the race chat, newest at the bottom. Below a line stands who gets the next answer, always, and what
/// is about to be sent: nobody should write to the wrong person at 250 km/h.
/// </summary>
public sealed class ChatOverlay : Overlay
{
    private const int MostRows = 2, MostDraftRows = 3;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "chat", Title = "Chat", Purpose = "What viewers and friends write, and who gets your answer.", Rate = 2, WorksWithoutGame = true, InGarageByDefault = true, FreeSize = (360, 210), Audience = Audience.DriverOnly,
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var chat = context.Chat;
        var bottom = Answer(chat, style, list);
        if (chat.Lines.Count == 0) list.Text(new Box(0, 0, list.Width, bottom), ReferenceEquals(chat, ChatPanel.Empty) ? "Switch on a chat on the chat page" : "No messages yet", style.Value, style.Theme.Off, TextAlign.Center);
        for (var i = chat.Lines.Count - 1; i >= 0; i--)
            if (!TryMessage(chat.Lines[i], style, list, ref bottom)) return;
    }

    private static int LineHeight(SizedFont font) => (int)MathF.Round(font.Size * 1.3f);

    /// <summary>Two columns: the sign of the service or an icon, and everything that is read.</summary>
    private static (int Sign, int Text) Columns(OverlayStyle style) => (3 * style.Unit, (5 * style.Unit) + Wide(style.Label, "TW"));

    /// <summary>Draws one message above <paramref name="bottom"/> and moves that up. False when it does not fit: half a line helps nobody.</summary>
    private static bool TryMessage(ChatLine line, OverlayStyle style, DisplayList list, ref int bottom)
    {
        var theme = style.Theme;
        var height = LineHeight(style.Value);
        var (left, textLeft) = Columns(style);
        var (sign, tint) = line.Platform switch
        {
            "Twitch" => ("TW", Rgba.Rgb(0xB9A3FF)), "YouTube" => ("YT", Rgba.Rgb(0xFF9A8F)), "Discord" => ("DC", Rgba.Rgb(0x9DB4FF)), _ => ("", theme.Off),
        };
        var room = list.Width - (2 * style.Unit) - textLeft;
        var name = line.Author.Length == 0 ? 0 : Math.Min(room / 2, Wide(style.ValueBold, line.Author) + (2 * style.Unit));
        var place = line.Channel.Length == 0 ? 0 : Math.Min(room / 4, Wide(style.Label, line.Channel) + (2 * style.Unit));
        var text = line.Text.AsSpan();
        var first = Cut(text, style.Value, room - name - place);
        var rows = first < text.Length ? MostRows : 1;
        var top = bottom - (rows * height) - style.Unit;
        if (top < 0) return false;
        var block = new Box(0, top, list.Width, bottom - top);
        if (line.Target) list.Fill(block, theme.Mine);
        if (line.Highlight) list.Fill(new Box(0, top + 1, style.BarWidth, block.Height - 2), theme.Caution);
        var y = top + (style.Unit / 2);
        if (sign.Length > 0) list.Text(new Box(left, y, textLeft - left, height), sign, style.Label, tint);
        if (name > 0) list.Text(new Box(textLeft, y, name - style.Unit, height), line.Author, style.ValueBold, line.Mine ? theme.Text : theme.Key);
        if (place > 0) list.Text(new Box(textLeft + name, y, place - style.Unit, height), line.Channel, style.Label, theme.Label);
        var color = sign.Length == 0 ? theme.Off : line.Mine ? theme.Label : line.Highlight || line.Target ? theme.Key : theme.Text;
        list.Text(new Box(textLeft + name + place, y, room - name - place, height), text[..first], style.Value, color);
        if (rows > 1) list.Text(new Box(textLeft, y + height, room, height), text[first..].TrimStart(), style.Value, color);
        bottom = top;
        return true;
    }

    /// <summary>The part below the line: who gets the answer, the draft, and what happened. Returns where it begins.</summary>
    private static int Answer(ChatPanel chat, OverlayStyle style, DisplayList list)
    {
        if (chat.ReplyTo.Length == 0 && chat.Draft.Length == 0 && chat.Note.Length == 0 && !chat.Recording) return list.Height;
        var theme = style.Theme;
        var (left, textLeft) = Columns(style);
        int room = list.Width - (2 * style.Unit) - textLeft, small = LineHeight(style.Label), large = LineHeight(style.Value);
        Span<int> noteRows = stackalloc int[2], draftRows = stackalloc int[MostDraftRows];
        var notes = Rows(chat.Note, style.Label, room, noteRows);
        var drafts = Rows(chat.Draft, style.Value, room, draftRows);
        // In a small panel the person stays and the rest gives way.
        while (Height() > list.Height && drafts + notes > 0)
            if (notes > 0) notes--;
            else drafts--;
        var height = Height();
        var top = list.Height - height;
        list.Fill(new Box(0, top, list.Width, height), theme.PanelAlt);
        list.Fill(new Box(0, top, list.Width, Math.Max(1, style.Unit / 4)), theme.Line);
        var y = top + style.Unit + (style.Unit / 2);
        list.Shape(new Box(left, y, small, small), chat.Recording ? Shapes.Microphone : Shapes.ChevronRight, chat.Recording ? theme.Loss : theme.Label);
        list.Text(new Box(textLeft, y, room, small), chat.ReplyTo.Length > 0 ? chat.ReplyTo : "nobody chosen", style.Label, chat.ReplyTo.Length > 0 ? theme.Text : theme.Caution);
        y += small;
        y = Draw(chat.Draft, draftRows[..drafts], style.Value, theme.Key, large);
        Draw(chat.Note, noteRows[..notes], style.Label, theme.Label, small);
        return top;

        int Height() => (3 * style.Unit) + small + (drafts * large) + (notes * small);

        int Draw(ReadOnlySpan<char> text, ReadOnlySpan<int> ends, SizedFont font, Rgba color, int row)
        {
            var from = 0;
            foreach (var end in ends)
            {
                list.Text(new Box(textLeft, y, room, row), text[from..end].TrimStart(), font, color);
                from = end;
                y += row;
            }
            return y;
        }
    }

    /// <summary>Where the rows of a text end; what does not fit any more stays in the last row and is cut off there.</summary>
    private static int Rows(ReadOnlySpan<char> text, SizedFont font, int width, Span<int> ends)
    {
        var from = 0;
        for (var row = 0; row < ends.Length; row++)
        {
            if (from >= text.Length) return row;
            from = ends[row] = row == ends.Length - 1 ? text.Length : from + Cut(text[from..], font, width);
        }
        return ends.Length;
    }

    /// <summary>How many letters fit, ending at a space when there is one.</summary>
    private static int Cut(ReadOnlySpan<char> text, SizedFont font, int width)
    {
        var fits = font.Fit(text, width);
        if (fits >= text.Length) return text.Length;
        var space = text[..fits].LastIndexOf(' ');
        return space > 0 ? space + 1 : fits;
    }

    private static int Wide(SizedFont font, string text) => (int)MathF.Ceiling(font.Measure(text));
}
