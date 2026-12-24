using Wsr.Core.Drawing;
using Wsr.Core.Model;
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
            new("pos", "POS", "Position in class", 2.4f),
            new("number", "#", "Car number on its class colour", 4.2f, Align: TextAlign.Center),
            new("name", "DRIVER", "Driver name", 12, OnByDefault: false, Align: TextAlign.Left),
            new("car", "CAR", "Car maker", 3.6f, Align: TextAlign.Center),
            new("flag", "FLAG", "Country", 3, OnByDefault: false, Align: TextAlign.Center, Only: Sim.IRacing),
            new("rating", "iR", "Licence and iRating", 5.8f, Only: Sim.IRacing),
            new("gained", "P", "Places gained since the start", 2.8f, OnByDefault: false),
            new("best", "BEST", "Best lap", 7, OnByDefault: false),
            new("average", "AVG", "Your average lap minus theirs", 5, OnByDefault: false),
            new("last", "LAST", "Last lap", 7),
            new("incidents", "INC", "Incident points (a guess for other iRacing drivers)", 3.4f, OnByDefault: false),
            new("tyre", "T", "Wet or dry tyres", 1.8f, Align: TextAlign.Center),
            new("status", "ST", "Pit, penalty, damage, or lap of the last stop", 4.4f, Align: TextAlign.Center),
            new("penalty", "PEN", "Disqualified, penalty, damage or cut", 4.4f, OnByDefault: false, Align: TextAlign.Center),
            new("since-stop", "LPIT", "Laps since the last stop", 3.4f, OnByDefault: false),
            new("report", "RPT", "Click it when a row looks wrong", 2.2f, OnByDefault: false, Align: TextAlign.Center, Audience: Audience.DriverOnly),
            new("gap", "GAP", "Gap in the race including laps", 5.2f, OnByDefault: false),
            new("interval", "INT", "Seconds on the road", 5.8f),
        ],
        Options =
        [
            new NumberOption("ahead", "Cars ahead", "", 2, 1, 20, 1),
            new NumberOption("behind", "Cars behind", "", 2, 1, 20, 1),
            new NumberOption("average-laps", "Laps in AVG", "", 5, 1, 30, 1),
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
        var theme = style.Theme;
        ref readonly var car = ref race.Frame.Cars[row.Car];
        var mine = row.Car == race.Me;
        var plate = ClassPlates.For(driver, style.Plates, ClassRank(race, driver.ClassId));
        TableParts.ClassBar(list, style, y, style.RowHeight, plate);
        if (!mine && context.MarkedCars.Contains(row.Car))
            list.Text(new Box(style.BarWidth, y, style.Unit * 2, style.RowHeight), "!", style.ValueBold, theme.Caution, TextAlign.Center);
        Span<char> buffer = stackalloc char[24];
        var quiet = mine ? theme.Key : theme.Text;
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            switch (column.Spec.Id)
            {
                case "pos": list.Text(cell, car.ClassPosition > 0 ? Format.Whole(buffer, car.ClassPosition) : Format.Missing, style.ValueBold, theme.Key, TextAlign.Right); break;
                case "number": TableParts.Plate(list, style, cell, driver.CarNumber, plate); break;
                case "name": list.Text(cell, driver.Name, style.Value, quiet); break;
                case "car": list.Text(cell, TableParts.Maker(buffer, driver.CarName), style.Value, quiet, TextAlign.Center); break;
                case "flag": list.Text(cell, driver.Country, style.Value, quiet, TextAlign.Center); break;
                case "rating": Rating(list, style, cell, driver, quiet); break;
                case "gained": Gained(list, style, cell, race, row.Car); break;
                case "best": Lap(list, style, cell, buffer, race.Laps[row.Car].Best, quiet); break;
                case "last": Lap(list, style, cell, buffer, car.LastLap, quiet); break;
                case "average":
                    var laps = (int)style.Number("average-laps");
                    var difference = mine ? float.NaN : race.Laps[race.Me].AverageOf(laps) - race.Laps[row.Car].AverageOf(laps);
                    list.Text(cell, mine ? "" : Format.Signed(buffer, difference), style.Value, theme.ForDelta(difference, 0.05f), TextAlign.Right);
                    break;
                case "incidents":
                    var points = mine ? Reading.Measured(race.Incidents.Points < 0 ? float.NaN : race.Incidents.Points) : race.Status.Incidents(row.Car);
                    TableParts.Value(list, style, cell, Format.Number(buffer, points.Value), points.Trust, quiet);
                    break;
                case "tyre": TableParts.Tyre(list, style, cell, race.Tyres.Mark(row.Car)); break;
                case "status": TableParts.Status(list, style, cell, race.Status[row.Car], race.Pits[row.Car].LastStopLap); break;
                case "penalty": if (race.Status[row.Car] is CarStatus.Disqualified or CarStatus.Penalty or CarStatus.MustRepair or CarStatus.CutWarning) TableParts.Status(list, style, cell, race.Status[row.Car], -1); break;
                case "since-stop": list.Text(cell, race.Pits[row.Car].LastStopLap < 0 ? Format.Missing : Format.Whole(buffer, race.Pits[row.Car].StintLaps), style.Value, quiet, TextAlign.Right); break;
                case "report": list.Text(cell, "?", style.Value, theme.Label, TextAlign.Center); break;
                case "gap": if (!mine) RaceGap(list, style, cell, buffer, race, row.Car); break;
                case "interval": if (!mine) Interval(list, style, cell, buffer, row); break;
            }
        }
    }

    /// <summary>The key number. A line under it: a lap behind the player; over it: a lap ahead.</summary>
    private static void Interval(DisplayList list, OverlayStyle style, Box cell, Span<char> buffer, in RelativeRow row)
    {
        var theme = style.Theme;
        var color = row.LapsApart > 0 ? theme.LapUp : row.LapsApart < 0 ? theme.LapDown : theme.Key;
        TableParts.Value(list, style, cell, Format.Signed(buffer, row.Interval), row.Trust, color, style.Key);
        if (row.LapsApart == 0) return;
        var line = new Box(cell.X + (cell.Width / 4), row.LapsApart > 0 ? cell.Y + 1 : cell.Bottom - 3, cell.Width * 3 / 4, 2);
        list.Fill(line, color);
    }

    private static void RaceGap(DisplayList list, OverlayStyle style, Box cell, Span<char> buffer, RaceState race, int car)
    {
        if (!race.Standings.TryRow(car, out var theirs) || !race.Standings.TryRow(race.Me, out var mine) || !race.SameClass(car, race.Me)) return;
        var laps = mine.LapsDown - theirs.LapsDown;
        if (laps != 0)
        {
            var text = Format.Signed(buffer, laps, 0);
            buffer[text.Length] = 'L';
            list.Text(cell, buffer[..(text.Length + 1)], style.Value, style.Theme.Text, TextAlign.Right);
            return;
        }
        list.Text(cell, Format.Signed(buffer, mine.GapToLeader - theirs.GapToLeader), style.Value, style.Theme.Text, TextAlign.Right);
    }

    private static void Rating(DisplayList list, OverlayStyle style, Box cell, DriverEntry driver, Rgba color)
    {
        if (driver.Rating < 0) return;
        Span<char> buffer = stackalloc char[12];
        list.Text(cell, Format.Thousands(buffer, driver.Rating), style.Value, color, TextAlign.Right);
        if (driver.Licence.Length > 0) list.Text(new Box(cell.X, cell.Y, style.DigitsToPixels(1.4f), cell.Height), driver.Licence.AsSpan(0, 1), style.ValueBold, Licence(driver.Licence[0]));
    }

    /// <summary>iRacing's licence colours, lifted so that every letter is readable on the dark panel.</summary>
    private static Rgba Licence(char letter) => Rgba.Rgb(letter switch { 'R' => 0xFF5A52, 'D' => 0xFF9B45, 'C' => 0xF2DC3A, 'B' => 0x35C759, 'A' => 0x6E9BFF, _ => 0xF2F4F7 });

    private static void Gained(DisplayList list, OverlayStyle style, Box cell, RaceState race, int car)
    {
        if (!race.Standings.TryRow(car, out var row)) return;
        Span<char> buffer = stackalloc char[12];
        if (row.PlacesGained is not { } places)
        {
            list.Text(cell, Format.Missing, style.Value, style.Theme.Off, TextAlign.Right);
            return;
        }
        list.Text(cell, Format.Signed(buffer, places, 0), style.Value, places == 0 ? style.Theme.Label : places > 0 ? style.Theme.Gain : style.Theme.Loss, TextAlign.Right);
    }

    private static void Lap(DisplayList list, OverlayStyle style, Box cell, Span<char> buffer, float seconds, Rgba color) =>
        list.Text(cell, Format.LapTime(buffer, seconds, 1), style.Value, seconds > 0 ? color : style.Theme.Off, TextAlign.Right);

    private static int ClassRank(RaceState race, int classId)
    {
        var classes = race.Standings.Classes;
        for (var i = 0; i < classes.Length; i++)
            if (classes[i].ClassId == classId) return i + 1;
        return 1;
    }
}
