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

    private static StrategyCar Rival(int car, float net, float pace) => new(car, 3, 40, 0.5f, 0.03f, pace, 0, float.NaN, 2, 50, net);

    [Fact]
    public void Without_a_need_to_stop_there_is_no_stop()
    {
        var answer = _brain.Solve(At(11, 38, 29));
        Assert.Empty(answer.Plan!.Stops);
        Assert.Equal((0, 0), answer.Window);
        Assert.Equal((0f, 0f), (answer.Plan.Save, answer.LitreWorth));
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

    [Fact]
    public void The_same_input_gives_the_same_answer_also_when_it_was_stored()
    {
        var input = At(21, 97, 11) with { Lengths = [new(97, 0.6f), new(98, 0.4f)], Cars = [Rival(4, 12, 100.2f), Rival(5, -8, 99.7f)], Prices = [new ClassPrice(1, [0.3f, float.NaN])], GoalPossible = true };
        var stored = JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(input, StrategyJson.Default.StrategyInput), StrategyJson.Default.StrategyInput)!;
        var (first, again) = (new StrategyBrain().Solve(input), _brain.Solve(stored));
        Assert.Equal(first.Plan!.Stops, again.Plan!.Stops);
        Assert.Equal((first.Window, first.Goal, first.LitreWorth), (again.Window, again.Goal, again.LitreWorth));
        Assert.Equal(first.PlaceChances, again.PlaceChances);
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

    [Fact]
    public void Under_a_yellow_a_stop_is_cheap_and_comes_at_once() =>
        Assert.InRange(_brain.Solve(At(20, 50, 11) with { Yellow = true, Yellows = 1 }).Plan!.Stops[0].Lap, 20, 21);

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

    [Theory]
    [InlineData(10, float.NaN)]     // it closes in 18 laps: too early to talk about it
    [InlineData(15, 0.032f)]
    [InlineData(20, 0.042f)]
    [InlineData(28, 0.07f)]
    [InlineData(30, float.NaN)]     // more than 8% a lap: that door is closed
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
    public void A_litre_is_worth_a_stop_when_it_saves_one_and_little_when_the_stop_comes_anyway()
    {
        // Half a lap short of the flag, or far from it.
        Assert.True(_brain.Solve(At(11, 38, 27.5f)).LitreWorth > 5);
        Assert.InRange(_brain.Solve(At(11, 55, 20)).LitreWorth, 0.3f, 0.6f);
        // Four tyres take longer than the fuel, and the crew does both at once: nothing to win.
        var together = At(11, 42, 20);
        Assert.Equal(0, _brain.Solve(together with { Crew = together.Crew with { TyresBesideFuel = true }, Fade = 0.2f }).LitreWorth);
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
        // For whom saving is so dear that a stop costs less, there is nothing to save.
        Assert.NotEqual(GoalKind.Save, After(2, At(11, 38, 26.5f) with { GoalPossible = true, Cars = [Rival(7, -60, 100)], SavingPrice = 30 }).Kind);
    }

    [Fact]
    public void Nothing_is_said_about_the_pace_while_nobody_can_know() => Assert.Equal(PaceGoal.None, After(2, At(5, 58, 29) with { Cars = [Rival(7, -3, 99.5f)] }));
}
