using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>
/// The lists an engineer has in front of him: laps, cars, corners, plans. They go to an AI with every question, so that it can put one thing beside the other
/// without asking for it first; as tables they take little room, see <see cref="FactSheet.ForTalk"/>.
/// </summary>
internal sealed partial class Blocks
{
    private const int LapsSeen = 6, CarsSeen = 20, LeadersSeen = 3, CornersSeen = 8, IncidentsSeen = 8, PlansSeen = 4, ForecastSeen = 6;

    /// <summary>His last laps, the newest first, and his sectors beside the best ones.</summary>
    public void MyLaps()
    {
        if (!HasMe) return;
        var laps = race.Laps[race.Me].All;
        for (var i = laps.Length - 1; i >= Math.Max(0, laps.Length - LapsSeen); i--)
        {
            ref readonly var lap = ref laps[i];
            Sheet.Block($"lap_{lap.Number}");
            Put("lap_time", lap.Time, FactKind.LapTime);
            if (lap.FuelUsed > 0) Put("fuel_used", lap.FuelUsed, FactKind.Litres, 2);
            if (lap.EnergyUsed > 0) Put("energy_used", lap.EnergyUsed, FactKind.Percent, 1);
            // foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index()) Put($"sector_{number + 1}", race.Sectors.OfLap(race.Me, lap.Number, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index()) Put($"sector_{number + 1}", race.Sectors.OfLap(race.Me, lap.Number, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
            Word("does_not_count", WhyNot(lap.Marks));
        }
        LastTwo();
        Sectors();
    }

    /// <summary>
    /// Every sector as he would read it from the Sectors overlay, and more: how he stands in it among his class, against the car ahead and behind, and which tyres are quicker there. A tenth decides here, so they have two
    /// digits behind the point.
    /// </summary>
    public void Sectors()
    {
        // if (race.Info.Driver(race.Me) is not { } me) return;  // 261226-201731 CLA
        if (!HasMe || race.Info.Driver(race.Me) is not { } me) return;  // 261226-201731 CLA
        var (ahead, behind) = (Next(-1), Next(1));
        foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index())
        {
            Sheet.Block($"sector_{number + 1}");
            Word("turns", TurnsIn(sector));
            // Put("last", race.Sectors.Last(race.Me, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            Put("last", race.Sectors.Last(race.Me, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
            // Put("on_best_lap", race.Sectors.OnBestLap(race.Me, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            Put("on_best_lap", race.Sectors.OnBestLap(race.Me, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
            // Put("best", race.Sectors.Best(race.Me, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            Put("best", race.Sectors.Best(race.Me, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
            // Put("class_best", race.Sectors.ClassBest(me.ClassId, sector), FactKind.Seconds, 1);  // 261226-201731 CLA
            Put("class_best", race.Sectors.ClassBest(me.ClassId, sector), FactKind.Seconds, 2);  // 261226-201731 CLA
            Standing(sector);
            var mine = SectorRanks.Usual(race, race.Me, sector);
            Against("car_ahead", ahead, mine, sector);
            Against("car_behind", behind, mine, sector);
            TyresIn(sector);
        }
    }

    /// <summary>"Weak", "even" or "strong" against the middle of his class on the same tyres, with his place in this sector and who is the quickest there.</summary>
    private void Standing(int sector)
    {
        var rank = SectorRanks.Of(race, race.Me, sector);
        if (!rank.IsKnown) return;
        Put("usual", rank.Usual, FactKind.Seconds, 2);
        Sheet.Word("he_is", rank.Verdict switch { > 0 => "strong", < 0 => "weak", _ => "even" });
        Put(rank.Lost > 0 ? "lost_to_the_middle_of_the_class" : "won_on_the_middle_of_the_class", MathF.Abs(rank.Lost), FactKind.Seconds, 2);
        Sheet.Add("place", rank.Place, FactKind.Place).Add("of", rank.Cars, FactKind.Count);
        if (rank.QuickestCar == race.Me || race.Info.Driver(rank.QuickestCar) is not { } quickest) return;
        Put("lost_to_the_quickest", rank.Usual - rank.Quickest, FactKind.Seconds, 2);
        Sheet.Outside("quickest_car", quickest.CarNumber.TrimStart('#'), 6);
    }

    /// <summary>For one sentence: the sector in which he is strongest and the one in which he is weakest, when they are that.</summary>
    private void Stand()
    {
        Sheet.Block("stand");
        if (!HasMe) return;
        var ranks = race.Sectors.Shown.ToArray().Select((sector, number) => (Number: number + 1, Rank: SectorRanks.Of(race, race.Me, sector))).Where(static one => one.Rank.IsKnown).ToList();
        if (ranks.Count == 0) return;
        var (strong, weak) = (ranks.MinBy(static one => one.Rank.Lost), ranks.MaxBy(static one => one.Rank.Lost));
        if (strong.Rank.Verdict > 0) Sheet.Add("strong_sector", strong.Number, FactKind.Sector).Add("strong_by", -strong.Rank.Lost, FactKind.Seconds, 1);
        if (weak.Rank.Verdict < 0) Sheet.Add("weak_sector", weak.Number, FactKind.Sector).Add("weak_by", weak.Rank.Lost, FactKind.Seconds, 1);
        if (ranks.Count == race.Sectors.Shown.Length && ranks.TrueForAll(static one => one.Rank.Verdict == 0)) Sheet.Word("is", "even");
    }

    /// <summary>Seconds in a sector from which on the other tyres are clearly quicker there, or clearly slower.</summary>
    private const float ReadyFrom = 0.3f, LateFrom = 0.2f;

    /// <summary>The sectors in which the other kind of tyre is quicker already, one bit for each, and the one in which it still costs most, -1 = nowhere much. Only what two cars at least have shown.</summary>
    internal static (int Ready, int Best, float Gain, int Late) SplitOf(RaceState race)
    {
        const int enough = 2;
        var (ready, best, gain, late, cost) = (0, -1, ReadyFrom, -1, -LateFrom);
        var starts = race.Info.Track.SectorStarts;
        if (race.Me < 0 || !race.Weather.Crossover.Active || starts.Count != race.Sectors.Count) return (0, -1, 0, -1);
        foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index())
        {
            var other = race.Weather.OtherTyresIn(starts[sector], sector + 1 < starts.Count ? starts[sector + 1] : 1);
            if (other.OnOther < enough || float.IsNaN(other.Gain)) continue;
            if (other.Gain >= ReadyFrom) ready |= 1 << number;
            if (other.Gain >= gain) (best, gain) = (number, other.Gain);
            if (other.Gain <= cost) (late, cost) = (number, other.Gain);
        }
        return (ready, best, best < 0 ? 0 : gain, late);
    }

    /// <summary>The road is ready for the other tyres in one sector and not yet in another.</summary>
    private void Split()
    {
        Sheet.Block("split");
        if (SplitOf(race) is not (_, >= 0 and var best, var gain, var late)) return;
        Word("faster_tyre", TyreWord(race.Tyres.Kind(race.Me) == TyreKind.Dry ? TyreKind.Wet : TyreKind.Dry));
        Sheet.Add("ready_sector", best + 1, FactKind.Sector).Add("ready_by", gain, FactKind.Seconds, 1, Trust.Estimated);
        if (late >= 0) Sheet.Add("late_sector", late + 1, FactKind.Sector);
    }

    /// <summary>How much of what lies between him and his rival is made in this sector.</summary>
    private void Against(string who, int car, float mine, int sector)
    {
        if (car < 0 || SectorRanks.Usual(race, car, sector) is not (> 0 and var his) || !(mine > 0)) return;
        Put(his < mine ? $"{who}_is_faster_by" : $"{who}_is_slower_by", MathF.Abs(his - mine), FactKind.Seconds, 2);
    }

    /// <summary>A road dries in one sector sooner than in another: what the other tyres would do there. Nothing as long as nobody drives on them.</summary>
    private void TyresIn(int sector)
    {
        if (!race.Weather.Crossover.Active || StretchOf(sector) is not var (from, to)) return;
        var other = race.Weather.OtherTyresIn(from, to);
        if (float.IsNaN(other.Gain) || race.Tyres.Kind(race.Me) is not (TyreKind.Dry or TyreKind.Wet) || TyreWord(race.Tyres.Kind(race.Me) == TyreKind.Dry ? TyreKind.Wet : TyreKind.Dry) is not { } word) return;
        // One car alone can be a good or a bad driver, or on cold tyres.
        Put(other.Gain > 0 ? $"{word}_tyres_faster_by" : $"{word}_tyres_slower_by", MathF.Abs(other.Gain), FactKind.Seconds, 1, other.OnOther >= 2 ? Trust.Measured : Trust.Estimated);
        Sheet.Add($"cars_on_{word}_tyres", other.OnOther, FactKind.Count);
    }

    /// <summary>Where a sector begins and ends, as shares of the lap. Null where the game does not say it.</summary>
    private (float From, float To)? StretchOf(int sector)
    {
        var starts = race.Info.Track.SectorStarts;
        return starts.Count != race.Sectors.Count || sector >= starts.Count ? null : (starts[sector], sector + 1 < starts.Count ? starts[sector + 1] : 1);
    }

    /// <summary>
    /// How many cars of all classes are on the other kind of tyre while the track changes. What each of his class wins or loses by its tyres stands in its row of the field, with what is normal for it taken off: so a slow
    /// driver on the right tyres does not hide them.
    /// </summary>
    public void WhoIsOnWhat()
    {
        if (!HasMe || !race.Weather.Crossover.Active || race.Tyres.Kind(race.Me) is not (TyreKind.Dry or TyreKind.Wet)) return;
        var others = Enumerable.Range(0, Frame.CarCount).Count(car => car != race.Me && Frame.Cars[car].InWorld && race.Tyres.Kind(car) is TyreKind.Dry or TyreKind.Wet && race.Tyres.Kind(car) != race.Tyres.Kind(race.Me));
        Sheet.Block("weather").Add("cars_of_all_classes_on_the_other_tyres", others, FactKind.Count);
    }

    /// <summary>For a row of the field: what the tyres of this car bring it now against those on the other kind.</summary>
    private void ByItsTyres(int car)
    {
        if (!race.Weather.Crossover.Active || race.Weather.TyresBring(car) is var bring && float.IsNaN(bring)) return;
        Put(bring > 0 ? "faster_by_its_tyres" : "slower_by_its_tyres", MathF.Abs(bring), FactKind.SecondsPerLap, 1, Trust.Estimated);
    }

    /// <summary>"T1 to T4": so that somebody who asks about a sector hears of its corners. Null where the game does not say where a sector begins.</summary>
    private string? TurnsIn(int sector)
    {
        // var starts = race.Info.Track.SectorStarts;  // 261226-201731 CLA
        // removed  261226-201731 CLA
        // if (starts.Count != race.Sectors.Count || sector >= starts.Count) return null;  // 261226-201731 CLA
        // removed  261226-201731 CLA
        // var (from, to) = (starts[sector], sector + 1 < starts.Count ? starts[sector + 1] : 1);  // 261226-201731 CLA
        // removed  261226-201731 CLA
        if (StretchOf(sector) is not var (from, to)) return null;
        var turns = race.Track.Corners.Where(corner => corner.Official > 0 && corner.Apex >= from && corner.Apex < to).Select(corner => corner.Official).Distinct().ToList();
        return turns.Count == 0 ? null : turns.Count == 1 ? $"T{turns[0]}" : $"T{turns[0]} to T{turns[^1]}";
    }

    /// <summary>Beginning of the blocks that say what was quicker or slower than on the lap before.</summary>
    internal const string LastLapAgainst = "last_lap_against";

    /// <summary>His last lap beside the one right before it: in which corners the time was, and what he has done otherwise there.</summary>
    private void LastTwo()
    {
        const int most = 3;
        const float metres = 4, faster = 0.6f;
        foreach (var (number, (now, before)) in race.Driving.AgainstTheLapBefore.Take(most).Index())
        {
            Sheet.Block($"{LastLapAgainst}_the_one_before_{number + 1}");
            At("where", race.Track.PlaceOfCorner(now.Corner));
            Put(now.Time < before.Time ? "won" : "lost", MathF.Abs(now.Time - before.Time), FactKind.Seconds, 1);
            if (MathF.Abs(before.BrakePoint - now.BrakePoint) >= metres) Put(now.BrakePoint < before.BrakePoint ? "braked_later" : "braked_earlier", MathF.Abs(before.BrakePoint - now.BrakePoint), FactKind.Metres);
            if (MathF.Abs(now.ApexSpeed - before.ApexSpeed) >= faster) Put(now.ApexSpeed > before.ApexSpeed ? "faster_inside" : "slower_inside", MathF.Abs(now.ApexSpeed - before.ApexSpeed), FactKind.Speed);
            Yes("in_traffic", now.Traffic);
        }
    }

    /// <summary>Everybody he races against in their order. Of a large class the first three and those around him.</summary>
    public void TheClass()
    {
        if (!HasMe || race.Standings.Mine is not { Count: > 1 } table) return;
        var cars = _order.In(table);
        if (cars.Length > CarsSeen)
        {
            const int around = CarsSeen - LeadersSeen;
            var from = Math.Clamp(Array.IndexOf(cars, race.Me) - (around / 2), LeadersSeen, cars.Length - around);
            cars = [.. cars[..LeadersSeen], .. cars[from..(from + around)]];
        }
        // How far he is behind the first one stands in "leader".
        foreach (var (number, car) in cars.Index()) Row(car, number + 1, first: car);
    }

    /// <summary>Where he loses time against his own best passes, the worst first, and what his target lap does better, where he may be told.</summary>
    public void Corners()
    {
        const float worthIt = 0.05f;
        foreach (var (number, corner) in race.Driving.Corners.Where(corner => corner.TypicalLoss >= worthIt).OrderByDescending(corner => corner.TypicalLoss).Take(CornersSeen).Index())
            Turn(corner.Corner, $"corner_{number + 1}", everything: false);
        if (race.Me >= 0) Leaders();
        if (IsClosed(race)) return;
        foreach (var (number, corner) in race.Target.Corners.Where(corner => corner.Worth >= worthIt).OrderByDescending(corner => corner.Worth).Take(CornersSeen).Index())
            Compared(corner, $"{InCorner}_{number + 1}");
    }

    /// <summary>What has happened to him in this session, the newest first.</summary>
    public void MyIncidents()
    {
        foreach (var (number, happened) in race.Incidents.Session.Where(incident => !incident.CloseCall).Reverse().Take(IncidentsSeen).Index())
        {
            Sheet.Block($"incident_{number + 1}");
            Number("lap", happened.Lap, FactKind.LapNumber);
            At("where", happened.Fraction);
            Word("what", happened.Cause switch
            {
                IncidentCause.LossOfControl => "lost_the_car", IncidentCause.OffTrack => "off_track", IncidentCause.WallContact => "touched_a_wall", IncidentCause.CarContact => "contact_with_a_car", _ => null,
            });
            if (happened.Points > 0) Sheet.Add("points", happened.Points, FactKind.Points);
        }
    }

    /// <summary>The stops of the strategist's plan, the other plans he has compared it with, and those of before the race.</summary>
    public void AllPlans()
    {
        if (!IsOn) return;
        var (sim, options) = (race.Info.Sim, race.Strategy.Options);
        foreach (var (number, stop) in (race.Strategy.Plan?.Stops ?? []).Index())
        {
            Sheet.Block($"planned_stop_{number + 1}").Add("on_lap", stop.Lap, FactKind.LapNumber, 0, Trust.Estimated).Word("tyres", TyresOf(stop));
            var (litres, percent) = stop.InMenuOf(sim);
            if (litres > 0) Put(Refill(sim), litres, FactKind.Litres, 0, Trust.Estimated);
            if (percent > 0) Put(Refill(sim), percent, FactKind.Percent, 0, Trust.Estimated);
        }
        foreach (var (number, option) in options.Take(PlansSeen).Index())
        {
            Sheet.Block($"option_{number + 1}").Add("stops", option.Stops.Count, FactKind.Count, 0, Trust.Estimated);
            if (option.Stops is [var next, ..]) Sheet.Add("next_on_lap", next.Lap, FactKind.LapNumber, 0, Trust.Estimated).Word("tyres", TyresOf(next));
            Put("costs", MathF.Max(0, option.Cost), FactKind.Seconds, 0, Trust.Estimated);
            Put("in_the_pits", option.InPits, FactKind.Seconds, 0, Trust.Estimated);
            Put("on_old_tyres", option.OnOldTyres, FactKind.Seconds, 0, Trust.Estimated);
            Put("by_weight_of_fuel", option.ByWeight, FactKind.Seconds, 0, Trust.Estimated);
            if (option.Save > 0)
            {
                Put("by_saving", option.BySaving, FactKind.Seconds, 0, Trust.Estimated);
                Put(race.Energy.Limiting ? "has_to_save_per_lap" : "has_to_save", option.Save, race.Energy.Limiting ? FactKind.Percent : FactKind.LitresPerLap, 2, Trust.Estimated);
            }
            else Sheet.Word("has_to_save", "nothing");
            Put("chance_it_is_best", option.Chance, FactKind.Share, 0, Trust.Estimated);
            if (option.Position > 0) Put("finishing_place", MathF.Round(option.Position), FactKind.Place, 0, Trust.Estimated);
        }
        Agreed();
    }

    /// <summary>What he can turn in the car, where it may be told.</summary>
    public void InTheCar()
    {
        if (!HasMe || !Frame.Player.Driving || !MayTellSetup) return;
        Sheet.Block("in_the_car");
        var turned = Turned();
        foreach (var (control, name) in Controls)
        {
            var now = Frame.Player.Control(control);
            if (float.IsNaN(now)) continue;
            Sheet.Setting(name, $"{now:0.##}");
            if (turned.TryGetValue(control, out var before)) Sheet.Setting(name + "_at_the_start", $"{before:0.##}");
        }
    }

    // ---- what hardly changes ----

    /// <summary>The track with its corners, by their numbers and never by a speed that a better lap would change.</summary>
    public void Here()
    {
        var track = race.Info.Track;
        if (track.Name.Length == 0) return;
        Sheet.Block("track").Outside("name", track.Name, 48);
        if (track.Layout.Length > 0) Sheet.Outside("layout", track.Layout, 32);
        Put("length", track.LengthMetres, FactKind.Metres);
        Put("pit_speed_limit", track.PitSpeedLimit, FactKind.Speed);
        foreach (var corner in race.Track.Corners.Where(corner => corner.Official > 0).DistinctBy(corner => corner.Official))
        {
            Sheet.Block($"turn_{corner.Official}").Word("goes", corner.Left ? "left" : "right");
            Word("speed", corner.Slows ? corner.Speed.ToString().ToLowerInvariant() : "flat_out");
        }
        CornerNames();
    }

    /// <summary>His car, and what earlier days here have shown.</summary>
    public void KnownFromBefore()
    {
        // rFactor 2 has no names of models: there a car is called like its team or its driver.
        if (Frame.Sim != Sim.RFactor2) Sheet.Block("car").Outside("is", race.Info.PlayerCar.Name, 40);
        if (race.Target.Own is { } own) Sheet.Block("earlier").Add("own_best_lap_time", own.Time, FactKind.LapTime);
        var (trouble, races) = race.Incidents.FirstLaps;
        if (races > 0) Sheet.Block("earlier").Add("first_laps_with_trouble", trouble, FactKind.Count).Add("of_races", races, FactKind.Count);
        foreach (var (number, spot) in race.Incidents.HotSpots.Where(spot => spot.Count - spot.Today > 1).OrderByDescending(spot => spot.Count).Take(CornersSeen).Index())
        {
            Sheet.Block($"trouble_{number + 1}");
            At("where", spot.Fraction);
            Sheet.Add("times", spot.Count - spot.Today, FactKind.Count);
        }
    }
}
