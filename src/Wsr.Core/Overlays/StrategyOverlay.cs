using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>What the strategist knows in this lap. Taken from the race, or made up to show any other moment of one.</summary>
/// <param name="Lap">The running lap; in the pit lane still the one that ended there.</param>
/// <param name="MostLaps">There will hardly be a lap after this one, -1 when unknown.</param>
public readonly record struct Outlook(int Lap, int MostLaps)
{
    public StopOption? Plan { get; init; } = null;
    public IReadOnlyList<StopOption> Options { get; init; } = [];
    public IReadOnlyList<(char Letter, StopOption Plan)> Letters { get; init; } = [];
    /// <summary>Real stops so far, -1 when nobody has seen them all.</summary>
    public int Made { get; init; } = 0;
    public (int First, int Last) Window { get; init; } = (-1, -1);
    public IReadOnlyList<RejoinForecast> Rejoin { get; init; } = [];
    public IReadOnlyList<NextMark> Next { get; init; } = [];
    public IReadOnlyList<Door> Doors { get; init; } = [];
    public IReadOnlyList<Order> Orders { get; init; } = [];
    public PaceGoal Goal { get; init; } = PaceGoal.None;
    public int NetPosition { get; init; } = 0;
    /// <summary>Nobody has planned new tyres for the next stop, but all four cost no time: the order takes them.</summary>
    public bool TyresAreFree { get; init; } = false;
    /// <summary>Whoever came in now would get a penalty: the first laps of a full-course yellow in iRacing.</summary>
    public bool PitsClosed { get; init; } = false;
    /// <summary>See <see cref="StrategyDesk.CallsIn"/>: a plan that has only just thought of this lap has to stand before anybody says "box".</summary>
    public bool CallsIn { get; init; } = true;

    /// <summary>The next stop, null when none is left or nobody has a plan.</summary>
    public PlannedStop? Stop => Plan?.Stops is [var next, ..] ? next : null;

    public char LetterOf(StopOption plan) => StrategyDesk.LetterOf(plan, Letters, Made);

    public bool StopsOn(int lap)
    {
        for (var i = 0; i < Plan?.Stops.Count; i++)
            if (Plan.Stops[i].Lap == lap) return true;
        return false;
    }

    public static Outlook Of(RaceState race)
    {
        var (desk, me) = (race.Strategy, race.Me);
        var now = new Outlook(Math.Max(1, me < 0 ? 0 : race.Frame.PlayerCar.Lap), race.Finish.LapsTotalSafe)
        {
            Plan = desk.Plan, Options = desk.Options, Letters = desk.Letters, Made = me < 0 ? -1 : race.Pits[me].Count, Window = desk.Window, Rejoin = desk.Rejoin, Next = desk.Next, Doors = desk.Doors,
            Orders = race.Orders.Open, Goal = desk.Goal, NetPosition = desk.NetPosition, PitsClosed = !race.Frame.PitsOpen, CallsIn = desk.CallsIn,
            TyresAreFree = desk.Plan is { Stops: [var next, ..] } && TyreMark.KindOf(next.Tyres) == TyreKind.Unknown && desk.TakesTyres(next),
        };
        return me >= 0 && race.Pits[me].InLane ? now.InTheLane() : now;
    }

    /// <summary>The line often lies in the pit lane: the stop at the end of the lap before is not over yet.</summary>
    internal Outlook InTheLane() => Stop?.Lap == Lap - 1 ? this with { Lap = Lap - 1 } : this;

    /// <summary>Some laps before a stop, with the cars of this race: for the settings and while the driver arranges his overlays.</summary>
    public static Outlook Example(RaceState race)
    {
        var lap = race.Me < 0 ? 12 : Math.Max(1, race.Frame.PlayerCar.Lap);
        var plan = new StopOption { Stops = [new(lap + 6, 62, float.NaN, 'M'), new(lap + 24, 48, float.NaN, TyreMark.Unknown)] };
        var other = plan with { Stops = [new(lap + 3, 62, float.NaN, 'M'), new(lap + 14, 62, float.NaN, 'M'), new(lap + 25, 30, float.NaN, TyreMark.Unknown)], Cost = 4 };
        var (ahead, behind, slower) = (-1, -1, -1);
        for (var car = 0; race.Me >= 0 && car < race.Frame.CarCount; car++)
        {
            var places = race.Standings.PlaceOf(car) - race.Standings.PlaceOf(race.Me);
            if (!race.SameClass(car, race.Me)) slower = car;
            else if (places == -1) ahead = car;
            else if (places == 1) behind = car;
        }
        var stuck = new RejoinForecast { ClassPosition = 9, CarAhead = slower, TrainAhead = 4, TrafficCost = 2, Trust = Trust.Estimated };
        var free = stuck with { ClassPosition = 7, TrafficCost = 0 };
        return new Outlook(lap, -1)
        {
            Plan = plan, Options = [plan, other], Letters = [('A', plan), ('B', other)], Window = (lap + 4, lap + 8), Rejoin = [stuck, stuck, stuck, stuck, free, free, free], NetPosition = 5,
            Next = [new(NextKind.RivalStop, lap + 2, lap + 4, ahead), new(NextKind.RivalStop, lap + 7, lap + 9, behind)], Doors = [new(DoorKind.SkipAStop, lap + 9, 22, 0.03f)],
            Goal = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, lap),
        };
    }
}

/// <summary>
/// The next laps at a glance: when to stop and where that leads to, a strip of fifteen laps, and choices that will soon be
/// gone. Everything in it changes once per lap, so it is painted once per lap.
/// </summary>
public sealed class StrategyOverlay : Overlay
{
    private const int Laps = 15, Lanes = 2;
    /// <summary>Seconds lost to traffic in the first laps after a stop below which the road counts as free.</summary>
    private const float FreeRoad = 0.5f;
    private static readonly int Bell = Shapes.Add("M12 2.5 C12.8 2.5 13.4 3.1 13.4 4 C16.6 4.7 18.3 7.2 18.3 10.5 C18.3 14.5 19.3 16 21 17.5 L3 17.5 C4.7 16 5.7 14.5 5.7 10.5 C5.7 7.2 7.4 4.7 10.6 4 C10.6 3.1 11.2 2.5 12 2.5 Z M9.5 19 L14.5 19 C14.2 20.6 13.3 21.5 12 21.5 C10.7 21.5 9.8 20.6 9.5 19 Z");

    public override OverlaySpec Spec { get; } = new()
    {
        // Id = "strategy", Title = "Strategy", Purpose = "When do you stop, and where do you come back?", Rate = 1, Audience = Audience.NotRivals,  // 261226-153942 CLA
        Id = "strategy", Title = "Strategy", Purpose = "When do you stop, and where do you come back?", Rate = 1, Audience = Audience.NotRivals, DrawsPanel = true,  // 261226-153942 CLA
        Options =
        [
            new SwitchOption("strip", "Strip of the next laps", "Your stop, the stops of your rivals and the last lap, side by side.", true),
            new NumberOption("choices", "Rows for choices", "Chances that close soon, your other plans and what you want to be told.", 3, 0, 3, 1),
        ],
    };

    public override bool HasData(OverlayContext context) => context.Race is { Session.IsRace: true, Finish.Finished: false, IsFilm: false };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        (style.Widened((Laps * style.DigitsToPixels(2.7f)) + (4 * style.Unit)),
            style.Switch("strip") ? style.HeightOf(3 + (int)style.Number("choices"), Lanes + 1) + ((Lanes + 1) * (style.Unit / 2)) + (6 * style.Unit) : style.HeightOf(3 + (int)style.Number("choices"), 0) + (3 * style.Unit));

    private static int HeadHeight(OverlayStyle style) => (3 * style.RowHeight) + (2 * style.Unit);

    private static int StripHeight(OverlayStyle style) => ((Lanes + 1) * LaneHeight(style)) + (3 * style.Unit);

    private static int LaneHeight(OverlayStyle style) => style.HeaderHeight + (style.Unit / 2);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, now) = (context.Race, Outlook.Of(context.Race));
        // Whoever moves it must see what its lower rows are for.
        var isEmpty = now.Plan is null || now is { Doors.Count: 0, Orders.Count: 0, Letters.Count: < 2 };
        Draw(context.Example && isEmpty ? Outlook.Example(race) : now, race, style, list);
    }

    public static void Draw(in Outlook now, RaceState race, OverlayStyle style, DisplayList list)
    {
        var (top, most, used) = (HeadHeight(style), (int)style.Number("choices"), ChoicesIn(now, race, (int)style.Number("choices")));
        var (hasStrip, hasLanes) = (style.Switch("strip"), used > 0 || HasMarks(now, race));
        var below = hasStrip ? top + StripHeight(style) : top;
        // The rows keep their places, but where nothing stands he sees the road.
        var end = used == most && (used > 0 || hasLanes || !hasStrip) ? list.Height : used > 0 ? below + (used * style.RowHeight) + style.Unit : hasStrip ? top + StripGround(style, hasLanes) : top;
        // if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), style.Theme.Glass);  // 261226-153942 CLA
        list.Fill(new Box(0, 0, list.Width, end), style.Panel);  // 261226-153942 CLA
        Head(now, race, style, list);
        // var y = HeadHeight(style);  // 261226-153942 CLA
        // removed  261226-153942 CLA
        // if (style.Switch("strip"))  // 261226-153942 CLA
        if (hasStrip)  // 261226-153942 CLA
        {
            list.Fill(new Box(0, top, list.Width, StripGround(style, hasLanes)), style.SeeThrough ? style.Theme.Glass : style.Theme.PanelAlt);
            // Strip(now, race, style, list, y);  // 261226-153942 CLA
            Strip(now, race, style, list, top);  // 261226-153942 CLA
            // y += StripHeight(style);  // 261226-153942 CLA
            // removed  261226-153942 CLA
        }
        // Choices(now, race, style, list, y);  // 261226-153942 CLA
        Choices(now, race, style, list, below, most);  // 261226-153942 CLA
    }

    /// <summary>Under the numbers of the laps lie the lanes for what others do.</summary>
    private static int StripGround(OverlayStyle style, bool hasLanes) => ((hasLanes ? Lanes + 1 : 1) * LaneHeight(style)) + (2 * style.Unit);

    // ---- the decision ----

    private static void Head(in Outlook now, RaceState race, OverlayStyle style, DisplayList list)
    {
        var (theme, unit) = (style.Theme, style.Unit);
        var row = new Box(2 * unit, unit, list.Width - (4 * unit), style.RowHeight + unit);
        var second = row with { Y = row.Bottom, Height = style.RowHeight };
        var third = second.Offset(0, second.Height);
        Span<char> buffer = stackalloc char[40];
        var (stop, (first, last)) = (now.Stop, now.Window);
        // The strategist answers within a moment after the line. Until then his last word is old.
        var (here, old) = (stop?.Lap == now.Lap, stop?.Lap < now.Lap);
        var isCalled = here && now.CallsIn;
        var text = now.Plan is null ? "NO PLAN YET"
            : stop is not { } next ? "TO THE FLAG"
            : here && now.PitsClosed ? "PITS CLOSED"
            : isCalled ? "BOX THIS LAP"
            : !old && first < last && next.Lap >= first && next.Lap <= last ? Format.Line(buffer, $"ANY LAP {Math.Max(first, now.Lap)}\u2013{last}")
            : Format.Line(buffer, $"BOX L{next.Lap}");
        var place = Box.FromEdges(row.X, row.Y, Goal(now.Goal, race, style, list, row) - (2 * unit), row.Bottom);
        if (now.Plan is { } plan && now.LetterOf(plan) is not '\0' and var letter) place = Box.FromEdges(place.X + Letter(list, style, row, letter, theme.Key) + (2 * unit), place.Y, place.Right, place.Bottom);
        var font = style.Key.Measure(text) <= place.Width ? style.Key : style.ValueBold;
        // The same words on the same colour as on the Now panel.
        var call = isCalled && !now.PitsClosed;
        if (call) list.Fill((OverlayStyle.Middle(place, style.ValueHeight + unit) with { X = place.X - unit, Width = Wide(font, text) + (2 * unit) }).Inset(0, unit), theme.Caution, unit * 0.6f);
        list.Text(place, text, font, call ? theme.Panel : now.Plan is null || old ? theme.Off : theme.Key);

        if (now.Plan is null) list.Text(second, "It needs a few clean laps", style.Value, theme.Label);
        else if (stop is { } planned && !old)
        {
            Back(now, race, style, list, second, planned.Lap - now.Lap, best: true);
            Service(planned, race.Info.Sim, now.TyresAreFree, style, list, second);
            Back(now, race, style, list, third, here ? 1 : 0, best: false);
        }
        else Back(now, race, style, list, second, 0, best: false);
        if (now.NetPosition <= 0) return;
        var net = third with { X = third.Right - style.DigitsToPixels(4.8f), Width = style.DigitsToPixels(4.8f) };
        TableParts.Value(list, style, net, Format.Line(buffer, $"P{now.NetPosition}"), Trust.Estimated, theme.Text, style.ValueBold);
        list.Text(third with { Width = net.X - third.X }, "NET", style.Label, theme.Label, TextAlign.Right);
    }

    /// <summary>One lap and where a stop at its end leads to: "L24 > P9 clean air". Of a planned one that is too far away for that at least "in 20 laps".</summary>
    private static void Back(in Outlook now, RaceState race, OverlayStyle style, DisplayList list, Box row, int lapsFromNow, bool best)
    {
        var back = lapsFromNow < now.Rejoin.Count ? now.Rejoin[lapsFromNow] : RejoinForecast.Unknown;
        if (back.ClassPosition <= 0 && (!best || lapsFromNow == 0)) return;
        var (theme, ink) = (style.Theme, best ? style.Theme.Key : style.Theme.Text);
        Span<char> buffer = stackalloc char[32];
        // As wide as the farthest lap, so that both rows stand in line.
        var x = row.X + Math.Max(style.DigitsToPixels(4.2f), Wide(style.ValueBold, Format.Line(buffer, $"L{now.Lap + 99}")) + style.Unit);
        list.Text(row with { Width = x - row.X }, lapsFromNow == 0 ? "NOW" : Format.Line(buffer, $"L{now.Lap + lapsFromNow}"), style.ValueBold, ink);
        if (back.ClassPosition <= 0)
        {
            list.Text(Box.FromEdges(x, row.Y, row.Right, row.Bottom), lapsFromNow == 1 ? "next lap" : Format.Line(buffer, $"in {lapsFromNow} laps"), style.Value, theme.Text);
            return;
        }
        var arrow = style.Label.Size;
        list.Shape(new Box(x, row.Y + ((row.Height - arrow) / 2), arrow, arrow), Shapes.ChevronRight, theme.Label);
        var place = new Box(x + arrow + style.Unit, row.Y, style.DigitsToPixels(4.8f), row.Height);
        TableParts.Value(list, style, place, Format.Line(buffer, $"P{back.ClassPosition}"), back.Trust, ink, style.ValueBold);
        list.Text(Box.FromEdges(place.Right + (2 * style.Unit), row.Y, row.Right, row.Bottom), Road(buffer, back, race, style), style.Value, ink);
    }

    /// <summary>"clean air", "behind 4 GT3", or "0.8 s behind GT3" while nobody has counted them.</summary>
    private static ReadOnlySpan<char> Road(Span<char> buffer, in RejoinForecast back, RaceState race, OverlayStyle style)
    {
        if (back.TrafficCost < FreeRoad) return "clean air";
        if (race.Info.Driver(back.CarAhead) is not { } ahead) return float.IsNaN(back.TrafficCost) ? "" : "in traffic";
        Span<char> number = stackalloc char[16];
        var cars = ClassPlates.For(ahead, style.Plates, 1).Word;
        if (back.TrainAhead > 1) return Format.Line(buffer, $"behind {back.TrainAhead} {cars}");
        return float.IsFinite(back.GapAhead) ? Format.Line(buffer, $"{Format.Number(number, back.GapAhead, 1)} s behind {cars}") : Format.Line(buffer, $"behind {cars}");
    }

    /// <summary>What to set for the stop, at the right edge: "62 L  M", in LMU "NRG 94%  M" or "TO 62 L  M". Rounded up: a little too little is far too little.</summary>
    private static void Service(in PlannedStop stop, Sim sim, bool tyresAreFree, OverlayStyle style, DisplayList list, Box row)
    {
        var (theme, right) = (style.Theme, row.Right);
        Span<char> buffer = stackalloc char[16], number = stackalloc char[16];
        if (TyreMark.KindOf(stop.Tyres) == TyreKind.Unknown) right -= Right(tyresAreFree ? "new tyres" : "no tyres", style.Label, theme.Label);
        else
        {
            var (letter, size) = (stop.Tyres, style.Value.Size);
            right -= Right(new ReadOnlySpan<char>(in letter), style.ValueBold, TyreMark.KindOf(letter) == TyreKind.Wet ? theme.Wet : theme.Text) + (style.Unit / 2) + size;
            list.Shape(new Box(right, row.Y + ((row.Height - size) / 2), size, size), Shapes.Tyre, theme.Label);
        }
        right -= 3 * style.Unit;
        var (litres, percent) = stop.InMenuOf(sim);
        if (!(litres > 0 || percent > 0)) return;
        right -= Right(percent > 0 ? Format.Line(buffer, $"{Format.Number(number, percent)}%") : Format.Line(buffer, $"{Format.Number(number, style.Units.Refill(litres), style.Units.RefillDecimals)} {style.Units.VolumeUnit}"), style.ValueBold, theme.Text) + style.Unit;
        Right(percent > 0 ? "NRG" : sim.FillsUpTo() ? "TO" : "", style.Label, theme.Label);

        int Right(ReadOnlySpan<char> text, SizedFont font, Rgba color)
        {
            list.Text(new Box(row.X, row.Y, right - row.X, row.Height), text, font, color, TextAlign.Right);
            return Wide(font, text);
        }
    }

    /// <summary>How hard to drive, at the right edge. Returns where it begins.</summary>
    private static int Goal(in PaceGoal goal, RaceState race, OverlayStyle style, DisplayList list, Box row)
    {
        if (goal.Kind == GoalKind.None) return row.Right;
        Span<char> buffer = stackalloc char[48];
        // The same words as on the Now panel, but its sentence about the points is too long for here.
        var why = goal.Reason == GoalReason.PointsNearlyGone ? "avoid contact" : NowOverlay.Goal(buffer, race, style.Units, goal);
        list.Text(row, why, style.Value, style.Theme.Text, TextAlign.Right);
        var right = row.Right - Wide(style.Value, why) - (2 * style.Unit);
        var word = goal.Kind switch { GoalKind.Push => "PUSH", GoalKind.Hold => "HOLD", _ => "SAVE" };
        list.Text(row with { Width = right - row.X }, word, style.ValueBold, style.Theme.Key, TextAlign.Right);
        return right - Wide(style.ValueBold, word);
    }

    // ---- the strip ----

    private static void Strip(in Outlook now, RaceState race, OverlayStyle style, DisplayList list, int top)
    {
        var (theme, unit, lane) = (style.Theme, style.Unit, LaneHeight(style));
        var cell = (list.Width - (4 * unit)) / Laps;
        // list.Fill(new Box(0, top, list.Width, StripHeight(style) - unit), style.SeeThrough ? theme.Glass : theme.PanelAlt);  // 261226-153942 CLA
        // removed  261226-153942 CLA
        var numbers = new Box((list.Width - (Laps * cell)) / 2, top + unit, Laps * cell, lane);
        var lanes = new Box(numbers.X, numbers.Bottom + unit, numbers.Width, lane);
        numbers = OverlayStyle.Middle(numbers, style.LabelHeight + (unit / 2));
        Numbers(now, style, list, numbers);
        var (from, to) = (Math.Max(now.Window.First, now.Lap) - now.Lap, Math.Min(now.Window.Last - now.Lap, Laps - 1));
        if (now.Stop is not null && from <= to) list.Fill(new Box(numbers.X + (from * cell) + style.Hair, numbers.Bottom, ((to - from + 1) * cell) - (2 * style.Hair), Math.Max(2, unit * 2 / 3)), theme.Key);

        Span<uint> taken = stackalloc uint[Lanes];
        Span<char> text = stackalloc char[32], place = stackalloc char[12];
        // What matters more comes first and gets its room.
        for (var i = 0; i < now.Next.Count; i++)
            if (now.Next[i] is { Kind: NextKind.LeaderLapsMe } mark) Mark(list, style, lanes, taken, mark.FirstLap - now.Lap, mark.LastLap - now.Lap, "leader laps you", theme.LapUp, 1, Shapes.ArrowUp);
        for (var i = 0; i < now.Next.Count; i++)
        {
            if (now.Next[i] is not { Kind: NextKind.RivalStop } mark || race.Info.Driver(mark.Car) is null) continue;
            var ahead = race.Me >= 0 && race.Standings.PlaceOf(mark.Car) < race.Standings.PlaceOf(race.Me);
            Mark(list, style, lanes, taken, mark.FirstLap - now.Lap, mark.LastLap - now.Lap, Format.Line(text, $"{Place(place, race, mark.Car)} pits"), theme.Key, ahead ? 0 : 1);
        }
        for (var i = 0; i < now.Orders.Count; i++)
        {
            var (order, lap) = (now.Orders[i], LapOf(now.Orders[i], race) - now.Lap);
            if (lap < 0) continue;
            var words = order.Words.Length > 0 ? order.Words : order.Topic.Length > 0 ? ButtonWords.TopicOf(order.Topic) : "reminder";
            Mark(list, style, lanes, taken, lap, lap, words, theme.Text, 1, Bell);
        }
        for (var i = 0; i < now.Next.Count; i++)
            if (now.Next[i] is { Kind: NextKind.LowSun } mark) Mark(list, style, lanes, taken, mark.FirstLap - now.Lap, mark.LastLap - now.Lap, NowOverlay.LowSun(text, race, mark), theme.Text, 0);
    }

    /// <summary>Laps from now.</summary>
    private static bool IsInStrip(int from, int to) => to >= Math.Max(0, from) && from < Laps;

    /// <summary>Something stands in the lanes under the numbers.</summary>
    private static bool HasMarks(in Outlook now, RaceState race)
    {
        for (var i = 0; i < now.Next.Count; i++)
            if (now.Next[i] is { Kind: NextKind.LeaderLapsMe or NextKind.RivalStop or NextKind.LowSun } mark && IsInStrip(mark.FirstLap - now.Lap, mark.LastLap - now.Lap)) return true;
        for (var i = 0; i < now.Orders.Count; i++)
            if (LapOf(now.Orders[i], race) - now.Lap is >= 0 and < Laps) return true;
        return false;
    }

    /// <summary>The numbers of the laps: the running one and every planned stop on a plate, those of the window bright, and the flag behind the last one.</summary>
    private static void Numbers(in Outlook now, OverlayStyle style, DisplayList list, Box row)
    {
        var (theme, unit, cell) = (style.Theme, style.Unit, row.Width / Laps);
        Span<char> buffer = stackalloc char[12];
        var flag = -1;
        for (var i = 0; i < now.Next.Count; i++)
            if (now.Next[i].Kind == NextKind.LastLap) flag = now.Next[i].LastLap;
        var last = flag > 0 ? flag : now.MostLaps;
        // Three digits would stand shoulder to shoulder, and four on top of each other: then only every second lap has its number, and none beside a planned stop.
        var wide = Math.Max(cell, Wide(style.Label, Format.Whole(buffer, now.Lap + Laps - 1)) + (2 * unit));
        for (var i = 0; i < Laps && (i == 0 || last <= 0 || now.Lap + i <= last); i++)
        {
            var (lap, planned) = (now.Lap + i, now.StopsOn(now.Lap + i));
            var box = new Box(Math.Max(0, row.X + (i * cell) - ((wide - cell) / 2)), row.Y, wide, row.Height);
            if (planned || i == 0) list.Fill(box.Inset(style.Hair, 0), !planned ? theme.Mine : i == 0 && !now.PitsClosed ? theme.Caution : theme.Key, unit * 0.6f);
            if (planned || wide == cell || (i == 0 && lap < 999) || (i % 2 == 0 && !now.StopsOn(lap - 1) && !now.StopsOn(lap + 1)))
                list.Text(box, Format.Whole(buffer, lap), style.Label, planned ? theme.Panel : i == 0 || (lap >= now.Window.First && lap <= now.Window.Last) ? theme.Key : theme.Label, TextAlign.Center);
            if (lap == flag) Flag(list, new Box(row.X + ((i + 1) * cell) - 1, row.Y, unit * 2, row.Height), unit, theme);
        }
    }

    private static void Flag(DisplayList list, Box box, int unit, Theme theme)
    {
        var size = Math.Max(2, unit);
        for (var y = 0; y * size < box.Height; y++)
            list.Fill(new Box(box.X + ((y & 1) * size), box.Y + (y * size), size, Math.Min(size, box.Height - (y * size))), theme.Key);
    }

    /// <summary>Something that lasts for some laps, in the first lane where it does not cover anything. Without room it is left out.</summary>
    /// <param name="taken">Cells in use, one bit each, per lane.</param>
    private static void Mark(DisplayList list, OverlayStyle style, Box lanes, Span<uint> taken, int from, int to, ReadOnlySpan<char> text, Rgba ink, int lane, int icon = -1)
    {
        if (to < from) return;
        // A sign stands on one lap, the likeliest.
        if (icon >= 0) from = to = (from + to) / 2;
        // if (to < 0 || from >= Laps) return;  // 261226-153942 CLA
        if (!IsInStrip(from, to)) return;  // 261226-153942 CLA
        (from, to) = (Math.Max(0, from), Math.Min(to, Laps - 1));
        var cell = lanes.Width / Laps;
        var words = Wide(style.Label, text) + (2 * style.Unit);
        var inside = icon < 0 && words <= (to - from + 1) * cell;
        // Outside of its bar the text stands behind it, or before it when there is more room.
        var cells = inside ? 0 : (words + cell - 1) / cell;
        var before = to + cells >= Laps && from > Laps - 1 - to;
        cells = Math.Min(cells, before ? from : Laps - 1 - to);
        var (first, last) = before ? (from - cells, to) : (from, to + cells);
        var needed = ((1u << (last - first + 1)) - 1) << first;
        if ((taken[lane] & needed) != 0) lane = 1 - lane;
        if ((taken[lane] & needed) != 0) return;
        taken[lane] |= needed;
        var bar = OverlayStyle.Middle(new Box(lanes.X + (from * cell), lanes.Y + (lane * lanes.Height), (to - from + 1) * cell, lanes.Height), style.LabelHeight + (style.Unit / 2)).Inset(style.Hair);
        if (icon < 0) list.Fill(bar, style.Theme.Line, style.Unit * 0.6f);
        else list.Shape(new Box(bar.X + ((bar.Width - bar.Height) / 2), bar.Y, bar.Height, bar.Height).Inset(1), icon, ink);
        var room = inside ? bar : before ? new Box(lanes.X + (first * cell), bar.Y, (from - first) * cell, bar.Height) : new Box(bar.Right + style.Unit, bar.Y, cells * cell, bar.Height);
        list.Text(room, text, style.Label, ink, inside ? TextAlign.Center : before ? TextAlign.Right : TextAlign.Left);
    }

    // ---- choices ----

    /// <summary>It closed at the line, and the strategist has not looked yet.</summary>
    private static bool IsOpen(in Door door, in Outlook now) => door.LastLap >= now.Lap;

    /// <summary>One of the plans with a letter, but not the one in use.</summary>
    private static bool IsOther(StopOption plan, in Outlook now) => now.LetterOf(plan) is not '\0' and var letter && letter != (now.Plan is null ? '\0' : now.LetterOf(now.Plan));

    /// <summary>So many of its rows are in use.</summary>
    private static int ChoicesIn(in Outlook now, RaceState race, int most)
    {
        var (used, hasOrders) = (0, 0);
        for (var i = 0; i < now.Doors.Count; i++)
            if (IsOpen(now.Doors[i], now)) used++;
        for (var i = 0; i < now.Options.Count; i++)
            if (IsOther(now.Options[i], now)) used++;
        for (var i = 0; i < now.Orders.Count; i++)
            if (LapOf(now.Orders[i], race) < 0) hasOrders = 1;
        return Math.Min(most, used + hasOrders);
    }

    // private static void Choices(in Outlook now, RaceState race, OverlayStyle style, DisplayList list, int y)  // 261226-153942 CLA
    private static void Choices(in Outlook now, RaceState race, OverlayStyle style, DisplayList list, int y, int rows)  // 261226-153942 CLA
    {
        // var rows = (int)style.Number("choices");  // 261226-153942 CLA
        // removed  261226-153942 CLA
        var row = new Box(2 * style.Unit, y, list.Width - (4 * style.Unit), style.RowHeight);
        for (var i = 0; i < now.Doors.Count && rows > 0; i++)
        {
            // if (now.Doors[i].LastLap < now.Lap) continue;  // 261226-153942 CLA
            if (!IsOpen(now.Doors[i], now)) continue;  // 261226-153942 CLA
            Closing(now.Doors[i], now, race, style, list, row);
            (rows, row) = (rows - 1, row.Offset(0, row.Height));
        }
        // var inUse = now.Plan is { } plan ? now.LetterOf(plan) : '\0';  // 261226-153942 CLA
        // removed  261226-153942 CLA
        for (var i = 0; i < now.Options.Count && rows > 0; i++)
        {
            // var letter = now.LetterOf(now.Options[i]);  // 261226-153942 CLA
            // removed  261226-153942 CLA
            // if (letter == '\0' || letter == inUse) continue;  // 261226-153942 CLA
            // removed  261226-153942 CLA
            if (!IsOther(now.Options[i], now)) continue;
            // Other(letter, now.Options[i], now, race, style, list, row);  // 261226-153942 CLA
            Other(now.LetterOf(now.Options[i]), now.Options[i], now, race, style, list, row);  // 261226-153942 CLA
            (rows, row) = (rows - 1, row.Offset(0, row.Height));
        }
        if (rows > 0) Orders(now, race, style, list, row);
    }

    /// <summary>A chance that closes: "SKIP A STOP  save 3%  −22 s  until L41". In its last two laps the end stands out.</summary>
    private static void Closing(in Door door, in Outlook now, RaceState race, OverlayStyle style, DisplayList list, Box row)
    {
        var theme = style.Theme;
        Span<char> buffer = stackalloc char[24], number = stackalloc char[16];
        var name = door.Kind switch
        {
            DoorKind.SkipAStop => "SKIP A STOP",
            DoorKind.OtherTyres => (race.Me < 0 ? TyreKind.Unknown : race.Tyres.Kind(race.Me)) switch { TyreKind.Wet => "DRY TYRES", TyreKind.Dry => "WET TYRES", _ => "OTHER TYRES" },
            _ => "LONGER STINT",
        };
        list.Text(row with { Width = style.DigitsToPixels(13) }, name, style.ValueBold, theme.Key);
        var left = door.LastLap - now.Lap;
        var until = left == 0 ? "this lap" : Format.Line(buffer, $"{(door.Kind == DoorKind.OtherTyres ? "decide by" : "until")} L{door.LastLap}");
        if (left <= 1)
        {
            var width = Wide(style.Label, until) + (2 * style.Unit);
            TableParts.Tag(list, style, row with { X = row.Right - width, Width = width }, until, theme.Caution, theme.Panel);
        }
        else list.Text(row, until, style.Value, theme.Text, TextAlign.Right);
        var x = row.X + style.DigitsToPixels(13);
        if (!float.IsNaN(door.Need)) list.Text(new Box(x, row.Y, style.DigitsToPixels(7), row.Height), Format.Line(buffer, $"save {Format.Number(number, door.Need * 100)}%"), style.Value, theme.Text);
        if (!float.IsNaN(door.Worth)) Cost(list, style, new Box(x + style.DigitsToPixels(6.5f), row.Y, style.DigitsToPixels(6.5f), row.Height), -door.Worth);
    }

    /// <summary>Another plan agreed on before the race, as it would go on from here: its letter, what it is, and what it costs against the one in use.</summary>
    private static void Other(char letter, StopOption plan, in Outlook now, RaceState race, OverlayStyle style, DisplayList list, Box row)
    {
        Span<char> buffer = stackalloc char[32];
        var x = row.X + Letter(list, style, row, letter, style.Theme.Text) + (2 * style.Unit);
        scoped ReadOnlySpan<char> text = "no more stop";
        if (plan.Stops is [var first, ..])
        {
            var (his, mine) = (TyreMark.KindOf(first.Tyres), race.Me < 0 ? TyreKind.Unknown : race.Tyres.Kind(race.Me));
            var tyres = his == mine || his == TyreKind.Unknown || mine == TyreKind.Unknown ? "" : his == TyreKind.Wet ? "wets, " : "slicks, ";
            text = Format.Line(buffer, $"{tyres}{plan.Stops.Count} {(plan.Stops.Count == 1 ? "stop" : "stops")}, L{first.Lap}");
        }
        list.Text(Box.FromEdges(x, row.Y, row.Right, row.Bottom), text, style.Value, style.Theme.Text);
        Cost(list, style, row, plan.Cost - (now.Plan?.Cost ?? 0));
    }

    /// <summary>Seconds against the plan in use, always worked out by us: minus = faster, as everywhere.</summary>
    private static void Cost(DisplayList list, OverlayStyle style, Box cell, float seconds)
    {
        Span<char> buffer = stackalloc char[24], number = stackalloc char[16];
        TableParts.Value(list, style, cell, Format.Line(buffer, $"{Format.Signed(number, seconds, 0)} s"), Trust.Estimated, seconds < 0 ? style.Theme.Gain : style.Theme.Text);
    }

    /// <summary>What the driver wants to be told and no lap is known for.</summary>
    private static void Orders(in Outlook now, RaceState race, OverlayStyle style, DisplayList list, Box row)
    {
        Span<char> text = stackalloc char[120];
        var used = 0;
        for (var i = 0; i < now.Orders.Count; i++)
        {
            var order = now.Orders[i];
            if (LapOf(order, race) >= 0) continue;
            if (used > 0) Add(text, ", ", ref used);
            Name(order, race.Track, text, ref used);
        }
        if (used == 0) return;
        var size = style.Label.Size;
        list.Shape(new Box(row.X, row.Y + ((row.Height - size) / 2), size, size), Bell, style.Theme.Label);
        list.Text(Box.FromEdges(row.X + size + (2 * style.Unit), row.Y, row.Right, row.Bottom), text[..used], style.Value, style.Theme.Label);

        static void Add(Span<char> text, ReadOnlySpan<char> more, ref int used)
        {
            if (used + more.Length > text.Length) more = more[..(text.Length - used)];
            more.CopyTo(text[used..]);
            used += more.Length;
        }

        static void Name(Order order, TrackModel track, Span<char> text, ref int used)
        {
            Span<char> buffer = stackalloc char[32], number = stackalloc char[16];
            var who = order.Side switch { Side.Ahead => " ahead", Side.Behind => " behind", Side.Leader => " to P1", _ => "" };
            Add(text, order.Words.Length > 0 ? order.Words : order.When switch
            {
                OrderWhen.EveryLaps => order.Value > 1 ? Format.Line(buffer, $"every {Format.Number(number, order.Value)} laps") : "every lap",
                OrderWhen.GapUnder => Format.Line(buffer, $"gap{who} under {Format.Number(number, order.Value, 1)} s"),
                OrderWhen.GapOver => Format.Line(buffer, $"gap{who} over {Format.Number(number, order.Value, 1)} s"),
                OrderWhen.FuelUnder => Format.Line(buffer, $"fuel under {Format.Number(number, order.Value)} laps"),
                OrderWhen.RainStarts => "rain",
                OrderWhen.RivalPits => Format.Line(buffer, $"car{who} pits"),
                OrderWhen.LastLap => "last lap",
                OrderWhen.AtTurn => track.PlaceOf(order) is { Name.Length: > 0 } place ? Format.Line(buffer, $"at {place.Name}") : Format.Line(buffer, $"at T{Format.Number(number, order.Value)}"),
                OrderWhen.CanDrink => "time to drink",
                OrderWhen.LapsLeft => Format.Line(buffer, $"{Format.Number(number, order.Value)} laps to go"),
                OrderWhen.MinutesLeft => Format.Line(buffer, $"{Format.Number(number, order.Value)} min to go"),
                _ => "reminder",
            }, ref used);
        }
    }

    /// <summary>The lap of a reminder, -1 when it does not wait for a certain one.</summary>
    private static int LapOf(Order order, RaceState race) => order.When == OrderWhen.OnLap ? (int)order.Value : race.Orders.LapOf(order);

    // ---- pieces ----

    private static int Wide(SizedFont font, ReadOnlySpan<char> text) => (int)MathF.Ceiling(font.Measure(text));

    /// <summary>The letter of a plan on a small plate at the left edge. Returns its width.</summary>
    private static int Letter(DisplayList list, OverlayStyle style, Box row, char letter, Rgba ink)
    {
        var size = style.Value.LineHeight;
        TableParts.Plate(list, style, row with { Width = size }, new ReadOnlySpan<char>(in letter), style.Theme.Line, ink);
        return size;
    }

    /// <summary>"P8", or its number while the game has no places yet.</summary>
    private static ReadOnlySpan<char> Place(Span<char> buffer, RaceState race, int car)
    {
        if (race.Info.Driver(car) is not { } driver) return "";
        var place = race.Standings.PlaceOf(car);
        return place > 0 ? Format.Line(buffer, $"P{place}") : Format.Line(buffer, $"#{driver.CarNumber}");
    }
}
