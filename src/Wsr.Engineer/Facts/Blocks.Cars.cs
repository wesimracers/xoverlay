using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>Other cars: the rivals in the class, whoever is near on the road, and any car somebody asks for.</summary>
internal sealed partial class Blocks
{
    /// <summary>Seconds up to which the live gap on the road is taken instead of the one the game measured at the line.</summary>
    private const float Near = 15;

    // ---- who is who ----

    /// <summary>The next car of the class that still races, <paramref name="step"/> -1 = in front, +1 = behind. -1 when there is none.</summary>
    public int NextInClass(int car, int step)
    {
        if (race.Info.Driver(car) is not { } driver) return -1;
        foreach (var table in race.Standings.Classes)
        {
            if (table.ClassId != driver.ClassId) continue;
            var at = 0;
            while (at < table.Count && table.Rows[at].Car != car) at++;
            if (at == table.Count) return -1;
            for (at += step; at >= 0 && at < table.Count; at += step)
                if (!IsOut(table.Rows[at].Car)) return table.Rows[at].Car;
        }
        return -1;
    }

    private int Leader => race.Standings.Mine is { Count: > 0 } table ? table.Rows[0].Car : -1;

    private bool IsOut(int car) => race.Session.IsRace && (race.Status[car] is CarStatus.Gone or CarStatus.Disqualified || Frame.Cars[car].Outcome is CarOutcome.Retired or CarOutcome.Disqualified);

    /// <param name="withClass">Also the class, when it is another one than the driver's.</param>
    private void Identity(int car, bool withClass)
    {
        if (race.Info.Driver(car) is not { } driver) return;
        if (driver.CarNumber.Length > 0) Sheet.Outside("car", driver.CarNumber.TrimStart('#'), 6);
        if (car != race.Me && driver.Name.Length > 0) Sheet.Name("name", driver.Name);
        if (withClass && driver.ClassName.Length > 0 && (car == race.Me || !race.SameClass(car, race.Me))) Sheet.Outside("class", driver.ClassName, 24);
    }

    // ---- rivals ----

    public void Ahead() => Neighbour("ahead", HasMe ? NextInClass(race.Me, -1) : -1);

    public void Behind() => Neighbour("behind", HasMe ? NextInClass(race.Me, 1) : -1);

    public void TheLeader()
    {
        Sheet.Block("leader");
        if (!HasMe || Leader < 0) return;
        if (Leader == race.Me)
        {
            Sheet.Word("is_me", "yes");
            return;
        }
        Identity(Leader, withClass: false);
        Gap(Leader);
        Word("pits", PitsOf(Leader));
    }

    private void Neighbour(string block, int car)
    {
        Sheet.Block(block);
        if (car < 0) return;
        Identity(car, withClass: false);
        Gap(car);
        Trend(car);
        Faster(car);
        Catch(car);
        Put("last_lap_time", race.Laps[car].Last, FactKind.LapTime);
        Stint(car);
        Word("tyre", TyreWord(race.Tyres.Mark(car)));
        Word("pits", PitsOf(car));
        Word("status", StatusOf(car));
        Plans(car);
    }

    /// <summary>Seconds, or whole laps when it is a lap or more.</summary>
    private void Gap(int car)
    {
        if (!race.Session.IsRace)
        {
            if (race.Standings.TryRow(car, out var his) && race.Standings.TryRow(race.Me, out var mine)) Put("gap", MathF.Abs(OrZero(his.GapToLeader) - OrZero(mine.GapToLeader)), FactKind.Seconds, 1);
            return;
        }
        if (!InRace) return;
        var (seconds, laps, trust) = Between(car, race.Me);
        if (laps > 0) Sheet.Add("apart", laps, FactKind.Laps);
        else Put("gap", seconds, FactKind.Seconds, 1, trust);
    }

    /// <summary>
    /// The gap between two cars of one class in the race, in either order. Near each other the live one of the road counts, as the
    /// relative shows it; otherwise the one of the standings. Unknown while the road and the game's order disagree: somebody has
    /// just been passed, and the game counts it only at the line.
    /// </summary>
    public (float Seconds, int Laps, Trust Trust) Between(int one, int other)
    {
        if (!race.Standings.TryRow(one, out var a) || !race.Standings.TryRow(other, out var b)) return (float.NaN, 0, Trust.Unknown);
        var (front, back) = a.ClassPosition < b.ClassPosition ? (a, b) : (b, a);
        var laps = Frame.Cars[front.Car].RaceDistance - Frame.Cars[back.Car].RaceDistance;
        if (laps >= 1) return (float.NaN, (int)laps, Trust.Measured);
        if ((front.Car == race.Me || back.Car == race.Me) && TryRoad(front.Car == race.Me ? back.Car : front.Car, out var road) && road.LapsApart == 0 && MathF.Abs(road.Interval) < Near)
            return road.Interval > 0 == (back.Car == race.Me) ? (MathF.Abs(road.Interval), 0, road.Trust) : (float.NaN, 0, Trust.Unknown);
        var seconds = back.ClassPosition == front.ClassPosition + 1 ? back.Interval : back.GapToLeader - OrZero(front.GapToLeader);
        if (!(seconds > 0)) return (float.NaN, 0, Trust.Unknown);
        // A car the game does not show has no place on the road: then its time says how many laps it is.
        if (double.IsNaN(laps) && race.Pace[back.Car].Now is > 0 and var lap && seconds >= lap) return (float.NaN, (int)(seconds / lap), Trust.Estimated);
        return (seconds, 0, Trust.Measured);
    }

    private static float OrZero(float gap) => float.IsNaN(gap) ? 0 : gap;

    private bool TryRoad(int car, out RelativeRow found)
    {
        foreach (var rows in (ReadOnlySpan<bool>)[true, false])
            foreach (ref readonly var row in rows ? race.Relative.Ahead : race.Relative.Behind)
                if (row.Car == car)
                {
                    found = row;
                    return true;
                }
        found = default;
        return false;
    }

    /// <summary>What the gap to the driver has done over the last laps. Nothing when he has just gained or lost much more than that in one go.</summary>
    private void Trend(int car)
    {
        if (!InRace || !HasMe) return;
        var (front, back) = race.Standings.TryRow(car, out var his) && race.Standings.TryRow(race.Me, out var mine) && his.ClassPosition < mine.ClassPosition ? (car, race.Me) : (race.Me, car);
        var change = GapHistory.PerLap(race, front, back);
        // With a lap between them the laps of the same number are not driven at the same time, and nobody waits for that gap.
        if (float.IsNaN(change) || Between(front, back).Laps > 0) return;
        Span<LapGap> last = stackalloc LapGap[1];
        const float jump = 1;
        if (GapHistory.Read(race, front, back, last) > 0 && Between(front, back) is { Laps: 0, Seconds: > 0 } now && MathF.Abs(now.Seconds - last[0].Seconds) > jump + MathF.Abs(change)) return;
        var rounded = MathF.Round(MathF.Abs(change), 1);
        Sheet.Word("gap_trend", rounded == 0 ? "steady" : change < 0 ? "closing" : "growing");
        if (rounded > 0) Sheet.Add("gap_change", rounded, FactKind.SecondsPerLap, 1);
    }

    /// <summary>Whose laps are quicker now, when it is more than luck.</summary>
    private void Faster(int car)
    {
        if (!HasMe) return;
        var (mine, his) = (race.Pace[race.Me], race.Pace[car]);
        var faster = his.Now - mine.Now;
        if (float.IsNaN(faster)) return;
        var doubt = MathF.Sqrt(Doubt(mine) + Doubt(his));
        var rounded = MathF.Round(MathF.Abs(faster), 1);
        var isEqual = rounded == 0 || MathF.Abs(faster) < doubt;
        Sheet.Word("faster", isEqual ? "equal" : faster > 0 ? "me" : "him");
        if (!isEqual) Sheet.Add("faster_by", rounded, FactKind.SecondsPerLap, 1);

        static float Doubt(CarPace pace) => pace.Noise * pace.Noise / Math.Clamp(pace.CleanLaps, 1, 5);
    }

    /// <summary>When the one behind reaches the one in front. Only when it is likely to happen at all.</summary>
    private void Catch(int car)
    {
        if (!InRace || !HasMe) return;
        var isAhead = race.Standings.TryRow(car, out var his) && race.Standings.TryRow(race.Me, out var mine) && his.ClassPosition < mine.ClassPosition;
        var forecast = isAhead ? race.Strategy.Catch(race.Me, car) : race.Strategy.Catch(car, race.Me);
        if (forecast.Trust == Trust.Unknown || float.IsNaN(forecast.Laps) || !(forecast.Earliest >= 0) || !(forecast.Latest < 100)) return;
        Sheet.Add("catch_from", Math.Max(1, MathF.Floor(forecast.Earliest)), FactKind.Laps, 0, Trust.Estimated);
        Sheet.Add("catch_to", Math.Max(1, MathF.Ceiling(forecast.Latest)), FactKind.Laps, 0, Trust.Estimated);
    }

    private void Stint(int car)
    {
        if (!race.Session.IsRace) return;
        Number("stint", race.Pits[car].StintLaps, FactKind.Laps);
        Number("stops", race.Pits[car].Count, FactKind.Count);
    }

    /// <summary>What a rival will probably do, and whether he is the driver's race at all.</summary>
    private void Plans(int car)
    {
        if (!InRace) return;
        var plan = race.Strategy.PlanOf(car);
        if (plan.EnergyLaps >= 0) Put("energy_left", plan.EnergyLaps, FactKind.Laps, 1);
        if (plan.Trust == Trust.Unknown) return;
        Put("stops_left", MathF.Round(plan.StopsOwed), FactKind.Count, 0, Trust.Estimated);
        Put("stop_in", MathF.Round(plan.LapsUntilStop), FactKind.Laps, 0, Trust.Estimated);
        Yes("saving_fuel", plan.SavingFuel);
        Yes("damaged", plan.Damaged);
        Word("my_race", FightOf(car) switch { true => "yes", false => "no", null => null });
    }

    /// <summary>Is this car worth a fight? Null when it is neither clearly so nor clearly not.</summary>
    public bool? FightOf(int car)
    {
        const float likely = 0.1f, unlikely = 0.05f;
        var threat = race.Strategy.PlanOf(car).Threat;
        if (threat >= likely) return true;
        return threat < unlikely && TryRoad(car, out var road) && road.LapsApart != 0 ? false : null;
    }

    private string? PitsOf(int car)
    {
        var pits = race.Pits[car];
        if (pits.InLane) return pits.Standing ? "box" : "lane";
        if (!Frame.Cars[car].InWorld) return null;
        return race.Session.IsRace && (race.Laps[car].RunningMarks & LapMarks.Out) != 0 ? "out_lap" : "no";
    }

    private string? StatusOf(int car) => race.Status[car] switch
    {
        CarStatus.Slow => "slow", CarStatus.OffTrack => "off_track", CarStatus.Stopped => "stopped_on_track", CarStatus.CutWarning => "cut_warning",
        CarStatus.MustRepair => "must_repair", CarStatus.Penalty => "has_a_penalty",
        CarStatus.Finished => "finished", CarStatus.Gone => "out_of_the_race", CarStatus.Disqualified => "disqualified", _ => null,
    };

    // ---- near on the road ----

    /// <summary>The nearest cars on the road, whatever their class, and what comes: faster cars from behind, slower ones ahead.</summary>
    public void Road()
    {
        OnRoad("road_ahead", race.Relative.Ahead, race.Traffic.SlowerAhead, "slower_ahead");
        OnRoad("road_behind", race.Relative.Behind, race.Traffic.FasterBehind, "faster_behind");
    }

    private void OnRoad(string block, ReadOnlySpan<RelativeRow> rows, ReadOnlySpan<TrafficItem> traffic, string trafficBlock)
    {
        var next = -1;
        foreach (ref readonly var row in rows)
        {
            if (race.Pits[row.Car].InLane || float.IsNaN(row.Interval)) continue;
            next = row.Car;
            Sheet.Block(block);
            Identity(row.Car, withClass: true);
            Sheet.Add("gap", MathF.Abs(row.Interval), FactKind.Seconds, 1, row.Trust);
            Word("role", RoleOf(row));
            if (traffic.Length > 0 && traffic[0].Car == next) Meeting(traffic[0]);
            break;
        }
        if (traffic.Length == 0 || traffic[0].Car == next) return;
        Sheet.Block(trafficBlock);
        Traffic(traffic[0]);
    }

    private string? RoleOf(in RelativeRow row) => row.Role switch
    {
        RelativeRole.Rival => race.Session.IsRace ? "rival" : "same_class",
        RelativeRole.SameClassOtherLap => row.LapsApart < 0 ? "same_class_a_lap_down" : "same_class_a_lap_up",
        RelativeRole.FasterClass => "faster_class", RelativeRole.SlowerClass => "slower_class", _ => null,
    };

    /// <summary>One car or a group that the driver will meet.</summary>
    /// <param name="isGroup">All of them are meant, not the first one: "three GTPs" would be wrong when one of them is an LMP2.</param>
    private void Traffic(in TrafficItem item, bool isGroup = true)
    {
        Identity(item.Car, withClass: !isGroup || !item.Mixed);
        Put("gap", item.Seconds, FactKind.Seconds, 1);
        Meeting(item);
    }

    private void Meeting(in TrafficItem item)
    {
        if (item.GroupSize > 1) Sheet.Add("cars", item.GroupSize, FactKind.Count);
        Yes("of_several_classes", item.Mixed);
        if (!float.IsNaN(item.MeetsIn)) Sheet.Word("gap_trend", "closing");
        Put("meets_in", item.MeetsIn, FactKind.Seconds, 0, Trust.Estimated);
        if (item.PlaceSure) At("meets_where", item.MeetsAt);
    }
}
