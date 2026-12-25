using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>What the car has left, and what the strategist makes of it.</summary>
internal sealed partial class Blocks
{
    // ---- fuel and energy ----

    public void Fuel()
    {
        Sheet.Block("fuel");
        Resource(race.Fuel, FactKind.Litres, FactKind.LitresPerLap, "use", "target", "save", NextStop?.InMenuOf(race.Info.Sim).Litres > 0);
        Put("tank", race.Fuel.Capacity, FactKind.Litres);
    }

    public void Energy()
    {
        Sheet.Block("energy");
        Resource(race.Energy, FactKind.Percent, FactKind.Percent, "use_per_lap", "target_per_lap", "save_per_lap", NextStop?.InMenuOf(race.Info.Sim).Percent > 0);
        Ratio();
    }

    /// <summary>The charge of a car with an electric motor. It is something else than the virtual energy, which counts the fuel too.</summary>
    public void Hybrid()
    {
        Sheet.Block("hybrid");
        if (HasMe) Put("battery", Frame.Player.BatteryFraction, FactKind.Share);
    }

    /// <summary>What an LMU driver sets instead of litres when his car has virtual energy.</summary>
    private void Ratio()
    {
        if (race.FuelRatio is > 0 and var ratio) Sheet.Setting("fuel_ratio", ratio.ToString("0.00"));
    }

    /// <summary>How an amount for the stop is called: "add 62 litres", in LMU "fill up to 94 percent".</summary>
    private static string Refill(Sim sim) => sim.FillsUpTo() ? "fill_to" : "add";

    /// <summary>The strategist's next stop.</summary>
    private PlannedStop? NextStop => HasRace && race.Strategy.Plan?.Stops is [var stop, ..] ? stop : null;

    /// <param name="isPlanned">The strategist has said how much goes in at the next stop. There is only one answer to that question, and it is his.</param>
    private void Resource(ResourcePlan plan, FactKind amount, FactKind rate, string use, string target, string save, bool isPlanned)
    {
        if (!plan.Available) return;
        // Without a lap of today everything rests on earlier sessions.
        var trust = plan.LapsKnown > 0 ? Trust.Measured : Trust.Estimated;
        Put("left", plan.Level, amount, 1);
        Put(use, plan.PerLap, rate, 2, trust);
        Put("left", plan.LapsLeft, FactKind.Laps, 1, trust);
        if (HasRace)
        {
            if (plan.Margin < 0) Put("short", -plan.Margin, FactKind.Laps, 1, trust);
            else Put("spare", plan.Margin, FactKind.Laps, 1, trust);
            if (IsClose(plan)) Sheet.Word("to_the_end", "too close to call");
            // The plan is made for the longest race that is still possible.
            if (race.Finish.LapsTotalSafe > race.Finish.LapsTotal) Sheet.Add("planned_to_lap", race.Finish.LapsTotalSafe, FactKind.LapNumber, 0, Trust.Estimated);
            // In the box with a full tank there is always a drop that still fits.
            const float aDrop = 0.5f;
            if (plan.ToSet > aDrop && !isPlanned)
            {
                Put(Refill(race.Info.Sim), plan.ToSet, amount, 0, trust);
                Yes("one_more_stop_after_that", plan.ToAddIsFullTank);
            }
            // What a lap may use to get to the end, and how much less than now that is: the same amount as in the goal.
            const float hardlyLess = 0.02f;
            if (race.Strategy.SavePerLap(plan) is >= hardlyLess and var less)
            {
                Put(target, plan.PerLap - less, rate, 2, trust);
                Put(save, less, rate, 2, trust);
            }
        }
        Yes("runs_out_first", plan.Limiting && race.Fuel.Available && race.Energy.Available);
    }

    /// <summary>What is short or spare is less than the driver's use varies over the laps to go, or so little that one wide corner decides it.</summary>
    private bool IsClose(ResourcePlan plan)
    {
        const float hardlyAnything = 0.3f;
        var varies = Math.Max(plan.Noise, 0) * MathF.Sqrt(Math.Max(1, race.Finish.LapsToGo));
        return MathF.Abs(plan.Margin) < hardlyAnything || MathF.Abs(plan.Margin * plan.PerLap) < varies;
    }

    // ---- tyres ----

    public void Tyres(bool everything = false)
    {
        Sheet.Block("tyres");
        if (!HasMe) return;
        var tyres = race.Tyres;
        Word("kind", TyreWord(tyres.Mark(race.Me)));
        // Laps that are over: on the first one it would be "less than half a lap" up to its end.
        if (tyres.Laps > 0) Number("used", tyres.Laps, FactKind.Laps);
        Yes("new", tyres.Laps == 0 && race.Pits[race.Me].LastStopLap >= 0);
        const float even = 0.015f;
        var (worst, most) = (-1, 0f);
        for (var wheel = 0; wheel < PlayerSample.Wheels; wheel++)
        {
            var tread = tyres.Tread((Wheel)wheel);
            Put(Wheels[wheel] + "_tread", tread, FactKind.Share);
            if (!tread.IsKnown) continue;
            most = MathF.Max(most, tread.Value);
            if (worst < 0 || tread.Value < tyres.Tread((Wheel)worst).Value) worst = wheel;
        }
        if (worst >= 0)
        {
            var tread = tyres.Tread((Wheel)worst);
            if (most - tread.Value >= even) Sheet.Word("worst", Wheels[worst]);
            Put("worst_tread", tread, FactKind.Share);
        }
        Put("good_for", tyres.LapsLeft.Value, FactKind.Laps, 0, tyres.LapsLeft.Trust);
        if (!everything) return;
        Put("fade", tyres.Fade, FactKind.SecondsPerLap, 2);
        for (var wheel = 0; wheel < PlayerSample.Wheels; wheel++)
        {
            Put(Wheels[wheel] + "_wear_per_lap", tyres.WearPerLap((Wheel)wheel), FactKind.Share, 1);
            Put(Wheels[wheel] + "_middle", tyres.Temperature((Wheel)wheel, TyreZone.Middle), FactKind.Celsius);
        }
        Number("sets_left", Frame.Player.TyreSetsLeft, FactKind.Count);
    }

    private static readonly string[] Wheels = ["lf", "rf", "lr", "rr"];

    // ---- stops ----

    public void Stop()
    {
        var (desk, plan, dry) = (race.Strategy, race.Strategy.Plan, RunsDry());
        Sheet.Block("stop");
        if (!HasRace) return;
        if (IsOn && race.Pits[race.Me].IsIn)
        {
            Sheet.Word("now", "yes");
            return;
        }
        // The plan is what we have decided: "box on lap 71", without "I think". What it leads to is a forecast.
        if (plan is not null) Sheet.Add("stops_left", plan.Stops.Count, FactKind.Count);
<<<<<<< HEAD
        // Of a stop on this lap that the plan has only just thought of nobody can say yet whether it stands: neither come in nor stay out.
        var mustCome = dry is not null || race.Status.MustComeIn;
        var isCalled = mustCome || desk.CallsIn;
        var isOpen = NextStop?.Lap <= Mine.Lap && !isCalled;
=======
        // Of a stop on this lap that the plan has only just thought of nobody can say yet whether it stands: neither come in nor stay out. Behind a closed lane he stays out.
        var isCalled = dry is not null || desk.CallsIn;
        var isOpen = NextStop?.Lap <= Mine.Lap && !isCalled && Frame.PitsOpen;
>>>>>>> b/next
        if (IsOn && (plan is not null || isCalled) && !isOpen) Sheet.Word("call", isCalled && Frame.PitsOpen ? "box" : "stay_out");
        Word("why", dry);
        if (NextStop is { } stop) Planned(mustCome ? stop with { Lap = Mine.Lap } : stop);
        if (!Frame.PitsOpen) Sheet.Word("pit_lane", "closed now, whoever comes in is punished");
        // "Between lap seven and lap seven" is no window.
        if (!mustCome && desk.Window is (> 0, > 0) window && window.Last > window.First)
        {
            Sheet.Add("from_lap", window.First, FactKind.LapNumber);
            Sheet.Add("to_lap", window.Last, FactKind.LapNumber);
        }
        if (plan?.Stops.Count > 0 && desk.FreeTyres == 4) Sheet.Word("new_tyres_cost_no_time", "yes");
        // With the work that would be done now. A drop to the flag takes half as long as the full stop that everybody has in mind.
        Put("loss", desk.IfStopNow is { ClassPosition: > 0, PitLoss: > 0 } now ? new Reading(now.PitLoss, race.Session.Neutralised ? Trust.Estimated : desk.PitLoss.Trust) : desk.PitLoss, FactKind.Seconds);
        Rejoin("now", desk.IfStopNow);
        Doubt(plan);
    }

    /// <summary>What is used up before he comes round to the pits once more: then he comes in, whatever the plan says. The strategist may count with a driver who saves; without him the reserve stays in the tank.</summary>
    private string? RunsDry() => IsOn && !race.Pits[race.Me].IsIn && race.Scarcer.RunsDry(toTheLastDrop: race.Strategy.Plan is not null) ? race.Energy.Limiting ? "energy" : "fuel" : null;

    private void Planned(in PlannedStop stop)
    {
        if (stop.Lap > Mine.Lap) Sheet.Add("in", stop.Lap - Mine.Lap, FactKind.Laps);
        Sheet.Add("on_lap", Math.Max(stop.Lap, Mine.Lap), FactKind.LapNumber);
        ToSet(stop);
        Word("tyres", TyresOf(stop));
    }

    private void ToSet(in PlannedStop stop)
    {
        var (sim, (litres, percent)) = (race.Info.Sim, stop.InMenuOf(race.Info.Sim));
        if (litres > 0) Put(Refill(sim), litres, FactKind.Litres);
        if (percent > 0) Put(Refill(sim), percent, FactKind.Percent);
    }

    /// <param name="when">"now" for a stop at the end of this lap.</param>
    private void Rejoin(string when, in RejoinForecast forecast)
    {
        const float cleanAir = 0.5f;
        if (forecast.Trust == Trust.Unknown || forecast.ClassPosition <= 0) return;
        Sheet.Add(when + "_place", forecast.ClassPosition, FactKind.Place, 0, Trust.Estimated);
        Around(when + "_ahead", forecast.CarAhead, forecast.GapAhead);
        Around(when + "_behind", forecast.CarBehind, forecast.GapBehind);
        if (forecast.TrafficCost < cleanAir) Sheet.Word(when + "_air", "clean");
        else Put(when + "_traffic_costs", forecast.TrafficCost, FactKind.Seconds, 1, Trust.Estimated);

        void Around(string side, int car, float gap)
        {
            if (car < 0 || race.Info.Driver(car) is not { CarNumber.Length: > 0 } driver) return;
            Sheet.Outside(side + "_car", driver.CarNumber.TrimStart('#'), 6);
            Put(side + "_gap", gap, FactKind.Seconds, 1, Trust.Estimated);
        }
    }

    /// <summary>How sure the strategist is, and what would change his mind.</summary>
    private void Doubt(StopOption? plan)
    {
        if (plan is null || race.Strategy.Options.FirstOrDefault(option => !ReferenceEquals(option, plan)) is not { } other) return;
        // Against this plan: one that he stands by because the other is not surely better may be the dearer one.
        if (other.Cost - plan.Cost >= 0.5f) Put("next_best_costs", other.Cost - plan.Cost, FactKind.Seconds, 0, Trust.Estimated);
        else Sheet.Word("next_best_costs", "no more than this plan");
        Put("sure", 1 - other.Chance, FactKind.Share, 0, Trust.Estimated);
        Hinge(other.Hinge, "changes_if");
    }

    private void Hinge(in Hinge hinge, string start)
    {
        switch (hinge.Kind)
        {
            case HingeKind.CautionWithinLaps: Put(start + "_yellow_within", hinge.Value, FactKind.Laps, 0, Trust.Estimated); break;
            case HingeKind.RainWithinMinutes: Put(start + "_rain_within", hinge.Value * 60, FactKind.Minutes, 0, Trust.Estimated); break;
            case HingeKind.DryWithinMinutes: Put(start + "_dry_within", hinge.Value * 60, FactKind.Minutes, 0, Trust.Estimated); break;
            case HingeKind.SaveLitresPerLap: Put(start + "_saving", hinge.Value, FactKind.LitresPerLap, 2, Trust.Estimated); break;
            case HingeKind.SlowerThanSecondsPerLap: Put(start + "_slower_by", hinge.Value, FactKind.SecondsPerLap, 1, Trust.Estimated); break;
        }
    }

    // ---- how to drive ----

    /// <param name="call">"goal.push" is true only while that is the goal.</param>
    public void Goal(string call = "")
    {
        var goal = race.Strategy.Goal;
        Sheet.Block("goal");
        var word = goal.Kind switch { GoalKind.Push => "push", GoalKind.Save => "save", _ => "hold" };
        if (goal.Kind == GoalKind.None || (call.StartsWith("goal.", StringComparison.Ordinal) && call[5..] != word)) return;
        Sheet.Word("call", word);
        Word("why", race.Strategy.MeetsAfterStops(goal) ? "after_stops" : goal.Reason switch
        {
            GoalReason.CarBehindIsAThreat => "car_behind", GoalReason.CarAheadIsInReach => "car_ahead", GoalReason.NobodyNear => "nobody_near", GoalReason.SavingSkipsAStop => "skips_stop",
            GoalReason.SavingReachesTheFlag => "reaches_flag", GoalReason.PointsNearlyGone => "points", _ => null,
        });
        Put("net_gap_ahead", MathF.Abs(goal.Ahead), FactKind.Seconds, 0, Trust.Estimated);
        Put("net_gap_behind", MathF.Abs(goal.Behind), FactKind.Seconds, 0, Trust.Estimated);
        if (goal.Kind != GoalKind.Save) return;
        var isEnergy = race.Energy.Limiting;
        Put(isEnergy ? "save_per_lap" : "save", goal.Amount, isEnergy ? FactKind.Percent : FactKind.LitresPerLap, 2, Trust.Estimated);
        // "Half a litre to the flag" is easier to drive than so much a lap.
        const float hardlyAnything = 0.1f;
        if (goal.Reason == GoalReason.SavingReachesTheFlag && goal.Amount * race.Finish.LapsToGo is >= hardlyAnything and var total) Put("save_total", total, isEnergy ? FactKind.Percent : FactKind.Litres, 1, Trust.Estimated);
    }

    public void Saving()
    {
        Sheet.Block("saving");
        if (race.Strategy.Saving is not { } bill) return;
        if (bill.NeedsNormalLaps) Sheet.Word("is", "unknown");
        else if (bill.IsTooDear(race.Finish.LapsToGo)) Sheet.Word("is", "too_dear");
        Put("costs", bill.PerLap, FactKind.SecondsPerLap, 1, bill.Trust);
        Put("costs_so_far", bill.SoFar, FactKind.Seconds, 0, bill.Trust);
        Put("one_more_stop_costs", bill.ExtraStop, FactKind.Seconds, 0, Trust.Estimated);
        if (!(bill.LiftMetres > 0) || bill.LiftAt.Count == 0) return;
        Put("lift", MathF.Round(bill.LiftMetres / 5) * 5, FactKind.Metres);
        At("first_where", race.Track.PlaceOfCorner(bill.LiftAt[0]));
        if (bill.LiftAt.Count > 1) At("second_where", race.Track.PlaceOfCorner(bill.LiftAt[1]));
    }

    /// <summary>Choices that will soon be gone. The most urgent one is called "door".</summary>
    public void Doors()
    {
        for (var i = 0; i < race.Strategy.Doors.Count; i++) DoorOf(race.Strategy.Doors[i], i == 0 ? "door" : $"door_{i + 1}");
    }

    public void DoorOf(in Door door, string block = "door")
    {
        Sheet.Block(block);
        Sheet.Word("to", door.Kind switch { DoorKind.SkipAStop => "skip_a_stop", DoorKind.OtherTyres => "change_tyres", _ => "go_longer" });
        if (door.Kind == DoorKind.OtherTyres && HasMe) Word("tyre", race.Tyres.Kind(race.Me) switch { TyreKind.Wet => "dry", TyreKind.Dry => "wet", _ => null });
        if (door.LastLap > 0) Sheet.Add("last_lap", door.LastLap, FactKind.LapNumber, 0, Trust.Estimated);
        Put("save", door.Need, FactKind.Share, 0, Trust.Estimated);
        Put("worth", door.Worth, FactKind.Seconds, 0, Trust.Estimated);
    }
}
