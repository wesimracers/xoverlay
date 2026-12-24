using Wsr.Core.Drawing;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Review;

/// <summary>Letters for the chart: names, what stands under them, numbers, and the sum at the end.</summary>
public readonly record struct BillFonts(SizedFont Name, SizedFont Detail, SizedFont Number, SizedFont Sum);

/// <summary>
/// The bill as a picture: every line with a bar to the right for what was lost and to the left for what was won, all from one
/// zero, and the sum below like on a receipt. The same for the page and for the picture that can be shared.
/// </summary>
public static class BillChart
{
    private const int Head = 26, Row = 44, Foot = 52;

    public static int HeightOf(RaceBill bill, float scale) => Px(Head + (Exact(bill).Count * Row) + Foot, scale);

    /// <summary>Those that add up.</summary>
    public static List<BillLine> Exact(RaceBill bill) => [.. bill.Lines.Where(line => !line.IsEstimate)];

    public static void Draw(DisplayList list, Box box, RaceBill bill, BillFonts fonts, float scale)
    {
        var lines = Exact(bill);
        var number = (int)fonts.Sum.Measure("+0000.0 s") + Px(8, scale);
        var name = Math.Max((box.Width - number) / 2, Px(200, scale));
        var bars = Box.FromEdges(box.X + name + Px(12, scale), box.Y, box.Right - number - Px(16, scale), box.Bottom - Px(Foot, scale));
        var (lost, won) = (Math.Max(0, lines.Max(line => line.Seconds)), Math.Max(0, -lines.Min(line => line.Seconds)));
        // Room for both words above the bars, also when nothing was lost or won.
        var zero = bars.X + Math.Clamp((int)(bars.Width * won / Math.Max(0.1f, lost + won)), Px(56, scale), bars.Width - Px(56, scale));
        var perSecond = Math.Min((zero - bars.X) / Math.Max(0.1f, won), (bars.Right - zero) / Math.Max(0.1f, lost));

        var head = bars with { Height = Px(Head - 6, scale) };
        Key(list, Box.FromEdges(head.X, head.Y, zero - Px(8, scale), head.Bottom), "won", UiTheme.Accent, fonts.Detail, TextAlign.Right, scale);
        Key(list, Box.FromEdges(zero + Px(8, scale), head.Y, head.Right, head.Bottom), "lost", UiTheme.Bad, fonts.Detail, TextAlign.Left, scale);
        var y = box.Y + Px(Head, scale);
        list.Fill(new Box(zero, y - Px(2, scale), Math.Max(1, Px(1, scale)), (lines.Count * Px(Row, scale)) + Px(2, scale)), UiTheme.InputBorder);
        foreach (var line in lines)
        {
            var row = new Box(box.X, y, box.Width, Px(Row, scale));
            if (y > box.Y + Px(Head, scale)) list.Fill(row with { Height = Math.Max(1, Px(1, scale)) }, UiTheme.Border);
            list.Text(new Box(row.X, row.Y + Px(3, scale), name, Px(20, scale)), BillWords.Title(line.Part), fonts.Name, UiTheme.Strong);
            list.Text(new Box(row.X, row.Y + Px(22, scale), name, Px(18, scale)), BillWords.Detail(line), fonts.Detail, UiTheme.Soft);
            Bar(list, zero, row, (int)MathF.Round(line.Seconds * perSecond), scale);
            list.Text(new Box(row.Right - number, row.Y, number, row.Height), Signed(line.Seconds), fonts.Number, UiTheme.Strong, TextAlign.Right);
            y = row.Bottom;
        }
        list.Fill(new Box(box.X, y + Px(5, scale), box.Width, Math.Max(1, Px(1, scale))), UiTheme.InputBorder);
        var foot = new Box(box.X, y + Px(8, scale), box.Width, Px(Foot - 10, scale));
        list.Text(foot with { Width = box.Width - number }, $"At the line after {bill.Laps} laps", fonts.Number, UiTheme.Strong);
        list.Text(foot with { X = foot.Right - number, Width = number }, Signed(bill.Gap), fonts.Sum, UiTheme.Strong, TextAlign.Right);
    }

    public static string Signed(float seconds)
    {
        Span<char> buffer = stackalloc char[16];
        return $"{Format.Signed(buffer, seconds)} s";
    }

    /// <summary>What a side and its colour mean.</summary>
    private static void Key(DisplayList list, Box box, string word, Rgba color, SizedFont font, TextAlign align, float scale)
    {
        var dot = Px(8, scale);
        var left = align == TextAlign.Left;
        list.Fill(new Box(left ? box.X : box.Right - dot, box.Y + ((box.Height - dot) / 2), dot, dot), color, Px(2, scale));
        list.Text(left ? Box.FromEdges(box.X + dot + Px(6, scale), box.Y, box.Right, box.Bottom) : box with { Width = box.Width - dot - Px(6, scale) }, word, font, UiTheme.Soft, align);
    }

    /// <summary>From the zero line outwards: square where it begins, round at its end.</summary>
    private static void Bar(DisplayList list, int zero, Box row, int length, float scale)
    {
        if (length == 0) return;
        var (thick, round, color) = (Px(16, scale), Px(4, scale), length > 0 ? UiTheme.Bad : UiTheme.Accent);
        var y = row.Y + ((row.Height - thick) / 2);
        var bar = length > 0 ? new Box(zero + 1, y, length, thick) : new Box(zero + length, y, -length, thick);
        if (bar.Width <= round) round = 0;
        list.Fill(bar, color, round);
        if (round > 0) list.Fill(length > 0 ? bar with { Width = bar.Width - round } : bar with { X = bar.X + round, Width = bar.Width - round }, color);
    }

    private static int Px(float value, float scale) => (int)MathF.Round(value * scale);
}
