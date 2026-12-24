using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Ui;

namespace Wsr.Core.Review;

/// <summary>The bill as a picture for others: the driver's own result and the lines, without the name or the number of anybody else.</summary>
public static class ReviewPicture
{
    private const int Width = 1200, Side = 56;
    private const float Scale = 1.35f;

    /// <summary>Whoever asks for it disposes it.</summary>
    public static Surface Draw(SessionRecord race, RaceBill bill, FontSet fonts)
    {
        var list = Compose(race, bill, fonts);
        var picture = new Surface(list.Width, list.Height);
        Painter.PaintAll(picture, list, fonts);
        return picture;
    }

    internal static DisplayList Compose(SessionRecord race, RaceBill bill, FontSet fonts)
    {
        bill = bill with { Number = "", Name = "" };
        SizedFont small = Font(18, 500), body = Font(21, 500), bold = Font(21, 600), title = Font(36, 600), large = Font(84, 600), sum = Font(28, 600);
        var chart = BillChart.HeightOf(bill, Scale);
        const int top = 250, foot = 84;
        var list = new DisplayList();
        list.Begin(Width, top + chart + foot, UiTheme.Card);
        var place = race.ClassPlace > 0 ? $"P{race.ClassPlace}" : "";
        var left = Side + (place.Length > 0 ? (int)large.Measure(place) + 36 : 0);
        list.Text(new Box(Side, 44, Width - (2 * Side), 28), string.Join("  \u00B7  ", new[] { race.Track, race.Car }.Where(part => part.Length > 0)), body, UiTheme.Soft);
        list.Text(new Box(Side, 84, left, 96), place, large, UiTheme.Strong);
        if (place.Length > 0) list.Text(new Box(Side, 178, 300, 26), $"of {race.CarsInClass} in {(race.Class.Length > 0 ? race.Class : "class")}", small, UiTheme.Soft);
        var row = new Box(left, 92, Width - left - Side, 48);
        foreach (var sentence in BillWords.Headline(race, bill))
        {
            var isFirst = row.Y == 92;
            list.Text(row, sentence, isFirst ? title : body, isFirst ? UiTheme.Strong : UiTheme.Text);
            row = row with { Y = row.Bottom + (isFirst ? 4 : 0), Height = 28 };
        }
        BillChart.Draw(list, new Box(Side, top - 24, Width - (2 * Side), chart), bill, new BillFonts(bold, small, bold, sum), Scale);
        var line = new Box(Side, list.Height - 64, Width - (2 * Side), 28);
        Logo.Draw(list, line with { Width = 28 }, UiTheme.Soft, UiTheme.Accent);
        list.Text(line with { X = line.X + 40, Width = 300 }, "wesimracers", bold, UiTheme.Text);
        list.Text(line, $"{race.At.LocalDateTime:d MMMM yyyy}", small, UiTheme.Soft, TextAlign.Right);
        return list;

        SizedFont Font(int size, int weight) => fonts.Get(BuiltInFonts.Family, weight, size);
    }
}
