using Wsr.Core.Drawing;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>Cars around the player on the road. The question it answers: who is near me, and do I fight or let go?</summary>
public sealed class RelativeOverlay : Overlay
{
    public override OverlaySpec Spec { get; } = new()
    {
        Id = "relative", Title = "Relative", Purpose = "Who is near you on the road: fight or let go?", Rate = 5, OnByDefault = true,
        Columns =
        [
            CarColumns.Position, CarColumns.Number, CarColumns.Name, CarColumns.Car, CarColumns.Flag, CarColumns.Rating, CarColumns.Gained, CarColumns.Best, CarColumns.Average, CarColumns.Last,
            CarColumns.Incidents, CarColumns.Tyre, CarColumns.Status, CarColumns.Penalty, CarColumns.SinceStop, CarColumns.Energy with { OnByDefault = false },
            new("report", "RPT", "Report a row that looks wrong", 2.6f, OnByDefault: false, Align: TextAlign.Center, Audience: Audience.DriverOnly),
            new("gap", "GAP", "Gap in the race including laps", 5.2f, OnByDefault: false),
            new("interval", "INT", "Seconds on the road", 6.6f),
        ],
        Options =
        [
            new NumberOption("ahead", "Cars ahead", "", 2, 1, 20, 1),
            new NumberOption("behind", "Cars behind", "", 2, 1, 20, 1),
            CarColumns.AverageLaps,
            new SwitchOption("headers", "Column headers", "", true),
        ],
    };

    public override bool WantsClicks(OverlayStyle style) => HasColumn(style, "report");

    public override AppCommand Click(OverlayContext context, OverlayStyle style, int x, int y)
    {
        foreach (var column in style.Columns)
        {
            if (column.Spec.Id != "report" || x < column.X || x >= column.X + column.Width) continue;
            var row = (y - (style.Switch("headers") ? style.HeaderHeight : 0)) / style.RowHeight;
            var above = (int)style.Number("ahead");
            var race = context.Race;
            var car = row < above ? CarAt(race.Relative.Ahead, above - 1 - row) : row == above ? race.Me : CarAt(race.Relative.Behind, row - above - 1);
            return car < 0 ? default : new AppCommand(CommandKind.SaveEvidence, $"relative:{car}");
        }
        return default;
    }

    private static int CarAt(ReadOnlySpan<RelativeRow> rows, int index) => (uint)index < (uint)rows.Length ? rows[index].Car : -1;

    private static bool HasColumn(OverlayStyle style, string id)
    {
        foreach (var column in style.Columns)
            if (column.Spec.Id == id) return true;
        return false;
    }

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        var rows = (int)style.Number("ahead") + (int)style.Number("behind") + 1;
        return (style.TableWidth, (rows * style.RowHeight) + (style.Switch("headers") ? style.HeaderHeight : 0));
    }

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var y = 0;
        if (style.Switch("headers"))
        {
            TableParts.Headers(list, style, 0);
            y = style.HeaderHeight;
        }
        int above = (int)style.Number("ahead"), below = (int)style.Number("behind");
        var ahead = race.Relative.Ahead;
        for (var i = above - 1; i >= 0; i--, y += style.RowHeight)
            if (i < ahead.Length) Row(context, style, list, y, ahead[i]);
        list.Fill(new Box(0, y, list.Width, style.RowHeight), style.Theme.Mine);
        if (race.Me >= 0) Row(context, style, list, y, new RelativeRow { Car = race.Me, Interval = float.NaN });
        y += style.RowHeight;
        var behind = race.Relative.Behind;
        for (var i = 0; i < below; i++, y += style.RowHeight)
            if (i < behind.Length) Row(context, style, list, y, behind[i]);
    }

    private static void Row(OverlayContext context, OverlayStyle style, DisplayList list, int y, in RelativeRow row)
    {
        var race = context.Race;
        if (race.Info.Driver(row.Car) is not { } driver) return;
        var mine = row.Car == race.Me;
        var plate = ClassPlates.For(driver, style.Plates, TableParts.ClassRank(race, driver.ClassId));
        TableParts.ClassBar(list, style, y, style.RowHeight, plate);
        if (!mine && context.MarkedCars.Contains(row.Car))
            list.Text(new Box(style.BarWidth, y, style.Unit * 2, style.RowHeight), "!", style.ValueBold, style.Theme.Caution, TextAlign.Center);
        var cells = new CarRow(context, style, list, row.Car, driver)
        {
            Place = race.Standings.TryRow(row.Car, out var place) ? place.ClassPosition : race.Frame.Cars[row.Car].ClassPosition, SameLap = row.LapsApart == 0, Plate = plate.Plate, Ink = plate.Ink,
        };
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            if (cells.Draw(column.Spec.Id, cell) || mine) continue;
            switch (column.Spec.Id)
            {
                case "report": list.Text(cell, "?", style.Value, style.Theme.Label, TextAlign.Center); break;
                case "gap": RaceGap(list, style, cell, race, row); break;
                case "interval": Interval(list, style, cell, race, row); break;
            }
        }
        TableParts.Point(context, style, list, y, row.Car);
    }

    /// <summary>The key number. A line under it: a lap behind the player; over it: a lap ahead.</summary>
    private static void Interval(DisplayList list, OverlayStyle style, Box cell, RaceState race, in RelativeRow row)
    {
        Span<char> buffer = stackalloc char[24];
        var theme = style.Theme;
        var color = row.LapsApart > 0 ? theme.LapUp : row.LapsApart < 0 ? theme.LapDown : theme.Key;
        // Not heard from for a second: nobody knows where he is now.
        var trust = race.Frame.SessionTime - race.Frame.Cars[row.Car].SeenAt > 1 ? Trust.Old : row.Trust;
        TableParts.Value(list, style, cell, Format.Signed(buffer, row.Interval), trust, color, style.Key);
        if (row.LapsApart == 0) return;
        var line = new Box(cell.X + (cell.Width / 4), row.LapsApart > 0 ? cell.Y + 1 : cell.Bottom - 3, cell.Width * 3 / 4, 2);
        list.Fill(line, color);
    }

    /// <summary>Where he is in the race, not on the road: "+2L" = two laps ahead. In the own class by the times of the standings.</summary>
    private static void RaceGap(DisplayList list, OverlayStyle style, Box cell, RaceState race, in RelativeRow row)
    {
        Span<char> buffer = stackalloc char[24], number = stackalloc char[12];
        var (laps, seconds) = (row.LapsApart, row.Interval);
        if (race.SameClass(row.Car, race.Me) && race.Standings is { Mine: { } table } standings && standings.TryRow(row.Car, out var theirs) && standings.TryRow(race.Me, out var mine))
            (laps, seconds) = (mine.LapsDown - theirs.LapsDown, Behind(table, mine) - Behind(table, theirs));
        var text = laps == 0 ? Format.Signed(buffer, seconds) : Format.Line(buffer, $"{Format.Signed(number, laps, 0)}L");
        list.Text(cell, text, style.Value, laps == 0 && float.IsNaN(seconds) ? style.Theme.Off : style.Theme.Text, TextAlign.Right);
    }

    /// <summary>The leader himself has no gap to the leader.</summary>
    private static float Behind(ClassTable table, in StandingRow row) => row.Car == table.Leader ? 0 : row.GapToLeader;
}
