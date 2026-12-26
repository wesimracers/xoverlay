using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// What the engineer said last, to read again. While driving it is small and changes only when he does something; in the
/// garage it grows and shows longer answers and lists to work off.
/// </summary>
public sealed class EngineerOverlay : Overlay
{
    /// <summary>Rows that come on top in the garage.</summary>
    private const int GarageRows = 9;
    /// <summary>Seconds: after that a sentence is no news any more, and then its numbers are old.</summary>
    private const double News = 15, TooOld = 60;
    private const string ProofTitle = "BASED ON";

    private static readonly EngineerCard Sample = new("Stop any time from lap 24 to 29. You come back in ninth, with clean air.", "", false, false, "62 L and four new tyres",
        [new("Rear wing", "6", "8", true), new("Front roll bar", "3", "2", false), new("Brake bias", "54.5%", "54.0%", null)], [], double.NaN);

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "engineer", Title = "Engineer", Purpose = "What did your engineer say, and what does he propose?", Rate = 5, InGarageByDefault = true, HoldsWhenBusy = false,
        FreeSize = (360, 86), Least = (0.65f, 0.75f), Audience = Audience.DriverOnly,
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.Size.Width, style.Size.Height + (IsLarge(context) ? style.Raised(GarageRows * style.RowHeight) : 0));

    /// <summary>While it is arranged on the screen the driver sees how much room it takes at most.</summary>
    private static bool IsLarge(OverlayContext context) => context.Garage || context.Example;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), style.Theme.Glass);
        var card = context.Example && context.Card.Text.Length == 0 ? Sample : context.Card;
        var (age, large) = (context.Race.Now - card.Clock, IsLarge(context));
        var room = new Box(2 * style.Unit, style.Unit, list.Width - (4 * style.Unit), style.HeaderHeight);
        Head(card, age, isProof: !large && card.Proof.Count > 0, style, list, room);
        room = Box.FromEdges(room.X, room.Bottom + (style.Unit / 2), room.Right, list.Height - style.Unit);
        if (large) Garage(card, age, context.Tap, style, list, room);
        else if (card.Proof.Count > 0) Proof(card, style, list, room);
        else if (card.Proposal.Length > 0) Proposal(card, context.Tap, style, list, room with { Height = list.Height - room.Y });
        else if (card.InCar) Said(card, age, stays: false, style, list, room with { Height = room.Height - Dials(card, style, list, room) });
        else Said(card, age, stays: false, style, list, room);
    }

    /// <summary>What he does at this moment, and how old his last words are.</summary>
    /// <param name="isProof">Below it stand the numbers and not the sentence.</param>
    private static void Head(EngineerCard card, double age, bool isProof, OverlayStyle style, DisplayList list, Box row)
    {
        var theme = style.Theme;
        // While somebody waits for him the word is as large as a key number: it is read from the corner of the eye.
        var (icon, tint, text, ink, font) = card switch
        {
            { Listening: true } => (Shapes.Microphone, theme.Loss, "LISTENING", theme.Key, style.Key),
            { Thinking: true } => (Shapes.Chat, theme.Text, "THINKING", theme.Key, style.Key),
            _ when isProof => (Shapes.Check, theme.Label, ProofTitle, theme.Label, style.Label),
            _ => (Shapes.Chat, theme.Label, card.Speaker.Length > 0 ? card.Speaker : "ENGINEER", theme.Label, style.Label),
        };
        list.Shape(new Box(row.X, row.Y, row.Height, row.Height).Inset(font == style.Key ? 0 : 1), icon, tint);
        Span<char> buffer = stackalloc char[16];
        var ago = card is { Listening: false, Thinking: false, Text.Length: > 0 } ? Ago(buffer, age) : "";
        list.Text(Box.FromEdges(row.X + row.Height + style.Unit, row.Y, row.Right - (int)style.Label.Measure(ago) - (2 * style.Unit), row.Bottom), text, font, ink);
        list.Text(row, ago, style.Label, theme.Label, TextAlign.Right);
    }

    /// <summary>In few steps, the first two together with the colour of the sentence, so that nothing counts seconds in the corner of the driver's eye.</summary>
    private static ReadOnlySpan<char> Ago(Span<char> buffer, double seconds) => seconds switch
    {
        >= 0 and < News => "now",
        >= News and < 30 => "15 s ago",
        >= 30 and < TooOld => "30 s ago",
        >= TooOld and < 3600 => Format.Line(buffer, $"{(int)(seconds / 60)} min ago"),
        _ => "",
    };

    private static int LineHeight(SizedFont font) => (int)MathF.Round(font.Size * 1.3f);

    /// <summary>What he has said. An answer that is too long for the card is written smaller, down to the size of the headings. Returns where it ends.</summary>
    private static int Said(EngineerCard card, double age, bool stays, OverlayStyle style, DisplayList list, Box room)
    {
        var theme = style.Theme;
        if (card.Text.Length == 0) return Rows("Nothing said yet", style.Value, theme.Off, list, room);
        var (busy, font) = (card.Listening || card.Thinking, style.Value);
        while (font.Size > Math.Max(11, style.Label.Size) && font.RowsFor(card.Text, room.Width, MostRows(font, room)) == 0) font = style.Sized(font.Size - 1);
        return Rows(card.Text, font, !busy && age < News ? theme.Key : stays || (!busy && age < TooOld) ? theme.Text : theme.Off, list, room);
    }

    private static int MostRows(SizedFont font, Box room) => Math.Clamp(room.Height / LineHeight(font), 1, 24);

    private static int Rows(ReadOnlySpan<char> text, SizedFont font, Rgba color, DisplayList list, Box room)
    {
        var height = LineHeight(font);
        Span<int> ends = stackalloc int[MostRows(font, room)];
        var rows = font.Rows(text, room.Width, ends);
        var from = 0;
        for (var i = 0; i < rows; i++)
        {
            list.Text(new Box(room.X, room.Y + (i * height), room.Width, height), text[from..ends[i]].Trim(), font, color);
            from = ends[i];
        }
        return room.Y + (rows * height);
    }

    /// <summary>The numbers behind the last sentence. An old one says its age in brackets at the end and is grey, as on the Now panel.</summary>
    private static void Proof(EngineerCard card, OverlayStyle style, DisplayList list, Box room)
    {
        var height = LineHeight(style.Value);
        for (var i = 0; i < card.Proof.Count && (i + 1) * height <= room.Height; i++)
            list.Text(new Box(room.X, room.Y + (i * height), room.Width, height), card.Proof[i], style.Value, card.Proof[i].EndsWith(')') ? style.Theme.Off : style.Theme.Text);
    }

    /// <summary>What he still has to turn in the cockpit, at the bottom of the small card: the sentence with the numbers is long gone when he gets to it. Returns how high it is.</summary>
    private static int Dials(EngineerCard card, OverlayStyle style, DisplayList list, Box room)
    {
        var (open, line) = (0, LineHeight(style.Value));
        for (var i = 0; i < card.Steps.Count; i++)
            if (card.Steps[i].Done != true) open++;
        // One row of his sentence always stays.
        var high = Math.Clamp((room.Height / line) - 1, 0, open) * line;
        var row = room with { Y = room.Bottom - high, Height = line };
        for (var i = 0; row.Y < room.Bottom; i++)
        {
            if (card.Steps[i].Done == true) continue;
            Step(card.Steps[i], isToDo: true, HasRoomForNow(card, style, row), style, list, row);
            row = row.Offset(0, row.Height);
        }
        return high;
    }

    /// <summary>What is too long for one large row gets two ordinary ones.</summary>
    private static bool IsShort(string proposal, OverlayStyle style, int width) => style.Key.Measure(proposal) <= width;

    /// <summary>Waits for the driver's button: a mark at the left edge, as for a chat message that is meant for him.</summary>
    private static void Proposal(EngineerCard card, string tap, OverlayStyle style, DisplayList list, Box room)
    {
        var (theme, unit, small, text) = (style.Theme, style.Unit, LineHeight(style.Label), card.Proposal);
        var (sign, does) = card.Hint(tap);
        var block = Box.FromEdges(0, room.Y, list.Width, room.Bottom);
        list.Fill(block, theme.Mine);
        list.Fill(block with { Width = style.BarWidth }, theme.Caution);
        var end = Rows(text, IsShort(text, style, room.Width) ? style.Key : style.ValueBold, theme.Key, list, room.Inset(0, unit) with { Height = room.Height - small - (2 * unit) });
        var row = new Box(room.X, end, room.Width, small);
        if (does.Length > 0)
        {
            // The same sign as on the Now panel.
            var plate = row with { Width = (int)MathF.Ceiling(style.Label.Measure(sign)) + (2 * unit) };
            list.Stroke(plate, theme.Label, style.Hair, unit * 0.6f);
            list.Text(plate, sign, style.Label, theme.Label, TextAlign.Center);
            row = Box.FromEdges(plate.Right + unit, row.Y, row.Right, row.Bottom);
        }
        list.Text(row, does.Length > 0 ? does : "Press your confirm button", style.Label, theme.Text);
    }

    // ---- in the garage ----

    /// <summary>
    /// One below the other: the answer, what it rests on, what waits for his button, what his buttons mean now, and the list or a passage to
    /// read. A long list gives way to four rows of the answer, as long as two of its own stay.
    /// </summary>
    private static void Garage(EngineerCard card, double age, string tap, OverlayStyle style, DisplayList list, Box room)
    {
        var (unit, line) = (style.Unit, LineHeight(style.Value));
        var proof = card.Proof.Count == 0 ? 0 : style.HeaderHeight + (card.Proof.Count * line) + unit;
        var proposal = card.Proposal.Length == 0 ? 0 : (IsShort(card.Proposal, style, room.Width) ? LineHeight(style.Key) : 2 * LineHeight(style.ValueBold)) + LineHeight(style.Label) + (2 * unit);
        var keys = card.Keys.Count == 0 ? 0 : Keys(card, style, null, room) + (2 * unit);
        int List(int rows) => card.Passage.Length > 0 ? style.HeaderHeight + (3 * rows * line) + unit : rows == 0 ? 0 : style.HeaderHeight + (rows * style.RowHeight) + unit;
        var free = room.Height - proof - proposal - keys - unit;
        var rows = card.Passage.Length > 0 ? 2 : card.Steps.Count;
        var said = Math.Max(free - List(rows), Math.Min(4 * line, free - List(Math.Min(card.Passage.Length > 0 ? 1 : 2, rows))));
        var y = Said(card, age, stays: true, style, list, room with { Height = said }) + unit;
        if (proof > 0)
        {
            Title(ProofTitle, "", style, list, room with { Y = y });
            Proof(card, style, list, new Box(room.X, y + style.HeaderHeight, room.Width, proof - style.HeaderHeight));
        }
        y += proof;
        if (proposal > 0) Proposal(card, tap, style, list, new Box(room.X, y, room.Width, proposal));
        y += proposal;
        if (keys > 0) _ = Keys(card, style, list, new Box(room.X, y + unit, room.Width, keys));
        y += keys;
        var rest = Box.FromEdges(room.X, y, room.Right, room.Bottom);
        if (card.Passage.Length > 0) Rows(card.Passage, style.Value, style.Theme.Text, list, Box.FromEdges(rest.X, Title(card.Title, "", style, list, rest).Bottom, rest.Right, rest.Bottom));
        else if (card.Steps.Count > 0) Steps(card, style, list, rest);
    }

    /// <summary>The names of the buttons on small plates, what they mean now behind them, as many beside each other as fit. Returns the height, also without a list to write on.</summary>
    private static int Keys(EngineerCard card, OverlayStyle style, DisplayList? list, Box room)
    {
        var (unit, height) = (style.Unit, LineHeight(style.Value) + style.Unit);
        var (x, y) = (room.X, room.Y);
        for (var i = 0; i < card.Keys.Count; i++)
        {
            var (button, meaning) = card.Keys[i];
            var plate = Math.Min((int)MathF.Ceiling(style.Label.Measure(button)) + (2 * unit), room.Width / 2);
            var text = Math.Min((int)MathF.Ceiling(style.ValueBold.Measure(meaning)) + 1, room.Width - plate - unit);
            if (x > room.X && x + plate + unit + text > room.Right) (x, y) = (room.X, y + height);
            if (list is not null)
            {
                var row = new Box(x, y, plate, height - unit);
                list.Stroke(row, style.Theme.Label, style.Hair, unit * 0.6f);
                list.Text(row, button, style.Label, style.Theme.Label, TextAlign.Center);
                list.Text(new Box(row.Right + unit, y, text, row.Height), meaning, style.ValueBold, style.Theme.Key);
            }
            x += plate + text + (4 * unit);
        }
        return y + height - room.Y;
    }

    /// <summary>A thin line with the name of what stands below it.</summary>
    private static Box Title(string text, ReadOnlySpan<char> right, OverlayStyle style, DisplayList list, Box room)
    {
        var head = room with { Height = style.HeaderHeight };
        list.Fill(new Box(0, head.Y, list.Width, style.Hair), style.Theme.Line);
        list.Text(head, text, style.Label, style.Theme.Label);
        list.Text(head, right, style.Label, style.Theme.Label, TextAlign.Right);
        return head;
    }

    private static void Steps(EngineerCard card, OverlayStyle style, DisplayList list, Box room)
    {
        var (done, isToDo) = (0, card.Title.Length == 0);
        for (var i = 0; i < card.Steps.Count; i++)
            if (card.Steps[i].Done == true) done++;
        Span<char> buffer = stackalloc char[24];
        var head = Title(isToDo ? "TO DO" : card.Title, isToDo ? Format.Line(buffer, $"{done} of {card.Steps.Count} done") : "", style, list, room);
        var row = room with { Y = head.Bottom, Height = style.RowHeight };
        var (fit, showsNow) = (Math.Max(1, (room.Bottom - head.Bottom) / row.Height), HasRoomForNow(card, style, row));
        for (var i = 0; i < card.Steps.Count && i < fit; i++, row = row.Offset(0, row.Height))
        {
            if (i == fit - 1 && card.Steps.Count > fit)
            {
                list.Text(row, Format.Line(buffer, $"and {card.Steps.Count - i} more"), style.Value, style.Theme.Label);
                return;
            }
            Step(card.Steps[i], isToDo, showsNow, style, list, row);
        }
    }

    /// <summary>In a narrow card the values of now stay away, in all rows alike: what is meant and what to set is worth more, and must never be cut.</summary>
    private static bool HasRoomForNow(EngineerCard card, OverlayStyle style, Box row)
    {
        for (var i = 0; i < card.Steps.Count; i++)
            if (card.Steps[i] is { From.Length: > 0 } step
                && row.Width - style.Value.Size - style.ValueBold.Measure(step.To) - style.Value.Measure(step.From) - style.Label.Size - (5 * style.Unit) < Math.Min(style.Value.Measure(step.Text), row.Width / 3f)) return false;
        return true;
    }

    /// <summary>What to change, and from what to what. Something to do has a box in front of it, checked in the game: a tick, or a warning when the game shows something else.</summary>
    private static void Step(CardStep step, bool isToDo, bool showsNow, OverlayStyle style, DisplayList list, Box row)
    {
        var (theme, unit, size) = (style.Theme, style.Unit, style.Value.Size);
        var box = new Box(row.X, row.Y + ((row.Height - size) / 2), size, size);
        if (!isToDo) list.Shape(box.Inset(size / 4), Shapes.ChevronRight, theme.Label);
        else if (step.Done == true) list.Shape(box, Shapes.Check, theme.Gain);
        else if (step.Done == false) list.Shape(box, Shapes.Warning, theme.Caution);
        else list.Stroke(box.Inset(1), theme.Label, style.Hair, unit * 0.6f);
        var right = row.Right;
        var ink = step.Done == true ? theme.Label : theme.Key;
        // The value to set must never be cut: "about 207 N/mm".
        Right(step.To, style.ValueBold, ink, row.Width * 3 / 5);
        if (step.From.Length > 0 && showsNow)
        {
            var arrow = style.Label.Size;
            list.Shape(new Box(right - arrow - unit, row.Y + ((row.Height - arrow) / 2), arrow, arrow), Shapes.ChevronRight, theme.Label);
            right -= arrow + (2 * unit);
            Right(step.From, style.Value, theme.Label, row.Width / 3);
        }
        list.Text(Box.FromEdges(row.X + size + (2 * unit), row.Y, right - unit, row.Bottom), step.Text, style.Value, step.Done == true ? theme.Label : theme.Text);

        void Right(string text, SizedFont font, Rgba color, int most)
        {
            var width = Math.Min((int)MathF.Ceiling(font.Measure(text)), most);
            right -= width;
            list.Text(row with { X = right, Width = width }, text, font, color);
        }
    }
}
