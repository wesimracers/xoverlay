using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>What the strategist makes of a race, from numbers that are easy to follow: laps of 100 s, 3 litres each, a tank for 30.</summary>
public sealed class StrategyBrainTests
{
    private readonly StrategyBrain _brain = new();

    /// <param name="left">Laps that the tank still lasts at the start of this lap.</param>
    private static StrategyInput At(int lap, int laps, float left) => new()
    {
        Lap = lap, Lengths = [new RaceLength(laps, 1)], Pace = 100, Class = 3, ClassName = "GT3", Gone = lap / (float)laps, Minutes = laps * 100 / 60f, Exit = 0.03f,
        Fuel = new Supply((left * 3) + 0.5f, 3, 90, 0.5f, 0.05f, Math.Max(0, laps - lap + 1 - left) * 3), TyreAge = lap - 1, Fade = 0.06f, FadeKnown = true, Tyre = 'D',
        Crew = new PitTimes { LitresPerSecond = 2.25f, FourTyres = 20, TwoTyres = 10 }, Drive = 30, Extra = 0, WayOut = 2, Late = 1.3f, LaneKnown = true,
    };

    private static StrategyCar Rival(int car, float net, float pace) => new(car, 3, 40, 0.5f, 0.03f, pace, 0, float.NaN, 2, float.NaN, 50, net);

    /// <summary>The pit menu of LMU asks for the level after the stop, those of iRacing and rFactor 2 for what to add.</summary>
    [Fact]
    public void A_stop_knows_what_goes_in_and_what_is_in_the_car_afterwards()
    {
        // Ten more laps in the tank and 24 to go; energy goes down a little faster than the fuel.
        var car = At(15, 38, 10) with { HasEnergy = true, Energy = new Supply(33, 3.2f, 100, 1, 0.05f, (24 * 3.2f) + 1 - 33) };
        var stop = Assert.Single(_brain.Solve(car).Plan!.Stops);
        var left = 33 - (3.2f * (stop.Lap - 14));
        Assert.Equal(MathF.Ceiling(((38 - stop.Lap) * 3.2f) + 1), stop.EnergyAfter);
        Assert.InRange(stop.Energy - (stop.EnergyAfter - left), 0, 1);
        Assert.Equal(((stop.Fuel, stop.Energy), (stop.Fuel, stop.Energy)), (stop.InMenuOf(Sim.IRacing), stop.InMenuOf(Sim.RFactor2)));
        Assert.Equal((float.NaN, stop.EnergyAfter), stop.InMenuOf(Sim.LeMansUltimate));
        Assert.Equal((stop.FuelAfter, float.NaN), (stop with { Energy = float.NaN }).InMenuOf(Sim.LeMansUltimate));
        // For tyres alone the crew shall leave the hose where it is.
        Assert.Equal((float.NaN, 0), (stop with { Fuel = 0, Energy = 0 }).InMenuOf(Sim.LeMansUltimate));

        // "What if I stop now with 60 percent?": more than he has, not 60 percent on top.
        PlannedStop Asked(bool fillsUpTo) => _brain.Try(car with { FillsUpTo = fillsUpTo }, new PlanQuestion(0, null, 60, null))!.Stops[0];
        Assert.Equal((60, 90), (Asked(true).EnergyAfter, Asked(false).EnergyAfter));
    }

    [Fact]
    public void Without_a_need_to_stop_there_is_no_stop()
    {
        var answer = _brain.Solve(At(11, 38, 29));
        Assert.Empty(answer.Plan!.Stops);
        Assert.Equal((0, 0), answer.Window);
        Assert.Equal(0f, answer.Plan.Save);
    }

    [Fact]
    public void One_stop_is_planned_while_the_tank_lasts_and_fills_what_the_race_needs()
    {
        var answer = _brain.Solve(At(11, 50, 20));
        var stop = Assert.Single(answer.Plan!.Stops);
        Assert.InRange(stop.Lap, 20, 30);
        Assert.InRange(stop.Lap, answer.Window.First, answer.Window.Last);
        // 20 laps are in the tank, 40 are to be driven: 20 are missing, with half a litre to spare.
        Assert.Equal(60.5f, stop.Fuel, 0.6f);
        Assert.Contains(answer.Plan, answer.Options);
    }

    /// <summary>The crews fill whole litres. So there is one number for strip, panel, voice and the order in the game, and nobody rounds it again.</summary>
    [Theory]
    [InlineData(2.87f)]
    [InlineData(3.0003f)]
    [InlineData(3.41f)]
    public void What_is_planned_can_be_filled(float perLap)
    {
        var input = At(11, 50, 20);
        var stop = Assert.Single(_brain.Solve(input with { Fuel = input.Fuel with { PerLap = perLap, Level = (20 * perLap) + 0.5f, Need = 20 * perLap } }).Plan!.Stops);
        Assert.Equal(MathF.Round(stop.Fuel), stop.Fuel);
        Assert.InRange(stop.Fuel, (20 * perLap) - 0.1f, (20 * perLap) + 1.6f);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(860)]
    public void In_a_race_of_a_day_the_first_stop_comes_when_the_tank_is_nearly_empty(int laps)
    {
        var answer = _brain.Solve(At(3, laps, 27));
        Assert.InRange(answer.Plan!.Stops[0].Lap, 26, 29);
        Assert.InRange(answer.Plan.Stops.Count, (laps - 30) / 30, (laps - 30) / 25);
        Assert.InRange(answer.Plan.Stops[^1].Lap, laps - 31, laps);
        Assert.All(answer.Options, option => Assert.True(float.IsFinite(option.Cost)));
        Assert.InRange(answer.Window.First, 22, answer.Plan.Stops[0].Lap);
        // Before the start nobody agrees on a plan with thirty stops.
        Assert.Empty(_brain.Solve(At(1, laps, 29) with { IsAhead = true }).Letters);
    }

    /// <summary>With four stops to come nobody counts them any more, with three he does: half a percent less fuel a lap lies just between the two.</summary>
    [Fact]
    public void A_stop_less_in_a_long_race_is_found_too()
    {
        var answer = _brain.Solve(At(1, 119, 30));
        Assert.Equal(3, answer.Plan!.Stops.Count);
        Assert.InRange(answer.Plan.Save / 3, 0.004f, 0.02f);
        Assert.InRange(answer.Plan.Stops[0].Lap, answer.Window.First, answer.Window.Last);
    }

    /// <summary>A real race: a driver who lifted a little more was home with a drop left, and a stop costs more than a minute there.</summary>
    [Theory]
    [InlineData(17, 0.02f, 16.67f)]
    [InlineData(19, 0.11f, 9.47f)]
    [InlineData(20, 0.09f, 6.02f)]
    [InlineData(21, 0.02f, 3.02f)]
    public void Near_the_flag_nobody_comes_in_for_what_he_can_save(int lap, float share, float level)
    {
        var input = At(lap, 21, 0) with { Share = share, Pace = 107, Drive = 52, GoalPossible = true, Cars = [Rival(7, -1, 106)] };
        var answer = _brain.Solve(input with { Fuel = new Supply(level, 3.56f, 54, 0.5f, 0.02f, 0) });
        Assert.Empty(answer.Plan!.Stops);
        Assert.InRange(answer.Plan.Save * (21 - lap + 1 - share), (3.56f * (21 - lap + 1 - share)) - level, (3.56f * (21 - lap + 1 - share)) - level + 0.3f);
        // Also with a faster car right behind: whoever pushes now has to stop.
        Assert.Equal((GoalKind.Save, GoalReason.SavingReachesTheFlag, answer.Plan.Save), (answer.Goal.Kind, answer.Goal.Reason, answer.Goal.Amount));
        // With a quarter less in the tank no saving helps.
        if (lap < 21) Assert.Single(_brain.Solve(input with { Fuel = new Supply(level * 0.75f, 3.56f, 54, 0.5f, 0.02f, 0) }).Plan!.Stops);
    }

    /// <summary>In a recorded race of 97 laps the tank just lasted for the last 34. With the fade that is usual in the class two stops looked quicker by a second, and he was to take half a tank. Nobody in the class did that.</summary>
    [Theory]
    [InlineData(0.065f, false, 1)]
    [InlineData(0.12f, true, 2)]      // on these tyres it is worth it, and he has seen it
    public void One_stop_more_than_he_needs_has_to_be_worth_it_for_sure(float fade, bool isKnown, int stops)
    {
        var input = At(63, 97, 1.7f) with { Lengths = [new(97, 0.7f), new(98, 0.3f)], Share = 0.03f, ClassName = "GTP", TyreAge = 32, Fade = fade, FadeKnown = isKnown, Drive = 30, Extra = 0 };
        var answer = _brain.Solve(input with { Fuel = new Supply(4.6f, 2.6f, 89, 0.5f, 0.03f, 87), Crew = new PitTimes { LitresPerSecond = 2.2f, FourTyres = 20, TwoTyres = 10, TyresBesideFuel = true } });
        Assert.Equal(stops, answer.Plan!.Stops.Count);
    }

    /// <summary>In a recorded race the lap before the stop took some drops more than usual. The plan for the next lap became "box this lap" with 7% of it to go. He drove on and came in with 0.3 L.</summary>
    [Theory]
    [InlineData(7.26f, true, 7)]
    [InlineData(7.26f, false, 6)]     // whoever plans anew keeps the whole reserve
    [InlineData(6.9f, true, 6)]       // and half of it stays in the tank in any case
    public void The_reserve_keeps_a_plan_from_changing_at_the_last_moment(float level, bool isPlanned, int lap)
    {
        var input = At(6, 12, 0) with { Share = 0.93f, Pace = 228, Fuel = new Supply(level, 6.46f, 48.5f, 0.5f, 0.06f, 32), Standing = isPlanned ? [new PlannedStop(7, 33, float.NaN, TyreMark.Unknown)] : null };
        Assert.Equal(lap, _brain.Solve(input).Plan!.Stops[0].Lap);
    }

    /// <summary>Short stops and tyres that fade fast: four stops are the quickest way, one more than he needs. Some drops less in the tank would make that a tenth cheaper, but win nothing.</summary>
    [Fact]
    public void Saving_that_wins_no_stop_is_not_asked_for()
    {
        var input = At(13, 90, 6.3f) with { Share = 0.9665668f, Lengths = [new(90, 0.6307609f), new(91, 0.34923908f), new(92, 0.02f)], Pace = 81.08226f, TyreAge = 34, Fade = 0.10557381f, Drive = 16.234102f, Extra = -1.3631403f };
        var answer = _brain.Solve(input with
        {
            Fuel = new Supply(21.645369f, 3.451294f, 123.7037f, 0, 0.059712555f, 253.8499f), Crew = new PitTimes { LitresPerSecond = 3.0925925f, FourTyres = 11.6867075f, TwoTyres = 10, TyresBesideFuel = true },
        });
        Assert.Equal((4, 0f), (answer.Plan!.Stops.Count, answer.Plan.Save));
    }

    /// <summary>The virtual energy lasts 25 laps, a full tank would last 36.</summary>
    [Fact]
    public void Beside_energy_that_ends_first_the_tank_gets_only_what_the_stint_takes()
    {
        // From the end of this lap on 13 laps are on board, 85 are to be driven: three times all the energy that fits.
        var input = At(11, 96, 14) with { HasEnergy = true, Energy = new Supply(57, 4, 100, 1, 0.05f, 288) };
        var stops = _brain.Solve(input with { Fuel = input.Fuel with { Capacity = 108.5f }, Crew = input.Crew with { EnergyPerSecond = 0.025f } }).Plan!.Stops;
        Assert.Equal(3, stops.Count);
        Assert.All(stops, stop => Assert.InRange(stop.Fuel, 23 * 3, 25 * 3));
    }

    [Fact]
    public void The_same_input_gives_the_same_answer_also_when_it_was_stored()
    {
        var input = At(21, 97, 11) with { Lengths = [new(97, 0.6f), new(98, 0.4f)], Cars = [Rival(4, 12, 100.2f), Rival(5, -8, 99.7f)], Prices = [new ClassPrice(1, [0.3f, float.NaN])], GoalPossible = true };
        var stored = JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(input, StrategyJson.Default.StrategyInput), StrategyJson.Default.StrategyInput)!;
        var (first, again) = (new StrategyBrain().Solve(input), _brain.Solve(stored));
        Assert.Equal(first.Plan!.Stops, again.Plan!.Stops);
        Assert.Equal((first.Window, first.Goal), (again.Window, again.Goal));
        Assert.Equal(first.Options.Select(option => (option.Cost, option.Chance, option.Position)), again.Options.Select(option => (option.Cost, option.Chance, option.Position)));
    }

    [Fact]
    public void Every_idea_is_offered_once_and_the_plan_is_one_of_them()
    {
        // The rain has begun a while ago: both kinds of tyres are a question, and so is the number of stops.
        var answer = _brain.Solve(At(21, 60, 6) with { Gain = 1.5f, GainTrend = 0.2f });
        var ideas = answer.Options.Select(option => $"{option.Stops.Count} {string.Concat(option.Stops.Select(stop => stop.Tyres == TyreMark.Unknown ? '-' : stop.Tyres))}").ToList();
        Assert.Equal(ideas.Distinct(), ideas);
        Assert.Contains(answer.Options, option => ReferenceEquals(option, answer.Plan));
        Assert.Equal(answer.Options.OrderBy(option => option.Cost), answer.Options);
        Assert.Equal('W', answer.Plan!.Stops[0].Tyres);
    }

    [Fact]
    public void A_plan_stays_while_another_one_is_hardly_better()
    {
        var input = At(11, 50, 20);
        var best = _brain.Solve(input).Plan!.Stops[0];
        // Two laps beside the best one it costs some tenths: no reason to change what was said.
        var other = best with { Lap = best.Lap + (best.Lap > 25 ? -2 : 2) };
        Assert.Equal(other.Lap, _brain.Solve(input with { Standing = [other] }).Plan!.Stops[0].Lap);
        // Two stops cost a whole stop more: that is a reason.
        Assert.Single(_brain.Solve(input with { Standing = [best with { Lap = 14 }, best with { Lap = 30 }] }).Plan!.Stops);
    }

    /// <summary>
    /// As in a recorded race of three hours: a full tank lasts to the flag if the race is not a lap longer, two halves always do. He stood by the two for an hour, because
    /// the one was the better bet but not quite a sure one. The driver filled up, and saved a stop.
    /// </summary>
    [Fact]
    public void A_stop_less_takes_the_place_of_the_plan_when_it_is_clearly_the_better_bet()
    {
        var input = At(34, 91, 29) with
        {
            Lengths = [new(91, 0.66f), new(92, 0.34f)], TyreAge = 3, Fade = 0.065f, Crew = new PitTimes { LitresPerSecond = 2.25f, FourTyres = 20, TwoTyres = 10, TyresBesideFuel = true },
            Standing = [new PlannedStop(60, 42, float.NaN, 'D'), new PlannedStop(76, 45, float.NaN, 'D')],
        };
        var answer = _brain.Solve(input);
        var one = Assert.Single(answer.Plan!.Stops);
        var two = Assert.Single(answer.Options, option => option.Stops.Count == 2);
        Assert.InRange(two.Cost, 2, 10);
        Assert.InRange(two.Chance, 0.3f, 0.35f);
        // For an even chance he does not change it, and back again he goes only for a sure thing.
        Assert.Equal(2, _brain.Solve(input with { FadeKnown = false, Fade = 0.06f }).Plan!.Stops.Count);
        Assert.Single(_brain.Solve(input with { Standing = [one], Fade = 0.08f }).Plan!.Stops);
    }

    [Fact]
    public void The_lap_moves_forward_when_the_tank_does_not_last_and_the_idea_stays()
    {
        // The stop was planned for lap 25, but the tank lasts to the end of lap 24 only.
        var answer = _brain.Solve(At(22, 50, 3.2f) with { Standing = [new PlannedStop(25, 60, float.NaN, 'D')] });
        Assert.Equal(24, Assert.Single(answer.Plan!.Stops).Lap);
    }

    [Fact]
    public void Tyres_that_are_worth_nothing_either_way_do_not_come_and_go()
    {
        // A new set wins back the 20 seconds that it costs, give or take one.
        foreach (var tyres in (char[])['D', TyreMark.Unknown])
            Assert.Equal(tyres, _brain.Solve(At(11, 38, 20) with { Fade = 0.065f, Standing = [new PlannedStop(24, 30, float.NaN, tyres)] }).Plan!.Stops[0].Tyres);
    }

    /// <summary>
    /// Behind the safety car, two laps before the flag and with fuel for ten more: whether there is a last lap more nobody knows, and the stop would only be made on that one. Its
    /// price counted with that chance, but what the yellow takes off it in full, so he was called in for no fuel and no tyres.
    /// </summary>
    [Theory]
    [InlineData(27, 26)]
    [InlineData(26, 27)]
    public void Under_yellow_nobody_comes_in_for_nothing(int likely, int other)
    {
        foreach (var chance in (float[])[0.1f, 0.25f, 0.5f, 0.75f, 0.9f])
            Assert.Empty(_brain.Solve(At(25, 27, 14) with { Yellow = true, Yellows = 1, Lengths = [new RaceLength(likely, chance), new RaceLength(other, 1 - chance)] }).Plan!.Stops);
        var random = new Random(3);
        for (var i = 0; i < 150; i++)
        {
            var (lap, left) = (random.Next(2, 40), random.Next(1, 14));
            var input = At(lap, lap + left, random.Next(1, 30)) with
            {
                Yellow = true, Yellows = random.Next(3), TyreAge = random.Next(30), IsChanging = random.Next(4) == 0,
                Lengths = [.. new[] { left, left - 1, left + 1 }.Where(static laps => laps >= 0).OrderBy(_ => random.Next()).Select((laps, at) => new RaceLength(lap + laps, at == 0 ? 0.6f : 0.2f))],
            };
            Assert.DoesNotContain(_brain.Solve(input).Plan!.Stops, stop => stop is { Fuel: <= 0, Tyres: TyreMark.Unknown });
        }
    }

    [Fact]
    public void Yellows_are_worth_something_only_where_they_can_come()
    {
        var input = At(11, 50, 20);
        var (never, often) = (_brain.Solve(input), _brain.Solve(input with { Yellows = 1.5f }));
        Assert.DoesNotContain(never.Options, option => option.Hinge.Kind == HingeKind.CautionWithinLaps);
        // Whoever still has his stop to come wins when one comes: he waits as long as he can.
        Assert.True(often.Plan!.Stops[0].Lap >= never.Plan!.Stops[0].Lap);
        Assert.Equal(30, often.Plan.Stops[0].Lap);
    }

    /// <summary>Behind the safety car the field closes up: "Box this lap. Clean air." was reckoned as if everybody went on racing, and he came out in a queue. The place is all that can be said.</summary>
    [Fact]
    public void Under_yellow_nobody_promises_clean_air_after_the_stop()
    {
        var input = At(20, 45, 11) with { ExitAfterLine = true, Cars = [Rival(1, 90, 100) with { Laps = 18, Share = 0.7f, NextStop = 30 }, Rival(2, 0, 100) with { Laps = 18, Share = 0, NextStop = 30 }] };
        var (green, yellow) = (_brain.Solve(input).Rejoin[0], _brain.Solve(input with { Yellow = true, Yellows = 1 }).Rejoin[0]);
        Assert.True(green is { ClassPosition: 2, TrafficCost: < 0.5f, GapAhead: > 20, CarAhead: 1 }, $"{green}");
        Assert.True(yellow is { ClassPosition: 2, TrafficCost: float.NaN, GapAhead: float.NaN, GapBehind: float.NaN, CarAhead: -1, CarBehind: -1, Trust: Trust.Estimated }, $"{yellow}");
        // As cheap as the strategist himself reckons with.
        Assert.InRange(yellow.PitLoss / green.PitLoss, 0.4f, 0.5f);
    }

    /// <summary>
    /// "Box next lap" was the word on every lap of a yellow: a lap later there might have come another yellow, and that made each stop two seconds dearer than the one a lap after it.
    /// Who believed it came in when the race was green again. Only behind a closed lane is the next lap the first one.
    /// </summary>
    [Fact]
    public void Under_yellow_a_stop_is_not_put_off_from_lap_to_lap()
    {
        var random = new Random(7);
        var stops = 0;
        for (var i = 0; i < 100; i++)
        {
            // One full tank is enough from here on: else a lap more can save him a second stop.
            var (lap, left) = (random.Next(2, 40), random.Next(5, 29));
            var input = At(lap, lap + left, random.Next(3, 29)) with { Yellow = true, Yellows = 0.5f + random.NextSingle(), TyreAge = random.Next(30) };
            // Without a plan, and when he was told "next lap" a lap ago.
            foreach (var standing in (PlannedStop[]?[])[null, [new PlannedStop(lap, 40, float.NaN, 'D')]])
            {
                if (_brain.Solve(input with { Standing = standing }).Plan!.Stops is not [var open, ..]) continue;
                var closed = _brain.Solve(input with { Standing = standing, Closed = true }).Plan!.Stops[0];
                Assert.True(open.Lap == lap && closed.Lap == lap + 1, $"lap {lap} of {lap + left}, {input.Fuel.Level} L, tyres {input.TyreAge}, told before {standing is not null}: {open.Lap}, behind a closed lane {closed.Lap}");
                stops++;
            }
        }
        Assert.True(stops > 100, $"{stops}");
    }

    /// <summary>And the window closes with the yellow: beside "box next lap" the panel said "any lap 12 to 22, they all cost the same".</summary>
    [Fact]
    public void Under_a_yellow_a_stop_is_cheap_and_comes_at_once()
    {
        var input = At(20, 50, 11);
        var (green, yellow) = (_brain.Solve(input), _brain.Solve(input with { Yellow = true, Yellows = 1 }));
        Assert.InRange(yellow.Plan!.Stops[0].Lap, 20, 21);
        Assert.True(green.Window.Last > 25, $"window {green.Window}");
        Assert.Equal(21, yellow.Window.Last);
    }

    [Fact]
    public void Under_a_yellow_nobody_comes_in_for_nothing()
    {
        // The tank lasts to the flag, the tyres are ten laps old.
        var answer = _brain.Solve(At(30, 50, 25) with { Yellow = true, Yellows = 1, TyreAge = 10, IsChanging = true });
        Assert.Empty(answer.Plan!.Stops);
        Assert.All(answer.Options, option => Assert.All(option.Stops, stop => Assert.True(stop.Fuel > 0 || stop.Tyres != TyreMark.Unknown)));
    }

    /// <summary>Whether it rains he sees himself. Until then the stop that a dry race needs is the plan, or none.</summary>
    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.6f)]
    public void Rain_that_may_come_brings_nobody_in_for_new_dry_tyres(float chance)
    {
        Assert.Empty(_brain.Solve(At(20, 40, 25) with { Rain = new RainAhead(chance, 5, 15) }).Plan!.Stops);
        // When he has to stop anyway he waits as long as the tank lasts: then he knows more.
        var stop = Assert.Single(_brain.Solve(At(20, 60, 12) with { Rain = new RainAhead(chance, 5, 15) }).Plan!.Stops);
        Assert.InRange(stop.Lap, 30, 31);
    }

    [Fact]
    public void Who_has_no_dry_set_left_still_gets_wet_tyres()
    {
        // Ten seconds a lap: the rain has begun.
        var answer = _brain.Solve(At(21, 60, 12) with { Gain = 10, Sets = 0 });
        Assert.Equal('W', answer.Plan!.Stops[0].Tyres);
        Assert.DoesNotContain(answer.Options, option => option.Stops.Any(stop => stop.Tyres == 'D'));
        Assert.All(_brain.Solve(At(21, 60, 12) with { Sets = 0, Fade = 0.2f }).Plan!.Stops, stop => Assert.Equal(TyreMark.Unknown, stop.Tyres));
    }

    [Fact]
    public void What_a_plan_costs_does_not_depend_on_how_many_lengths_are_left_out()
    {
        var input = At(11, 50, 20);
        var (all, most) = (_brain.Solve(input), _brain.Solve(input with { Lengths = [new(50, 0.85f)] }));
        Assert.Equal(all.Options.Select(option => option.Cost), most.Options.Select(option => option.Cost));
    }

    [Fact]
    public void A_stop_waits_for_rain_that_comes_soon()
    {
        var dry = At(16, 60, 14);
        var rain = dry with { Rain = new RainAhead(0.8f, 9, 11) };
        var answer = _brain.Solve(rain);
        Assert.True(answer.Plan!.Stops[0].Lap >= 25, $"L{answer.Plan.Stops[0].Lap}");
        Assert.Equal('W', answer.Plan.Stops[0].Tyres);
        Assert.NotEqual('W', _brain.Solve(dry).Plan!.Stops[0].Tyres);
    }

    /// <summary>In a real race the leader was told "you come out P six" and came out first: the five behind him had to stop on the same lap, their tanks were empty.</summary>
    [Theory]
    [InlineData(0.6f, 1)]
    [InlineData(1.6f, 2)]     // he can still do a lap, and nobody knows whether he will
    [InlineData(float.NaN, 2)]
    public void Who_has_to_stop_on_the_same_lap_is_not_in_front_afterwards(float last, int place)
    {
        var behind = Rival(7, -10, 100) with { Laps = 13, Share = 0.4f, NextStop = 0.6f, Doubt = 2.5f, LastStop = last };
        var answer = _brain.Solve(At(14, 23, 1) with { Share = 0.5f, Cars = [behind] });
        Assert.Equal(14, answer.Plan!.Stops[0].Lap);
        Assert.Equal(place, answer.Rejoin[0].ClassPosition);
    }

    /// <summary>
    /// In the recorded three hour race the driver was to save fuel and fill up once, 87 litres. Where he comes back was worked out for the 43 litres of a plan with
    /// a stop more, which needs no saving: 20 seconds and some places too good.
    /// </summary>
    [Theory]
    [InlineData(91, 1)]     // with 4% less a lap one tank is enough for the rest
    [InlineData(100, 2)]    // and here he drives as he likes
    public void Where_a_stop_leads_to_is_told_for_the_stop_that_is_planned(int laps, int stops)
    {
        var answer = _brain.Solve(At(60, laps, 1.5f) with { Cars = [Rival(7, -10, 100)] });
        Assert.Equal((stops, stops == 1), (answer.Plan!.Stops.Count, answer.Plan.Save > 0));
        Assert.Equal(answer.StopSeconds[0], answer.Rejoin[answer.Plan.Stops[0].Lap - 60].PitLoss, 0.1f);
    }

    /// <summary>In a recorded race that needed no stop one would have cost 33 s, and from the moment on in which its length was certain 52 s: with a tank that holds all that is left the crew had nothing to do but change the tyres.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(0.95f)]
    public void A_stop_that_nobody_needs_costs_the_way_through_the_lane(float sure)
    {
        var answer = _brain.Solve(At(8, 20, 25) with { Lengths = [new(20, sure), new(21, 1 - sure)], Cars = [Rival(7, -10, 100)] });
        Assert.Empty(answer.Plan!.Stops);
        Assert.InRange(answer.Rejoin[0].PitLoss, 31, 34);
    }

    [Theory]
    [InlineData(10, float.NaN)]     // it closes in 18 laps: too early to talk about it
    [InlineData(15, 0.032f)]
    [InlineData(20, 0.042f)]
    [InlineData(28, 0.063f)]
    [InlineData(31, float.NaN)]     // more than 8% a lap: that door is closed
    public void The_door_to_one_stop_less_shows_what_it_asks_for(int lap, float share)
    {
        // The tank is three quarters of a lap short, whatever the lap: the fewer laps are left, the more each of them has to give.
        var door = _brain.Solve(At(lap, 38, 38 - lap + 1 - 0.75f)).Doors.FirstOrDefault(door => door.Kind == DoorKind.SkipAStop);
        if (float.IsNaN(share)) Assert.Equal(default, door);
        else
        {
            Assert.Equal(share, door.Need, 0.006f);
            Assert.True(door.Worth > 20 && door.LastLap >= lap);
        }
    }

    [Fact]
    public void Tyres_are_free_while_the_fuel_takes_longer()
    {
        var input = At(11, 60, 20);
        Assert.Equal(0, _brain.Solve(input).FreeTyres);
        Assert.Equal(4, _brain.Solve(input with { Crew = input.Crew with { TyresBesideFuel = true } }).FreeTyres);
    }

    [Fact]
    public void A_letter_stays_with_its_idea()
    {
        var agreed = _brain.Solve(At(1, 65, 30) with { IsAhead = true });
        Assert.Equal('A', agreed.Letters[0].Letter);
        Assert.Same(agreed.Plan, agreed.Letters[0].Plan);
        var plans = agreed.Letters.Select(letter => new AgreedPlan(letter.Letter, StrategyBrain.KindsOf(letter.Plan))).ToArray();
        // Ten laps later the laps have moved, one of the stops is made: A is still the plan with as many stops in all.
        var made = new PlannedStop(24, 80, float.NaN, 'D');
        var later = _brain.Solve(At(34, 65, 20) with { Agreed = plans, Made = [made] });
        Assert.Equal('A', StrategyDesk.LetterOf(later.Plan!, later.Letters, made: 1));
        Assert.Equal(made, later.Letters[0].Plan.Stops[0]);
        Assert.Equal(agreed.Plan!.Stops.Count, later.Letters[0].Plan.Stops.Count);
    }

    // ---- push, hold or save ----

    /// <summary>The word after some laps with these rivals.</summary>
    private PaceGoal After(int laps, StrategyInput input)
    {
        for (var lap = 0; lap < laps; lap++)
        {
            var answer = _brain.Solve(input);
            input = input with { Lap = input.Lap + 1, Fuel = input.Fuel with { Level = input.Fuel.Level - 3 }, Goal = answer.Goal, Wish = answer.Wish };
        }
        return input.Goal;
    }

    [Fact]
    public void Somebody_faster_right_behind_means_push_and_free_space_means_hold()
    {
        var input = At(30, 58, 29) with { GoalPossible = true };
        var push = After(2, input with { Cars = [Rival(7, -3, 99.5f)], Goal = PaceGoal.None with { Kind = GoalKind.Hold, SinceLap = 20 } });
        Assert.Equal((GoalKind.Push, GoalReason.CarBehindIsAThreat, 7), (push.Kind, push.Reason, push.Car));
        var hold = After(2, input with { Cars = [Rival(7, -30, 100), Rival(8, 30, 100)] });
        Assert.Equal((GoalKind.Hold, GoalReason.NobodyNear), (hold.Kind, hold.Reason));
        Assert.Equal((30, 30), (hold.Ahead, hold.Behind));
    }

    /// <summary>In a recorded race he heard "hold this pace, you have room both ways" while somebody won two seconds on every lap, and lost the place eight laps later.</summary>
    [Theory]
    [InlineData(-40, 100, true)]
    [InlineData(-40, 98.4f, false)]
    [InlineData(-60, 98.4f, true)]      // he does not get there before the flag
    public void There_is_no_room_when_somebody_will_be_there_before_the_flag(float net, float pace, bool hasRoom)
    {
        var goal = After(2, At(30, 58, 29) with { GoalPossible = true, Cars = [Rival(7, net, pace), Rival(8, 60, 100)] });
        Assert.Equal(hasRoom ? GoalKind.Hold : GoalKind.None, goal.Kind);
    }

    /// <summary>Whoever wins two seconds on every lap is not held up by a driver who pushes: that is no reason to risk anything.</summary>
    [Fact]
    public void Nobody_is_told_to_push_against_a_car_that_is_much_faster()
    {
        var input = At(30, 58, 29) with { GoalPossible = true };
        Assert.Equal(GoalKind.Push, After(2, input with { Cars = [Rival(7, -8, 99.2f)] }).Kind);
        Assert.Equal(GoalKind.None, After(2, input with { Cars = [Rival(7, -8, 98)] }).Kind);
    }

    [Fact]
    public void A_word_does_not_change_for_one_lap()
    {
        var input = At(30, 58, 29) with { GoalPossible = true, Cars = [Rival(7, -30, 100)], Goal = PaceGoal.None with { Kind = GoalKind.Hold, SinceLap = 20 } };
        // His stop has cost less than expected for a moment: a chance of one in seven to lose the place.
        var near = _brain.Solve(input with { Cars = [Rival(7, -6, 100)] });
        Assert.Equal(GoalKind.Hold, near.Goal.Kind);
        Assert.Equal(GoalKind.Push, _brain.Solve(input with { Lap = 31, Cars = [Rival(7, -6, 100)], Goal = near.Goal, Wish = near.Wish }).Goal.Kind);
    }

    [Fact]
    public void Saving_is_asked_for_only_when_it_wins_something()
    {
        var save = After(2, At(11, 38, 27.5f) with { GoalPossible = true, Cars = [Rival(7, -60, 100)] });
        Assert.Equal((GoalKind.Save, GoalReason.SavingReachesTheFlag), (save.Kind, save.Reason));
        Assert.InRange(save.Amount, 0.02f, 0.12f);
        // Also in a sprint, and long before anybody knows how hard the others can push. Nobody else has to know, only the tank.
        var sprint = _brain.Solve(At(11, 38, 27.5f)).Goal;
        Assert.Equal((GoalKind.Save, GoalReason.SavingReachesTheFlag), (sprint.Kind, sprint.Reason));
        Assert.Equal(PaceGoal.None, _brain.Solve(At(4, 31, 27.5f)).Goal);
        Assert.Equal(PaceGoal.None, _brain.Solve(At(11, 38, 27.5f) with { Yellow = true }).Goal);
        // For whom saving is so dear that a stop costs less, there is nothing to save.
        Assert.NotEqual(GoalKind.Save, After(2, At(11, 38, 26.5f) with { GoalPossible = true, Cars = [Rival(7, -60, 100)], SavingPrice = 30 }).Kind);
    }

    [Fact]
    public void Nothing_is_said_about_the_pace_while_nobody_can_know() => Assert.Equal(PaceGoal.None, After(2, At(5, 58, 29) with { Cars = [Rival(7, -3, 99.5f)] }));
}
