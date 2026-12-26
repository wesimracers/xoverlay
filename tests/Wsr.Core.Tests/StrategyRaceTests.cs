using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The strategist in whole races whose truth is known. The player stops when and as he is told.</summary>
public sealed class StrategyRaceTests
{
    /// <summary>As in iRacing: four tyres take 20 seconds, one thing after the other, and the crew needs a moment to begin and to end.</summary>
    private static DemoScript Real(DemoScript script) => script with { TyreSeconds = 20, SeriesTag = "", Plants = [.. script.Plants, new Plant(PlantKind.LateLaunch, 0, float.MaxValue, Strength: 1.3f)] };

    /// <summary>What a driver knows who has raced here before with this car.</summary>
    private static KeptKnowledge Known(DemoScript script)
    {
        var notes = new KeptKnowledge();
        notes.Save(new KnowledgeKey("pit-loss", script.Sim, "demo-park"), new LaneNote(19.5f, 0, 0.3f, 40), StrategyJson.Default.LaneNote);
        foreach (var type in script.Field)
            notes.Save(new KnowledgeKey("pit-crew", script.Sim, "", type.Class.CarPath), new CrewNote([new CrewRule(script.SeriesTag, false, 2.18f, script.TyreSeconds, false, 1.3f)]), StrategyJson.Default.CrewNote);
        return notes;
    }

    /// <param name="each">After every picture, a second apart.</param>
    private static (RaceState Race, RaceSimulator Truth) Play(DemoScript script, double until, IKnowledge? knowledge, Action<RaceState, RaceSimulator> each, Action<Frame>? game = null)
    {
        var (race, simulator) = (new RaceState(knowledge ?? NoKnowledge.Instance), new RaceSimulator(script));
        simulator.RunUntil(until, 1, new Frame(), frame =>
        {
            game?.Invoke(frame);
            race.Update(frame, simulator.Info);
            each(race, simulator);
            if (race.Strategy.Plan is not { } plan || race.Pits[race.Me].InLane) return;
            if (plan.Stops is [var next, ..]) simulator.Order(race.Me, next.Lap, next.Fuel, TyreMark.KindOf(next.Tyres));
            else simulator.Order(race.Me, -1, 0, TyreKind.Unknown);
        });
        return (race, simulator);
    }

    // ---- when he says something, and when not ----

    [Fact]
    public void Nothing_is_said_that_nobody_can_know_yet()
    {
        var spoke = double.NaN;
        Play(DemoScript.Dry, 400, null, (race, _) =>
        {
            var desk = race.Strategy;
            if (desk.Plan is not null && double.IsNaN(spoke)) spoke = race.Frame.PlayerCar.RaceDistance;
            if (desk.Plan is not null) return;
            Assert.True(desk is { Options.Count: 0, Window: (-1, -1), Doors.Count: 0, Next.Count: 0, Saving: null, FreeTyres: 0 });
            Assert.True(desk.Goal == PaceGoal.None && desk.IfStopNow.ClassPosition == 0);
        });
        Assert.InRange(spoke, 1, 4);
    }

    [Fact]
    public void The_first_plan_is_there_within_a_lap_when_the_fuel_is_known_from_before()
    {
        var notes = new KeptKnowledge();
        Play(DemoScript.Dry, 1000, notes, static (_, _) => { }).Race.Keep();
        var spoke = double.NaN;
        Play(DemoScript.Dry with { Seed = 3 }, 200, notes, (race, _) =>
        {
            if (race.Strategy.Plan is { Stops.Count: 1 } && race.Session.Racing && double.IsNaN(spoke)) spoke = race.Frame.PlayerCar.RaceDistance;
        });
        Assert.InRange(spoke, -1, 1);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_stop_leaves_the_plan_in_the_frame_in_which_it_is_counted_and_does_not_come_back(Sim sim)
    {
        var (stops, counted) = (0, -1);
        Play(DemoScript.Dry with { Sim = sim }, 3000, null, (race, _) =>
        {
            var (count, lap) = (race.Pits[race.Me].Count, race.Frame.PlayerCar.Lap);
            if (count > stops) (stops, counted) = (count, lap);
            if (counted < 0) return;
            Assert.Empty(race.Strategy.Plan!.Stops);
            Assert.Equal((0, 0), race.Strategy.Window);
            Assert.DoesNotContain(race.Strategy.Next, mark => mark.Kind is NextKind.PlannedStop or NextKind.StopWindow);
        });
        Assert.Equal(1, stops);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Nobody_is_asked_to_save_while_his_tank_is_filled(Sim sim)
    {
        var goal = typeof(StrategyDesk).GetProperty(nameof(StrategyDesk.Goal))!;
        var (onTheWay, served) = (0, 0);
        Play(DemoScript.Dry with { Sim = sim }, 3000, null, (race, _) =>
        {
            if (!race.Pits[race.Me].InLane) return;
            var isServed = race.Pits.Mine.Step >= StopStep.Work;
            if (isServed) served++;
            else onTheWay++;
            Assert.Equal(!isServed && onTheWay > 1, race.Strategy.Goal.Kind == GoalKind.Save);
            if (served == 0) goal.SetValue(race.Strategy, new PaceGoal(GoalKind.Save, GoalReason.SavingSkipsAStop, -1, 9, 9, 0.1f, race.Frame.PlayerCar.Lap));
        });
        Assert.True(onTheWay > 5 && served > 10, $"{onTheWay} {served}");
    }

    /// <summary>On the first lap on wet tyres nobody knows what they use. What the laps before have shown is still a better plan than none.</summary>
    [Fact]
    public void The_plan_stays_after_a_change_to_other_tyres()
    {
        var (planned, wet) = (false, 0);
        Play(DemoScript.RainBegins with { RaceSeconds = 5400 }, 3400, null, (race, _) =>
        {
            Assert.True(race.Strategy.Plan is not null || !planned, $"L{race.Frame.PlayerCar.Lap}");
            planned |= race.Strategy.Plan is not null;
            wet += race.Tyres.Kind(race.Me) == TyreKind.Wet ? 1 : 0;
        });
        Assert.True(wet > 300);
    }

    [Fact]
    public void While_the_game_does_not_show_his_car_the_plan_stays_as_it_is()
    {
        var (before, checks) = ((StopOption?)null, 0);
        Play(DemoScript.Dry with { RaceSeconds = 6000 }, 1400, null, (race, _) =>
        {
            if (race.Frame.SessionTime < 1200) before = race.Strategy.Plan;
            if (race.Frame.SessionTime is < 1202 or > 1238) return;
            Assert.Same(before, race.Strategy.Plan);
            Assert.True(race.Strategy.TryAsync(new PlanQuestion(2, null, null, null), CancellationToken.None).Result is null);
            checks++;
        }, static frame =>
        {
            // Without a car there is no lap either.
            if (frame.SessionTime is > 1200 and < 1240) frame.PlayerCar = CarSample.Unknown;
        });
        Assert.True(before is { Stops.Count: > 0 } && checks > 30);
    }

    [Fact]
    public void A_lap_counter_that_runs_wild_for_a_moment_does_not_silence_him()
    {
        var race = Play(DemoScript.Dry, 1200, null, static (_, _) => { }, static frame => frame.PlayerCar.Lap = (int)frame.SessionTime == 800 ? 255 : frame.PlayerCar.Lap).Race;
        // Hours of silence would follow if he waited for lap 255.
        var last = StrategyAdviceTests.Unpack(race.Strategy.Reasons);
        Assert.InRange(last.Lap, race.Frame.PlayerCar.Lap - 1, race.Frame.PlayerCar.Lap);
    }

    [Fact]
    public void Who_has_just_taken_other_tyres_is_not_called_in_again()
    {
        var out_ = double.NegativeInfinity;
        var changes = 0;
        Play(DemoScript.Drying, 3500, null, (race, _) =>
        {
            var pits = race.Pits[race.Me];
            if (pits.InLane) out_ = race.Frame.SessionTime;
            if (pits.Count == 0 || pits.InLane || race.Frame.SessionTime - out_ > 60) return;
            if (race.Tyres.Kind(race.Me) == TyreKind.Dry) changes++;
            Assert.False(race.Strategy.Plan is { Stops: [var next, ..] } && next.Lap <= race.Frame.PlayerCar.Lap, $"L{race.Frame.PlayerCar.Lap}");
        });
        Assert.True(changes > 0);
    }

    /// <summary>Nobody is sent on a lap that his tank does not last, with what he wants to keep in it.</summary>
    [Theory]
    [InlineData(4, Sim.IRacing)]
    [InlineData(24, Sim.IRacing)]
    [InlineData(4, Sim.LeMansUltimate)]
    public void The_stop_is_planned_for_a_lap_that_the_tank_reaches(int me, Sim sim)
    {
        var checks = 0;
        Play(DemoScript.Dry with { Player = me, Sim = sim, RaceSeconds = 6000 }, 5900, null, (race, _) =>
        {
            var car = race.Frame.PlayerCar;
            // Just behind the line the word of the last lap still stands for a moment: everybody who shows it can see that by its lap.
            if (race.Strategy.Plan is not { Stops: [var next, ..] } || race.Pits[me].InLane || car.LapFraction < 0.08f) return;
            var left = race.Energy.Limiting ? race.Energy.LapsLeft : race.Fuel.LapsLeft;
            Assert.True(next.Lap >= car.Lap, $"L{car.Lap}, planned L{next.Lap}");
            Assert.True(next.Lap - car.Lap + 1 - car.LapFraction <= left + 0.2f, $"L{car.Lap} {car.LapFraction:F2}, planned L{next.Lap}, {left:F2} laps left");
            checks++;
        });
        Assert.True(checks > 1000);
    }

    // ---- is it true? ----

    [Fact]
    public void He_comes_back_where_it_was_said_a_lap_before()
    {
        var (places, gaps) = (new List<int>(), new List<float>());
        foreach (var me in (int[])[4, 24, 45])
        {
            var (said, isOver) = (new Dictionary<int, RejoinForecast>(), false);
            var script = Real(DemoScript.Busy with { Player = me });
            Play(script, 2900, Known(script), (race, truth) =>
            {
                var (car, lap) = (race.Frame.PlayerCar, race.Pace[me].Typical);
                if (car.LapFraction is > 0.5f and < 0.9f && race.Strategy.IfStopNow is { ClassPosition: > 0 } forecast) said[car.Lap] = forecast;
                if (isOver || race.Pits[me].Stops is not [var stop] || race.Frame.SessionTime - stop.EnteredAt - stop.LaneSeconds < 4) return;
                var last = said[stop.Lap];
                places.Add(Math.Abs(last.ClassPosition - 1 - Enumerable.Range(0, truth.CarCount).Count(other => other != me && race.SameClass(other, me) && truth.Distance(other) > truth.Distance(me))));
                gaps.Add(MathF.Abs(MathF.IEEERemainder((Ahead(last.CarAhead) * lap) - last.GapAhead, lap)));
                gaps.Add(MathF.Abs(MathF.IEEERemainder((Ahead(last.CarBehind) * lap) + last.GapBehind, lap)));
                isOver = true;

                float Ahead(int other) => (float)(truth.Distance(other) - truth.Distance(me));
            });
        }
        Assert.Equal(3, places.Count);
        Assert.InRange(places.Average(), 0, 1);
        // Now and then somebody beside him stops, too. Over many cars nine of ten are right (`wsr-lab strategy busy obey=yes cars=...`).
        Assert.True(gaps.Count(seconds => seconds < 2.5f) >= 4, string.Join(" ", gaps));
    }

    [Fact]
    public void Gaps_in_the_race_count_whole_laps()
    {
        Play(DemoScript.Busy, 1500, null, (race, truth) =>
        {
            if (race.Frame.SessionTime < 1499) return;
            for (var car = 0; car < truth.CarCount; car++)
            {
                if (car == race.Me || !race.SameClass(car, race.Me)) continue;
                var laps = truth.Distance(car) - truth.Distance(race.Me);
                // Half of the way is not quite half of the time.
                Assert.Equal(laps, race.Strategy.Catch(race.Me, car).Gap / race.Pace[race.Me].Typical, 0.05);
            }
        });
    }

    /// <summary>The numbers of the recorded race: from one car on cold slicks he was asked to take some too, and nobody else did.</summary>
    [Fact]
    public void One_car_that_has_just_tried_other_tyres_proves_nothing()
    {
        var one = new Crossover { Active = true, Gain = -2, GainTrend = 5.4f, Cars = 1, Laps = 1, Trust = Trust.Estimated };
        Assert.Equal((-2, 0), StrategyDesk.OtherTyres(one, 107));
        Assert.Equal((0, 0), StrategyDesk.OtherTyres(one with { Gain = 2 }, 107));
        // What the weather has decided holds, and three cars tell how it goes on. But no track dries in a lap.
        var many = one with { Better = TyreKind.Dry, Gain = 1.2f, GainTrend = 0.4f, Cars = 3, Laps = 5, Trust = Trust.Measured };
        Assert.Equal((1.2f, 0.4f), StrategyDesk.OtherTyres(many, 107));
        Assert.Equal(1.07f, StrategyDesk.OtherTyres(many with { GainTrend = 5.4f }, 107).Trend, 0.001f);
        // Nobody has tried it: then it is worked out, and its trend is unknown.
        Assert.Equal((1.5f, 0), StrategyDesk.OtherTyres(new Crossover { Active = true, Gain = 1.5f, GainTrend = float.NaN, Trust = Trust.Estimated }, 107));
    }

    /// <summary>In another one the first car on slicks was three seconds slower and spun, and for a lap the plan was wets to the flag. Four laps later everybody had changed to slicks.</summary>
    [Fact]
    public void A_track_that_dries_makes_slicks_better_with_every_lap_whatever_a_few_cars_show()
    {
        var few = new Crossover { Active = true, Better = TyreKind.Wet, Gain = -3, GainTrend = -0.5f, Cars = 3, Laps = 4, Trust = Trust.Measured };
        Assert.Equal((-3, -0.5f), StrategyDesk.OtherTyres(few, 100, TyreKind.Wet, TrackTrend.Steady));
        Assert.True(StrategyDesk.OtherTyres(few, 100, TyreKind.Wet, TrackTrend.Drying) is { Gain: -3, Trend: > 0.4f });
        // On slicks nobody goes back to wets there for what they bring now, and on wets nobody takes slicks while it gets wetter.
        Assert.Equal((1, -0.6f), StrategyDesk.OtherTyres(few with { Gain = 1, GainTrend = 0.5f }, 100, TyreKind.Dry, TrackTrend.Drying));
        Assert.Equal((1, -0.6f), StrategyDesk.OtherTyres(few with { Better = TyreKind.Dry, Gain = 1, GainTrend = 0.5f }, 100, TyreKind.Wet, TrackTrend.GettingWetter));
    }

    /// <summary>
    /// In a recorded race the comparison of wet and dry tyres turned round for nine seconds. He was called in just before the pits, and half a minute later he
    /// was to come in on the next lap. What was planned the lap before is called at once.
    /// </summary>
    [Fact]
    public void A_stop_that_nobody_expected_has_to_stand_for_a_while_before_he_is_called_in()
    {
        var (before, wanted, waited, atOnce) = (int.MaxValue, double.NaN, new List<double>(), 0);
        foreach (var script in new[] { DemoScript.RainBegins, DemoScript.Dry })
            Play(script, 2300, null, (race, _) =>
            {
                var (desk, lap) = (race.Strategy, race.Frame.PlayerCar.Lap);
                var next = desk.Plan is { Stops: [var stop, ..] } ? stop.Lap : int.MaxValue;
                if (next > lap || race.Pits[race.Me].InLane) (wanted, before) = (double.NaN, next);
                else if (double.IsNaN(wanted))
                {
                    wanted = before <= lap + 1 ? double.NegativeInfinity : race.Now;
                    atOnce += double.IsNegativeInfinity(wanted) ? 1 : 0;
                }
                Assert.Equal(next <= lap && !(race.Now - wanted < 20), desk.CallsIn || race.Pits[race.Me].InLane);
                if (desk.CallsIn && double.IsFinite(wanted)) waited.Add(race.Now - wanted);
            });
        Assert.True(waited.Count > 0 && atOnce > 0, $"{waited.Count} {atOnce}");
    }

    /// <summary>
    /// The pits are closed when a yellow begins and open in the middle of a lap. Until then he stays out, from then on he is called in on this very lap: "next lap" came on every
    /// lap of the yellow, and nobody had thought of the lane.
    /// </summary>
    [Fact]
    public void When_the_pits_open_under_a_yellow_he_is_called_in_on_this_lap()
    {
        var (yellowFrom, opens, called, line, before) = (double.NaN, double.NaN, double.NaN, 0.0, 0);
        Play(DemoScript.Dry, 1300, null, (race, _) =>
        {
            var (desk, lap, now) = (race.Strategy, race.Frame.PlayerCar.Lap, race.Now);
            if (double.IsNaN(yellowFrom) && lap == 6 && desk.Plan is { Stops: [{ Lap: > 8 }, ..] }) (yellowFrom, opens) = (now, now + 130);
            if (lap != before) (line, before) = (now, lap);
            if (!(now > yellowFrom) || !double.IsNaN(called)) return;
            if (now >= opens) called = desk.CallsIn ? now : double.NaN;
            else Assert.True(!desk.CallsIn && (now < Math.Max(yellowFrom, line) + 10 || desk.Plan!.Stops[0].Lap == lap + 1), $"{now - yellowFrom:F0} s after the yellow, lap {lap}: {desk.Plan!.Stops[0].Lap}");
        }, frame =>
        {
            if (frame.SessionTime < yellowFrom || double.IsNaN(yellowFrom)) return;
            frame.Flags |= TrackFlags.Caution;
            frame.PitsOpen = frame.SessionTime >= opens;
        });
        Assert.InRange(called - opens, 0, 8);
    }

    /// <summary>
    /// He has taken too little and comes in once more for a drop. In a recorded race all the others were to do the same, the leader too. Then the race is a lap
    /// shorter, for that he has enough, so it is a lap longer again: the number of laps changed every second, and "last lap" came a lap too early.
    /// </summary>
    [Theory]
    [InlineData(2000, 39)]
    [InlineData(2009, 39)]
    [InlineData(2108, 45)]
    public void Who_comes_in_for_a_drop_does_not_make_the_race_a_lap_shorter(int seconds, float fuel)
    {
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp with { FuelPerLap = 6 }, 10)], FuelSpread = 0, RaceSeconds = seconds });
        for (var car = 0; car < simulator.CarCount; car++) simulator.Order(car, 8 + (car % 5), car == simulator.Player ? fuel - 8 : fuel, TyreKind.Unknown);
        HoldsTheNumberOfLaps(simulator, seconds);
    }

    /// <summary>
    /// With a stop in his plan the leader was to make one too, and then the race was a lap shorter. For that he had enough fuel, so the leader needed none either
    /// and the race was a lap longer again, for which he had to stop: for three minutes the number of laps changed at every look.
    /// </summary>
    [Fact]
    public void What_he_plans_himself_does_not_change_the_number_of_laps() =>
        HoldsTheNumberOfLaps(new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp with { FuelPerLap = 6 }, 10), (DemoScript.Gt3, 8)], FuelSpread = 0, RaceSeconds = 2700, Seed = 6 }), 2700);

    private static void HoldsTheNumberOfLaps(RaceSimulator simulator, int seconds)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var (total, at, last, jumps) = (-1, 0.0, -1, 0);
        simulator.RunUntil(seconds + 200, 1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            if (race.Finish.LastLap && last < 0) last = race.Finish.LapsTotal;
            if (race.Finish.LapsTotal == total || race.Finish.Finished) return;
            if (total > 0 && race.Now - at < 8) jumps++;
            (total, at) = (race.Finish.LapsTotal, race.Now);
        });
        Assert.Equal((0, race.Finish.LapsTotal), (jumps, last));
    }

    /// <summary>In a recorded race he had to come in for three litres on the last lap but one, and all the others were through. "You're P twelve", and after the stop he was eighteenth.</summary>
    [Fact]
    public void His_own_stop_for_a_drop_counts_in_his_place_with_all_stops_made()
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp with { FuelPerLap = 6 }, 10)], FuelSpread = 0, RaceSeconds = 2060 };
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script));
        for (var car = 0; car < simulator.CarCount; car++) simulator.Order(car, 10 + (car % 4), car == script.Player ? 38 : 51, TyreKind.Unknown);
        var places = new List<(int Road, int Net)>();
        simulator.RunUntil(2260, 1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            if (race.Strategy.Plan is { Stops.Count: 1 } && race.Pits[race.Me] is { Count: 1, InLane: false, Visiting: false }) places.Add((race.Standings.PlaceOf(race.Me), race.Strategy.NetPosition));
        });
        var end = race.Standings.PlaceOf(race.Me);
        // The plan changes at once, his place with it at the next look.
        Assert.True(places.Count > 60 && places.Count(place => Math.Abs(place.Net - end) <= 1) > 0.95 * places.Count && places.Exists(place => end - place.Road > 2), $"{places.Count} looks, in the end P{end}: {string.Join(" ", places.Distinct())}");
    }

    /// <summary>With all stops made the net gap is just the gap: the measured one of this moment, also when his table shows those of the last line.</summary>
    [Fact]
    public void The_net_gap_starts_from_the_live_one_whatever_the_table_shows()
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 10)], RaceSeconds = 1500 };
        var (live, line, simulator) = (new RaceState(NoKnowledge.Instance) { Settings = new RaceSettings { LiveGaps = true } }, new RaceState(NoKnowledge.Instance), new RaceSimulator(script));
        var (compared, apart) = (0, 0);
        simulator.RunUntil(1400, 1, new Frame(), frame =>
        {
            live.Update(frame, simulator.Info);
            line.Update(frame, simulator.Info);
            if (frame.SessionTime < 700 || live.Standings.Mine is not { } table || line.Standings.Mine is not { } other) return;
            for (var i = 1; i < table.Count; i++)
            {
                var (car, ahead) = (table.Rows[i].Car, table.Rows[i - 1].Car);
                if (car != live.Me && ahead != live.Me || !(table.Rows[i].Interval > 0)) continue;
                var (sign, rival) = car == live.Me ? (1, ahead) : (-1, car);
                Assert.Equal(sign * table.Rows[i].Interval, live.Strategy.PlanOf(rival).NetGap, 0.01f);
                Assert.Equal(live.Strategy.PlanOf(rival).NetGap, line.Strategy.PlanOf(rival).NetGap, 0.01f);
                compared++;
                if (MathF.Abs(other.Rows[i].Interval - table.Rows[i].Interval) > 0.05f) apart++;
            }
        });
        Assert.True(compared > 1000 && apart > 200, $"{compared} {apart}");
    }

    /// <summary>All start with a full tank. He comes in some laps before the others: that costs places on the road. With everybody's stops counted it costs only what it is worth.</summary>
    [Theory]
    [InlineData(4800, 0)]     // one stop is enough for all of them
    [InlineData(6000, 4)]     // now he needs two, and the others still get along with one
    public void A_stop_costs_places_on_the_road_but_none_with_everybodys_stops_counted_unless_he_needs_one_more(float seconds, int lost)
    {
        var (before, after) = ((Place: 0, Net: 0), (Place: 0, Net: 0));
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { RaceSeconds = seconds, FuelSpread = 0 }));
        simulator.Order(4, 22, 48, TyreKind.Dry);
        simulator.RunUntil(2700, 1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            var now = (frame.PlayerCar.ClassPosition, race.Strategy.NetPosition);
            if (frame.PlayerCar.Lap == 21) before = now;
            if (frame.PlayerCar.Lap == 24) after = now;
        });
        Assert.True(after.Place >= before.Place + 3, $"{before} {after}");
        Assert.True(lost == 0 ? Math.Abs(after.Net - before.Net) <= 1 : after.Net >= before.Net + lost, $"{before} {after}");
    }

    /// <summary>In a recorded race it was P fifteen when he came in, P four when he drove off, and P ten half a minute later.</summary>
    [Fact]
    public void While_he_stops_his_place_with_all_stops_counted_stays_the_same()
    {
        var (before, inside, after) = (0, new List<int>(), 0);
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { RaceSeconds = 4800, FuelSpread = 0 }));
        simulator.Order(4, 22, 48, TyreKind.Dry);
        simulator.RunUntil(2700, 1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            if (race.Pits[race.Me].Visiting) inside.Add(race.Strategy.NetPosition);
            else if (inside.Count == 0) before = race.Strategy.NetPosition;
            else if (after == 0 && race.Frame.PlayerCar.LapFraction > 0.4f) after = race.Strategy.NetPosition;
        });
        // How long the crew will need he knows only when it lets him go.
        Assert.True(inside.Count > 30 && Math.Abs(after - before) <= 1 && inside.Count(place => place == before) > 0.7 * inside.Count && inside.TrueForAll(place => Math.Abs(place - before) <= 2), $"{before} | {string.Join(" ", inside)} | {after}");
    }

    /// <summary>In the garage his car is nowhere on the road, so nobody is ahead of it any more. In Le Mans Ultimate, which keeps his laps there, that made him "net P1".</summary>
    [Fact]
    public void In_the_garage_nobody_knows_his_place_with_all_stops_counted()
    {
        var (driving, garage) = (new List<int>(), new List<int>());
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { Sim = Sim.LeMansUltimate, RaceSeconds = 4800 }));
        simulator.RunUntil(1220, 1, new Frame(), frame =>
        {
            ref var me = ref frame.Cars[frame.PlayerIndex];
            var isOut = frame.SessionTime > 1200;
            if (isOut) (me.Spot, me.LapFraction, me.Speed, frame.Player.Driving) = (TrackSpot.NotInWorld, float.NaN, 0, false);
            race.Update(frame, simulator.Info);
            (isOut ? garage : driving).Add(race.Strategy.NetPosition);
        });
        Assert.True(driving[^1] > 3, $"{driving[^1]}");
        Assert.All(garage.Skip(2), place => Assert.Equal(0, place));
    }

    /// <summary>Where the tyres are changed beside the fuel, a full tank and then a cup of it takes longer than twice the half: he plans that, and nobody else is as stupid.</summary>
    [Fact]
    public void The_others_share_out_their_fuel_as_he_does()
    {
        var wrong = new List<string>();
        var asked = 0;
        Play(DemoScript.Dry with { Field = [(DemoScript.Gtp, 10)], FuelSpread = 0, RaceSeconds = 6700, TyresBesideFuel = true, TyreSeconds = 20 }, 1100, null, (race, _) =>
        {
            if (race.Frame.PlayerCar.Lap is < 6 or > 10 || race.Strategy.Plan is not { Stops.Count: 2 }) return;
            for (var car = 0; car < race.Frame.CarCount; car++)
            {
                if (car == race.Me) continue;
                var (net, now) = (race.Strategy.PlanOf(car).NetGap, race.Strategy.Catch(race.Me, car).Gap);
                asked++;
                if (MathF.Abs(net - now) > 5) wrong.Add($"car {car}: {net:F1} s with all stops, {now:F1} s now");
            }
        });
        Assert.True(asked > 1000 && wrong.Count == 0, $"{asked} asked, {wrong.Count} wrong: {string.Join("; ", wrong.Take(5))}");
    }

    /// <summary>In two recorded races he had an incident on nearly every lap. Then nobody knew his pace, not how long the race would last, and not that any of the others had to stop.</summary>
    [Fact]
    public void The_stops_of_the_others_are_known_also_when_he_has_not_driven_one_clean_lap()
    {
        var (asked, wrong) = (0, new List<string>());
        Play(DemoScript.Dry with { RaceSeconds = 4800, FuelSpread = 0, Incidents = [.. Enumerable.Range(1, 60).Select(i => new DemoIncident(i * 40, 1, IncidentCause.OffTrack))], IncidentPenaltyAt = 500 }, 1500, null, (race, _) =>
        {
            if (race.Frame.PlayerCar.Lap < 6) return;
            Assert.True(float.IsNaN(race.Pace[race.Me].Forecast));
            for (var car = 0; car < race.Frame.CarCount; car++)
            {
                if (car == race.Me || !race.SameClass(car, race.Me) || race.Pits[car].Stops.Length > 0 || race.Pits[car].InLane) continue;
                asked++;
                if (!(race.Strategy.PlanOf(car).StopsOwed > 0)) wrong.Add($"car {car} L{race.Frame.Cars[car].Lap}");
            }
        });
        Assert.True(asked > 3000 && wrong.Count == 0, $"{asked} asked, {wrong.Count} wrong: {string.Join("; ", wrong.Take(5))}");
    }

    /// <summary>In ten of ten recorded races the forecast of his place ran down to the first one on his last lap: with every rival who had taken the flag he "won" a place.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Who_has_taken_the_flag_keeps_his_place_in_the_forecast(Sim sim)
    {
        var (race, simulator, looks) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { Sim = sim, Field = [(DemoScript.Gtp, 10)], Player = 7, RaceSeconds = 900 }), 0);
        simulator.RunUntil(1100, 0.5, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            var finished = race.Standings.Mine is { } table ? table.Rows.ToArray().Count(row => race.Laps[row.Car].Finished) : 0;
            if (finished < 3 || race.Me < 0 || race.Laps[race.Me].Finished) return;
            looks++;
            Assert.InRange(race.Strategy.NetPosition, race.Standings.PlaceOf(race.Me) - 1, race.Standings.PlaceOf(race.Me) + 1);
        });
        Assert.True(looks > 5, $"{looks} looks");
    }

    /// <summary>
    /// As in real races with one stop: everybody comes in on another lap, most of them long before the tank is empty, and takes what he needs to the
    /// flag. That a stint was short does not mean that a tank is small, and until the stops nobody has an advantage from them.
    /// </summary>
    [Fact]
    public void Who_came_in_early_and_took_what_he_needs_does_not_stop_again()
    {
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 10)], FuelSpread = 0 }));
        // They drive 39 or 40 laps, and a tank lasts 32.
        var missing = (40 * DemoScript.Gtp.FuelPerLap) + 4 - DemoScript.Gtp.Tank;
        for (var car = 0; car < simulator.CarCount; car++) simulator.Order(car, 10 + (2 * car), missing, TyreKind.Unknown);
        var (asked, wrong) = (0, new List<string>());
        simulator.RunUntil(3450, 1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            for (var car = 0; car < simulator.CarCount; car++)
            {
                if (car == race.Me || race.Pits[car] is { InLane: true } or { Visiting: true } || race.Strategy.PlanOf(car) is not { Trust: not Trust.Unknown } plan) continue;
                var (owes, isFirst) = (simulator.PitVisits(car).Count == 0, frame.PlayerCar.Lap is > 3 and < 10);
                asked++;
                if (plan.StopsOwed > 0 != owes || float.IsNaN(plan.LapsUntilStop) == owes) wrong.Add($"car {car} L{frame.Cars[car].Lap}: {plan}");
                else if (isFirst && MathF.Abs(plan.NetGap - race.Strategy.Catch(race.Me, car).Gap) > 2) wrong.Add($"car {car} L{frame.Cars[car].Lap}: {plan.NetGap} s with all stops, {race.Strategy.Catch(race.Me, car).Gap} s now");
            }
        });
        Assert.True(asked > 20000 && wrong.Count == 0, $"{asked} asked, {wrong.Count} wrong: {string.Join("; ", wrong.Take(5))}");
        Assert.Equal(race.Frame.PlayerCar.ClassPosition, race.Strategy.NetPosition);
    }

    /// <summary>Half of the class comes in long before the tanks are empty, for repairs or for other tyres. Their short stints say nothing about how far a tank goes.</summary>
    [Fact]
    public void When_half_the_class_has_come_in_early_the_others_still_drive_until_their_tanks_are_empty()
    {
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 10)], FuelSpread = 0, RaceSeconds = 9600 }));
        for (var car = 1; car < simulator.CarCount; car += 2) simulator.Order(car, 8 + (car / 2), 20, TyreKind.Dry);
        var (asked, wrong) = (0, new List<string>());
        simulator.RunUntil(2000, 1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            for (var car = 0; car < simulator.CarCount; car += 2)
            {
                if (car == race.Me || frame.Cars[car].Lap < 13) continue;
                asked++;
                // A tank lasts 32 laps.
                if (race.Strategy.PlanOf(car).LapsUntilStop + frame.Cars[car].LapFraction + frame.Cars[car].Lap is not (> 29 and < 34)) wrong.Add($"car {car} L{frame.Cars[car].Lap}: {race.Strategy.PlanOf(car).LapsUntilStop}");
            }
        });
        Assert.True(simulator.PitVisits(1).Count == 1 && asked > 1000 && wrong.Count == 0, $"{asked} asked, {wrong.Count} wrong: {string.Join("; ", wrong.Take(5))}");
    }

    /// <summary>A TCR car takes 48 seconds for a tank and then 40 for its tyres, and under the rules of the NEC every tank takes two minutes. Such stops are no repairs: they show how far a class gets.</summary>
    [Fact]
    public void Slow_crews_are_no_repairs()
    {
        var script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3 with { Name = "TCR", CarPath = "demotcr" }, 8)], Player = 1, RaceSeconds = 9600, SeriesTag = "", TyreSeconds = 50 };
        var (race, truth) = Play(script, 6000, null, static (_, _) => { });
        var stops = Enumerable.Range(4, 8).SelectMany(car => truth.PitVisits(car)).Select(stop => stop.Stood).ToList();
        Assert.True(stops.Count >= 8 && stops.TrueForAll(stood => stood > 90), string.Join(", ", stops));
        Assert.All(Enumerable.Range(4, 8), car => Assert.NotEqual(Trust.Unknown, race.Strategy.PlanOf(car).Trust));
    }

    /// <summary>In a real race he was told that a rival "must stop within two laps", who stayed out for four more, and of two others while they stood in the box.</summary>
    [Fact]
    public void A_rival_must_stop_when_his_tank_is_empty_and_not_when_he_is_already_there()
    {
        var (last, real) = (new Dictionary<int, double>(), new Dictionary<int, int>());
        Play(DemoScript.Dry with { RaceSeconds = 4800, FuelSpread = 0 }, 3400, null, (race, truth) =>
        {
            for (var car = 0; car < truth.CarCount; car++)
            {
                if (car == race.Me || !race.SameClass(car, race.Me)) continue;
                var plan = race.Strategy.PlanOf(car);
                // The second after he has left the lane belongs to it: until then his stop is not in the book.
                if (race.Pits[car] is { InLane: true } or { Visiting: true }) Assert.True(plan is { LapsUntilStop: float.NaN, MustStopIn: float.NaN, StopSoon: 0 or float.NaN });
                else if (truth.PitVisits(car).Count == 0 && plan.MustStopIn >= 0) last[car] = race.Frame.Cars[car].RaceDistance + plan.MustStopIn;
                if (truth.PitVisits(car) is [var stop, ..]) real.TryAdd(car, stop.Lap);
            }
        });
        Assert.True(real.Count >= 8 && real.Keys.All(last.ContainsKey));
        // These drivers use up nearly all they have.
        Assert.All(real, stop => Assert.InRange(stop.Value, last[stop.Key] - 2.1, last[stop.Key] + 0.1));
    }

    /// <summary>He has taken a splash early on, and comes in again when that is used up. The game hangs while he stands: it is a stop all the same, and he has filled up as most do.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]     // the player himself
    public void A_stop_of_which_nobody_saw_the_end_is_one(int car)
    {
        var (race, simulator, due, back) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry with { RaceSeconds = 9600, FuelSpread = 0 }), float.NaN, double.NaN);
        simulator.Order(car, 10, 10, TyreKind.Unknown);
        simulator.RunUntil(4500, 0.5, new Frame(), frame =>
        {
            var visits = simulator.PitVisits(car);
            var isStanding = race.Pits[car] is { Standing: true, Still: > 4 } && race.Pits[car].Stops.Length == 1;
            if (isStanding && visits.Count < 2 || back + 20 < frame.SessionTime) return;
            if (visits.Count == 2 && double.IsNaN(back)) back = frame.SessionTime;
            race.Update(frame, simulator.Info);
            if (!race.Pits[car].InLane && double.IsNaN(back)) due = race.Strategy.PlanOf(car).LapsUntilStop;
        });
        Assert.True(race.Pits[car].Stops is [{ StandSeconds: > 0 }, { StandSeconds: float.NaN }]);
        Assert.InRange(due, 0, 4);
        Assert.InRange(race.Strategy.PlanOf(car).LapsUntilStop, 28, 34);
        if (car == 4) Assert.True(race.Strategy.Plan!.Stops[0].Lap > race.Frame.PlayerCar.Lap + 10);
    }

    [Fact]
    public void The_energy_of_everybody_tells_when_he_must_stop()
    {
        var (said, checks) = (new Dictionary<int, float>(), 0);
        Play(DemoScript.Dry with { Sim = Sim.LeMansUltimate }, 1301, null, (race, truth) =>
        {
            if (race.Frame.SessionTime is < 700 or > 702 and < 1300) return;
            for (var car = 0; car < truth.CarCount; car++)
            {
                // What was left then is still left now, less the laps driven since: the lap on which he runs dry stays the same.
                var dry = race.Strategy.PlanOf(car).EnergyLaps + (float)truth.Distance(car);
                if (race.Frame.SessionTime < 1300) said[car] = dry;
                else Assert.Equal(said[car], dry, 0.5f);
                checks += race.Frame.SessionTime < 1300 ? 0 : 1;
            }
        });
        Assert.True(checks >= 32);
    }

    [Fact]
    public void Rivals_stop_within_their_bars_on_the_strip()
    {
        // The first bar that was shown for a car, in laps of the player, and the lap on which it came in.
        var (bars, real) = (new Dictionary<int, NextMark>(), new Dictionary<int, int>());
        Play(DemoScript.Dry with { Sim = Sim.LeMansUltimate }, 3300, null, (race, _) =>
        {
            foreach (var mark in race.Strategy.Next)
                if (mark.Kind == NextKind.RivalStop && !real.ContainsKey(mark.Car)) bars.TryAdd(mark.Car, mark);
            for (var car = 0; car < race.Frame.CarCount; car++)
                if (race.Pits[car].InLane) real.TryAdd(car, race.Frame.PlayerCar.Lap);
        });
        var checkable = bars.Where(bar => real.ContainsKey(bar.Key)).ToList();
        Assert.True(checkable.Count >= 3);
        Assert.True(checkable.Count(bar => real[bar.Key] >= bar.Value.FirstLap && real[bar.Key] <= bar.Value.LastLap) >= checkable.Count * 0.7);
    }

    [Fact]
    public void A_car_with_the_repair_flag_is_damaged()
    {
        var damaged = false;
        Play(DemoScript.Dry with { Plants = [new Plant(PlantKind.RepairFlag, 300, 900, 2, Strength: 30)] }, 500, null, (race, _) =>
        {
            damaged |= race.Strategy.PlanOf(2).Damaged;
            Assert.False(race.Strategy.PlanOf(3).Damaged);
        });
        Assert.True(damaged);
    }

    [Fact]
    public void Who_only_watches_can_ask_about_everybody()
    {
        var asked = 0;
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry));
        simulator.RunUntil(900, 1, new Frame(), frame =>
        {
            frame.PlayerIndex = -1;
            race.Update(frame, simulator.Info);
            for (var car = 0; car < frame.CarCount; car++)
            {
                asked += race.Strategy.PlanOf(car).Trust == Trust.Unknown && float.IsNaN(race.Strategy.PlanOf(car).NetGap) ? 1 : 0;
                _ = race.Strategy.Catch(car, 0);
            }
            Assert.Null(race.Strategy.Plan);
        });
        Assert.True(asked > 0);
    }

    /// <summary>Everybody has three stops to make. While a car stands in its box nobody knows yet what it fills in, and "NONE" in the table would say that it can go to the end.</summary>
    [Fact]
    public void Of_a_car_in_the_pits_nobody_says_that_it_need_not_stop_again()
    {
        var (inLane, after) = (0, 0);
        Play(DemoScript.Dry with { Field = [(DemoScript.Gt3 with { Tank = 55 }, 8)], Player = 3, RaceSeconds = 5400 }, 2100, null, (race, _) =>
        {
            for (var car = 0; car < race.Frame.CarCount; car++)
            {
                if (car == race.Me || race.Pits[car] is { InLane: false, Count: 0 }) continue;
                var plan = race.Strategy.PlanOf(car);
                if (race.Pits[car].InLane) Assert.Equal((Trust.Unknown, ++inLane > 0), (plan.Trust, true));
                else if (plan.LapsUntilStop > 1) after++;
            }
        });
        Assert.True(inLane > 100 && after > 100, $"{inLane} looks in the lane, {after} behind it");
    }
}
