using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>Other cars: the rivals in the class, whoever is near on the road, and any car somebody asks for.</summary>
internal sealed partial class Blocks
{
    private readonly RaceOrder _order = new(race);
    /// <summary>What he has heard last of the gap that a call is about.</summary>
    private float? _told;

    /// <summary>The next car of the driver's class that still races, -1 = in front, +1 = behind.</summary>
    public int Next(int step) => HasMe ? _order.Next(race.Me, step) : -1;

    public int Leader => _order.Leader;

    /// <param name="withClass">Also the class, when it is another one than the driver's.</param>
    private void Identity(int car, bool withClass)
    {
        if (race.Info.Driver(car) is not { } driver) return;
        if (driver.CarNumber.Length > 0) Sheet.Outside("car", driver.CarNumber.TrimStart('#'), 6);
        if (car != race.Me && driver.Name.Length > 0) Sheet.Name("name", driver.Name);
        if (withClass && driver.ClassName.Length > 0 && (car == race.Me || !race.SameClass(car, race.Me))) Sheet.Outside("class", driver.ClassName, 24);
    }

    // ---- rivals ----

    public void Ahead() => Neighbour("ahead", Next(-1));

    public void Behind() => Neighbour("behind", Next(1));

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
        ToMe(Leader, withTrend: false);
        Word("pits", PitsOf(Leader));
        Word("status", StatusOf(Leader));
    }

    private void LeaderFor(string call)
    {
        TheLeader();
        if (call == "answer.stops-leader" && HasMe && Leader >= 0 && Leader != race.Me) Stint(Leader);
    }

    private void Neighbour(string block, int car)
    {
        Sheet.Block(block);
        if (car < 0) return;
        Identity(car, withClass: false);
        ToMe(car, withTrend: true);
        Put("last_lap_time", race.Laps[car].Last, FactKind.LapTime);
        Stint(car);
        Word("tyre", TyreWord(race.Tyres.Mark(car)));
        Word("pits", PitsOf(car));
        Word("status", StatusOf(car));
        Plans(car);
    }

    /// <summary>The gap between the driver and a car of his class, and what becomes of it.</summary>
    private void ToMe(int car, bool withTrend)
    {
        var (front, back) = _order.PlaceOf(car) < _order.PlaceOf(race.Me) ? (car, race.Me) : (race.Me, car);
        var isClosing = InRace && Gap(front, back, withTrend);
        // Outside of races it is how much quicker the best lap is. For a moment the order can be older than the times.
        if (!race.Session.IsRace && race.Standings.TryRow(front, out var first) && race.Standings.TryRow(back, out var second) && second.GapToLeader - OrZero(first.GapToLeader) is >= 0 and var quicker) Put("gap", quicker, FactKind.Seconds, 1);
        if (!withTrend) return;
        if (Quicker(race.Me, car) is var pace && !float.IsNaN(pace))
        {
            Sheet.Word("faster", pace == 0 ? "equal" : pace > 0 ? "me" : "him");
            if (pace != 0) Sheet.Add("faster_by", MathF.Abs(pace), FactKind.SecondsPerLap, 1);
        }
        if (IsOn && isClosing) Catch(front, back);
    }

    /// <summary>Seconds, or whole laps when it is a lap or more, and what the seconds do, see <see cref="GapHistory.Trend"/>. Nothing about that after the flag.</summary>
    /// <param name="of">Whose gap it is, when it is not measured from the driver: "back_".</param>
    /// <returns>Whether it is told to get smaller.</returns>
    private bool Gap(int front, int back, bool withTrend, string of = "")
    {
        const float another = 0.4f, share = 0.1f, same = 0.15f;
        var (seconds, laps, trust) = _order.Gap(front, back);
        if (laps > 0) Sheet.Add(of + "apart", laps, FactKind.Laps);
        else Put(of + "gap", seconds, FactKind.Seconds, 1, trust);
        // With a lap between them the laps of the same number are not driven at the same time, and nobody waits for that gap.
        if (!withTrend || !(seconds >= 0) || race.Laps[front].Finished || race.Laps[back].Finished) return false;
        var change = GapHistory.Trend(race, front, back, seconds, _told);
        // What it does from lap to lap nobody can say, or it does nothing: then the measure is the number that he remembers. "Still" is not said of another number.
        if (_told is { } before && !(MathF.Abs(change) > 0) && MathF.Abs(seconds - before) is var moved && (moved < same || moved >= Math.Max(another, share * before)))
        {
            Sheet.Word(of + "gap_since", moved < same ? "same" : seconds < before ? "less" : "more");
            if (moved >= same) Sheet.Add(of + "gap_before", before, FactKind.Seconds, 1);
            return false;
        }
        if (float.IsNaN(change))
        {
            if (GapHistory.Before(race, front, back, seconds) is not { Laps: > 0 } then) return false;
            Sheet.Word(of + "gap_lately", seconds < then.Seconds ? "closing" : "growing");
            if (then.Seconds > 0) Sheet.Add($"{of}gap_{then.Laps}_laps_ago", then.Seconds, FactKind.Seconds, 1);
            else Sheet.Word($"{of}gap_{then.Laps}_laps_ago", "the other way round");
            return false;
        }
        Sheet.Word(of + "gap_trend", change == 0 ? "steady" : change < 0 ? "closing" : "growing");
        if (change != 0) Sheet.Add(of + "gap_change", MathF.Abs(change), FactKind.SecondsPerLap, 1);
        return change < 0;
    }

    private static float OrZero(float gap) => float.IsNaN(gap) ? 0 : gap;

    /// <summary>Seconds per lap by which the first car is quicker now than the second, below 0 when it is slower, 0 when it may be luck. NaN when nobody knows.</summary>
    private float Quicker(int car, int than)
    {
        var (one, other) = (race.Pace[car], race.Pace[than]);
        var quicker = MathF.Round(other.Now - one.Now, 1);
        return MathF.Abs(other.Now - one.Now) < MathF.Sqrt(Doubt(one) + Doubt(other)) ? 0 : quicker;

        static float Doubt(CarPace pace) => pace.Noise * pace.Noise / Math.Clamp(pace.CleanLaps, 1, 5);
    }

    /// <summary>When the one behind reaches the one in front, once he comes closer. Never "in one to thirty laps".</summary>
    private void Catch(int front, int back)
    {
        const float wide = 5;
        var forecast = race.Strategy.Catch(back, front);
        if (forecast.Trust == Trust.Unknown || !(forecast.Earliest >= 0) || !(forecast.Latest - forecast.Earliest <= Math.Max(wide, forecast.Laps))) return;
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
        if (!IsOn) return;
        var plan = race.Strategy.PlanOf(car);
        if (plan.EnergyLaps >= 0) Put("energy_left", plan.EnergyLaps, FactKind.Laps, 1);
        if (plan.Trust == Trust.Unknown) return;
        // Whoever misses less than that of a tank stretches it and drives on.
        const float stretched = 0.15f;
        var stopsAgain = !float.IsNaN(plan.LapsUntilStop);
        Put("stops_left", stopsAgain ? Math.Max(1, MathF.Ceiling(plan.StopsOwed - stretched)) : 0, FactKind.Count, 0, Trust.Estimated);
        if (stopsAgain) Put("stop_in", MathF.Round(plan.LapsUntilStop), FactKind.Laps, 0, Trust.Estimated);
        Yes("saving_fuel", plan.SavingFuel);
        Yes("damaged", plan.Damaged);
        // Only when it is clearly so, or clearly not.
        if (plan.IsMyRace) Sheet.Word("my_race", "yes");
        else if (race.Strategy.IsNotMyRace(car)) Sheet.Word("my_race", "no");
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

    /// <summary>One car or a group that the driver will meet. All of them are meant, not the first one: "three GTPs" would be wrong when one of them is an LMP2.</summary>
    private void Traffic(in TrafficItem item)
    {
        Identity(item.Car, withClass: !item.Mixed);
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
