using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>Whose best a time is.</summary>
public enum BestOf : byte { Nobody, Driver, Class }

/// <summary>Pieces that every table overlay shares, so a class plate or a pit sign looks the same everywhere.</summary>
public static class TableParts
{
    /// <summary>The sign beside everything that is the best of a whole class.</summary>
    private static readonly int Star = Shapes.Add("M12 2 L14.9 8.9 L22.4 9.5 L16.7 14.4 L18.4 21.7 L12 17.8 L5.6 21.7 L7.3 14.4 L1.6 9.5 L9.1 8.9 Z");
    private const int MostDots = 1024;
    private static readonly string Dots = new('·', MostDots);

    /// <summary>The coloured bar at the left edge, cut into as many blocks as the class is steps away from the fastest.</summary>
    public static void ClassBar(DisplayList list, OverlayStyle style, int y, int height, in ClassPlate plate)
    {
        var gap = Math.Max(1, style.Unit / 2);
        var block = (height - (2 * style.Hair) - (gap * (plate.Notches - 1))) / plate.Notches;
        for (var i = 0; i < plate.Notches; i++) list.Fill(new Box(0, y + style.Hair + (i * (block + gap)), style.BarWidth, block), plate.Plate);
    }

    /// <summary>One of its sessions has ten hours or more: clocks and what is left of it need more digits.</summary>
    public static bool IsLong(RaceInfo info) => info.Sessions.Any(static session => session.TimeLimit >= 36_000);

    /// <summary>1 for the fastest class of the session.</summary>
    public static int ClassRank(RaceState race, int classId)
    {
        var classes = race.Standings.Classes;
        for (var i = 0; i < classes.Length; i++)
            if (classes[i].ClassId == classId) return i + 1;
        return 1;
    }

    /// <summary>The car with the best last lap of a class, -1 when nobody has one.</summary>
    public static int FastestLast(RaceState race, ClassTable table)
    {
        var fastest = -1;
        foreach (ref readonly var row in table.Rows)
            if (race.Laps[row.Car].LastCounts && (fastest < 0 || race.Laps[row.Car].Last < race.Laps[fastest].Last)) fastest = row.Car;
        return fastest;
    }

    /// <summary>A plate leaves a little air above and below, so that those of two rows do not touch.</summary>
    private static Box Inner(OverlayStyle style, Box cell) => cell.Inset(0, Math.Max(1, (cell.Height - style.Value.LineHeight) / 2));

    /// <summary>A car number or a class on its colour.</summary>
    public static void Plate(DisplayList list, OverlayStyle style, Box cell, ReadOnlySpan<char> text, Rgba plate, Rgba ink, SizedFont? font = null)
    {
        list.Fill(Inner(style, cell), plate, style.Unit * 0.6f);
        list.Text(cell, text, Fitting(style, text, cell.Width - 2, font ?? style.ValueBold), ink, TextAlign.Center);
    }

    /// <summary>A word in capitals on a filled plate: a state that is different from normal.</summary>
    public static void Tag(DisplayList list, OverlayStyle style, Box cell, ReadOnlySpan<char> text, Rgba fill, Rgba ink) => Plate(list, style, cell, text, fill, ink, style.Label);

    public static void Headers(DisplayList list, OverlayStyle style, int y)
    {
        foreach (var column in style.Columns) Header(list, style, column, y, column.Header);
    }

    /// <summary>A heading that says what its cell shows right now. One that the driver has written himself stays.</summary>
    public static void Header(DisplayList list, OverlayStyle style, in ColumnPlace column, int y, ReadOnlySpan<char> text, Rgba? color = null)
    {
        if (column.Header != column.Spec.Header) text = column.Header;
        // The letters of a small table are not much smaller than its numbers, so its longest headings need a pixel or two of the space beside them. Half of that is theirs.
        var more = Math.Clamp((int)MathF.Ceiling(style.Label.Measure(text)) - column.Width, 0, style.Space / 2);
        var (left, right) = column.Spec.Align switch { TextAlign.Right => (more, 0), TextAlign.Center => (more, more), _ => (0, more) };
        list.Text(new Box(column.X - left, y, column.Width + left + right, style.HeaderHeight), text, style.Label, color ?? style.Theme.Label, column.Spec.Align);
    }

    /// <summary>
    /// The one state worth knowing about a car, in one place: a filled sign for what is happening now, a quiet "L31" for what
    /// lies behind it, the lap of its last stop. In the pit lane with the seconds since it came in.
    /// </summary>
    public static void Status(DisplayList list, OverlayStyle style, Box cell, CarStatus status, float laneSeconds, int lastStopLap, Rgba quiet)
    {
        var theme = style.Theme;
        var (word, fill, ink) = status switch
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
        Span<char> buffer = stackalloc char[16];
        if (word.Length == 0)
        {
            if (lastStopLap >= 0) list.Text(cell, Format.Line(buffer, $"L{lastStopLap}"), style.Label, quiet, TextAlign.Center);
            return;
        }
        scoped ReadOnlySpan<char> text = word;
        if (status is CarStatus.InPitBox or CarStatus.InPitLane && laneSeconds >= 1)
        {
            var seconds = Format.Line(buffer, $"PIT {(int)laneSeconds}");
            // Who stays for hours, as in practice, is just in the pits.
            if (style.Label.Measure(seconds) <= cell.Width - style.Unit) text = seconds;
        }
        Tag(list, style, cell, text, fill, ink);
    }

    /// <summary>The sign of a driver whom he has marked, at the left edge of his row.</summary>
    public static void Marked(DisplayList list, OverlayStyle style, int y) =>
        list.Text(new Box(style.BarWidth, y, Math.Max(2 * style.Unit, (int)MathF.Ceiling(style.ValueBold.Measure("!"))), style.RowHeight), "!", style.ValueBold, style.Theme.Caution, TextAlign.Center);

    /// <summary>Compound as a letter: wet in blue, unknown as a dash, dry quiet. The game's own letter wins when it has one.</summary>
    public static void Tyre(DisplayList list, OverlayStyle style, Box cell, char mark, Rgba quiet)
    {
        var kind = TyreMark.KindOf(mark);
        if (kind == TyreKind.Unknown) mark = '-';
        list.Text(cell, new ReadOnlySpan<char>(in mark), style.Value, kind switch { TyreKind.Wet => style.Theme.Wet, TyreKind.Dry => quiet, _ => style.Theme.Off }, TextAlign.Center);
    }

    /// <summary>
    /// A number with its trust: a quiet "~" in front of estimates, old and unknown ones in grey. When it is too long for its
    /// column it is written smaller: without its end it could be taken for another one. Returns the place it takes.
    /// </summary>
    public static Box Value(DisplayList list, OverlayStyle style, Box cell, scoped ReadOnlySpan<char> text, Trust trust, Rgba color, SizedFont? font = null, TextAlign align = TextAlign.Right)
    {
        if (trust == Trust.Unknown) text = Format.Missing;
        var about = trust == Trust.Estimated ? (int)MathF.Ceiling(style.Value.Measure("~")) + (style.SignUnit / 4) : 0;
        font = Fitting(style, text, cell.Width - about, font ?? style.Value);
        var width = (int)MathF.Ceiling(font.Measure(text));
        var left = align switch { TextAlign.Left => cell.X + about, TextAlign.Center => cell.X + ((cell.Width + about - width) / 2), _ => cell.Right - width };
        if (about > 0) list.Text(new Box(left - about, cell.Y, about, cell.Height), "~", style.Value, style.Theme.Label);
        if (about > 0 && align == TextAlign.Center) cell = cell with { X = cell.X + about, Width = cell.Width - about };
        list.Text(align == TextAlign.Left ? cell with { X = left, Width = cell.Width - about } : cell, text, font, style.Theme.ForTrust(trust, color), align);
        return new Box(left, cell.Y, width, cell.Height);
    }

    /// <summary>A bright number and right behind it its quiet rest: 18/42, 5/25.</summary>
    public static void Pair(DisplayList list, OverlayStyle style, Box cell, scoped ReadOnlySpan<char> number, scoped ReadOnlySpan<char> rest, Rgba color, TextAlign align = TextAlign.Left)
    {
        var (bright, quiet) = (style.ValueBold, style.Value);
        if (bright.Measure(number) + quiet.Measure(rest) > cell.Width) bright = quiet = style.Label;
        int first = (int)MathF.Ceiling(bright.Measure(number)), second = (int)MathF.Ceiling(quiet.Measure(rest));
        var middle = align == TextAlign.Right ? cell.Right - second : cell.X + first;
        list.Text(Box.FromEdges(middle - first, cell.Y, middle + 1, cell.Bottom), number, bright, color);
        list.Text(Box.FromEdges(middle, cell.Y, middle + second + 1, cell.Bottom), rest, quiet, style.Theme.Label);
    }

    /// <summary>The largest font from this one down in which the whole text fits.</summary>
    private static SizedFont Fitting(OverlayStyle style, ReadOnlySpan<char> text, int width, SizedFont font)
    {
        foreach (var smaller in (ReadOnlySpan<SizedFont>)[font, style.Key, style.ValueBold, style.Label])
            if (smaller.Size <= font.Size && smaller.Measure(text) <= width) return smaller;
        return style.Label;
    }

    /// <summary>
    /// A lap or a sector. The best of the class has a star, one's own best a dot, both at the left edge of the cell: the
    /// number keeps its place.
    /// </summary>
    public static void Time(DisplayList list, OverlayStyle style, Box cell, float seconds, int decimals, Rgba color, BestOf best = BestOf.Nobody, SizedFont? font = null)
    {
        Span<char> buffer = stackalloc char[16];
        var known = seconds > 0;
        if (known && best != BestOf.Nobody)
        {
            var size = (int)(style.Value.CapHeight * (best == BestOf.Class ? 0.95f : 0.8f));
            list.Shape(new Box(cell.X, cell.Y + ((cell.Height - size + 1) / 2), size, size), best == BestOf.Class ? Star : Shapes.Dot, best == BestOf.Class ? style.Theme.Best : style.Theme.Gain);
            cell = cell with { X = cell.X + size + style.Hair, Width = cell.Width - size - style.Hair };
            color = best == BestOf.Class ? style.Theme.Best : style.Theme.Gain;
        }
        Value(list, style, cell, Format.LapTime(buffer, seconds, decimals), known ? Trust.Measured : Trust.Unknown, color, font);
    }

    /// <summary>LMU sends the energy of a car five times a second. What is older than some seconds is grey.</summary>
    public static bool IsFresh(RaceState race, int car)
    {
        const double fresh = 5;
        return race.Frame.SessionTime - race.Frame.Cars[car].SeenAt < fresh;
    }

    /// <summary>In the place of his own times while a setup is on trial: he sees them as soon as he has said how it feels.</summary>
    public static void Later(DisplayList list, OverlayStyle style, Box cell) => list.Text(cell, "LATER", style.Label, style.Theme.LabelOnMine, TextAlign.Right);

    /// <summary>A lap that does not count: still there, but crossed out.</summary>
    public static void Struck(DisplayList list, OverlayStyle style, Box cell, float seconds, int decimals)
    {
        Span<char> buffer = stackalloc char[16];
        var place = Value(list, style, cell, Format.LapTime(buffer, seconds, decimals), Trust.Measured, style.Theme.Label);
        list.Fill(place with { Y = cell.Y + (cell.Height / 2), Height = style.Hair }, style.Theme.Label);
    }

    /// <summary>A dotted line on the border of two rows: places in between are left out.</summary>
    public static void LeftOut(DisplayList list, OverlayStyle style, int y)
    {
        var dots = Math.Clamp((int)((list.Width - (4 * style.Unit)) / style.Label.Measure("·")), 0, MostDots);
        list.Text(new Box(style.BarWidth, y - (style.Unit / 2) - 1, list.Width - style.BarWidth, (style.Unit / 2 * 2) + 2), Dots.AsSpan(0, dots), style.Label, style.Theme.Off, TextAlign.Center);
    }

    /// <summary>The engineer talks about this car: the ear finds the place for the eye.</summary>
    public static void Point(OverlayContext context, OverlayStyle style, DisplayList list, int y, int car)
    {
        if (context.Pointed.Car == car && context.Race.Now < context.Pointed.Until) list.Stroke(new Box(0, y, list.Width, style.RowHeight), style.Theme.Key, Math.Max(2, style.Unit / 2));
    }

    /// <summary>First letters of a car maker for the CAR column, from the car's name. A name that begins with a type keeps its number: "MX5", not "MXC" for an MX-5 Cup.</summary>
    public static ReadOnlySpan<char> Maker(Span<char> buffer, string carName)
    {
        var used = 0;
        var isType = carName.AsSpan(0, carName.IndexOf(' ') is > 0 and var end ? end : carName.Length).ContainsAnyInRange('0', '9');
        foreach (var letter in carName)
        {
            if (!char.IsLetter(letter) && !(isType && char.IsAsciiDigit(letter))) continue;
            buffer[used++] = char.ToUpperInvariant(letter);
            if (used == 3) break;
        }
        return buffer[..used];
    }
}

/// <summary>Columns that say something about one car, described once for every table that has them.</summary>
internal static class CarColumns
{
    public static readonly ColumnSpec
        Position = new("pos", "POS", "Position in class", 2.4f),
        Number = new("number", "#", "Car number on its class colour", 4.2f, Align: TextAlign.Center),
        Name = new("name", "DRIVER", "Driver name", 12, OnByDefault: false, Align: TextAlign.Left) { IsLong = true },
        Car = new("car", "CAR", "Car maker", 4.2f, Align: TextAlign.Center),
        Flag = new("flag", "FLAG", "Country", 3, OnByDefault: false, Align: TextAlign.Center, Only: Sim.IRacing),
        Rating = new("rating", "iR", "Licence and iRating", 6.2f, Only: Sim.IRacing),
        Gained = new("gained", "P", "Places gained since the start", 2.8f, OnByDefault: false),
        Best = new("best", "BEST", "Best lap", 6, OnByDefault: false),
        Average = new("average", "±AVG", "Your average lap minus theirs", 4.6f, OnByDefault: false),
        Last = new("last", "LAST", "Last lap", 6),
        Incidents = new("incidents", "INC", "Incident points (a guess for other iRacing drivers, not in rFactor 2)", 3.4f, OnByDefault: false, Not: Sim.RFactor2),
        Tyre = new("tyre", "T", "Wet or dry tyres", 1.8f, Align: TextAlign.Center),
        Status = new("status", "ST", "Pit, penalty, damage, or lap of the last stop", 4.4f, Align: TextAlign.Center),
        Penalty = new("penalty", "PEN", "Disqualified, penalty, damage or cut", 4.4f, OnByDefault: false, Align: TextAlign.Center),
        SinceStop = new("since-stop", "LPIT", "Laps since the last stop or the start", 3.4f, OnByDefault: false),
        Energy = new("energy", "NRG", "Virtual energy left, of every car", 3.8f, Only: Sim.LeMansUltimate, Audience: Audience.NotRivals);

    /// <summary>For the column BEST. The order of the table and the gaps stay those of the game.</summary>
    public static readonly ChoiceOption BestCounts = new("best-counts", "Laps for BEST", "With invalid laps too you see how quick somebody really is. The game itself ranks by valid laps only: then a best lap that it does not count is crossed out.", All, [(All, "Invalid too"), (Valid, "Only valid")]);
    internal const string Valid = "valid", All = "all";

    public static readonly NumberOption AverageLaps = new("average-laps", "Laps in AVG", "", 5, 1, 30, 1);
}

/// <summary>One car in a table: draws the cells of <see cref="CarColumns"/>.</summary>
internal readonly ref struct CarRow(OverlayContext context, OverlayStyle style, DisplayList list, int car, DriverEntry driver)
{
    private readonly RaceState _race = context.Race;
    /// <summary>On the lighter ground of the player's row everything is one step brighter.</summary>
    private readonly Rgba _quiet = car == context.Race.Me ? style.Theme.Key : style.Theme.Text, _label = car == context.Race.Me ? style.Theme.LabelOnMine : style.Theme.Label;

    /// <summary>Place in class, 0 = unknown.</summary>
    public int Place { get; init; }
    /// <summary>He is as many laps into the race as the player. Decides the look of the place while the strategist does not know better.</summary>
    public bool SameLap { get; init; }
    /// <summary>His last lap is the best one of the class.</summary>
    public bool Fastest { get; init; }
    /// <summary>Places won since the start, for the column of that name. Null when nobody knows.</summary>
    public int? PlacesGained { get; init; }
    public Rgba Plate { get; init; }
    public Rgba Ink { get; init; }

    /// <summary>False when it is not one of the common columns.</summary>
    public bool Draw(string column, Box cell)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[24];
        switch (column)
        {
            case "pos":
                var mine = IsMyRace();
                list.Text(cell, Place > 0 ? Format.Whole(buffer, Place) : Format.Missing, mine ? style.ValueBold : style.Value, Place <= 0 ? theme.Off : mine ? theme.Key : theme.Label, TextAlign.Right);
                break;
            case "number": TableParts.Plate(list, style, cell, driver.CarNumber, Plate, Ink); break;
            case "name": list.Text(cell, driver.Name, style.Value, _quiet); break;
            case "car": TableParts.Value(list, style, cell, TableParts.Maker(buffer, driver.CarName), Trust.Measured, _quiet, align: TextAlign.Center); break;
            case "flag": TableParts.Value(list, style, cell, driver.Country, Trust.Measured, _quiet, align: TextAlign.Center); break;
            case "rating": Rating(cell); break;
            case "gained": Gained(cell); break;
            case "best" or "last" when _race.FeelsFirst && car == _race.Me: TableParts.Later(list, style, cell); break;
            case "best":
                var all = style.Choice(CarColumns.BestCounts.Id) == CarColumns.All;
                // var best = _race.Laps.BestOf(car);  // 261227-120102 CLA
                var best = all ? _race.Laps.BestOfAll(car) : _race.Laps.BestOf(car);  // 261227-120102 CLA
                // The game has none for him: in iRacing one point is enough to spoil a lap, and for half of a recorded race nobody could see that this one does not count.
                // if (best > 0 && !(_race.Frame.Cars[car].BestLap > 0)) TableParts.Struck(list, style, cell, best, 1);  // 261227-120102 CLA
                if (!all && best > 0 && !(_race.Frame.Cars[car].BestLap > 0)) TableParts.Struck(list, style, cell, best, 1);  // 261227-120102 CLA
                else TableParts.Time(list, style, cell, best, 1, _quiet);
                break;
            case "average": Average(cell); break;
            case "last": Last(cell); break;
            case "incidents":
                var points = car == _race.Me && _race.Incidents.Points >= 0 ? Reading.Measured(_race.Incidents.Points) : _race.Status.Incidents(car);
                TableParts.Value(list, style, cell, Format.Number(buffer, points.Value), points.Trust, _quiet);
                break;
            case "tyre": TableParts.Tyre(list, style, cell, _race.Tyres.Mark(car), _quiet); break;
            case "status": TableParts.Status(list, style, cell, _race.Status[car], _race.Pits[car].LaneSeconds, _race.Pits[car].LastStopLap, _label); break;
            case "penalty":
                if (_race.Status[car] is CarStatus.Disqualified or CarStatus.Penalty or CarStatus.MustRepair or CarStatus.CutWarning) TableParts.Status(list, style, cell, _race.Status[car], float.NaN, -1, _label);
                break;
            case "since-stop":
                var laps = _race.Pits[car].StintLaps;
                list.Text(cell, laps >= 0 ? Format.Whole(buffer, laps) : Format.Missing, style.Value, laps >= 0 ? _quiet : theme.Off, TextAlign.Right);
                break;
            // Classes without virtual energy have nothing there.
            case "energy" when _race.Frame.Cars[car].EnergyFraction is >= 0 and var energy:
                TableParts.Value(list, style, cell, Format.Line(buffer, $"{(int)MathF.Round(energy * 100)}%"), TableParts.IsFresh(_race, car) ? Trust.Measured : Trust.Old, _quiet);
                break;
            case "energy": break;
            default: return false;
        }
        return true;
    }

    /// <summary>What the strategist says comes from fuel and stops too, so viewers get the simple answer: same class, same lap.</summary>
    private bool IsMyRace()
    {
        if (car == _race.Me) return true;
        if (!_race.SameClass(car, _race.Me)) return false;
        var plan = context.HidesPlans ? RivalPlan.Unknown : _race.Strategy.PlanOf(car);
        return float.IsNaN(plan.Threat) ? SameLap : plan.IsMyRace;
    }

    private void Last(Box cell)
    {
        var last = _race.Laps[car].Last;
        if (last > 0 && !_race.Laps[car].LastCounts) TableParts.Struck(list, style, cell, last, 1);
        else TableParts.Time(list, style, cell, last, 1, _quiet, Fastest ? BestOf.Class : BestOf.Nobody);
    }

    private void Average(Box cell)
    {
        if (car == _race.Me || _race.FeelsFirst) return;
        Span<char> buffer = stackalloc char[12];
        var laps = (int)style.Number("average-laps");
        var difference = (_race.Me < 0 ? float.NaN : _race.Laps[_race.Me].AverageOf(laps)) - _race.Laps[car].AverageOf(laps);
        // Another class is always quicker or slower: that is neither good nor bad.
        list.Text(cell, Format.Signed(buffer, difference), style.Value, style.Theme.ForDelta(difference, _race.SameClass(car, _race.Me) ? 0.05f : float.PositiveInfinity), TextAlign.Right);
    }

    private void Rating(Box cell)
    {
        if (driver.Rating < 0) return;
        Span<char> buffer = stackalloc char[12];
        list.Text(cell, Format.Thousands(buffer, driver.Rating), style.Value, _quiet, TextAlign.Right);
        if (driver.Licence.Length > 0) list.Text(new Box(cell.X, cell.Y, style.DigitsToPixels(1.4f), cell.Height), driver.Licence.AsSpan(0, 1), style.ValueBold, Licence(driver.Licence[0]));
    }

    /// <summary>iRacing's licence colours, lifted so that every letter is readable on the dark panel.</summary>
    private static Rgba Licence(char letter) => Rgba.Rgb(letter switch { 'R' => 0xFF5A52, 'D' => 0xFF9B45, 'C' => 0xF2DC3A, 'B' => 0x35C759, 'A' => 0x6E9BFF, _ => 0xF2F4F7 });

    private void Gained(Box cell)
    {
        if (Place <= 0) return;
        Span<char> buffer = stackalloc char[12];
        var theme = style.Theme;
        if (PlacesGained is { } places) list.Text(cell, Format.Signed(buffer, places, 0), style.Value, places == 0 ? _label : places > 0 ? theme.Gain : theme.Loss, TextAlign.Right);
        else list.Text(cell, Format.Missing, style.Value, theme.Off, TextAlign.Right);
    }
}
