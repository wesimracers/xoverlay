using Wsr.Core.Drawing;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// His own sectors one below the other, as iRacing's box beside the delta has them: the one that he drives in now at the top, below it those that he has driven last, and then his last lap, his best one and his
/// optimum. Only the newest ones are shown, three unless he wants more: so it is equally large on every track, and a box that OBS has made for it fits.
/// </summary>
public sealed class SplitsOverlay : Overlay
{
    /// <summary>As long as nobody knows the track.</summary>
    private const int UsualSectors = 3;
    private const int Laps = 4;
    private const float NameDigits = 8.4f, TimeDigits = 8.8f, DeltaDigits = 6.2f, Same = 0.0005f;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "splits", Title = "Sectors", Purpose = "Your own sectors: the running one on top, below it the two before, your last lap, what this one will be, your best lap and your optimum.", Rate = 10, HoldsWhenBusy = false, GrowsDown = true, InGarageByDefault = true,
        Options =
        [
            new ChoiceOption("against", "Compare with", "", "lap", [("lap", "Your best lap"), ("best", "Your best sectors"), ("class", "Best of class")]),
            new ChoiceOption("order", "Order", "", "newest", [("newest", "Newest on top"), ("first", "Sector 1 on top")]),
            new NumberOption("rows", "Sectors shown", "Always the newest ones: the running one and those before it. However many the track has.", UsualSectors, 1, SectorBoard.MaxSectors, 1),
            new SwitchOption("laps", "Last, estimate, best and optimum", "The estimate is the time that this lap becomes if you drive the rest like your best one.", true),
        ],
    };

    private static int RowsOf(RaceState race, OverlayStyle style) => Math.Min(race.Sectors.Count > 0 ? race.Sectors.Count : UsualSectors, (int)style.Number("rows"));

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (style.Widened(style.DigitsToPixels(NameDigits + TimeDigits + DeltaDigits) + (4 * style.Unit)), style.HeightOf(RowsOf(context.Race, style) + (style.Switch("laps") ? Laps : 0), 1) + style.Unit);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, theme) = (context.Race, style.Theme);
        if (!style.IsGuest) list.Fill(new Box(0, 0, list.Width, list.Height), style.Panel);
        var against = style.Choice("against");
        list.Text(new Box(2 * style.Unit, 0, list.Width - (4 * style.Unit), style.HeaderHeight), against switch { "best" => "VS YOUR BEST SECTORS", "class" => "VS BEST OF CLASS", _ => "VS SESSION BEST LAP" }, style.Label, theme.Label);
        var row = new Box(0, style.HeaderHeight, list.Width, style.RowHeight);
        var rows = RowsOf(race, style);
        var isExample = context.Example && race.Sectors.Count == 0;
        var count = race.Sectors.Count > 0 ? race.Sectors.Count : UsualSectors;
        var now = isExample ? 2 : race.Sectors.Current(race.Me);
        // Nobody knows where he is: then the lap begins.
        var newest = Math.Max(0, now);
        for (var i = 0; i < rows; i++, row = row.Offset(0, row.Height))
        {
            // Of all sectors the newest ones, in the order that he wants.
            var sector = style.Choice("order") == "first" ? rows == count ? i : (newest - rows + 1 + i + count) % count : (newest - i + count) % count;
            if (race.FeelsFirst || (race.Me < 0 && !isExample)) Say(style, list, row, sector, theme.Off, float.NaN, float.NaN, BestOf.Nobody);
            else if (isExample) Say(style, list, row, sector, sector == 2 ? theme.Key : theme.Text, sector switch { 0 => 28.412f, 1 => 41.957f, _ => 12.4f }, sector switch { 0 => -0.062f, 1 => 0.184f, _ => 0.02f }, BestOf.Nobody, isRunning: sector == 2);
            else Sector(style, list, row, race, sector, against, isRunning: sector == now);
        }
        if (!style.Switch("laps")) return;
        list.Fill(new Box(2 * style.Unit, row.Y, list.Width - (4 * style.Unit), Math.Max(1, style.Unit / 4)), theme.Line);
        row = row.Offset(0, style.Unit);
        var (last, best) = race.FeelsFirst || race.Me < 0 ? (float.NaN, float.NaN) : (race.Frame.Cars[race.Me].LastLap, race.Laps.BestOf(race.Me));
        if (isExample) (last, best) = (110.284f, 109.918f);
        Lap(style, list, row, "Last", last, last - best, race.Me >= 0 && race.Laps[race.Me].All is [.., var newestLap] && (newestLap.Marks & LapMarks.Invalid) != 0 && !race.FeelsFirst);
        // As long as no lap of this session counts it is measured with the one that stands in for it, see DeltaBoard.
        var (estimate, ahead) = race.FeelsFirst || race.Me < 0 ? (float.NaN, float.NaN) : (race.Delta.Predicted(DeltaAgainst.SessionBest), race.Delta.Against(DeltaAgainst.SessionBest));
        if (isExample) (estimate, ahead) = (110.061f, 0.142f);
        Lap(style, list, row.Offset(0, row.Height), "Est.", estimate, race.Delta.IsStandIn(DeltaAgainst.SessionBest) && !isExample ? float.NaN : ahead, isInvalid: false);
        Lap(style, list, row.Offset(0, 2 * row.Height), "Best", best, float.NaN, isInvalid: false);
        Lap(style, list, row.Offset(0, 3 * row.Height), "Optimum", race.FeelsFirst ? float.NaN : isExample ? 109.702f : race.Sectors.Ideal(race.Me), float.NaN, isInvalid: false);
    }

    private static void Sector(OverlayStyle style, DisplayList list, Box row, RaceState race, int sector, string against, bool isRunning)
    {
        var theme = style.Theme;
        if (isRunning)
        {
            Say(style, list, row, sector, theme.Key, race.Sectors.Elapsed, against == "lap" ? race.Sectors.LostNow : float.NaN, BestOf.Nobody, isRunning: true);
            return;
        }
        // As it was when he left it, also when the line lies in between.
        foreach (ref readonly var driven in race.Sectors.Driven[..Math.Min(race.Sectors.Driven.Length, race.Sectors.Count)])
        {
            if (driven.Sector != sector) continue;
            var best = driven.AgainstClass <= Same ? BestOf.Class : driven.AgainstBest <= Same ? BestOf.Driver : BestOf.Nobody;
            Say(style, list, row, sector, theme.Text, driven.Time, against switch { "best" => driven.AgainstBest, "class" => driven.AgainstClass, _ => driven.AgainstLap }, best);
            return;
        }
        Say(style, list, row, sector, theme.Off, float.NaN, float.NaN, BestOf.Nobody);
    }

    private static (Box Name, Box Time, Box Delta) Cells(OverlayStyle style, Box row)
    {
        var (delta, time) = (style.DigitsToPixels(DeltaDigits), style.DigitsToPixels(TimeDigits));
        var right = row.Right - (2 * style.Unit);
        return (Box.FromEdges(row.X + (2 * style.Unit), row.Y, right - delta - time, row.Bottom), new Box(right - delta - time, row.Y, time, row.Height), new Box(right - delta, row.Y, delta, row.Height));
    }

    private static void Say(OverlayStyle style, DisplayList list, Box row, int sector, Rgba color, float time, float difference, BestOf best, bool isRunning = false)
    {
        var theme = style.Theme;
        if (isRunning) list.Fill(row, theme.Mine);
        Span<char> buffer = stackalloc char[14];
        var cells = Cells(style, row);
        list.Text(cells.Name, Format.Line(buffer, $"Sector {sector + 1}"), isRunning ? style.ValueBold : style.Value, color);
        TableParts.Time(list, style, cells.Time, isRunning && time >= 0 ? Math.Max(0.001f, time) : time, 3, color, best);
        list.Text(cells.Delta, float.IsNaN(difference) ? Format.Missing : Format.Signed(buffer, MathF.Abs(difference) < 0.005f ? 0 : difference, 2), style.Value, float.IsNaN(difference) || color == theme.Off ? theme.Off : theme.ForDelta(difference), TextAlign.Right);
    }

    private static void Lap(OverlayStyle style, DisplayList list, Box row, string name, float time, float difference, bool isInvalid)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[14];
        var cells = Cells(style, row);
        list.Text(cells.Name, name, style.Value, theme.Label);
        if (isInvalid && time > 0) TableParts.Struck(list, style, cells.Time, time, 3);
        else TableParts.Time(list, style, cells.Time, time, 3, theme.Key);
        if (!float.IsNaN(difference)) list.Text(cells.Delta, Format.Signed(buffer, MathF.Abs(difference) < 0.005f ? 0 : difference, 2), style.Value, theme.ForDelta(difference), TextAlign.Right);
    }
}
