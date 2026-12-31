using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The player's class: the first places, the cars around him, a dotted line where places are left out. Below it the first ones of every other class
/// under a heading of their own. It is the same table in the car and out of it, and in a race it moves only when he comes over the line, see
/// <see cref="StandingsBoard.Shown"/>. The leader of a class has no gap, so his lap stands in that place.
/// </summary>
// public sealed class StandingsOverlay : Overlay  // 261226-160929 CLA
public sealed class StandingsOverlay : TableOverlay  // 261226-160929 CLA
{
    private const int MostClasses = 16;
    /// <summary>Seconds. Who has won or lost a place has a small arrow for so long.</summary>
    private const double News = 5;
    /// <summary>Laps until the next stop of a car that needs none.</summary>
    private const float NoStop = float.PositiveInfinity;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "standings", Title = "Standings", Purpose = "Where are you in your class, and who decides your race?", Rate = 2, OnByDefault = true, InGarageByDefault = true,
        Columns =
        [
            CarColumns.Position with { Digits = 3.4f }, CarColumns.Number, CarColumns.Name, CarColumns.Car, CarColumns.Flag, CarColumns.Rating with { OnByDefault = false }, CarColumns.Gained, CarColumns.Best,
            CarColumns.Average, CarColumns.Last with { Digits = 6.4f }, CarColumns.Incidents, CarColumns.Tyre, CarColumns.Status, CarColumns.Penalty, CarColumns.SinceStop,
            new("pit-time", "PIT", "Seconds in the pit lane at the last stop", 4.4f, OnByDefault: false), CarColumns.Energy,
            new("stop", "STOP", "When he must stop (or that he saves, or is damaged)", 4.4f, Align: TextAlign.Center, Audience: Audience.NotRivals),
            new("gap", "GAP", "Gap to the class leader (for the leader: his lap)", 6),
            new("interval", "INT", "Gap to the car one place ahead", 4.6f),
        ],
        Options =
        [
            new NumberOption("top", "Places from the top", "Of your class, always shown.", 3, 0, 10, 1),
            new NumberOption("ahead", "Places ahead of you", "", 3, 1, 15, 1),
            new NumberOption("behind", "Places behind you", "", 3, 1, 15, 1),
            new NumberOption("others", "Rows for each other class", "Under the name of the class. 0 = only your own class.", 1, 0, 5, 1),
            // CarColumns.AverageLaps,  // 261227-120102 CLA
            CarColumns.AverageLaps, CarColumns.BestCounts,  // 261227-120102 CLA
            new SwitchOption("best-laps", "Fastest last laps", "The three best last laps of your class above the table.", false),
            new SwitchOption("headers", "Column headers", "", true),
            .. Strips,
        ],
    };

    // ---- size ----

    /// <summary>Rows of the player's class.</summary>
    private static int OwnRows(OverlayStyle style) => (int)(style.Number("top") + style.Number("ahead") + style.Number("behind")) + 1;

    /// <summary>Above the rows stand the name of the class, the headings and the three fastest last laps.</summary>
    // public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>  // 261226-160929 CLA
    protected override (int Width, int Height) MeasureRows(OverlayContext context, OverlayStyle style) =>  // 261226-160929 CLA
        (style.TableWidth, style.HeightOf(1 + RowsOf(context.Race, style), (style.Switch("headers") ? 1 : 0) + (style.Switch("best-laps") ? 1 : 0)));

    /// <summary>Counted from the list of entries: that is complete from the start, the order on track comes later.</summary>
    private static int RowsOf(RaceState race, OverlayStyle style)
    {
        Span<(int Class, int Cars)> classes = stackalloc (int, int)[MostClasses];
        var count = 0;
        foreach (var driver in race.Info.Drivers)
        {
            if (driver is not { IsPaceCar: false, IsSpectator: false }) continue;
            var at = 0;
            while (at < count && classes[at].Class != driver.ClassId) at++;
            if (at == MostClasses) continue;
            if (at == count) classes[count++] = (driver.ClassId, 0);
            classes[at].Cars++;
        }
        if (count == 0) return OwnRows(style);
        // Without a car of his own the first class stands in for his.
        var mine = race.Info.Driver(race.Me)?.ClassId ?? classes[0].Class;
        var (rows, others) = (0, (int)style.Number("others"));
        foreach (var (type, cars) in classes[..count]) rows += type == mine ? Math.Min(cars, OwnRows(style)) : others > 0 ? 1 + Math.Min(cars, others) : 0;
        return rows;
    }

    // ---- picture ----

    // public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)  // 261226-160929 CLA
    protected override void ComposeRows(OverlayContext context, OverlayStyle style, DisplayList list)  // 261226-160929 CLA
    {
        var race = context.Race;
        var own = Own(race.Standings);
        if (own is not null) ClassStrip(context, style, list, 0, own);
        var y = style.RowHeight;
        if (style.Switch("best-laps"))
        {
            if (own is not null && !race.FeelsFirst) BestLaps(style, list, y, race, own);
            y += style.HeaderHeight;
        }
        if (style.Switch("headers"))
        {
            TableParts.Headers(list, style, y);
            y += style.HeaderHeight;
        }
        if (own is null) return;

        AllClasses(context, style, list, y, own, (list.Height - y) / style.RowHeight);
    }

    /// <summary>His class. As long as nobody of it is there, the first one in which somebody is.</summary>
    private static ClassTable? Own(StandingsBoard standings)
    {
        ClassTable? first = null;
        foreach (var table in standings.Shown)
        {
            if (table.Count == 0) continue;
            if (table.ClassId == standings.Mine?.ClassId) return table;
            first ??= table;
        }
        return first;
    }

    /// <summary>His class, and the first ones of each other class under its name. Those stand at the bottom: nothing moves when a car of his class leaves.</summary>
    private void AllClasses(OverlayContext context, OverlayStyle style, DisplayList list, int y, ClassTable own, int room)
    {
        var classes = context.Race.Standings.Shown;
        var (each, others) = ((int)style.Number("others"), 0);
        foreach (var table in classes)
            if (table != own && table.Count > 0 && each > 0) others += 1 + Math.Min(table.Count, each);
        // The window keeps its size while he drives, however many join meanwhile. What room there is belongs to his class first.
        others = Math.Clamp(room - Math.Min(own.Count, OwnRows(style)), 0, others);
        Rows(context, style, list, y, own, Math.Min(OwnRows(style), room - others));
        y = list.Height - (others * style.RowHeight);
        foreach (var table in classes)
        {
            if (table == own || table.Count == 0) continue;
            // A name without a car under it says nothing.
            if (others < 2) return;
            ClassStrip(context, style, list, y, table);
            var rows = Math.Min(Math.Min(table.Count, each), others - 1);
            Rows(context, style, list, y + style.RowHeight, table, rows);
            y += (rows + 1) * style.RowHeight;
            others -= rows + 1;
        }
    }

    /// <summary>The class in words on its colour, the player's place in it, and how strong the field is.</summary>
    private static void ClassStrip(OverlayContext context, OverlayStyle style, DisplayList list, int y, ClassTable table)
    {
        var (race, theme) = (context.Race, style.Theme);
        if (table.Count == 0 || race.Info.Driver(table.Rows[0].Car) is not { } leader) return;
        Span<char> buffer = stackalloc char[24];
        var plate = ClassPlates.For(leader, style.Plates, TableParts.ClassRank(race, table.ClassId));
        list.Fill(new Box(0, y, list.Width, style.RowHeight), theme.PanelAlt);
        TableParts.ClassBar(list, style, y, style.RowHeight, plate);
        var (x, end) = (style.BarWidth + style.Unit, list.Width - (2 * style.Unit));
        var code = new Box(x, y, Math.Min(list.Width - x, Math.Max(style.DigitsToPixels(5), (int)style.ValueBold.Measure(plate.Code) + (2 * style.Unit))), style.RowHeight);
        TableParts.Plate(list, style, code, plate.Code, plate.Plate, plate.Ink);
        x = code.Right + (2 * style.Unit);

        var place = 0;
        foreach (ref readonly var row in table.Rows)
            if (row.Car == race.Me) place = row.ClassPosition;
        if (place > 0) Write(Format.Line(buffer, $"P{place}"), style.ValueBold, theme.Key);
        Write(Format.Line(buffer, $"{(place > 0 ? "/" : " ")}{table.Count}"), style.Value, theme.Label);
        if (place == 0) Write(" CARS", style.Label, theme.Label);
        x += 3 * style.Unit;
        if (table.StrengthOfField > 0)
        {
            var strength = Format.Thousands(buffer, table.StrengthOfField);
            // The word without its number says nothing.
            if (x + Wide("SOF ", style.Label) + Wide(strength, style.Value) > end) x = end;
            else
            {
                Write("SOF ", style.Label, theme.Label);
                Write(strength, style.Value, theme.Text);
            }
        }
        var net = race.Strategy.NetPosition;
        if (place == 0 || net <= 0 || net == place || context.HidesPlans) return;
        // The place he really has when everybody's stops are counted, at the right edge.
        var text = Format.Line(buffer, $"P{net}");
        var left = end - style.Unit - Wide("NET", style.Label) - Wide(text, style.ValueBold);
        if (left < x) return;
        x = left;
        Write("NET", style.Label, theme.Label);
        x += style.Unit;
        Write(text, style.ValueBold, theme.Text);

        // With few columns there is not room for everything: what does not fit stays away, and all that follows it.
        void Write(ReadOnlySpan<char> text, SizedFont font, Rgba color)
        {
            var width = Wide(text, font);
            if (x + width <= end) list.Text(new Box(x, y, width + 1, style.RowHeight), text, font, color);
            else x = end;
            x += width;
        }

        static int Wide(ReadOnlySpan<char> text, SizedFont font) => (int)MathF.Ceiling(font.Measure(text));
    }

    /// <summary>The three fastest last laps of the class: who is quick right now, whatever his place.</summary>
    private static void BestLaps(OverlayStyle style, DisplayList list, int y, RaceState race, ClassTable table)
    {
        Span<int> best = [-1, -1, -1];
        Span<char> buffer = stackalloc char[16];
        for (var n = 0; n < best.Length; n++)
            foreach (ref readonly var row in table.Rows)
                if (!best[..n].Contains(row.Car) && race.Laps[row.Car].LastCounts && (best[n] < 0 || race.Laps[row.Car].Last < race.Laps[best[n]].Last)) best[n] = row.Car;
        var left = style.BarWidth + style.Unit;
        var width = (list.Width - left - style.Unit) / best.Length;
        for (var n = 0; n < best.Length; n++)
        {
            if (best[n] < 0 || race.Info.Driver(best[n]) is not { } driver) return;
            var cell = new Box(left + (n * width), y, width - style.Unit, style.HeaderHeight);
            var number = (int)MathF.Ceiling(style.Label.Measure(driver.CarNumber));
            var time = Format.LapTime(buffer, race.Laps[best[n]].Last, 2);
            if (number + style.Unit + style.Label.Measure(time) > cell.Width) return;
            list.Text(cell, driver.CarNumber, style.Label, style.Theme.Label);
            list.Text(cell with { X = cell.X + number + style.Unit, Width = cell.Width - number - style.Unit }, time, style.Label, n == 0 ? style.Theme.Best : style.Theme.Text);
        }
    }

    /// <summary>The first places, then those around the player. Without him in it: from the top.</summary>
    private static void Rows(OverlayContext context, OverlayStyle style, DisplayList list, int y, ClassTable table, int rows)
    {
        rows = Math.Min(rows, table.Count);
        if (rows <= 0) return;
        var race = context.Race;
        var (me, fastest) = (-1, TableParts.FastestLast(race, table));
        for (var i = 0; i < table.Count; i++)
            if (table.Rows[i].Car == race.Me) me = i;
        // With less room than he has chosen those behind him go first, then the top, then those ahead, and never he himself.
        var ahead = Math.Min((int)style.Number("ahead"), rows - 1);
        var top = me < 0 ? rows : Math.Min(rows - 1 - ahead, (int)style.Number("top"));
        var from = me < 0 ? top : Math.Clamp(me - ahead, top, table.Count - (rows - top));
        for (var i = 0; i < rows; i++)
            Row(context, style, list, y + (i * style.RowHeight), table, i < top ? i : from + i - top, me, fastest);
        if (top > 0 && from > top && rows > top) TableParts.LeftOut(list, style, y + (top * style.RowHeight));
    }

    private static void Row(OverlayContext context, OverlayStyle style, DisplayList list, int y, ClassTable table, int index, int me, int fastest)
    {
        var (race, theme) = (context.Race, style.Theme);
        ref readonly var row = ref table.Rows[index];
        if (race.Info.Driver(row.Car) is not { } driver) return;
        var mine = index == me;
        if (mine) list.Fill(new Box(0, y, list.Width, style.RowHeight), theme.Mine);
        var plate = ClassPlates.For(driver, style.Plates, TableParts.ClassRank(race, table.ClassId));
        if (mine) TableParts.ClassBar(list, style, y, style.RowHeight, plate);
        var isMarked = !mine && context.MarkedCars.Contains(row.Car);
        if (isMarked) TableParts.Marked(list, style, y);
        // The heading has the colour of the class already. In its rows only the player's own car wears it.
        var cells = new CarRow(context, style, list, row.Car, driver)
        {
            Place = row.ClassPosition, PlacesGained = row.PlacesGained, SameLap = me < 0 || row.LapsDown == table.Rows[me].LapsDown, Fastest = row.Car == fastest, Plate = mine ? plate.Plate : theme.Line, Ink = mine ? plate.Ink : theme.Key,
        };
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            switch (column.Spec.Id)
            {
                case "pos":
                    cells.Draw("pos", cell);
                    var (movedAt, places) = race.Standings.MovedIn(row.Car);
                    if (isMarked || race.Now - movedAt >= News) break;
                    var size = 3 * style.Unit;
                    list.Shape(new Box(cell.X - (style.Unit / 2), cell.Y + ((cell.Height - size) / 2), size, size), places > 0 ? Shapes.TriangleUp : Shapes.TriangleDown, places > 0 ? theme.Gain : theme.Loss);
                    break;
                // Without a race the gap is the difference of the best laps.
                case "gap" or "interval" when race.FeelsFirst && mine: TableParts.Later(list, style, cell); break;
                case "gap" when row.Car == table.Leader: LeadersLap(list, style, cell, race, table, mine ? theme.LabelOnMine : theme.Label); break;
                case "gap": Behind(list, style, cell, race, row.LapsDown, row.GapToLeader, mine ? theme.Key : theme.Text, style.Value); break;
                case "interval" when index == 0: break;
                case "interval":
                    // He races the car ahead, not the leader.
                    var isNext = me >= 0 && Math.Abs(index - me) <= 1;
                    Behind(list, style, cell, race, row.IntervalLaps, row.Interval, isNext ? theme.Key : theme.Text, isNext ? style.ValueBold : style.Value);
                    break;
                case "stop" when !race.Session.IsRace || race.Laps[row.Car].Finished: break;
                case "stop" when mine:
                    var tank = race.Scarcer;
                    // Whoever saves to the flag has no stop to come either: the strategist knows.
                    LapsLeft(list, style, cell, tank.Margin >= 0 || race.Strategy.Plan is { Stops.Count: 0 } ? NoStop : tank.LapsLeft, tank.LapsKnown == 0 ? Trust.Estimated : Trust.Measured, theme.Key);
                    break;
                case "stop": Stop(list, style, cell, race.Strategy.PlanOf(row.Car), TableParts.IsFresh(race, row.Car)); break;
                case "pit-time": PitTime(list, style, cell, race.Pits[row.Car]); break;
                default: cells.Draw(column.Spec.Id, cell); break;
            }
        }
        TableParts.Point(context, style, list, y, row.Car);
    }

    // ---- cells ----

    /// <summary>The leader is behind nobody: on which lap he is, or his best lap where that decides.</summary>
    private static void LeadersLap(DisplayList list, OverlayStyle style, Box cell, RaceState race, ClassTable table, Rgba color)
    {
        Span<char> buffer = stackalloc char[16];
        if (!race.Session.IsRace) list.Text(cell, Format.LapTime(buffer, race.Laps.BestOf(table.Leader), 2), style.Value, color, TextAlign.Right);
        else if (table.LeaderLap > 0) list.Text(cell, Format.Line(buffer, $"L{table.LeaderLap}"), style.Value, color, TextAlign.Right);
    }

    /// <summary>Whole laps, else tenths in a race, hundredths where the best lap decides, whole seconds from a hundred on.</summary>
    private static void Behind(DisplayList list, OverlayStyle style, Box cell, RaceState race, int laps, float seconds, Rgba color, SizedFont font)
    {
        Span<char> buffer = stackalloc char[16];
        var text = laps > 0 ? Format.Line(buffer, $"{laps}L") : Format.Number(buffer, seconds, seconds >= 99.95f ? 0 : race.Session.IsRace ? 1 : 2);
        list.Text(cell, text, font, laps <= 0 && float.IsNaN(seconds) ? style.Theme.Off : color, TextAlign.Right);
    }

    /// <summary>When he must stop: "6L" measured, "~6L" our guess, "NONE" when he can go to the end. Or why he may come earlier or later than that.</summary>
    /// <param name="isFresh">The game has told his energy a moment ago.</param>
    internal static void Stop(DisplayList list, OverlayStyle style, Box cell, in RivalPlan plan, bool isFresh)
    {
        var theme = style.Theme;
        if (plan.Damaged) TableParts.Tag(list, style, cell, "DMG", theme.Caution, theme.Panel);
        else if (plan.SavingFuel) TableParts.Tag(list, style, cell, "SAVE", theme.Line, theme.Key);
        else if (plan.Trust != Trust.Unknown && float.IsNaN(plan.LapsUntilStop)) LapsLeft(list, style, cell, NoStop, plan.Trust, theme.Text);
        else if (!float.IsNaN(plan.EnergyLaps)) LapsLeft(list, style, cell, plan.EnergyLaps, isFresh ? Trust.Measured : Trust.Old, theme.Text);
        else LapsLeft(list, style, cell, plan.LapsUntilStop, Trust.Estimated, theme.Text);
    }

    private static void LapsLeft(DisplayList list, OverlayStyle style, Box cell, float laps, Trust trust, Rgba color)
    {
        if (float.IsPositiveInfinity(laps))
        {
            list.Text(cell, "NONE", style.Label, color, TextAlign.Center);
            return;
        }
        Span<char> buffer = stackalloc char[12];
        TableParts.Value(list, style, cell, float.IsNaN(laps) ? Format.Missing : Format.Line(buffer, $"{(int)laps}L"), float.IsNaN(laps) ? Trust.Unknown : trust, color, align: TextAlign.Center);
    }

    private static void PitTime(DisplayList list, OverlayStyle style, Box cell, CarPits pits)
    {
        Span<char> buffer = stackalloc char[12];
        var seconds = pits.InLane || pits.LastStopLap >= 0 ? pits.LaneSeconds : float.NaN;
        list.Text(cell, Format.Number(buffer, seconds, pits.InLane || seconds >= 99.95f ? 0 : 1), style.Value, float.IsNaN(seconds) ? style.Theme.Off : pits.InLane ? style.Theme.Key : style.Theme.Text, TextAlign.Right);
    }
}
