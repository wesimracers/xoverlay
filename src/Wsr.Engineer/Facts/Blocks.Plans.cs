using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Facts;

/// <summary>The look-ups about driving, plans, weather, settings and what has happened.</summary>
internal sealed partial class Blocks
{
    /// <summary>How long the strategist may think about a plan before the answer goes out without him.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);

    // ---- how he drives ----

    /// <param name="corner">The number or the name of a corner, empty = where he loses most.</param>
    public void Driving(string corner)
    {
        const int worst = 3;
        var driving = race.Driving;
        if (corner.Length > 0)
        {
            if (driving.Corners.Count == 0)
            {
                NotMeasured();
                return;
            }
            if (CornerWords.Of(corner, race.Track) is not { } asked)
            {
                UnknownCorner();
                return;
            }
            Turn(asked.Number, "corner", everything: true);
        }
        else
        {
            var most = driving.Corners.Where(corner => corner.TypicalLoss >= 0.05f).OrderByDescending(corner => corner.TypicalLoss).Take(worst).ToList();
            for (var i = 0; i < most.Count; i++) Turn(most[i].Corner, $"corner_{i + 1}", everything: false);
            Leaders();
            if (Sheet.Facts.Count == 0 && driving.Corners.Count == 0) NotMeasured();
            else if (Sheet.Facts.Count == 0) Sheet.Block("problem").Word("why", "nothing_stands_out").Word("say", "He loses no clear time in any corner, against his own best or against the best of his class.");
        }
        Sheet.Block("driving");
        if (HasMe) Put("spread", race.Pace[race.Me].Noise, FactKind.Seconds, 1);
        if (driving.LastLap is not { } lap) return;
        Put("full_throttle", lap.FullThrottle, FactKind.Share);
        Put("coasting", lap.Coasting, FactKind.Share);
        Number("slides_last_lap", lap.Slides, FactKind.Count);
        Word("balance", BalanceWord(lap.Balance));
    }

    /// <summary>After a few laps "wait for clean laps" would be no answer any more: then pedals and steering do not reach us, as in a replay.</summary>
    private void NotMeasured()
    {
        const int enough = 5;
        if (HasMe && race.Pace[race.Me].CleanLaps >= enough) Problem("not_measured", "I get no measurements of his driving here, so I cannot say what he does in the corners.");
        else Problem("no_data_yet", "I need two or three clean laps before I can say where he loses time.");
    }

    private void Turn(int corner, string block, bool everything)
    {
        var summary = race.Driving.Corners.FirstOrDefault(known => known.Corner == corner);
        Sheet.Block(block);
        At("where", race.Track.PlaceOfCorner(corner));
        if (summary is null) return;
        Put("lost", summary.TypicalLoss, FactKind.Seconds, 1);
        Number("passes", summary.Passes, FactKind.Count);
        if (summary.Slides > 0) Sheet.Add("slides", summary.Slides, FactKind.Count);
        Word("balance", BalanceWord(summary.Balance));
        Put("brake_point_varies_by", summary.BrakePointSpread, FactKind.Metres);
        if (!everything) return;
        if (race.Driving.BestAndUsual(corner) is var (best, usual))
        {
            Put("usual_brake_point", usual.BrakePoint, FactKind.Metres);
            Put("best_brake_point", best.BrakePoint, FactKind.Metres);
            Put("usual_slowest", usual.ApexSpeed, FactKind.Speed);
            Put("best_slowest", best.ApexSpeed, FactKind.Speed);
            Put("usual_trail_braking", usual.TrailBraking, FactKind.Share);
            Put("best_trail_braking", best.TrailBraking, FactKind.Share);
            Put("usual_coasting", usual.CoastSeconds, FactKind.Seconds, 1);
            Put("best_coasting", best.CoastSeconds, FactKind.Seconds, 1);
            Put("usual_throttle_behind_slowest_point", usual.ThrottlePoint, FactKind.Metres);
            Put("best_throttle_behind_slowest_point", best.ThrottlePoint, FactKind.Metres);
        }
        if (race.Driving.LastPasses.FirstOrDefault(pass => pass.Corner == corner) is not { } last) return;
        Put("last_lap_lost", last.Lost > 0 ? last.Lost : 0, FactKind.Seconds, 1);
        Put("last_lap_brake_point", last.BrakePoint, FactKind.Metres);
        Put("last_lap_slowest", last.ApexSpeed, FactKind.Speed);
        if (last.Gear > 0) Sheet.Add("last_lap_gear", last.Gear, FactKind.Gear);
        Yes("last_lap_in_traffic", last.Traffic);
    }

    private static string? BalanceWord(float degrees) => float.IsNaN(degrees) ? null : degrees >= 1 ? "understeer" : degrees <= -1 ? "oversteer" : "neutral";

    /// <summary>The one or two places where he loses most to the three best others of his class. What is called the same is one place. Null when nobody knows, and for whoever leads himself.</summary>
    internal static IReadOnlyList<(Place Where, float Lost)>? LostToTheLeaders(RaceState race)
    {
        const float little = 0.05f, worthIt = 0.1f;
        const int most = 2;
        var lost = race.Driving.LossBySection();
        if (lost.Count == 0 || race.Standings.Mine!.Rows[0].Car == race.Me) return null;
        var places = new List<(Place Where, float Lost)>();
        for (var i = 0; i < lost.Count; i++)
        {
            if (lost[i] < little) continue;
            var where = race.Track.PlaceAt((i + 0.5f) / lost.Count);
            if (where.HasName() && places.FindIndex(known => known.Where with { Fraction = 0 } == where with { Fraction = 0 }) is >= 0 and var same) places[same] = (places[same].Where, places[same].Lost + lost[i]);
            else places.Add((where, lost[i]));
        }
        return [.. places.Where(place => place.Lost >= worthIt).OrderByDescending(place => place.Lost).Take(most)];
    }

    /// <summary>What he loses to them on every lap, and where. Without such a place it is the difference of their normal laps, a little everywhere.</summary>
    private void Leaders()
    {
        const float noticed = 0.1f;
        if (LostToTheLeaders(race) is not { } places) return;
        Sheet.Block("leaders").Word("are", "the three best others of his class");
        if (places.Count == 0)
        {
            var (best, count) = (0f, 0);
            foreach (ref readonly var row in race.Standings.Mine!.Rows)
                if (row.Car != race.Me && count < 3) (best, count) = (best + race.Pace[row.Car].Typical, count + 1);
            var behind = race.Pace[race.Me].Typical - (best / count);
            if (behind >= noticed) Sheet.Word("most", "everywhere").Add("lost", behind, FactKind.SecondsPerLap, 1);
            else if (!float.IsNaN(behind)) Sheet.Word("level", "yes");
            return;
        }
        // The parts are told beside the whole: they have to add up.
        Put("lost", places.Sum(place => MathF.Round(place.Lost, 1)), FactKind.SecondsPerLap, 1);
        for (var i = 0; i < places.Count; i++)
        {
            Sheet.Block($"leaders_{i + 1}");
            At("where", places[i].Where);
            Put("lost", places[i].Lost, FactKind.SecondsPerLap, 1);
        }
    }

    // ---- what if ----

    /// <summary>
    /// Everything is read from the race before the first wait; afterwards the race thread goes on without us, and only the
    /// strategist's answer is added.
    /// </summary>
    public async Task PlanAsync(int stopIn, string tyres, int fuel, CancellationToken stop)
    {
        if (HasMe) Agreed();
        if (!IsOn)
        {
            // Before the race there is nothing to compare yet, but the plans for it are there.
            if (Sheet.Facts.Count == 0) Problem("not_in_a_race", "There is no plan now. One for the next race is made as soon as he has driven some clean laps here.");
            return;
        }
        var (sim, lap, rest) = (race.Info.Sim, Mine.Lap, 1 - Mine.LapFraction);
        // A stop at the end of the last lap is none.
        if (stopIn >= 0 && MathF.Round(race.Finish.LapsToGo - rest) is var after && stopIn >= after)
        {
            Problem("after_the_finish", "The race is over before that.", after >= 1 ? $"stop_in_laps from 0 to {after - 1:0}" : "");
            return;
        }
        stopIn = Math.Max(-1, stopIn);
        var isEnergy = race.Energy.Available;
        var amount = fuel < 0 ? (float?)null : fuel;
        var question = new PlanQuestion(stopIn, isEnergy ? null : amount, isEnergy ? amount : null, Token.Fold(tyres) switch { "dry" => TyreKind.Dry, "wet" => TyreKind.Wet, "keep" => TyreKind.Unknown, _ => null });
        Sheet.Block("plan");
        if (stopIn < 0) Sheet.Word("asked", "no more stop");
        else Sheet.Add("asked_stop_on_lap", lap + stopIn, FactKind.LapNumber);
        var reach = race.Scarcer.LapsLeft;
        if (stopIn + rest > reach) Sheet.Word("possible", "no, the tank is empty before that").Add("tank_lasts", reach, FactKind.Laps, 1);
        else if (stopIn >= 0 && stopIn < race.Strategy.Rejoin.Count) Rejoin("then", race.Strategy.Rejoin[stopIn]);
        // The strategist's best plan stands in the picture as "stop".
        try
        {
            if (await race.Strategy.TryAsync(question, stop).WaitAsync(Patience, stop).ConfigureAwait(false) is { } option) Result(option, sim, lap);
            else Sheet.Block("plan_result").Word("not_known", "the strategist has too few laps to compare plans");
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            Sheet.Block("plan_result").Word("not_known", "the strategist did not answer in time");
        }
        catch (Exception error)
        {
            Log.Error("plan", error);
            Sheet.Block("plan_result").Word("not_known", "the strategist could not work it out");
        }
    }

    /// <summary>Only what the strategist gave us: the race has moved on.</summary>
    private void Result(StopOption option, Sim sim, int lap)
    {
        Sheet.Block("plan_result").Add("stops", option.Stops.Count, FactKind.Count, 0, Trust.Estimated);
        for (var i = 0; i < option.Stops.Count; i++)
        {
            var stop = option.Stops[i];
            Sheet.Add($"stop_{i + 1}_on_lap", Math.Max(stop.Lap, lap), FactKind.LapNumber, 0, Trust.Estimated);
            Sheet.Word($"stop_{i + 1}_tyres", TyreWord(stop.Tyres) ?? "keep");
            var (litres, percent) = stop.InMenuOf(sim);
            if (litres > 0) Put($"stop_{i + 1}_{Refill(sim)}", litres, FactKind.Litres, 0, Trust.Estimated);
            if (percent > 0) Put($"stop_{i + 1}_{Refill(sim)}", percent, FactKind.Percent, 0, Trust.Estimated);
        }
        Sheet.Word("compared_with", "the best plan");
        if (option.Cost > 0.5f) Put("costs", option.Cost, FactKind.Seconds, 0, Trust.Estimated);
        else Sheet.Word("costs", "no real difference");
        Put("chance_it_is_better", option.Chance, FactKind.Share, 0, Trust.Estimated);
        if (option.Position > 0) Put("finishing_place", MathF.Round(option.Position), FactKind.Place, 0, Trust.Estimated);
        Hinge(option.Hinge, "better_if");
    }

    /// <summary>The plans of before the race, with their laps as they are now and without the stops he has made.</summary>
    private void Agreed()
    {
        var made = race.Session.IsRace ? Math.Max(0, race.Pits[race.Me].Count) : 0;
        foreach (var (letter, plan) in race.Strategy.Letters)
        {
            if (plan.Stops.Count < made) continue; // he has stopped more often than this
            Sheet.Block($"plan_{char.ToLowerInvariant(letter)}").Add("stops_left", plan.Stops.Count - made, FactKind.Count, 0, Trust.Estimated);
            if (made < plan.Stops.Count)
            {
                Sheet.Add("next_stop_on_lap", plan.Stops[made].Lap, FactKind.LapNumber, 0, Trust.Estimated);
                Sheet.Word("tyres", TyreWord(plan.Stops[made].Tyres) ?? "keep");
            }
            Put("costs", plan.Cost, FactKind.Seconds, 0, Trust.Estimated);
        }
    }

    // ---- weather, settings, events ----

    /// <summary>LMU has a forecast, and the driver has not allowed us to read it.</summary>
    private bool HasSwitchForForecast => Frame.Sim == Sim.LeMansUltimate && !race.Settings.LmuLocalPage;

    /// <returns>How many parts of the forecast there are.</returns>
    public int WeatherToCome(int minutes = 120, int most = ForecastSeen)
    {
        var until = Frame.SessionTime + (minutes * 60);
        var number = 0;
        foreach (var point in race.Weather.Forecast)
        {
            if (point.To <= Frame.SessionTime || point.From > until || number == most) continue;
            Sheet.Block($"forecast_{++number}");
            Put("from", (float)Math.Max(0, point.From - Frame.SessionTime), FactKind.Minutes, 0, Trust.Estimated);
            if (point.HasEnd) Put("until", (float)(point.To - Frame.SessionTime), FactKind.Minutes, 0, Trust.Estimated);
            Put("rain_chance", point.Chance, FactKind.Share, 0, Trust.Estimated);
            Word("rain", point.Rain switch { >= 0.6f => "heavy", >= 0.25f => "medium", > 0 => "light", _ => null });
            Yes("read_by_the_driver", point.FromDriver);
        }
        return number;
    }

    public void WeatherAhead(int minutes)
    {
        Weather();
        Word("rubber", race.Weather.Rubber);
        var number = WeatherToCome(Math.Clamp(minutes, 0, 120), most: 8);
        if (minutes > 0 && number == 0)
            Problem("no_forecast", Frame.Sim == Sim.IRacing ? "iRacing gives no forecast to programs. The driver can read it aloud from the box on his screen."
                // : HasSwitchForForecast ? "There is no forecast. The driver can switch it on for the next session: in this app, page Race, Le Mans Ultimate." : "There is no forecast.");  // 261226-174142 CLA
                : HasSwitchForForecast ? "There is no forecast. The driver can switch it on for the next session: in this app, page Race, Settings, Le Mans Ultimate." : "There is no forecast.");  // 261226-174142 CLA
        Grip();
        Traps();
    }

    private void Traps()
    {
        var traps = race.Field.Traps;
        for (var i = 0; i < traps.Length; i++)
        {
            Sheet.Block($"trap_{i + 1}");
            At("where", traps[i].Fraction);
            Number("mistakes_of_others", traps[i].Moments, FactKind.Count);
        }
    }

    private static readonly (InCarControl Control, string Name)[] Controls =
    [
        (InCarControl.BrakeBias, "brake_bias"), (InCarControl.TractionControl, "traction_control"), (InCarControl.TractionControl2, "traction_control_2"),
        (InCarControl.Abs, "abs"), (InCarControl.EngineMap, "engine_map"),
        (InCarControl.FuelMixture, "fuel_mixture"), (InCarControl.EngineBraking, "engine_braking"), (InCarControl.BrakeBiasMigration, "brake_migration"), (InCarControl.AntiRollFront, "front_anti_roll_bar"),
        (InCarControl.AntiRollRear, "rear_anti_roll_bar"), (InCarControl.DiffEntry, "diff_entry"), (InCarControl.DiffMiddle, "diff_middle"),
        (InCarControl.DiffExit, "diff_exit"), (InCarControl.HybridMode, "hybrid_mode"),
    ];

    /// <summary>What the driver can turn in the car. Of a bought setup nothing leaves this PC, also not what he has turned: a click more or less gives the value away.</summary>
    public void Settings(bool all)
    {
        if (!HasMe || !Frame.Player.Driving)
        {
            // What he mostly has there is known all the same.
            Sheet.Block("settings");
            if (HasMe && MayTellSetup)
                foreach (var (control, name) in Controls)
                    if (race.Cockpit.Usual(control, race.Tyres.Kind(race.Me)) is { IsKnown: true } known) Sheet.Setting(name + "_usually", known.Value.ToString("0.##"));
            Problem("not_driving", "What they are now is known only while he sits in the car.");
            return;
        }
        if (!MayTellSetup)
        {
            Problem("private_setup", "This setup was bought, or nobody has said yet where it is from: its values stay on his PC. Say that you may not see them.");
            return;
        }
        Sheet.Block("settings");
        var turned = Turned();
        foreach (var (control, name) in Controls)
        {
            var (now, before) = (Frame.Player.Control(control), turned.GetValueOrDefault(control, float.NaN));
            if (float.IsNaN(now) || (float.IsNaN(before) && !all)) continue;
            Sheet.Setting(name, Text(now));
            if (!float.IsNaN(before)) Sheet.Setting(name + "_at_the_start", Text(before));
            if (race.Cockpit.Usual(control, race.Tyres.Kind(race.Me)) is { IsKnown: true } usual) Sheet.Setting(name + "_usually", Text(usual.Value));
        }
        if (Sheet.Facts.Count == 0) Sheet.Word("changed", "nothing in this session");

        static string Text(float value) => value.ToString("0.##");
    }

    /// <summary>The controls the driver has turned with this setup, each with its value before the first time.</summary>
    private Dictionary<InCarControl, float> Turned()
    {
        var turned = new Dictionary<InCarControl, float>();
        var number = BeforeOldest;
        while (race.Events.TryNext(ref number, out var next))
        {
            if (next.Kind is RaceEventKind.SessionStarted or RaceEventKind.SetupChanged) turned.Clear();
            else if (next.Kind == RaceEventKind.ControlChanged) turned.TryAdd((InCarControl)next.Other, next.Before);
        }
        return turned;
    }

    public void Events(int minutes, string about)
    {
        const int most = 10;
        minutes = Math.Clamp(minutes, 1, 60);
        var found = News(most, minutes * 60, Token.Fold(about) switch
        {
            "my_car" => car => car >= 0 && car == race.Me,
            "my_class" => car => car >= 0 && race.SameClass(car, race.Me),
            "track" => car => car < 0,
            _ => _ => true,
        });
        if (found == 0) Problem("nothing", "Nothing worth telling happened in this time.");
        else if (found > most) Sheet.Block("events").Word("older_ones", "are left out");
    }
}
