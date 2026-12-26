using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Facts;

/// <summary>The answers to the look-ups: the names of the picture, in more depth.</summary>
internal sealed partial class Blocks
{
    private const int MostCars = 4;

    /// <summary>For a question that has no answer: why, and what would be possible.</summary>
    public void Problem(string why, string say, string possible = "")
    {
        const int most = 300;
        Sheet.Block("problem").Word("why", why).Word("say", say);
        // Names of classes are in it, and those come from outside.
        if (possible.Length > 0) Sheet.Read("possible", possible, most);
    }

    // ---- which car ----

    /// <summary>The cars somebody can mean by these words. Several when a number is used in more than one class, and -1 when he means a place where nobody is.</summary>
    private List<int> Find(string asked)
    {
        var words = Token.Fold(asked).Replace('#', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word is not ("car" or "the" or "number" or "my" or "in" or "class")).ToArray();
        var text = string.Join(' ', words);
        const int noWord = -2;
        var special = text switch
        {
            "me" or "mine" or "own" => race.Me, "ahead" or "in front" or "front" => Next(-1), "behind" => Next(1), "leader" => Leader, _ => noWord,
        };
        if (special != noWord) return [special];
        if (AtPlace(words) is { } placed) return placed;
        var found = Cars().Where(car => NumberOf(car) == text).ToList();
        if (found.Count == 0) found = [.. Cars().Where(car => NumberOf(car).TrimStart('0') is { Length: > 0 } bare && bare == text.TrimStart('0'))];
        if (found.Count == 0 && TableOf(text) is { Count: > 0 } table) return [_order.In(table)[0]];
        if (found.Count > 0 || text.Length < 3) return found;
        return [.. Cars().Where(car => race.Info.Driver(car) is { } driver && (Holds(driver.Name) || Holds(driver.TeamName)))];

        // Whole words only: "Costa" is not "Acosta".
        bool Holds(string name) => Token.Fold(name).Split(' ', '.', '-') is var parts && words.All(word => parts.Contains(word.TrimEnd('.')));
    }

    /// <summary>"P3", "p 3" or "GT3 P1". Null when the words name no place.</summary>
    private List<int>? AtPlace(string[] words)
    {
        for (var i = 0; i < words.Length; i++)
        {
            var isWhole = words[i].Length > 1 && words[i][0] == 'p' && int.TryParse(words[i].AsSpan(1), out _);
            if (!isWhole && !(words[i] == "p" && i + 1 < words.Length)) continue;
            if (!int.TryParse(isWhole ? words[i].AsSpan(1) : words[i + 1], out var place)) continue;
            var rest = string.Join(' ', words.Where((_, at) => at != i && (isWhole || at != i + 1)));
            var table = rest.Length == 0 ? race.Standings.Mine : TableOf(rest);
            return table is null ? [] : [.. _order.In(table).Where(car => _order.PlaceOf(car) == place)];
        }
        return null;
    }

    private ClassTable? TableOf(string name)
    {
        var wanted = Bare(name);
        if (wanted.Length == 0) return null;
        foreach (var table in race.Standings.Classes)
            if (Bare(table.Name) == wanted) return table;
        return null;
    }

    private static string Bare(string text) => string.Concat(Token.Fold(text).Where(char.IsAsciiLetterOrDigit));

    private IEnumerable<int> Cars() => race.Info.Drivers.OfType<DriverEntry>().Where(driver => !driver.IsPaceCar && !driver.IsSpectator).Select(driver => driver.CarIndex);

    private string NumberOf(int car) => race.Info.Driver(car)?.CarNumber.TrimStart('#') ?? "";

    /// <summary>The block of a car: "car_63", with its class when the number is used twice.</summary>
    private string BlockOf(int car)
    {
        var number = Bare(NumberOf(car));
        if (number.Length == 0) return $"car_at_place_{(race.Standings.TryRow(car, out var row) ? row.Position : 0)}";
        return Cars().Count(other => Bare(NumberOf(other)) == number) > 1 ? $"car_{number}_{Bare(race.Info.Driver(car)!.ClassName)}" : "car_" + number;
    }

    /// <summary>The one car that is meant, or a sheet that says why there is none.</summary>
    private int One(string asked)
    {
        if (!Several(asked, out var cars) || cars.Count == 1) return cars.Count == 1 ? cars[0] : -1;
        var places = cars.Take(MostCars).Select(car => $"{race.Info.Driver(car)!.ClassName} P{_order.PlaceOf(car)}");
        Problem("which_car", "There are several cars like this. Ask the driver which one, or name them all.", string.Join(", ", places));
        return -1;
    }

    private bool Several(string asked, out List<int> cars)
    {
        cars = Find(asked);
        if (cars is [-1])
        {
            Problem("nobody_there", "Nobody is there in his class: he is the first or the last of it, or the game has not said the order yet.");
            return false;
        }
        if (cars.Count > 0) return true;
        const int shown = 12;
        var known = race.Standings.Mine is { Count: > 0 } mine ? "cars of his class from the leader on: " + string.Join(", ", _order.In(mine).Take(shown).Select(NumberOf)) : "";
        Problem("unknown_car", "There is no such car in this session. Say so and do not guess which one is meant.", known);
        return false;
    }

    // ---- one car ----

    public void CarNow(string asked)
    {
        if (!Several(asked, out var cars)) return;
        if (cars.Count > 1)
        {
            Problem("which_car", "There are several cars like this. Ask the driver which one, or name them all.");
            Sheet.Add("cars", cars.Count, FactKind.Count);
        }
        var block = Token.Fold(asked).Trim();
        foreach (var car in cars.Take(MostCars))
        {
            if (car == race.Me) MyCar();
            else Detail(car, block is "ahead" or "behind" or "leader" ? block : BlockOf(car));
        }
    }

    private void MyCar()
    {
        Me();
        Tyres(everything: true);
        Damage();
        Health();
        Penalty();
        Limits();
    }

    private void Detail(int car, string block)
    {
        Sheet.Block(block);
        Identity(car, withClass: true);
        Place(car);
        Distance(car);
        LapTimes(car);
        Put("pace_lap_time", race.Pace[car].Now, FactKind.LapTime);
        Stint(car);
        Number("last_stop_lap", race.Pits[car].LastStopLap, FactKind.LapNumber);
        Word("tyre", TyreWord(race.Tyres.Mark(car)));
        // Nobody tells whether a rival has changed his tyres: how long he stood does.
        if (race.Session.IsRace && race.Tyres.LapsOf(car) is > 0 and var used) Number("tyre_used", used, FactKind.Laps, Trust.Estimated);
        Word("pits", PitsOf(car));
        Word("status", StatusOf(car));
        // LMU counts contacts. iRacing keeps the points of others to itself, so none that we have seen does not mean none.
        var incidents = race.Status.Incidents(car);
        if (Frame.Sim == Sim.LeMansUltimate) Put("contacts", incidents, FactKind.Count);
        else if (incidents.Trust == Trust.Measured || incidents.Value > 0) Put("incident_points", incidents, FactKind.Points);
        if (race.Status.OpenPenalties(car) > 0) Sheet.Word("penalty_open", "yes");
        if (HasMe && race.SameClass(car, race.Me)) Plans(car);
    }

    /// <returns>His place in his class, 0 when nobody knows.</returns>
    private int Place(int car)
    {
        if (race.Session.Kind == SessionKind.Testing || _order.PlaceOf(car) is not (> 0 and var place)) return 0;
        Sheet.Add("place", place, FactKind.Place);
        if (race.Standings.Classes.Length > 1 && race.Standings.PlaceInAll(car) is > 0 and var inAll) Sheet.Add("place_all", inAll, FactKind.Place);
        return place;
    }

    /// <summary>For a car of the driver's class the gap in the race and what becomes of it, for any other one only where it is on the road.</summary>
    private void Distance(int car)
    {
        if (!HasMe || car == race.Me) return;
        if (race.SameClass(car, race.Me) && _order.PlaceOf(car) is > 0 and var his && _order.PlaceOf(race.Me) is > 0 and var mine)
        {
            Sheet.Word("side", his < mine ? "ahead" : "behind");
            ToMe(car, withTrend: true);
            return;
        }
        if (!race.Relative.TryRow(car, out var road) || float.IsNaN(road.Interval)) return;
        Sheet.Word("side", road.Interval > 0 ? "ahead" : "behind");
        Sheet.Add("gap", MathF.Abs(road.Interval), FactKind.Seconds, 1, road.Trust);
        Sheet.Word("gap_is", "on the road only, not for position");
        Word("role", RoleOf(road));
    }

    // ---- a class ----

    public void Field(string name, int from, int count)
    {
        count = Math.Clamp(count, 1, 8);
        if (Token.Fold(name) == "all")
        {
            var next = 1;
            foreach (var each in race.Standings.Classes)
                if (each.Count > 0 && next <= count) Row(_order.In(each)[0], next++, _order.In(each)[0]);
            if (next == 1) Problem("no_data_yet", "The game has not sent any standings yet.");
            return;
        }
        var table = name.Length == 0 || Token.Fold(name) is "mine" or "my class" ? race.Standings.Mine : TableOf(name);
        if (table is null || table.Count == 0)
        {
            var known = new List<string>();
            foreach (var each in race.Standings.Classes) known.Add(each.Name);
            Problem("unknown_class", "There is no such class in this session.", string.Join(", ", known));
            return;
        }
        Sheet.Block("field").Outside("class", table.Name, 24).Add("cars", table.Count, FactKind.Count);
        if (table.StrengthOfField > 0) Sheet.Setting("strength_of_field", table.StrengthOfField.ToString());
        var cars = _order.In(table);
        var at = from > 0 ? from - 1 : Array.IndexOf(cars, race.Me) - (count / 2);
        at = Math.Clamp(at, 0, Math.Max(0, cars.Length - count));
        for (var i = 0; i < count && at + i < cars.Length; i++) Row(cars[at + i], i + 1, cars[0]);
    }

    /// <param name="first">The leader of the class.</param>
    private void Row(int car, int number, int first)
    {
        Sheet.Block($"field_{number}");
        if (car == race.Me) Sheet.Word("is", "me");
        Identity(car, withClass: car != race.Me);
        var place = _order.PlaceOf(car);
        if (place > 0) Sheet.Add("place", place, FactKind.Place);
        if (car != race.Me && race.SameClass(car, race.Me) && _order.PlaceOf(race.Me) is > 0 and var mine)
        {
            Sheet.Word("side", place < mine ? "ahead" : "behind");
            ToMe(car, withTrend: false);
        }
        else if (InRace && car != first) Gap(first, car, withTrend: false, of: "to_first_");
        Put("last_lap_time", race.Laps[car].Last, FactKind.LapTime);
        Put("best_lap_time", race.Laps.BestOf(car), FactKind.LapTime);
        Put("pace_lap_time", race.Pace[car].Now, FactKind.LapTime);
        Stint(car);
        if (race.Info.Driver(car) is { Rating: > 0 } driver) Sheet.Setting("irating", driver.Rating.ToString());
        // So that he sees at once who is quick where. Numbered as in "sector".
        if (HasMe && race.SameClass(car, race.Me))
            foreach (var (n, sector) in race.Sectors.Shown.ToArray().Index()) Put($"usual_sector_{n + 1}", SectorRanks.Usual(race, car, sector), FactKind.Seconds, 2);
        Word("tyre", TyreWord(race.Tyres.Mark(car)));
        ByItsTyres(car);
        Word("pits", PitsOf(car) is { } pits and not "no" ? pits : null);
        Word("status", StatusOf(car));
        if (HasMe && car != race.Me && race.SameClass(car, race.Me)) Plans(car);
    }

    // ---- laps and stops ----

    public void LapsOf(string asked, int count)
    {
        if (One(asked) is not (>= 0 and var car)) return;
        var laps = race.Laps[car].All;
        Sheet.Block((car == race.Me ? "me" : BlockOf(car)) + "_laps");
        Identity(car, withClass: true);
        if (laps.Length == 0)
        {
            Problem("no_data_yet", "This car has not finished a lap while we watched.");
            return;
        }
        var pace = race.Pace[car];
        Number("clean_laps_counted", pace.CleanLaps, FactKind.Count);
        Put("clean_average_lap_time", race.Laps[car].AverageOf(5), FactKind.LapTime);
        Put("best_lap_time", race.Laps.BestOf(car), FactKind.LapTime);
        Put("spread", pace.Noise, FactKind.Seconds, 1);
        for (var i = 0; i < Math.Min(laps.Length, Math.Clamp(count, 1, 12)); i++)
        {
            ref readonly var lap = ref laps[laps.Length - 1 - i];
            Put($"lap_{lap.Number}_time", lap.Time, FactKind.LapTime);
            Word($"lap_{lap.Number}_does_not_count", WhyNot(lap.Marks));
            if (car == race.Me && i < 5) Put($"lap_{lap.Number}_fuel_used", lap.FuelUsed, FactKind.Litres, 2);
            // foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index()) Put($"lap_{lap.Number}_sector_{number + 1}", race.Sectors.OfLap(car, lap.Number, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index()) Put($"lap_{lap.Number}_sector_{number + 1}", race.Sectors.OfLap(car, lap.Number, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
        }
        if (race.Info.Driver(car) is not { } driver) return;
        // Numbered as in the picture and on his screen: of more than three the three longest.
        foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index())
        {
            // Put($"sector_{number + 1}_best", race.Sectors.Best(car, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            Put($"sector_{number + 1}_best", race.Sectors.Best(car, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
            // Put($"sector_{number + 1}_class_best", race.Sectors.ClassBest(driver.ClassId, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            Put($"sector_{number + 1}_class_best", race.Sectors.ClassBest(driver.ClassId, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
        }
    }

    /// <summary>The first reason that explains a lap, null for a clean one.</summary>
    private static string? WhyNot(LapMarks marks)
    {
        foreach (var (mark, word) in (ReadOnlySpan<(LapMarks, string)>)[(LapMarks.In | LapMarks.Out, "pit"), (LapMarks.Neutralised, "yellow"), (LapMarks.First, "first_lap"), (LapMarks.Incident, "incident"),
            (LapMarks.OffTrack, "off_track"), (LapMarks.Invalid, "not_counted_by_the_game"), (LapMarks.Refuelled, "refuelled"), (LapMarks.Incomplete, "not_seen_completely"), (LapMarks.Slow, "slow")])
            if ((marks & mark) != 0) return word;
        return null;
    }

    public void StopsOf(string asked)
    {
        if (One(asked) is not (>= 0 and var car)) return;
        var pits = race.Pits[car];
        Sheet.Block((car == race.Me ? "me" : BlockOf(car)) + "_stops");
        Identity(car, withClass: true);
        Stint(car);
        if (!pits.Complete && race.Session.IsRace) Sheet.Word("seen_from_the_start", "no, stops before we came are missing");
        for (var i = 0; i < pits.Stops.Length; i++)
        {
            ref readonly var stop = ref pits.Stops[i];
            var name = $"stop_{i + 1}_";
            Sheet.Add(name + "lap", stop.Lap, FactKind.LapNumber);
            Put(name + "in_pit_lane", stop.LaneSeconds, FactKind.Seconds, 1);
            if (stop.DriveThrough) Sheet.Word(name + "was", "a drive-through");
            else Put(name + "standing", stop.StandSeconds, FactKind.Seconds, 1);
            // How long a rival stood is all we know about his tyres, unless they are of another kind.
            var isSure = car == race.Me || TyreMark.KindOf(stop.TyreBefore) != TyreMark.KindOf(stop.TyreAfter);
            if (!stop.DriveThrough) Sheet.Word(name + "tyres", stop.NewTyres ? (isSure ? "new " : "probably new ") + (TyreWord(stop.TyreAfter) ?? "ones") : "same tyres");
            Yes(name + "under_yellow", stop.Neutralised);
            if (car != race.Me) continue;
            if (stop.FuelAdded > 0) Put(name + "fuel_added", stop.FuelAdded, FactKind.Litres);
            if (stop.EnergyAdded > 0) Put(name + "energy_added", stop.EnergyAdded, FactKind.Percent);
        }
        if (car == race.Me && pits.Stops.Length > 0) Review();
    }

    // ---- two cars ----

    public void Compare(string first, string second, int horizon)
    {
        if (One(first) is not (>= 0 and var a) || One(second) is not (>= 0 and var b)) return;
        horizon = Math.Clamp(horizon, 1, 30);
        if (a == b || !race.SameClass(a, b))
        {
            Problem(a == b ? "same_car" : "other_class", a == b ? "Both are the same car." : "These cars are in different classes and do not race each other. Compare cars of one class, or ask for each car alone.");
            return;
        }
        if (!race.Session.IsRace || _order.PlaceOf(a) is not (> 0 and var one) || _order.PlaceOf(b) is not (> 0 and var other))
        {
            Problem("not_in_a_race", "Gaps between cars exist only in a race. Compare their laps instead.");
            return;
        }
        var (front, back) = one < other ? (a, b) : (b, a);
        if (front == race.Me || back == race.Me) Rival(front == race.Me ? back : front, front, back, horizon);
        else Pair(front, back, horizon);
    }

    /// <summary>The driver and another car: the names are those of "ahead" and "behind".</summary>
    private void Rival(int car, int front, int back, int horizon)
    {
        Sheet.Block(BlockOf(car));
        Identity(car, withClass: false);
        Place(car);
        Distance(car);
        History(front, back);
        Forecast(front, back, horizon, inFront: car == front ? "me" : "him");
        var lost = race.Driving.LossBySection(car);
        var (worst, best) = (Extreme(lost, 1), Extreme(lost, -1));
        if (worst >= 0)
        {
            At("quicker_than_me_where", (worst + 0.5f) / lost.Count);
            Put("quicker_than_me_there", lost[worst], FactKind.SecondsPerLap, 1);
        }
        if (best >= 0)
        {
            At("slower_than_me_where", (best + 0.5f) / lost.Count);
            Put("slower_than_me_there", -lost[best], FactKind.SecondsPerLap, 1);
        }
        if (worst < 0 && best < 0) Sheet.Word("quicker_where_on_the_lap", lost.Count == 0 ? "not measured yet" : "nowhere more than elsewhere");
        Bill(car);
    }

    private void Bill(int car)
    {
        if (BillAgainst(car) is { } bill) EveryLine(Sheet, bill, NumberOf(car));
    }

    private RaceBill? BillAgainst(int car) =>
        race.Info.Driver(race.Me) is { } me ? RaceBill.Between(BillCar.Of(race, race.Me), BillCar.Of(race, car), race.Session.GreenAt, RaceBills.RoadBesideTheLane(race, me.ClassId)) : null;

    /// <summary>What the time between the driver and another car is made of since the green flag. It tells where, never why.</summary>
    internal static void EveryLine(FactSheet sheet, RaceBill bill, string number)
    {
        const float worthIt = 0.5f;
        sheet.Block("bill_" + Bare(number)).Word("is", "where the time against him was lost or won since the green flag").Add("up_to_lap", bill.Laps, FactKind.LapNumber);
        foreach (var line in bill.Lines.Where(line => MathF.Abs(line.Seconds) >= worthIt).OrderBy(line => line.IsEstimate).ThenByDescending(line => MathF.Abs(line.Seconds)))
            sheet.Add($"{(line.IsEstimate ? "of_that_" : "")}{(line.Seconds > 0 ? "lost" : "won")}_{WordFor(line.Part)}", MathF.Abs(line.Seconds), FactKind.Seconds, 1, line.IsEstimate ? Trust.Estimated : Trust.Measured);
    }

    private void BillAfterTheFlag(int car)
    {
        Sheet.Block("bill");
        if (HasMe && race.Info.Driver(car) is not null && BillAgainst(car) is { } bill) InTwoNumbers(Sheet, bill, hasWon: race.Standings.PlaceOf(race.Me) == 1);
    }

    /// <summary>
    /// The race in two numbers: the time to the winner of the class (or to the second, for the winner), and where most of it was lost.
    /// Nothing when too many laps are missing to say so, or when it was lost where a driver can do nothing about it.
    /// </summary>
    internal static void InTwoNumbers(FactSheet sheet, RaceBill bill, bool hasWon)
    {
        const float worthIt = 1;
        if (!(MathF.Abs(bill.Gap) >= worthIt)) return;
        if (bill.Gap < 0)
        {
            if (hasWon) sheet.Add("won_by", -bill.Gap, FactKind.Seconds);
            return;
        }
        var most = bill.Lines.Where(line => !line.IsEstimate).MaxBy(line => line.Seconds);
        if (bill.MissesTooMuch() || !(most.Seconds >= worthIt) || most.Part is BillPart.LapToLap or BillPart.Yellow or BillPart.NotSeen) return;
        sheet.Add("behind", bill.Gap, FactKind.Seconds).Add($"lost_{WordFor(most.Part)}", most.Seconds, FactKind.Seconds);
    }

    private static string WordFor(BillPart part) => part switch
    {
        BillPart.Pace => "by_pace", BillPart.SlowLaps => "by_slow_laps", BillPart.LapToLap => "on_the_other_laps", BillPart.PitLane => "in_pit_lane", BillPart.InAndOutLaps => "on_in_and_out_laps",
        BillPart.FirstLap => "on_the_first_lap", BillPart.Yellow => "under_yellow", BillPart.NotSeen => "on_laps_nobody_saw", BillPart.Traffic => "in_traffic", _ => "by_penalties",
    };

    /// <summary>Two others: every fact belongs to the one behind, or to the one in front.</summary>
    private void Pair(int front, int back, int horizon)
    {
        Sheet.Block($"gap_{Bare(NumberOf(front))}_{Bare(NumberOf(back))}");
        Sheet.Outside("front_car", NumberOf(front), 6);
        if (race.Info.Driver(front) is { } first) Sheet.Name("front_name", first.Name);
        Sheet.Outside("back_car", NumberOf(back), 6);
        if (race.Info.Driver(back) is { } second) Sheet.Name("back_name", second.Name);
        Gap(front, back, withTrend: true, of: "back_");
        if (Quicker(back, front) is var quicker && MathF.Abs(quicker) > 0)
        {
            Sheet.Word(quicker > 0 ? "back_faster" : "front_faster", "him");
            Sheet.Add(quicker > 0 ? "back_faster_by" : "front_faster_by", MathF.Abs(quicker), FactKind.SecondsPerLap, 1);
        }
        History(front, back);
        Forecast(front, back, horizon, inFront: "the one behind now");
    }

    private void History(int front, int back)
    {
        Span<LapGap> gaps = stackalloc LapGap[5];
        var count = GapHistory.Read(race, front, back, gaps);
        for (var i = 0; i < count; i++)
            if (gaps[i].Seconds > 0) Sheet.Add($"gap_after_lap_{gaps[i].Lap}", gaps[i].Seconds, FactKind.Seconds, 1);
            else Sheet.Word($"after_lap_{gaps[i].Lap}", "the other way round");
    }

    /// <param name="inFront">Who is in front when the pass happens.</param>
    private void Forecast(int front, int back, int horizon, string inFront)
    {
        var forecast = race.Strategy.Catch(back, front, horizon);
        if (forecast.Trust == Trust.Unknown || float.IsNaN(forecast.Expected)) return;
        Sheet.Add("then_after", forecast.Horizon, FactKind.Laps);
        Sheet.Add("then_gap", MathF.Abs(forecast.Expected), FactKind.Seconds, 1, Trust.Estimated);
        Sheet.Word("then_in_front", forecast.Expected < 0 ? inFront : "as now");
        Put("pass_chance", forecast.Chance, FactKind.Share, 0, Trust.Estimated);
        Yes("may_not_reach_him_before_a_stop", float.IsNaN(forecast.Laps));
    }

    /// <summary>The section with the largest value in one direction, -1 when none is worth a word.</summary>
    private static int Extreme(IReadOnlyList<float> values, int sign)
    {
        const float worthIt = 0.05f;
        var found = -1;
        for (var i = 0; i < values.Count; i++)
            if (values[i] * sign >= worthIt && (found < 0 || values[i] * sign > values[found] * sign)) found = i;
        return found;
    }
}
