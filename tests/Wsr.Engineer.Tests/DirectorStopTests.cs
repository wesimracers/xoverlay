using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>The stop: when to come in, what to set, every word in the lane, and whether the fuel lasts.</summary>
public sealed class DirectorStopTests
{
    /// <summary>He starts with little fuel and has to come in soon: on this lap his tank is empty.</summary>
    private static readonly DemoScript Short = DirectorRace.Calm with { FuelAtStart = 0.22f };

    private static bool InLane(DirectorRace race) => race.Race.Pits[race.Race.Me].InLane;

    [Fact]
    public void The_call_to_the_box_comes_once_and_once_more_when_he_does_not_answer()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1));
        Assert.True(race.Until(() => race.Times("box.now") == 2), race.Story());
        // Shortly before the pits, but not when it is too late.
        Assert.InRange(race.Race.Frame.PlayerCar.LapFraction, 0.7f, 0.92f);
        race.Run(30);
        Assert.Equal(2, race.Times("box.now"));
    }

    [Theory]
    [InlineData(true, "confirm")]
    [InlineData(false, "copy")]
    public void Whoever_has_touched_the_button_is_not_told_again(bool supported, string meaning)
    {
        // Where there is nothing to confirm on the card a touch means "copy", else it means both.
        var race = new DirectorRace();
        race.Desk.Supported = supported;
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1));
        race.Run(1.5);
        Assert.Equal(meaning, race.Director.Tap);
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Talk), race.Race, tapped: true));
        race.To(6, 0.02f);
        Assert.Equal(1, race.Times("box.now"));
    }

    [Fact]
    public void Whoever_stays_out_twice_knows_what_he_is_doing()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        for (var lap = 5; lap < 9; lap++) race.Stops(lap).To(lap + 1, 0.02f);
        Assert.InRange(race.Times("box.now"), 2, 4);
        Assert.DoesNotContain(race.Director.Calls.All, remark => remark is { Call: "box.now", Lap: > 6 });
    }

    [Fact]
    public void Another_plan_while_he_is_told_to_come_in_is_a_change_of_plan()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1));
        race.Stops(9);
        Assert.True(race.Until(() => race.Times("box.changed") == 1), race.Story());
        Assert.Equal("Change of plan. Stay out.", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void An_empty_tank_is_called_in_whatever_the_plan_says_but_never_on_the_last_lap()
    {
        var race = new DirectorRace(Short).Stops(20);
        Assert.True(race.Until(() => race.Times("box.empty") == 1, 900, 0.1), race.Story());
        Assert.Equal("Fuel for this lap only. Box.", race.Line.Heard[^1].Text);
        // He was right: at the next line there is less than a lap in the tank.
        var lap = race.Race.Frame.PlayerCar.Lap;
        Assert.InRange(race.Truth.Fuel(race.Race.Me) / race.Race.Fuel.PerLap, 0, 2 - race.Race.Frame.PlayerCar.LapFraction);

        var last = new DirectorRace(Short with { RaceSeconds = 0, RaceLaps = lap }) { Plan = new StopOption() };
        last.Until(() => last.Race.Frame.PlayerCar.LapsCompleted >= lap, 1200);
        Assert.DoesNotContain("box.empty", last.Said);
    }

    [Fact]
    public void Three_two_one_at_the_box_and_go_when_the_work_is_done()
    {
        var race = new DirectorRace(Short).Stops(5);
        race.Until(() => InLane(race), 900);
        race.Plan = new StopOption();
        var steps = new List<(StopStep Step, double At)>();
        race.Then = state =>
        {
            if (steps.Count == 0 || steps[^1].Step != state.Pits.Mine.Step) steps.Add((state.Pits.Mine.Step, state.Now));
        };
        var before = race.Line.Heard.Count;
        Assert.True(race.Until(() => race.Times("stop.go") == 1, 120, 0.05), race.Story());
        Assert.Equal(["Three.", "Two.", "One.", "Go, go, go."], race.Line.Heard.Skip(before).Where(heard => heard.Call.Name.StartsWith("stop.", StringComparison.Ordinal)).Select(heard => heard.Text));
        // The sound needs a quarter of a second, he not more than a frame.
        Assert.InRange(race.Line.Heard[^1].From - steps.First(step => step.Step == StopStep.Go).At, 0, 0.35);
        Assert.True(race.Until(() => race.Times("stop.out") == 1, 60), race.Story());
    }

    [Theory]
    [InlineData(0, "^Out in P [a-z]+\\.")]
    [InlineData(1, "^Out in P [a-z]+(, net P one|, but P one once everybody has stopped)\\.$")]
    public void Back_on_the_track_he_hears_his_place_and_what_it_is_worth(int net, string words)
    {
        var race = new DirectorRace(Short).Stops(5);
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.NetPosition), net);
        race.Until(() => InLane(race), 900);
        race.Plan = new StopOption();
        Assert.True(race.Until(() => race.Times("stop.out") == 1, 200), race.Story());
        Assert.Matches(words, race.Line.Heard.Last(heard => heard.Call.Name == "stop.out").Text);
    }

    [Fact]
    public void A_late_launch_is_told_on_the_next_straight()
    {
        var race = new DirectorRace(Short with { Plants = [new(PlantKind.LateLaunch, 0, 3600, Car: DirectorRace.Calm.Player, Strength: 8)] }).Stops(5);
        race.Until(() => InLane(race), 900);
        race.Plan = new StopOption();
        Assert.True(race.Until(() => race.Times("stop.review") == 1, 200), race.Story());
        Assert.Matches("^You lost (seven|eight|nine) seconds waiting at the box", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void A_penalty_is_told_reminded_and_done_and_its_stop_stays_silent()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Plants = [new(PlantKind.Penalty, 300, 330, Car: DirectorRace.Calm.Player, Place: (float)PenaltyReason.PitSpeeding)] });
        Assert.True(race.Until(() => race.Times("penalty.served") == 1, 900), race.Story());
        Assert.Equal("penalty.given", race.Said.First());
        Assert.DoesNotContain(race.Said, call => call.StartsWith("stop.", StringComparison.Ordinal));
    }

    [Fact]
    public void The_letter_stays_with_its_idea_after_a_stop()
    {
        StopOption one = new() { Stops = [new PlannedStop(20, 40, float.NaN, 'D')] }, two = new() { Stops = [new PlannedStop(5, 40, float.NaN, 'D'), new PlannedStop(20, 40, float.NaN, 'D')] };
        var race = new DirectorRace(Short) { Plan = two };
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', two), ('B', one) });
        race.Until(() => InLane(race), 900);
        // One of two stops is made, one is left: that is still plan A.
        race.Plan = one;
        race.Until(() => !InLane(race), 200);
        race.Run(300);
        Assert.DoesNotContain("plan.letter", race.Said);
        // No other stop at all: that is plan B.
        race.Plan = new StopOption();
        race.Run(300);
        Assert.Equal("Plan B.", Assert.Single(race.Line.Heard, heard => heard.Call.Name == "plan.letter").Text);
    }

    [Fact]
    public void No_more_stops_is_a_new_plan()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Stops(12);
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', new StopOption { Stops = [new PlannedStop(12, 40, float.NaN, 'D'), new PlannedStop(20, 40, float.NaN, 'D')] }) });
        race.Run(20);
        race.Plan = new StopOption();
        race.Run(300);
        Assert.Equal("New plan. No more stops.", race.Line.Heard[0].Text);
    }

    // ---- the card with the settings ----

    [Fact]
    public void The_settings_are_put_on_the_card_a_lap_before_and_set_with_one_touch()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Stops(6);
        race.Run(20);
        Assert.Equal(0, race.Desk.Proposed);
        race.To(5, 0.02f);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1), race.Story());
        Assert.Equal((40f, PitService.AllTyres | PitService.Fuel), (race.Desk.Proposal!.Order.FuelLitres, race.Desk.Proposal.Order.Services));
        race.Run(2);
        Assert.Equal("confirm", race.Director.Tap);
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Talk), race.Race, tapped: true));
        Assert.Equal(PitDeskState.Set, race.Desk.State);
        Assert.True(race.Until(() => race.Times("pit.set") == 1, 20), race.Story());
        Assert.Equal("Pit stop is set, forty litres.", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void A_stop_is_never_confirmed_while_he_brakes()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        race.Run(2);
        race.Game = frame => frame.Player.Brake = 0.8f;
        race.Run(0.2);
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Talk), race.Race, tapped: true));
        Assert.Equal(PitDeskState.Waiting, race.Desk.State);
    }

    [Fact]
    public void Whoever_says_no_is_not_asked_again_for_this_stop()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Dismiss), race.Race));
        var proposed = race.Desk.Proposed;
        race.Run(60);
        Assert.Equal((proposed, 1), (race.Desk.Proposed, race.Times("pit.ask")));
    }

    [Fact]
    public void Where_the_game_takes_no_orders_he_hears_the_numbers()
    {
        var race = new DirectorRace();
        race.Desk.Supported = false;
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.tell") == 1), race.Story());
        Assert.Equal(("Forty litres and slicks.", 0), (race.Line.Heard[^1].Text, race.Desk.Proposed));
    }

    // ---- does it last ----

    /// <summary>What the fuel plan and the forecast of the last lap say.</summary>
    private static Action<RaceState> Fuel(float margin, int laps, int atMost) => race =>
    {
        if (race.Me < 0) return;
        var gone = race.Frame.PlayerCar.LapsCompleted + race.Frame.PlayerCar.LapFraction;
        Planted.Set(race.Fuel, nameof(ResourcePlan.Margin), margin);
        Planted.Set(race.Fuel, nameof(ResourcePlan.LapsLeft), atMost - gone + margin);
        Planted.Set(race.Fuel, nameof(ResourcePlan.LapsKnown), 5);
        Planted.Set(race.Fuel, nameof(ResourcePlan.Noise), 0.02f);
        Planted.Set(race.Finish, nameof(RaceFinish.LapsTotal), laps);
        Planted.Set(race.Finish, nameof(RaceFinish.LapsTotalSafe), atMost);
        Planted.Set(race.Finish, nameof(RaceFinish.LapsToGo), laps - gone);
    };

    [Theory]
    [InlineData(-0.8f, 20, 20, "fuel.short")]
    [InlineData(-0.8f, 19, 20, "fuel.tight")]
    [InlineData(-0.2f, 20, 20, "")]
    // Two percent on every lap: there is time, and until then it gets clearer how long the race is.
    [InlineData(-0.8f, 45, 46, "")]
    [InlineData(1.5f, 20, 20, "")]
    public void A_number_is_told_only_when_the_length_of_the_race_is_sure(float margin, int laps, int atMost, string call)
    {
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(5, 0.05f);
        race.Modules = Fuel(margin, laps, atMost);
        race.Run(330);
        Assert.Equal(call.Length > 0 ? [call] : [], race.Said);
    }

    [Fact]
    public void A_forecast_that_jumps_for_a_moment_is_no_news_and_good_news_come_only_as_an_answer()
    {
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(5, 0.05f);
        var (fine, tooLittle) = (Fuel(0.7f, 20, 20), Fuel(-0.9f, 20, 20));
        race.Modules = state => (state.Now % 60 < 25 ? tooLittle : fine)(state);
        race.Run(300);
        Assert.Empty(race.Said);
        race.Modules = tooLittle;
        Assert.True(race.Until(() => race.Times("fuel.short") == 1), race.Story());
        race.Modules = fine;
        Assert.True(race.Until(() => race.Times("fuel.good") == 1), race.Story());
        race.Run(200);
        Assert.Equal(["fuel.short", "fuel.good"], race.Said);
    }

    [Fact]
    public void Nobody_is_told_to_save_fuel_twice()
    {
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(5, 0.05f);
        race.Modules = Fuel(-0.8f, 20, 20);
        race.Goal = new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 9, 9, 0.1f, 5);
        race.Run(400);
        Assert.Equal(["goal.save"], race.Said);
    }
}
