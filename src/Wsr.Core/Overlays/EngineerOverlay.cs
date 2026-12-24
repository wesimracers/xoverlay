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

    private static readonly EngineerCard Sample = new("Stop any time from lap 24 to 29. You come back in ninth, with clean air.", "", false, false, "62 L and four new tyres",
        [new("Rear wing", "6", "8", true), new("Front roll bar", "3", "2", false), new("Brake bias", "54.5%", "54.0%", null)], [], double.NaN);

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "engineer", Title = "Engineer", Purpose = "What your engineer said last, what he proposes, and lists to work off in the garage.", Rate = 5, InGarageByDefault = true, HoldsWhenBusy = false,
        FreeSize = (360, 86), Audience = Audience.DriverOnly,
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.Size.Width, style.Size.Height + (IsLarge(context) ? GarageRows * style.RowHeight : 0));

    /// <summary>While it is arranged on the screen the driver sees how much room it takes at most.</summary>
    private static bool IsLarge(OverlayContext context) => context.Garage || context.Example;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), style.Theme.Glass);
        var card = context.Example && context.Card.Text.Length == 0 ? Sample : context.Card;
        var age = context.Race.Now - card.Clock;
        var large = IsLarge(context);
        var room = new Box(2 * style.Unit, style.Unit, list.Width - (4 * style.Unit), style.HeaderHeight);
        Head(card, age, style, list, room);
        room = Box.FromEdges(room.X, room.Bottom + (style.Unit / 2), room.Right, list.Height - style.Unit);
        if (large) Garage(card, age, context.Tap, style, list, room);
        else if (card.Proof.Count > 0) Proof(card, style, list, room);
        else if (card.Proposal.Length > 0) Proposal(card.Proposal, context.Tap, style, list, room);
        else Said(card, age, large, style, list, room);
    }

    /// <summary>What he does at this moment, and how old his last words are.</summary>
    private static void Head(EngineerCard card, double age, OverlayStyle style, DisplayList list, Box row)
    {
        var theme = style.Theme;
        var (icon, tint, text, ink) = card switch
        {
            { Listening: true } => (Shapes.Microphone, theme.Loss, "LISTENING", theme.Key),
            { Thinking: true } => (Shapes.Chat, theme.Text, "THINKING", theme.Key),
            { Proof.Count: > 0 } => (Shapes.Check, theme.Label, "WHAT IT RESTS ON", theme.Label),
            _ => (Shapes.Chat, theme.Label, card.Speaker.Length > 0 ? card.Speaker : "ENGINEER", theme.Label),
        };
        list.Shape(new Box(row.X, row.Y, row.Height, row.Height).Inset(1), icon, tint);
        list.Text(Box.FromEdges(row.X + row.Height + style.Unit, row.Y, row.Right, row.Bottom), text, style.Label, ink);
        Span<char> buffer = stackalloc char[16];
        list.Text(row, card.Text.Length == 0 ? "" : Ago(buffer, age), style.Label, theme.Label, TextAlign.Right);
    }

    /// <summary>In steps that grow, so that the card does not count seconds in the corner of the driver's eye.</summary>
    private static ReadOnlySpan<char> Ago(Span<char> buffer, double seconds) => seconds switch
    {
        >= 0 and < 10 => "now",
        >= 10 and < 60 => Format.Join(buffer, $"{(int)(seconds / 10) * 10} s ago"),
        >= 60 and < 3600 => Format.Join(buffer, $"{(int)(seconds / 60)} min ago"),
        _ => "",
    };

    private static int LineHeight(SizedFont font) => (int)MathF.Round(font.Size * 1.3f);

    /// <summary>The sentence. Returns where it ends.</summary>
    private static int Said(EngineerCard card, double age, bool stays, OverlayStyle style, DisplayList list, Box room)
    {
        var theme = style.Theme;
        if (card.Text.Length == 0) return Rows("Nothing said yet", style.Value, theme.Off, list, room);
        var busy = card.Listening || card.Thinking;
        return Rows(card.Text, style.Value, !busy && age < News ? theme.Key : stays || (!busy && age < TooOld) ? theme.Text : theme.Off, list, room);
    }

    private static int Rows(ReadOnlySpan<char> text, SizedFont font, Rgba color, DisplayList list, Box room)
    {
        var height = LineHeight(font);
        Span<int> ends = stackalloc int[Math.Clamp(room.Height / height, 1, 24)];
        var rows = font.Rows(text, room.Width, ends);
        var from = 0;
        for (var i = 0; i < rows; i++)
        {
            list.Text(new Box(room.X, room.Y + (i * height), room.Width, height), text[from..ends[i]].Trim(), font, color);
            from = ends[i];
        }
        return room.Y + (rows * height);
    }

    private static int Proof(EngineerCard card, OverlayStyle style, DisplayList list, Box room)
    {
        var height = LineHeight(style.Value);
        for (var i = 0; i < card.Proof.Count && room.Height >= height; i++)
        {
            list.Text(room with { Height = height }, card.Proof[i], style.Value, style.Theme.Text);
            room = Box.FromEdges(room.X, room.Y + height, room.Right, room.Bottom);
        }
        return room.Y;
    }

    /// <summary>Waits for the driver's button: a mark at the left edge, as for a chat message that is meant for him.</summary>
    private static int Proposal(string text, string tap, OverlayStyle style, DisplayList list, Box room)
    {
        var (theme, unit) = (style.Theme, style.Unit);
        int line = LineHeight(style.ValueBold), small = LineHeight(style.Label);
        var place = list.FillLater();
        var end = Rows(text, style.ValueBold, theme.Key, list, room with { Y = room.Y + unit, Height = Math.Min(2 * line, Math.Max(line, room.Height - small - (2 * unit))) });
        Span<char> buffer = stackalloc char[64];
        list.Text(new Box(room.X, end, room.Width, small), tap.Length > 0 ? Format.Join(buffer, $"TAP  {tap}") : "Press your confirm button", style.Label, theme.Caution);
        var block = Box.FromEdges(0, room.Y, list.Width, end + small + unit);
        list.Complete(place, block, theme.Mine);
        list.Fill(block with { Width = style.BarWidth }, theme.Caution);
        return block.Bottom;
    }

    // ---- in the garage ----

    private static void Garage(EngineerCard card, double age, string tap, OverlayStyle style, DisplayList list, Box room)
    {
        var unit = style.Unit;
        var steps = card.Steps.Count == 0 ? 0 : style.HeaderHeight + (Math.Min(card.Steps.Count, GarageRows) * style.RowHeight);
        var above = room with { Height = Math.Max(style.RowHeight, room.Height - steps - (card.Proposal.Length == 0 ? 0 : 3 * style.RowHeight)) };
        var y = Said(card, age, stays: true, style, list, above) + unit;
        if (card.Proof.Count > 0) y = Proof(card, style, list, Box.FromEdges(room.X, y, room.Right, above.Bottom)) + unit;
        if (card.Proposal.Length > 0) y = Proposal(card.Proposal, tap, style, list, Box.FromEdges(room.X, y, room.Right, room.Bottom)) + unit;
        if (steps > 0) Steps(card, style, list, Box.FromEdges(room.X, y, room.Right, room.Bottom));
    }

    private static void Steps(EngineerCard card, OverlayStyle style, DisplayList list, Box room)
    {
        var (theme, unit) = (style.Theme, style.Unit);
        var done = 0;
        for (var i = 0; i < card.Steps.Count; i++)
            if (card.Steps[i].Done == true) done++;
        Span<char> buffer = stackalloc char[24];
        var head = room with { Height = style.HeaderHeight };
        list.Fill(new Box(0, head.Y, list.Width, Math.Max(1, unit / 3)), theme.Line);
        list.Text(head, "TO DO", style.Label, theme.Label);
        list.Text(head, Format.Join(buffer, $"{done} of {card.Steps.Count} done"), style.Label, theme.Label, TextAlign.Right);
        var row = room with { Y = head.Bottom, Height = style.RowHeight };
        var fit = Math.Max(1, (room.Bottom - head.Bottom) / row.Height);
        for (var i = 0; i < card.Steps.Count && i < fit; i++, row = row.Offset(0, row.Height))
        {
            if (i == fit - 1 && card.Steps.Count > fit)
            {
                list.Text(row, Format.Join(buffer, $"and {card.Steps.Count - i} more"), style.Value, theme.Label);
                return;
            }
            Step(card.Steps[i], style, list, row);
        }
    }

    /// <summary>A box to tick, what to change, and from what to what. Checked in the game: a tick, or a warning when the game shows something else.</summary>
    private static void Step(CardStep step, OverlayStyle style, DisplayList list, Box row)
    {
        var (theme, unit, size) = (style.Theme, style.Unit, style.Value.Size);
        var box = new Box(row.X, row.Y + ((row.Height - size) / 2), size, size);
        if (step.Done == true) list.Shape(box, Shapes.Check, theme.Gain);
        else if (step.Done == false) list.Shape(box, Shapes.Warning, theme.Caution);
        else list.Stroke(box.Inset(1), theme.Label, Math.Max(1, unit / 3), unit * 0.6f);
        var right = row.Right;
        var ink = step.Done == true ? theme.Label : theme.Key;
        Right(step.To, style.ValueBold, ink);
        if (step.From.Length > 0)
        {
            var arrow = style.Label.Size;
            list.Shape(new Box(right - arrow - unit, row.Y + ((row.Height - arrow) / 2), arrow, arrow), Shapes.ChevronRight, theme.Label);
            right -= arrow + (2 * unit);
            Right(step.From, style.Value, theme.Label);
        }
        list.Text(Box.FromEdges(row.X + size + (2 * unit), row.Y, right - unit, row.Bottom), step.Text, style.Value, step.Done == true ? theme.Label : theme.Text);

        void Right(string text, SizedFont font, Rgba color)
        {
            list.Text(row with { Width = right - row.X }, text, font, color, TextAlign.Right);
            right -= (int)MathF.Ceiling(font.Measure(text));
        }
    }
}
