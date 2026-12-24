using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// Where on the lap the driver loses time: his newest sectors, below them the difference to the quickest last lap on the
/// same tyres, below that the quickest cars of his class. Only the worst sector is filled: one thing to work on per lap.
/// </summary>
public sealed class SectorsOverlay : Overlay
{
    /// <summary>Three on dry and three on wet tyres, or all on one kind.</summary>
    private const int Rows = 6, RowsOfEachKind = 3;
    /// <summary>Seconds. A smaller loss is no lesson, a larger one was a pit stop or an accident.</summary>
    private const float WorthIt = 0.05f, Accident = 10;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "sectors", Title = "Sectors", Purpose = "Where on the lap do you lose time?", Rate = 2,
        Columns =
        [
            CarColumns.Position with { Title = "Place by the last lap" }, CarColumns.Number, CarColumns.Name, CarColumns.Car with { OnByDefault = false },
            new("s1", "S1", "First sector shown", 7.2f), new("s2", "S2", "Second sector shown", 7.2f), new("s3", "S3", "Third sector shown", 7.2f),
            new("lap", "LAP", "Lap time", 8.4f), CarColumns.Tyre,
        ],
        Options = [new SwitchOption("headers", "Column headers", "", true)],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.TableWidth, ((2 + Rows) * style.RowHeight) + (style.Switch("headers") ? style.HeaderHeight : 0));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var y = 0;
        if (style.Switch("headers"))
        {
            Headers(list, style, race.Sectors.Shown);
            y = style.HeaderHeight;
        }
        list.Fill(new Box(0, y, list.Width, 2 * style.RowHeight), style.Theme.Mine);
        if (race.Info.Driver(race.Me) is not { } driver) return;
        Span<int> dry = stackalloc int[Rows], wet = stackalloc int[Rows];
        dry = dry[..Rank(race, driver.ClassId, wet: false, dry)];
        wet = wet[..Rank(race, driver.ClassId, wet: true, wet)];
        var others = race.Tyres.Kind(race.Me) == TyreKind.Wet ? wet : dry;
        Row(context, style, list, y, race.Me, others.IndexOf(race.Me) + 1, isPlayer: true);
        Differences(style, list, y + style.RowHeight, race, others is [var first, ..] && first != race.Me ? first : others is [_, var second, ..] ? second : race.Me);
        y += 2 * style.RowHeight;
        if (dry.Length + wet.Length == 0) list.Text(Box.FromEdges(0, y, list.Width, list.Height), "After the first complete lap", style.Label, style.Theme.Off, TextAlign.Center);
        if (dry.Length > 0 && wet.Length > 0)
        {
            wet = wet[..Math.Min(RowsOfEachKind, wet.Length)];
            Table(context, style, list, y, dry[..Math.Min(RowsOfEachKind, dry.Length)]);
            y += RowsOfEachKind * style.RowHeight;
            list.Fill(new Box(0, y, list.Width, Math.Max(1, style.Unit / 4)), style.Theme.Label);
        }
        Table(context, style, list, y, wet.Length > 0 ? wet : dry);
    }

    /// <summary>With more than three sectors the longest ones are shown: the headings say which.</summary>
    private static void Headers(DisplayList list, OverlayStyle style, ReadOnlySpan<int> shown)
    {
        Span<char> buffer = stackalloc char[8], number = stackalloc char[4];
        foreach (var column in style.Columns)
            if (SlotOf(column.Spec.Id) is >= 0 and var slot && slot < shown.Length) TableParts.Header(list, style, column, 0, Format.With(buffer, 'S', Format.Whole(number, shown[slot] + 1)));
            else TableParts.Header(list, style, column, 0, column.Header);
    }

    private static int SlotOf(string column) => column switch { "s1" => 0, "s2" => 1, "s3" => 2, _ => -1 };

    /// <summary>The cars of a class with complete sectors on this kind of tyre, quickest last lap first. Whoever has left does not count any more.</summary>
    private static int Rank(RaceState race, int classId, bool wet, Span<int> best)
    {
        var count = 0;
        for (var car = 0; car < race.Info.Drivers.Count; car++)
        {
            if (race.Info.Drivers[car] is not { IsPaceCar: false, IsSpectator: false } driver || driver.ClassId != classId) continue;
            if (race.Status[car] is CarStatus.Gone or CarStatus.Disqualified || (race.Tyres.Kind(car) == TyreKind.Wet) != wet) continue;
            var time = LastLap(race, car);
            // Without the sectors of a track the lap times still say who is quick.
            if (!(time > 0) || !TableParts.LastCounts(race, car) || (race.Sectors.Shown is [var sector, ..] && float.IsNaN(race.Sectors.Last(car, sector)))) continue;
            var at = count;
            while (at > 0 && LastLap(race, best[at - 1]) > time) at--;
            if (at == best.Length) continue;
            count = Math.Min(count + 1, best.Length);
            best[at..(count - 1)].CopyTo(best[(at + 1)..]);
            best[at] = car;
        }
        return count;
    }

    /// <summary>The lap the sectors belong to. False for a moment after the line: the game has not published it yet.</summary>
    private static bool TryLast(RaceState race, int car, out LapRecord lap)
    {
        var laps = race.Laps[car];
        lap = laps.All is [.., var newest] ? newest : default;
        return laps.All.Length > 0 && !(lap.EndedAt < laps.RunningSince - 1);
    }

    /// <summary>The time of that lap. Until it is published: what the sectors add up to.</summary>
    private static float LastLap(RaceState race, int car)
    {
        if (TryLast(race, car, out var lap)) return lap.Time;
        var sum = 0f;
        for (var sector = 0; sector < race.Sectors.Count; sector++) sum += race.Sectors.Last(car, sector);
        return race.Sectors.Count > 0 ? sum : float.NaN;
    }

    private static void Table(OverlayContext context, OverlayStyle style, DisplayList list, int y, ReadOnlySpan<int> cars)
    {
        for (var i = 0; i < cars.Length; i++) Row(context, style, list, y + (i * style.RowHeight), cars[i], i + 1, isPlayer: false);
    }

    /// <param name="isPlayer">His row at the top: sectors of the running lap as soon as they are done, brighter than those of the lap before.</param>
    private static void Row(OverlayContext context, OverlayStyle style, DisplayList list, int y, int car, int place, bool isPlayer)
    {
        var (race, theme) = (context.Race, style.Theme);
        if (race.Info.Driver(car) is not { } driver) return;
        Span<char> buffer = stackalloc char[8];
        var plate = ClassPlates.For(driver, style.Plates, TableParts.ClassRank(race, driver.ClassId));
        var mine = car == race.Me;
        if (mine) TableParts.ClassBar(list, style, y, style.RowHeight, plate);
        var cells = new CarRow(context, style, list, car, driver) { Plate = mine ? plate.Plate : theme.Line, Ink = mine ? plate.Ink : theme.Key };
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            switch (column.Spec.Id)
            {
                case "pos":
                    if (place > 0) list.Text(cell, Format.Whole(buffer, place), mine ? style.ValueBold : style.Value, mine ? theme.Key : theme.Label, TextAlign.Right);
                    break;
                case "s1" or "s2" or "s3": Sector(style, list, cell, race, car, driver.ClassId, SlotOf(column.Spec.Id), isPlayer); break;
                case "lap" when TryLast(race, car, out var last) && last.Time > 0 && (last.Marks & LapMarks.Invalid) != 0: TableParts.Struck(list, style, cell, last.Time, 3); break;
                case "lap":
                    var lap = LastLap(race, car);
                    TableParts.Time(list, style, cell, lap, 3, theme.Text, lap <= race.Laps.ClassBest(driver.ClassId) ? BestOf.Class : mine && lap <= TableParts.BestLap(race, car) ? BestOf.Driver : BestOf.Nobody);
                    break;
                default: cells.Draw(column.Spec.Id, cell); break;
            }
        }
    }

    private static void Sector(OverlayStyle style, DisplayList list, Box cell, RaceState race, int car, int classId, int slot, bool isPlayer)
    {
        if (slot >= race.Sectors.Shown.Length) return;
        var sector = race.Sectors.Shown[slot];
        var running = isPlayer ? race.Sectors.Running(car, sector) : float.NaN;
        var isNew = !float.IsNaN(running);
        var time = isNew ? running : race.Sectors.Last(car, sector);
        var marks = isNew ? race.Laps[car].RunningMarks : TryLast(race, car, out var last) ? last.Marks : LapMarks.None;
        var best = IsBest(race.Sectors.ClassBest(classId, sector)) ? BestOf.Class : car == race.Me && IsBest(race.Sectors.Best(car, sector)) ? BestOf.Driver : BestOf.Nobody;
        TableParts.Time(list, style, cell, time, 3, isNew ? style.Theme.Key : style.Theme.Text, best, isNew ? style.ValueBold : style.Value);

        // On a lap that was cut, or through the pits, a sector can be shorter than the best one without being it.
        bool IsBest(float known) => time == known || (time < known && (marks & (LapMarks.Invalid | LapMarks.In | LapMarks.Out)) == 0);
    }

    /// <param name="to">The car he is compared with. Himself = his best lap, when nobody else has driven one.</param>
    private static void Differences(OverlayStyle style, DisplayList list, int y, RaceState race, int to)
    {
        var (theme, sectors, me) = (style.Theme, race.Sectors, race.Me);
        Span<float> lost = stackalloc float[3];
        lost.Fill(float.NaN);
        var worst = -1;
        for (var slot = 0; slot < sectors.Shown.Length; slot++)
        {
            var sector = sectors.Shown[slot];
            var mine = float.IsNaN(sectors.Running(me, sector)) ? sectors.Last(me, sector) : sectors.Running(me, sector);
            lost[slot] = mine - (to == me ? sectors.OnBestLap(me, sector) : sectors.Last(to, sector));
            if (lost[slot] > WorthIt && lost[slot] < Accident && (worst < 0 || lost[slot] > lost[worst])) worst = slot;
        }
        Span<char> buffer = stackalloc char[16];
        var left = 0;
        foreach (var column in style.Columns)
        {
            var slot = SlotOf(column.Spec.Id);
            if (slot < 0 && column.Spec.Id != "lap") continue;
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            var seconds = slot >= 0 ? lost[slot] : LastLap(race, me) - (to == me ? TableParts.BestLap(race, me) : LastLap(race, to));
            if (float.IsNaN(seconds)) continue;
            left = left == 0 ? column.X : Math.Min(left, column.X);
            var text = Format.Signed(buffer, seconds, 3);
            if (slot >= 0 && slot == worst)
            {
                var width = Math.Min(cell.Width, (int)style.ValueBold.Measure(text) + (2 * style.Unit));
                TableParts.Plate(list, style, cell with { X = cell.Right - width + style.Unit, Width = width }, text, theme.Loss, theme.Panel);
            }
            else TableParts.Value(list, style, cell, text, Trust.Measured, theme.ForDelta(seconds));
        }
        // What he is compared with stands in the room before the first number.
        var room = new Box(style.BarWidth + style.Unit, y, left - style.BarWidth - (2 * style.Unit), style.RowHeight);
        if (to == me) list.Text(room, "TO MY BEST", style.Label, theme.LabelOnMine, TextAlign.Right);
        else if (race.Info.Driver(to) is { CarNumber.Length: < 8 and var _ } driver) list.Text(room, TableParts.Join(buffer, "TO #", driver.CarNumber), style.Label, theme.LabelOnMine, TextAlign.Right);
    }
}
