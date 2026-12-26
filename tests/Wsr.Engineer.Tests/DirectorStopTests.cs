using System.Reflection;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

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
        Assert.InRange(race.Race.Frame.PlayerCar.LapFraction, 0.65f, 0.92f);
        race.Run(30);
        Assert.Equal(2, race.Times("box.now"));
    }

    /// <summary>The strategist looks again while he is saying "Box this lap. Box.", and now the lane leads into clean air: that is no reason to call him in twice within two seconds.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void While_he_says_it_the_call_to_the_box_gets_no_other_words(bool isCleanFirst)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        var isClean = isCleanFirst;
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Rejoin), (RejoinForecast[])[RejoinForecast.Unknown with { ClassPosition = 4, TrafficCost = isClean ? 0 : 3, Trust = Trust.Estimated }]);
        var (first, second) = isCleanFirst ? ("box.clean-air", "box.now") : ("box.now", "box.clean-air");
        Assert.True(race.Until(() => race.Times("pit.ask") == 1), race.Story());
        race.Run(1);
        race.Then = _ => isClean = race.Line.State == LineState.Speaking ? !isCleanFirst : isClean;
        Assert.True(race.Until(() => race.Times(first) == 1), race.Story());
        race.Run(8);
        Assert.False(race.Director.Calls.All.Any(remark => remark.Call == second), race.Story());
    }

    /// <summary>When the plan changes two seconds before the line he would hear "Next lap. Box next lap." while he crosses it, and nobody could tell which one is meant.</summary>
    [Theory]
    [InlineData(0.9f, Fate.Said)]
    [InlineData(0.98f, Fate.HeldBack)]
    public void The_next_lap_is_announced_before_the_line_or_not_at_all(float planFrom, Fate fate)
    {
        var race = new DirectorRace();
        race.To(5, planFrom);
        race.Stops(6);
        race.To(6, 0.02f);
        Assert.True(race.Director.Calls.All.Single(remark => remark.Call == "box.next").Fate == fate, race.Story());
    }

    /// <summary>In nearly every recorded stop the second call came while he braked for the pit entry. With an empty tank he still hears it, but before he brakes or when he is off the brake again.</summary>
    [Theory]
    [InlineData(false, 1, 1)]
    [InlineData(true, 1, 1)]
    [InlineData(true, 0.88f, 2)]
    public void The_second_call_to_the_box_does_not_talk_into_his_braking(bool isEmpty, float brakesUntil, int times)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        if (isEmpty)
            race.Modules = state =>
            {
                Planted.Set(state.Fuel, nameof(ResourcePlan.Level), state.Fuel.PerLap * (1.2f - state.Frame.PlayerCar.LapFraction));
                Planted.Set(state.Fuel, nameof(ResourcePlan.LapsLeft), 1.2f - state.Frame.PlayerCar.LapFraction);
            };
        var call = isEmpty ? "box.empty" : "box.now";
        Assert.True(race.Until(() => race.Times(call) == 1), race.Story());
        race.Run(3);
        race.Game = frame => frame.Player.Brake = frame.PlayerCar.LapFraction < brakesUntil ? 0.6f : 0;
        race.To(6, 0.02f, 0.1);
        Assert.True(times == race.Times(call), race.Story());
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

    /// <summary>"Next lap. Box next lap." And half a minute later "Box this lap", as if he had never said the other.</summary>
    [Fact]
    public void Whoever_was_told_a_later_lap_hears_that_the_plan_has_changed()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("box.next") == 1), race.Story());
        race.Run(3);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.sooner") == 1), race.Story());
        Assert.Equal("Change of plan. Box this lap.", race.Line.Heard[^1].Text);
        // The second time he only has to hear it.
        Assert.True(race.Until(() => race.Times("box.now") == 1), race.Story());
        // On the lap he was told there is no change.
        race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("box.next") == 1), race.Story());
        Assert.True(race.Until(() => race.Times("box.now") == 1), race.Story());
        Assert.Equal(0, race.Times("box.sooner"));
    }

    /// <summary>"I'm staying out." "I don't know that." And then "Box this lap" once more.</summary>
    [Theory]
    [InlineData("I'm staying out", Language.English)]
    [InlineData("one more lap", Language.English)]
    [InlineData("not now", Language.English)]
    [InlineData("vou ficar na pista", Language.Brazil)]
    [InlineData("mais uma volta", Language.Brazil)]
    [InlineData("agora não", Language.Portugal)]
    [InlineData("una vuelta más", Language.Spain)]
    [InlineData("me quedo en pista", Language.LatinAmerica)]
    public void Whoever_says_that_he_stays_out_hears_copy_and_no_second_call(string said, Language language)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1), race.Story());
        race.Director.CanThink = true;
        Assert.True(race.Director.Handle(Hearing.Understand(said, language), race.Race));
        race.To(6, 0.02f);
        Assert.Equal((1, 1), (race.Times("box.now"), race.Times("radio.copy")));
        Assert.DoesNotContain("radio.quiet", race.Said);
    }

    [Fact]
    public void With_an_empty_tank_staying_out_is_not_agreed_to()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        race.Modules = state =>
        {
            Planted.Set(state.Fuel, nameof(ResourcePlan.Level), state.Fuel.PerLap * (1.2f - state.Frame.PlayerCar.LapFraction));
            Planted.Set(state.Fuel, nameof(ResourcePlan.LapsLeft), 1.2f - state.Frame.PlayerCar.LapFraction);
        };
        Assert.True(race.Until(() => race.Times("box.empty") == 1), race.Story());
        Assert.True(race.Director.Handle(Hearing.Understand("one more lap", Language.English), race.Race));
        race.Run(6);
        Assert.Equal(2, race.Times("box.empty"));
        Assert.DoesNotContain("radio.copy", race.Said);
    }

    /// <summary>His yes is as good as his button, but only to this question and only within ten seconds. A "no" is a no.</summary>
    [Theory]
    [InlineData("Confirm", 0, true, "pit.set")]
    [InlineData("Yes", 0, true, "pit.set")]
    [InlineData("Yes", 12, false, "pit.ask")]
    [InlineData("Yes", 25, false, "pit.ask")]
    [InlineData("Confirm", 25, false, "pit.ask")]
    [InlineData("No", 0, false, "radio.copy")]
    public void A_yes_to_his_proposal_for_the_stop_sets_it_and_a_late_one_brings_the_question_back(string said, double seconds, bool isSent, string answer)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Said.LastOrDefault() == "pit.ask"), race.Story());
        race.Run(seconds + 0.1);
        var heard = race.Line.Heard.Count;
        Assert.True(race.Director.Handle(Hearing.Understand(said, Language.English), race.Race));
        Assert.Equal(isSent, race.Desk.State == PitDeskState.Set);
        Assert.True(race.Until(() => race.Line.Heard.Count > heard && race.Line.State == LineState.Silent, 25), race.Story());
        Assert.Equal((answer, answer == "pit.ask"), (race.Line.Heard[heard].Call.Name, race.Desk.State == PitDeskState.Waiting));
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

        // In two recorded races he was called in one lap before the end. He stayed out and finished with 0.3 and 0.4 litres, but wanted to have half a litre left.
        var few = new DirectorRace(Short with { RaceSeconds = 0, RaceLaps = lap }) { Plan = new StopOption() };
        few.Race.Settings = new RaceSettings { FuelReserve = 5 };
        few.Until(() => few.Race.Frame.PlayerCar.LapsCompleted >= lap, 1200);
        Assert.DoesNotContain(few.Said, call => call.StartsWith("box.", StringComparison.Ordinal));
    }

    /// <summary>In a recorded race he was called in one lap before the last with a tenth too little in the tank, for a litre. He lifted a little and came home.</summary>
    [Theory]
    [InlineData(0.9f, false)]
    [InlineData(0.8f, true)]
    public void Who_can_save_what_is_missing_to_the_flag_is_not_called_in(float share, bool isCalled)
    {
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 8 }) { Plan = new StopOption { Save = 0.3f } };
        race.Modules = state =>
        {
            if (state.Me < 0 || !(state.Fuel.PerLap > 0) || state.Finish.LapsToGo is not (> 1 and < 2)) return;
            Planted.Set(state.Fuel, nameof(ResourcePlan.Level), state.Fuel.PerLap * state.Finish.LapsToGo * share);
            Planted.Set(state.Fuel, nameof(ResourcePlan.LapsLeft), state.Finish.LapsToGo * share);
        };
        Assert.True(race.Until(() => race.Race.Finish.Finished, 1200));
        Assert.True(isCalled == race.Said.Contains("box.empty"), race.Story());
    }

    /// <summary>Neither for this lap nor for the next one: who hears "box next lap" comes in then, open or not.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Nobody_is_called_into_closed_pits(int lap)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Game = frame => frame.PitsOpen = false;
        race.Stops(lap);
        race.To(6, 0.02f);
        Assert.DoesNotContain(race.Said, call => call.StartsWith("box.", StringComparison.Ordinal));
    }

    /// <summary>In the seconds in which the pits open the plan is still the one from behind the closed lane: "next lap, box next lap", and with the next breath "change of plan, box this lap".</summary>
    [Fact]
    public void When_the_pits_open_he_hears_nothing_before_the_plan_knows_it()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        var isOpen = false;
        race.Game = frame => frame.PitsOpen = isOpen;
        // As the strategist does it: behind a closed lane the next lap is the first one, and he needs some seconds to see that it is open.
        var knows = false;
        race.Modules = state =>
        {
            knows |= isOpen && state.Strategy.KnowsTheLane;
            Planted.Set(state.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [new PlannedStop(knows ? 5 : 6, 40, float.NaN, 'D')] });
        };
        race.Run(20);
        isOpen = true;
        race.To(5, 0.97f);
        Assert.True(knows);
        Assert.Equal((0, 1), (race.Times("box.next"), race.Times("box.now") > 0 ? 1 : 0));
    }

    /// <summary>
    /// He was told "box next lap", and on that lap there is a yellow and the pits are closed. In a race made for this nobody took the word back, and whoever came in as told got a
    /// penalty. When they open in time he comes in after all.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_was_told_next_lap_hears_in_time_that_the_pits_are_closed(bool opens)
    {
        var race = new DirectorRace();
        race.To(5, 0.3f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("box.next") == 1), race.Story());
        race.To(6, 0.02f);
        race.Game = frame => frame.PitsOpen = false;
        Assert.True(race.Until(() => race.Times("box.changed") == 1, 100), race.Story());
        Assert.Equal("Stay out, the pits are closed.", race.Line.Heard[^1].Text);
        // In time, but not a lap before it matters.
        Assert.InRange(race.Race.Frame.PlayerCar.LapFraction, 0.1f, 0.85f);
        if (opens) race.Game = null;
        race.To(7, 0.01f);
        Assert.True((race.Times("box.changed"), race.Times("box.sooner")) == (1, opens ? 1 : 0), race.Story());
    }

    [Fact]
    public void When_the_pits_close_after_the_call_he_is_told_to_stay_out()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1));
        race.Run(3);
        race.Game = frame => frame.PitsOpen = false;
        Assert.True(race.Until(() => race.Times("box.changed") == 1), race.Story());
        Assert.Equal("Stay out, the pits are closed.", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void The_call_to_the_box_is_made_ready_while_it_waits()
    {
        var race = new DirectorRace();
        race.To(5, 0.4f);
        // He is busy: the call has to wait, and the voice can use the time.
        race.Game = frame => frame.Player.Brake = 0.5f;
        race.Stops(5);
        Assert.True(race.Until(() => race.Line.Prepared.Any(call => call.Name == "box.now"), 90), race.Story());
        Assert.Equal(0, race.Times("box.now"));
        Assert.True(race.Until(() => race.Times("box.now") == 1, 60), race.Story());
        Assert.Contains(race.Line.Prepared, call => ReferenceEquals(call.Facts, race.Line.Heard[^1].Call.Facts) && call.Line!.Text == race.Line.Heard[^1].Text);
    }

    [Fact]
    public void While_the_crew_works_he_tells_who_has_stopped_and_how_much_is_to_go()
    {
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.22f, Seed = 1 }).Stops(5);
        race.Until(() => race.Race.Pits.Mine.Step == StopStep.Work, 900);
        race.Plan = new StopOption();
        var before = race.Line.Heard.Count;
        race.Until(() => race.Race.Pits.Mine.Step != StopStep.Work, 120);
        Assert.Equal(LineState.Silent, race.Line.State);
        Assert.Equal(["missed.stops", "answer.laps"], race.Said.Skip(before));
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

    /// <summary>
    /// Le Mans Ultimate says "the crew works" and "done" in turn for as long as a car stands in its box. A driver who had parked there heard "go, go, go" eleven times in 75 seconds.
    /// </summary>
    [Fact]
    public void Whoever_stays_in_his_box_is_sent_away_once_and_again_only_when_more_went_in()
    {
        var race = new DirectorRace(Short).Stops(5);
        race.Until(() => InLane(race), 900);
        race.Plan = new StopOption();
        Assert.True(race.Until(() => race.Times("stop.go") == 1, 120, 0.05), race.Story());
        var (from, place, litres) = (race.Race.Frame.SessionTime, race.Race.Frame.PlayerCar.LapFraction, race.Race.Frame.Player.FuelLitres);
        var laps = race.Race.Frame.PlayerCar.LapsCompleted;
        race.Game = frame =>
        {
            ref var car = ref frame.PlayerCar;
            (car.LapFraction, car.LapsCompleted, car.Speed, car.OnPitRoad, car.Spot) = (place, laps, 0, true, TrackSpot.PitStall);
            (frame.Player.Speed, frame.Player.InPitStall, frame.Player.FuelLitres) = (0, true, litres);
            frame.Player.PitServiceActive = (int)((frame.SessionTime - from) / 4) % 2 == 1;
        };
        race.Run(75, 0.05);
        Assert.True(race.Times("stop.go") + race.Times("stop.enough") == 1, race.Story());
        // He has asked for ten litres more.
        litres += 10;
        race.Run(20, 0.05);
        Assert.True(race.Times("stop.go") + race.Times("stop.enough") == 2, race.Story());
    }

    [Fact]
    public void A_plan_of_before_the_stop_is_nothing_to_tell_on_the_lap_out_of_the_pits()
    {
        var race = new DirectorRace(Short).Stops(5);
        race.Until(() => InLane(race), 900);
        // The strategist needs a moment: his plan still holds the stop that is over.
        race.Stops(race.Race.Frame.PlayerCar.Lap + 1).Window = (4, 9);
        race.Until(() => !InLane(race), 200);
        var (before, proposed) = (race.Line.Heard.Count, race.Desk.Proposed);
        race.To(race.Race.Frame.PlayerCar.Lap, 0.9f);
        Assert.Equal(["stop.out"], race.Said.Skip(before).Where(call => !call.StartsWith("rival.", StringComparison.Ordinal)));
        Assert.Equal(proposed, race.Desk.Proposed);
    }

    [Fact]
    public void On_the_lap_on_which_he_comes_in_nobody_tells_him_how_hard_to_drive()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 5);
        race.Stops(5);
        race.To(6, 0.02f);
        Assert.Contains("box.now", race.Said);
        Assert.DoesNotContain("goal.hold", race.Said);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_choice_that_is_made_is_not_offered_any_more(bool inTheBox)
    {
        var race = new DirectorRace(inTheBox ? Short : null);
        race.Modules = state =>
        {
            if (state.Me >= 0 && state.Frame.PlayerCar.Lap >= 5 && state.Pits[state.Me].InLane == inTheBox) Planted.Set(state.Strategy, nameof(StrategyDesk.Doors), new[] { new Door(DoorKind.OtherTyres, state.Frame.PlayerCar.Lap + 1, 40, float.NaN) });
        };
        if (inTheBox)
        {
            // The crew puts them on just now.
            race.Stops(5).Until(() => race.Race.Pits.Mine.Step == StopStep.Work, 900);
            race.Until(() => race.Race.Pits.Mine.Step != StopStep.Work, 120);
        }
        else
        {
            // He comes in for them on the next lap.
            race.To(5, 0.05f);
            race.Plan = new StopOption { Stops = [new PlannedStop(6, 40, float.NaN, 'W')] };
            race.To(6, 0.9f);
        }
        Assert.DoesNotContain("door.tyres", race.Said);
    }

    [Fact]
    public void After_a_stop_the_next_car_is_the_one_on_the_road_and_not_the_one_of_the_last_line()
    {
        var race = new DirectorRace(Planted.Trouble) { Alone = false };
        // iRacing changes places only when somebody comes over the line. His box is behind it.
        var (places, hasStopped) = (new int[Frame.MaxCars], false);
        race.Game = frame =>
        {
            hasStopped |= race.Race.Pits[frame.PlayerIndex].InLane;
            for (var car = 0; car < frame.CarCount; car++)
            {
                if (hasStopped) frame.Cars[car].ClassPosition = places[car];
                else places[car] = frame.Cars[car].ClassPosition;
            }
        };
        Assert.True(race.Until(() => hasStopped && !InLane(race), 1500));
        race.Run(5);
        var (me, truth) = (race.Race.Me, race.Truth);
        var road = Enumerable.Range(0, race.Race.Frame.CarCount).Where(car => race.Race.SameClass(car, me)).OrderByDescending(truth.Distance).ToList();
        Assert.NotEqual(places[me], road.IndexOf(me) + 1);
        var neighbour = typeof(Notice).GetMethod("Neighbour", BindingFlags.NonPublic | BindingFlags.Static)!;
        int[] steps = [-2, -1, 1, 2];
        Assert.Equal(steps.Select(step => road.IndexOf(me) + step is >= 0 and var at && at < road.Count ? road[at] : -1), steps.Select(step => (int)neighbour.Invoke(null, [race.Race, step])!));
    }

    [Fact]
    public void On_the_lap_out_of_the_pits_he_hears_his_own_place_and_nobody_elses()
    {
        var race = new DirectorRace(Short).Stops(5);
        race.Until(() => InLane(race), 900);
        race.Plan = new StopOption();
        race.Until(() => !InLane(race), 200);
        var before = race.Line.Heard.Count;
        // Somebody of his class has come out right behind him.
        race.To(7, 0.9f);
        Assert.Equal(["stop.out"], race.Said.Skip(before).Where(call => call is "stop.out" or "rival.back"));
    }

    [Theory]
    [InlineData(0, "^Out in P [a-z]+\\.")]
    [InlineData(1, "^Out in P [a-z]+, net P one, I think\\.$")]
    public void Back_on_the_track_he_hears_his_place_and_what_it_is_worth(int net, string words)
    {
        var race = new DirectorRace(Short).Stops(5);
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.NetPosition), net);
        race.Until(() => InLane(race), 900);
        race.Plan = new StopOption();
        Assert.True(race.Until(() => race.Times("stop.out") == 1, 200), race.Story());
        Assert.Matches(words, race.Line.Heard.Last(heard => heard.Call.Name == "stop.out").Text);
    }

    /// <summary>In a recorded race somebody flew by in the second in which he heard that he was sixth. When nobody comes he hears it at once: on a long lap the next quiet place is half a minute away.</summary>
    [Theory]
    [InlineData(0.015f, 4, 6)]
    [InlineData(0.4f, 1, 2.5)]
    public void His_place_after_a_stop_waits_for_whoever_flies_by(float behind, double least, double most)
    {
        var race = new DirectorRace(Short, settings => settings.Engineer.SpeakPlace = SpeakPlace.Anywhere).Stops(5);
        race.Until(() => InLane(race), 900);
        race.Game = frame =>
        {
            ref var me = ref frame.PlayerCar;
            for (var car = 0; car < frame.CarCount; car++)
            {
                if (car == frame.PlayerIndex) continue;
                // Those of his class come first, one after the other.
                var place = me.LapFraction + 1 - behind - (0.01f * ((car + frame.CarCount - 5) % frame.CarCount));
                (frame.Cars[car].LapFraction, frame.Cars[car].LapsCompleted, frame.Cars[car].Lap) = (place - MathF.Floor(place), me.LapsCompleted - 1 + (int)MathF.Floor(place), me.Lap - 1 + (int)MathF.Floor(place));
                (frame.Cars[car].Spot, frame.Cars[car].OnPitRoad) = (TrackSpot.OnTrack, false);
            }
        };
        race.Plan = new StopOption();
        Assert.True(race.Until(() => !InLane(race), 200));
        var left = race.Race.Now;
        Assert.True(race.Until(() => race.Times("stop.out") == 1, 60), race.Story());
        Assert.InRange(race.Line.Heard[^1].From - left, least, most);
    }

    /// <summary>"Save" was the word for the stint before. After the stop it is another one.</summary>
    [Fact]
    public void After_a_stop_he_hears_again_that_he_has_to_save()
    {
        var race = new DirectorRace(Short with { RaceSeconds = 6000 }).Stops(5);
        race.Goal = new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 9, 9, 0.1f, 2);
        race.Until(() => InLane(race), 900);
        Assert.Equal(1, race.Times("goal.save"));
        race.Plan = new StopOption();
        race.Until(() => !InLane(race), 200);
        race.Run(400);
        Assert.True(race.Times("goal.save") == 2, race.Story());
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
    public void A_penalty_at_the_start_is_told_when_the_crowd_of_the_first_lap_is_over()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Sim = Sim.LeMansUltimate }, settings => settings.Engineer.LeaveFlagsToGame = false);
        race.Until(() => race.Race.Session.Phase == SessionPhase.Racing, 300);
        race.Run(5);
        var given = false;
        race.Game = frame =>
        {
            if (given) return;
            given = true;
            frame.Report(new GameReport(GameReportKind.PenaltyGiven, frame.PlayerIndex, Penalty: PenaltyKind.DriveThrough, Reason: PenaltyReason.JumpStart));
        };
        race.To(2, 0.3f);
        Assert.True(race.Said.Contains("penalty.given"), race.Story());
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void An_open_penalty_is_called_in_again_on_the_next_lap_in_every_game_although_nobody_has_shown_the_pits(Sim sim)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Sim = sim }, settings => settings.Engineer.LeaveFlagsToGame = false);
        race.To(4, 0.2f);
        var given = false;
        race.Game = frame =>
        {
            frame.PlayerCar.Flags |= CarFlags.Black;
            if (sim != Sim.IRacing) frame.PlayerCar.PenaltyCount = 1;
            if (given || sim == Sim.IRacing) return;
            given = true;
            frame.Report(new GameReport(GameReportKind.PenaltyGiven, frame.PlayerIndex, Penalty: PenaltyKind.DriveThrough, Reason: PenaltyReason.PitSpeeding));
        };
        race.To(5, 0.95f);
        Assert.Contains("penalty.given", race.Said);
        Assert.True(race.Line.Heard.Any(heard => heard.Text.Contains("Box this lap", StringComparison.Ordinal)), race.Story());
    }

    /// <summary>
    /// In LMU and rFactor 2 the crew does nothing but watch the clock as long as a penalty is open. He heard "drive-through, box this lap" and "box this lap, box" on the same
    /// lap, and would have waited in his box for energy that does not come.
    /// </summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate, "Drive-through. Box this lap.")]
    [InlineData(Sim.RFactor2, "Penalty to serve. Box this lap.")]
    public void While_a_penalty_is_open_he_serves_it_first_and_stops_a_lap_later(Sim sim, string words)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Sim = sim }).Stops(6);
        race.To(6, 0.05f);
        var (given, open) = (false, true);
        race.Game = frame =>
        {
            frame.PlayerCar.PenaltyCount = open ? 1 : 0;
            if (open) frame.PlayerCar.Flags |= CarFlags.Black;
            if (given || sim != Sim.LeMansUltimate) return;
            given = true;
            frame.Report(new GameReport(GameReportKind.PenaltyGiven, frame.PlayerIndex, Penalty: PenaltyKind.DriveThrough, Reason: PenaltyReason.TrackLimits));
        };
        // On the lap on which it is given the game says it, and on the next one he does.
        race.To(8, 0.05f);
        Assert.Equal([words], Calls());
        open = false;
        race.To(9, 0.05f);
        Assert.Contains("Box this lap. Box.", Calls());

        IEnumerable<string> Calls() => race.Line.Heard.Where(heard => heard.Call.Name is "flag.black" or "box.now" or "box.clean-air" or "box.sooner" or "box.changed").Select(heard => heard.Text);
    }

    [Fact]
    public void After_a_drive_through_the_window_is_not_told_again()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Plants = [new(PlantKind.Penalty, 500, 520, Car: DirectorRace.Calm.Player, Place: (float)PenaltyReason.PitSpeeding)] }) { Window = (4, 16) };
        race.Stops(16);
        Assert.True(race.Until(() => race.Times("penalty.served") == 1, 1200), race.Story());
        race.Run(300);
        Assert.True(race.Times("window.any") == 1, race.Story());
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
        Assert.True(!race.Said.Contains("plan.letter"), race.Story());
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

    /// <summary>In a recorded race the first cars on slicks were quick on one lap and spun on the next: the best stop was in five laps, then in eighteen, then in six, all within three minutes.</summary>
    [Theory]
    [InlineData(TrackTrend.Steady, 1)]
    [InlineData(TrackTrend.Drying, 0)]
    public void While_the_track_changes_a_plan_is_one_when_it_has_stood_for_two_laps(TrackTrend trend, int times)
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Stops(10);
        race.Modules = state =>
        {
            Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', new StopOption { Stops = [new PlannedStop(10, 40, float.NaN, 'D')] }) });
            Planted.Set(state.Weather, nameof(WeatherTrend.Track), trend);
        };
        race.Run(20);
        race.Stops(18);
        race.Run(110);
        Assert.True(times == race.Times("plan.changed"), race.Story());
        // It still stands three laps later: now it is one there, too.
        race.Run(200);
        Assert.True(race.Times("plan.changed") == 1, race.Story());
    }

    /// <summary>"New plan. Box on lap thirty-seven" on lap eight: with every lap the use of fuel is known better, and a stop so far away goes to and fro.</summary>
    [Fact]
    public void Another_lap_for_a_stop_far_away_is_no_news_until_it_comes_near()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Stops(14);
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', new StopOption { Stops = [new PlannedStop(14, 40, float.NaN, 'D')] }) });
        race.Run(20);
        race.Stops(19);
        race.To(7, 0.5f);
        Assert.True(race.Times("plan.changed") == 0, race.Story());
        Assert.True(race.Until(() => race.Times("plan.changed") == 1, 400), race.Story());
        Assert.Equal("New plan. Box on lap nineteen.", race.Line.Heard[^1].Text);
    }

    /// <summary>On a drying track the strategist changed his mind with every lap: "Plan B", "Plan A" and "Plan B" again within five minutes.</summary>
    [Fact]
    public void A_letter_is_told_when_its_plan_has_stood_for_a_while_and_not_with_every_change_of_mind()
    {
        StopOption one = new() { Stops = [new PlannedStop(20, 40, float.NaN, 'D')] }, two = new() { Stops = [new PlannedStop(12, 40, float.NaN, 'D'), new PlannedStop(20, 40, float.NaN, 'D')] };
        var race = new DirectorRace { Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', two), ('B', one) }) };
        race.Plan = two;
        race.To(4, 0.05f);
        race.Plan = one;
        race.Run(12);
        race.Plan = two;
        race.Run(60);
        Assert.True(race.Times("plan.letter") == 0, race.Story());
        for (var turn = 0; turn < 3; turn++)
        {
            race.Plan = one;
            race.Run(60);
            race.Plan = two;
            race.Run(60);
        }
        Assert.True(race.Times("plan.letter") == 2, race.Story());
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

    /// <summary>One press sends the order. So his words, the card and the order are the same, also for tyres that nobody has planned but that cost no time.</summary>
    [Theory]
    [InlineData(0, 'D', "slicks", "40 L, 4 dry tyres", PitService.AllTyres | PitService.Fuel)]
    [InlineData(0, TyreMark.Unknown, "no tyres", "40 L, no tyres", PitService.Fuel)]
    [InlineData(2, TyreMark.Unknown, "no tyres", "40 L, no tyres", PitService.Fuel)]
    [InlineData(4, TyreMark.Unknown, "new tyres", "40 L, 4 tyres", PitService.AllTyres | PitService.Fuel)]
    public void What_he_asks_about_is_what_one_press_sets(int free, char planned, string words, string card, PitService services)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        Planted.Set(race.Race.Strategy, nameof(StrategyDesk.FreeTyres), free);
        race.Plan = new StopOption { Stops = [new PlannedStop(6, 40, float.NaN, planned)] };
        Assert.True(race.Until(() => race.Times("pit.ask") == 1), race.Story());
        Assert.Contains(words, race.Line.Heard[^1].Text, StringComparison.Ordinal);
        var order = race.Desk.Proposal!.Order;
        Assert.Equal((services, card), (order.Services, PitDesk.Describe(order, race.Race.Info.PlayerCar.TyreMarks, new Units(true, true))));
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
    public void Whoever_has_set_the_stop_himself_is_not_asked_to_press()
    {
        var race = new DirectorRace();
        race.To(5, 0.02f);
        race.Game = frame => frame.Player.Beside = SideBySide.Left;
        race.Stops(6);
        Assert.True(race.Until(() => race.Desk.State == PitDeskState.Waiting, 60));
        race.Game = frame =>
        {
            frame.Known |= KnownFacts.PitRequest;
            (frame.Player.PitRequest, frame.Player.PitFuelRequest) = (PitService.AllTyres | PitService.Fuel, 40);
        };
        race.Run(60);
        Assert.Equal((PitDeskState.Nothing, 0), (race.Desk.State, race.Times("pit.ask")));
    }

    [Theory]
    [InlineData(PitService.None, 2)]
    [InlineData(PitService.AutoFuel, 1)]
    public void An_empty_order_is_asked_about_once_more_on_the_way_to_the_box(PitService ordered, int times)
    {
        var race = new DirectorRace(Short) { Game = frame => (frame.Known, frame.Player.PitRequest, frame.Player.PitFuelRequest) = (frame.Known | KnownFacts.PitRequest, ordered, 0) };
        race.Stops(5);
        Assert.True(race.Until(() => InLane(race), 900));
        race.Run(20);
        Assert.Equal(times, race.Times("pit.ask"));
    }

    /// <summary>
    /// In a recorded race he had what he needed to the flag, turned it down by three litres in the pit lane, and had to come in again six laps later. It was the automatic
    /// fuel of the game that he turned down.
    /// </summary>
    [Theory]
    [InlineData(30, true, false, 1)]
    [InlineData(30, true, true, 1)]
    // It is enough, or a stop is planned after this one.
    [InlineData(39, true, true, 0)]
    [InlineData(30, false, false, 0)]
    public void Who_turns_the_fuel_down_on_his_way_to_the_box_is_asked_once_when_he_would_not_see_the_flag(float litres, bool isLast, bool automatic, int times)
    {
        var race = new DirectorRace(Short);
        var (lane, order) = (false, PitService.AllTyres | PitService.Fuel | (automatic ? PitService.AutoFuel : 0));
        race.Game = frame => (frame.Known, frame.Player.PitRequest, frame.Player.PitFuelRequest) = (frame.Known | KnownFacts.PitRequest, order, lane ? litres : 40);
        race.Stops(isLast ? [5] : [5, 20]);
        // With 40 litres he gets home, with a litre to spare.
        race.Modules = state => Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), (state.Fuel.Level + (state.Me >= 0 && state.Pits[state.Me].InLane && state.Pits.Mine.Step != StopStep.In ? 0 : 39)) / state.Fuel.PerLap);
        Assert.True(race.Until(() => InLane(race), 900));
        Assert.Equal((PitDeskState.Nothing, 0, 0), (race.Desk.State, race.Times("pit.ask"), race.Times("pit.short")));
        var turnedDown = race.Race.Now;
        lane = true;
        race.Run(20);
        Assert.True(times == race.Times("pit.short"), race.Story());
        if (times == 0) return;
        Assert.Equal(40, race.Desk.Proposal!.Order.FuelLitres);
        // The box is seconds away.
        var asked = race.Line.Heard.Single(heard => heard.Call.Name == "pit.short");
        Assert.Equal("Too little fuel. Press confirm.", asked.Text);
        Assert.InRange(asked.Until - turnedDown, 0, 4);
    }

    /// <summary>In two of three recorded races it was too little long before he turned in, and in the lane there were four seconds left to do something about it.</summary>
    [Theory]
    [InlineData(36, true, "pit.short")]
    [InlineData(36, false, "pit.short-tell")]
    [InlineData(40, true, "")]
    public void With_too_little_for_the_flag_he_hears_it_while_he_is_still_on_the_track(float litres, bool hasButton, string call)
    {
        var race = new DirectorRace(Short);
        race.Desk.Supported = hasButton;
        const PitService automatic = PitService.AllTyres | PitService.Fuel | PitService.AutoFuel;
        // The game counts anew all the time, and now and then it is a litre more.
        race.Game = frame => (frame.Known, frame.Player.PitRequest, frame.Player.PitFuelRequest) = (frame.Known | KnownFacts.PitRequest, automatic, race.Race.Now % 20 < 2 ? litres + 1 : litres);
        race.Stops(5);
        race.Modules = state => Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), (state.Fuel.Level + 39) / state.Fuel.PerLap);
        race.Until(() => race.Times("pit.short") + race.Times("pit.short-tell") > 0 || InLane(race), 900);
        Assert.True((call.Length == 0) == InLane(race), race.Story());
        if (call.Length == 0) return;
        Assert.StartsWith("Too little fuel.", race.Line.Heard[^1].Text);
        Assert.InRange(race.Race.Curves.Seconds(race.Race.Me, race.Race.Frame.PlayerCar.LapFraction, race.Race.Track.PitEntry).Value, 8, 75);
        // He has not pressed: once more in the lane, and then nobody asks him again.
        Assert.True(race.Until(() => InLane(race), 900));
        Assert.Equal(1, race.Times(call));
        race.Run(30);
        Assert.Equal(2, race.Times(call));
    }

    /// <summary>iRacing has shown our amount for a moment, "pit stop is set", and then its automatic fuel puts its own back.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void When_the_automatic_fuel_takes_the_order_back_he_hears_it(bool takesBack, int times)
    {
        var race = new DirectorRace();
        race.To(5, 0.02f);
        var litres = 52f;
        race.Game = frame => (frame.Known, frame.Player.PitRequest, frame.Player.PitFuelRequest) = (frame.Known | KnownFacts.PitRequest, PitService.AllTyres | PitService.Fuel | PitService.AutoFuel, litres);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1, 120));
        litres = 40;
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Confirm), race.Race));
        race.Run(10);
        // It is not taken back when the plan wants a little more in the meantime.
        if (takesBack) litres = 52;
        else race.Plan = new StopOption { Stops = [new PlannedStop(6, 46, float.NaN, 'D')] };
        race.Run(50);
        Assert.True((1, times) == (race.Times("pit.set"), race.Times("pit.failed")), race.Story());
        if (takesBack) Assert.StartsWith("Auto fuel keeps its own amount.", race.Line.Heard.Single(heard => heard.Call.Name == "pit.failed").Text);
    }

    /// <summary>In another one a full tank was not quite enough, and he had to save three litres. With what he had ordered it would have been twice as much.</summary>
    [Theory]
    [InlineData(60, 1)]
    [InlineData(200, 0)]
    public void Who_has_to_save_anyway_is_told_to_fill_it_up(float litres, int times)
    {
        var race = new DirectorRace(Short);
        race.Game = frame => (frame.Known, frame.Player.PitRequest, frame.Player.PitFuelRequest) = (frame.Known | KnownFacts.PitRequest, PitService.AllTyres | PitService.Fuel, litres);
        race.Plan = new StopOption { Stops = [new PlannedStop(5, 200, float.NaN, 'D')] };
        race.Modules = state =>
        {
            if (state.Me >= 0 && state.Pits[state.Me].InLane) Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), (state.Fuel.Capacity + 3) / state.Fuel.PerLap);
        };
        Assert.True(race.Until(() => InLane(race), 900));
        var before = race.Times("pit.short");
        race.Run(20);
        Assert.True(before + times == race.Times("pit.short"), race.Story());
    }

    /// <summary>Whoever has pressed for wets must not miss that he shall have slicks. For some litres more or less he is not asked twice.</summary>
    [Fact]
    public void Another_kind_of_tyre_is_asked_about_again_and_another_litre_is_not()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Plan = new StopOption { Stops = [new PlannedStop(6, 40, float.NaN, 'W')] };
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        Assert.Contains("wets", race.Line.Heard[^1].Text, StringComparison.Ordinal);
        race.Plan = new StopOption { Stops = [new PlannedStop(6, 45, float.NaN, 'W')] };
        race.Run(20);
        Assert.Equal((1, 45f), (race.Times("pit.ask"), race.Desk.Proposal!.Order.FuelLitres));
        race.Plan = new StopOption { Stops = [new PlannedStop(6, 45, float.NaN, 'D')] };
        Assert.True(race.Until(() => race.Times("pit.ask") == 2), race.Story());
        Assert.Equal("Forty-five litres and slicks. Press confirm.", race.Line.Heard[^1].Text);
    }

    /// <summary>In a recorded race he was asked for 43 litres. A minute later the plan spared him a stop with 87, and nobody said that he has to press once more.</summary>
    [Fact]
    public void Clearly_more_fuel_is_asked_about_again_when_the_plan_has_stood_for_a_while()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        var more = new StopOption { Stops = [new PlannedStop(6, 80, float.NaN, 'D')] };
        race.Plan = more;
        race.Run(10);
        race.Stops(6);
        race.Run(15);
        Assert.True(race.Times("pit.ask") == 1, race.Story());
        race.Plan = more;
        Assert.True(race.Until(() => race.Times("pit.ask") == 2, 50), race.Story());
        Assert.Equal("Eighty litres and slicks. Press confirm.", race.Line.Heard[^1].Text);
    }

    /// <summary>In a recorded race he pressed for 59 litres and heard that 62 were set: he had been busy, the card was empty again by then, and the plan was another one.</summary>
    [Fact]
    public void What_is_set_is_what_he_has_pressed_for_also_when_he_hears_it_late()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        race.Run(2);
        race.Director.Handle(new AppCommand(CommandKind.Confirm), race.Race);
        race.Game = frame => frame.Player.Beside = SideBySide.Left;
        race.Run(5);
        race.Desk.Dismiss();
        race.Plan = new StopOption { Stops = [new PlannedStop(6, 43, float.NaN, 'D')] };
        race.Run(5);
        Assert.Equal(0, race.Times("pit.set"));
        race.Game = null;
        Assert.True(race.Until(() => race.Times("pit.set") == 1, 60), race.Story());
        Assert.Equal("Pit stop is set, forty litres.", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void Whoever_has_confirmed_hears_that_it_is_set_and_in_gallons_when_he_reads_gallons()
    {
        var race = new DirectorRace(set: settings => settings.Look.MetricUnits = false);
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        Assert.Matches("^Eleven gallons", race.Line.Heard[^1].Text);
        race.Director.Handle(new AppCommand(CommandKind.Confirm), race.Race);
        Assert.True(race.Until(() => race.Times("pit.set") == 1, 60), race.Story());
        Assert.Matches("eleven gallons", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void Where_the_game_takes_no_orders_he_hears_the_numbers()
    {
        var race = new DirectorRace();
        race.Desk.Supported = false;
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.tell") == 1), race.Story());
        Assert.Equal(("For the stop: forty litres and slicks.", 0), (race.Line.Heard[^1].Text, race.Desk.Proposed));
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

    /// <summary>"Lift early until I tell you to stop": he waits for that, whoever has said it, also when the engineer is to speak little.</summary>
    [Theory]
    [InlineData("fuel.short")]
    [InlineData("goal.save")]
    public void Whoever_is_told_to_save_is_also_told_that_it_is_enough(string call)
    {
        var race = new DirectorRace(set: all => all.Engineer.TalkLevel = TalkLevel.Quiet) { Plan = new StopOption() };
        race.To(5, 0.05f);
        race.Modules = Fuel(-0.9f, 20, 20);
        if (call == "goal.save") race.Goal = new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 9, 9, 0.1f, 5);
        Assert.True(race.Until(() => race.Times(call) == 1), race.Story());
        race.Goal = default;
        race.Modules = Fuel(0.7f, 20, 20);
        race.Run(200);
        Assert.Equal([call, "fuel.good"], race.Said);
    }

    /// <summary>
    /// "Save 0.2 litres" is no word for the radio as long as they are in the reserve. In an invented race of two hours they were not: 0.4 litres were missing for the last twenty
    /// laps, the overlay showed it, he said nothing, and the car stopped with the flag in sight.
    /// </summary>
    [Theory]
    [InlineData(0.2f, "")]
    [InlineData(-0.2f, "goal.save")]
    public void Less_than_half_a_litre_is_worth_a_word_when_the_tank_does_not_last_without_it(float left, string call)
    {
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(5, 0.05f);
        race.Modules = state =>
        {
            var toGo = state.Finish.LapsToGo;
            Planted.Set(state.Fuel, nameof(ResourcePlan.Level), (state.Fuel.PerLap * toGo) + left);
            Planted.Set(state.Strategy, nameof(StrategyDesk.Goal), new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 9, 9, 0.4f / toGo, 5));
        };
        race.Run(200);
        Assert.Equal(call.Length > 0 ? [call] : [], race.Said);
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
        // He has not saved enough: now every lap has to give much more.
        race.Goal = race.Goal with { Amount = 0.2f };
        race.Run(200);
        Assert.Equal(["goal.save", "goal.save"], race.Said);
    }
}
