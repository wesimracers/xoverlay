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
            foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index()) Put($"sector_{number + 1}", race.Sectors.OfLap(race.Me, lap.Number, sector), FactKind.Seconds, 1);
            Word("does_not_count", WhyNot(lap.Marks));
        }
        LastTwo();
        if (race.Info.Driver(race.Me) is not { } me) return;
        foreach (var (number, sector) in race.Sectors.Shown.ToArray().Index())
        {
            Sheet.Block($"sector_{number + 1}");
            Word("turns", TurnsIn(sector));
            Put("last", race.Sectors.Last(race.Me, sector), FactKind.Seconds, 1);
            Put("on_best_lap", race.Sectors.OnBestLap(race.Me, sector), FactKind.Seconds, 1);
            Put("best", race.Sectors.Best(race.Me, sector), FactKind.Seconds, 1);
            Put("class_best", race.Sectors.ClassBest(me.ClassId, sector), FactKind.Seconds, 1);
        }
    }

    /// <summary>"T1 to T4": so that somebody who asks about a sector hears of its corners. Null where the game does not say where a sector begins.</summary>
    private string? TurnsIn(int sector)
    {
        var starts = race.Info.Track.SectorStarts;
        if (starts.Count != race.Sectors.Count || sector >= starts.Count) return null;
        var (from, to) = (starts[sector], sector + 1 < starts.Count ? starts[sector + 1] : 1);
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
