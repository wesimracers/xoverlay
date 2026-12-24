using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>The page as the driver uses it: with the mouse before the test, with four buttons on the wheel while it runs.</summary>
public sealed class SetupPageTests
{
    private const CommandKind Better = CommandKind.BetterThanBefore, Same = CommandKind.SameAsBefore, Worse = CommandKind.WorseThanBefore, Next = CommandKind.NextTestStep;

    private static readonly SetupSheet Fixed = Gt3("fixed"), Race = Gt3("race_v3", 1, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/LeftRear/SpringRate", "180 N/mm"), ("Chassis/RightRear/SpringRate", "180 N/mm"));

    private static SetupEvening Two()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Race);
        evening.Load(Fixed);
        return evening;
    }

    private static void Press(SetupEvening evening, SetupWindow window, CommandKind command)
    {
        evening.Lab.Handle(new AppCommand(command));
        window.Wait();
    }

    [Fact]
    public void An_evening_from_the_plan_to_the_setup_to_go_on_with()
    {
        var evening = Two();
        var window = new SetupWindow(evening.Lab);
        Assert.Contains("This shows a direction", window.Text, StringComparison.Ordinal);
        window.Click("Start");
        Assert.Contains("Drive 3 clean laps", window.Text, StringComparison.Ordinal);

        evening.Drive(3);
        Assert.Contains("Load race_v3", window.Wait().Text, StringComparison.Ordinal);
        evening.Load(Race);
        Assert.Contains("Drive 3 clean laps", window.Wait().Text, StringComparison.Ordinal);
        evening.Drive(3, 59);

        // First the feeling: no time, no word and no number about the result is on any part of the page.
        foreach (var tab in new[] { "Results", "Setups", "Test" })
        {
            Assert.DoesNotContain("faster", window.Click(tab).Text, StringComparison.Ordinal);
            Assert.DoesNotContain("better", window.Text.Replace("Feels better", "", StringComparison.Ordinal), StringComparison.Ordinal);
        }
        Assert.Contains("Better, the same or worse than the run before?", window.Text, StringComparison.Ordinal);

        Press(evening, window, Better);
        Assert.Contains("faster", window.Text, StringComparison.Ordinal);
        Assert.Contains("Going back and forth once more", window.Text, StringComparison.Ordinal);
        Press(evening, window, Next);
        Assert.Contains("Load fixed", window.Text, StringComparison.Ordinal);
        evening.Load(Fixed);
        evening.Drive(3);
        Press(evening, window, Worse);
        Assert.Contains("Likely better", window.Text, StringComparison.Ordinal);
        window.Click("Keep it");
        while (evening.View.Test!.Phase != TestPhase.Done) Press(evening, window, Next);
        Assert.Contains("Go on with race_v3", window.Wait().Text, StringComparison.Ordinal);
        Assert.Contains("Rear spring", window.Text, StringComparison.Ordinal);
        window.Click("Plan the next test");
        Assert.Null(evening.View.Test);
        Assert.Contains("0.", window.Click("Results").Text, StringComparison.Ordinal);
        Assert.Contains("Likely better", window.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_answer_of_the_wheel_can_also_be_clicked()
    {
        var evening = Two();
        var window = new SetupWindow(evening.Lab).Click("Start");
        evening.Drive(3);
        window.Wait().Click("It is on the car");                          // the app may be wrong about what is on the car
        Assert.Equal(TestPhase.Drive, evening.View.Test!.Phase);
        window.Click("Leave this one out");
        Assert.Equal((TestPhase.Done, 1), (evening.View.Test!.Phase, evening.View.Test.Runs.Count));
        window.Click("Plan the next test").Click("Start");
        evening.Drive(3);
        evening.Load(Race);
        evening.Drive(1);
        window.Wait().Click("Enough laps");
        Assert.Equal(TestPhase.Ask, evening.View.Test!.Phase);
        window.Click("I cannot tell");
        Assert.Equal(TestPhase.Choose, evening.View.Test!.Phase);
        window.Click("Go back").Click("End the test");
        Assert.Null(evening.View.Test);
    }

    [Fact]
    public void A_complaint_brings_ideas_and_the_driver_can_add_his_own()
    {
        var evening = new SetupEvening(Fixed);
        var window = new SetupWindow(evening.Lab, height: 1400).Click("Changes").Click("Nothing special, make it faster").Click("It does not turn (understeer)");
        Assert.Contains("Rear wing: 1 step less wing", window.Text, StringComparison.Ordinal);
        Assert.Contains("7 degrees \u2192 6 degrees", window.Text, StringComparison.Ordinal);
        window.Click("Choose").Click("Rear ride height: 66.0 mm \u2192 63.0 mm").Click("Start");
        Assert.Equal(["fixed", "Rear ride height: 6 steps lower", "fixed"], evening.View.Test!.Runs.Take(3).Select(run => run.Who.Name));
        evening.Drive(3);
        Assert.Contains("66.0 mm \u2192 63.0 mm", window.Wait().Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Nobody_is_ever_told_to_change_a_tyre_pressure()
    {
        var window = new SetupWindow(Two().Lab, height: 2400).Click("Changes");
        Assert.DoesNotContain("pressure", window.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pressure", window.Click("Choose").Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Bought_setups_are_only_opened_after_the_note_about_the_shops()
    {
        var evening = Two();
        var window = new SetupWindow(evening.Lab, height: 1200).Click("Setups");
        evening.Lab.Tell(evening.View.Setups[1].Setup.Print, SetupOrigin.Bought);
        window.Wait().Click("The engineer may see them");
        Assert.False(window.Settings.SetupLab.BoughtSetupsAllowed);
        Assert.Contains("Many shops do not allow", window.Text, StringComparison.Ordinal);
        window.Click("Leave it off");
        Assert.Equal((false, 0), (window.Settings.SetupLab.BoughtSetupsAllowed, window.Saves));
        Assert.True(evening.View.Setups[1].Restricted);

        window.Click("The engineer may see them").Click("I have read them, allow it");
        Assert.Equal((true, 1), (window.Settings.SetupLab.BoughtSetupsAllowed, window.Saves));
        Assert.False(evening.View.Setups[1].Restricted);
        // Off at once, and the note comes only once.
        window.Click("The engineer may see them");
        Assert.True(evening.View.Setups[1].Restricted);
        window.Click("The engineer may see them");
        Assert.False(evening.View.Setups[1].Restricted);
    }

    [Fact]
    public void The_driver_says_where_a_setup_is_from_and_a_slip_with_the_bin_can_be_undone()
    {
        var evening = new SetupEvening(Fixed);
        var window = new SetupWindow(evening.Lab).Click("Setups");
        Assert.Contains("Say where your setups are from", window.Text, StringComparison.Ordinal);
        window.Click("Not said yet").Click("My own");
        Assert.Equal((SetupOrigin.Own, false), (evening.View.Setups[0].Origin, evening.View.Setups[0].Restricted));
        Assert.DoesNotContain("Say where your setups are from", window.Text, StringComparison.Ordinal);

        window.Click("My own", right: 200);                               // the bin beside it
        Assert.Empty(evening.View.Setups);
        window.Click("Undo");
        Assert.Equal(SetupOrigin.Own, evening.View.Setups[0].Origin);
    }

    [Fact]
    public void One_corner_is_tested_with_the_next_lap_in_large_letters()
    {
        var evening = Two();
        KnowCorners(evening);
        var window = new SetupWindow(evening.Lab).Click("One corner").Click("Turn 1").Click("The Loop").Click("Start");
        Assert.Contains("Next lap: gear 2", window.Text, StringComparison.Ordinal);
        for (var lap = 1; lap <= 8; lap++) Pass(evening, lap, lap is > 2 and < 7);
        Assert.Contains("Gear 3: proven better", window.Wait().Text, StringComparison.Ordinal);
        Assert.Contains("faster in this corner", window.Text, StringComparison.Ordinal);
        window.Click("End the test");
        Assert.Null(evening.View.Trial);

        static void Pass(SetupEvening evening, int lap, bool second) => Analysed(evening, new CornerPass { Corner = 2, Lap = lap, Time = second ? 7.2f + (lap * 0.01f) : 7.5f - (lap * 0.01f), Gear = (sbyte)(second ? 3 : 2) });
    }

    [Fact]
    public void The_corner_test_knows_already_what_he_does_today()
    {
        var evening = Two();
        evening.Stage.Cockpit = player =>
        {
            evening.Sit(player);
            player.Controls[(int)InCarControl.BrakeBias] = 53.25f;
        };
        evening.Drive(3);
        KnowCorners(evening);
        var lap = evening.Stage.Laps(0).All[^2].Number;
        Analysed(evening, new CornerPass { Corner = 1, Lap = lap, Time = 7, Gear = 4, BrakePoint = 83 });
        var window = new SetupWindow(evening.Lab).Click("One corner");
        Assert.Contains("Measured in your last laps.", window.Text, StringComparison.Ordinal);
        Assert.Contains("\n4\n", window.Text, StringComparison.Ordinal);
        Assert.Contains("\n5\n", window.Text, StringComparison.Ordinal);
        window.Click("Braking point");
        Assert.Contains("85 m", window.Text, StringComparison.Ordinal);
        Assert.Contains("75 m", window.Text, StringComparison.Ordinal);
        window.Click("A knob");
        Assert.Contains("53.25 %", window.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Traction control", window.Click("Brake bias").Text, StringComparison.Ordinal);       // this car has none
        // The next day, without the game, the corners still have their names.
        var tomorrow = new SetupLab(evening.Knowledge, new StageCars(Facts), RunAtOnce.Instance).View;
        Assert.Equal(["Turn 1", "The Loop", "Corner at 87%"], tomorrow.Corners.Values);
        Assert.Equal((4, 83f), tomorrow.Habits[1]);
    }

    private static void KnowCorners(SetupEvening evening)
    {
        typeof(TrackModel).GetProperty(nameof(TrackModel.Corners))!.SetValue(evening.Stage.Race.Track, new[]
        {
            new Corner { Number = 1, Official = 1, BrakingStart = 0.17f, Entry = 0.18f, Apex = 0.2f, Exit = 0.23f }, new Corner { Number = 2, Official = 2, Name = "The Loop", HasOwnName = true, BrakingStart = 0.57f, Entry = 0.58f, Apex = 0.6f, Exit = 0.64f },
            new Corner { Number = 3, BrakingStart = 0.84f, Entry = 0.85f, Apex = 0.87f, Exit = 0.9f },
        });
        Analysed(evening, new CornerPass { Corner = 1, Time = 5 });
    }

    private static void Analysed(SetupEvening evening, CornerPass pass)
    {
        typeof(DrivingAnalysis).GetProperty(nameof(DrivingAnalysis.LastPasses))!.SetValue(evening.Stage.Race.Driving, new[] { pass });
        evening.Stage.Race.Events.Add(RaceEventKind.LapAnalysed, 0);
        evening.Lab.Follow(evening.Stage.Race);
    }

    [Fact]
    public void A_game_that_hides_its_setups_gets_names()
    {
        var evening = new SetupEvening(null, sim: Sim.RFactor2, car: "rf2car");
        var window = new SetupWindow(evening.Lab).Click("Its name").Type("soft rear").Click("Its name").Type("stiff rear");
        Assert.Equal(["stiff rear", "soft rear"], evening.View.Setups.Select(entry => entry.Setup.Name));
        window.Click("Start");
        evening.Drive(3);
        Assert.Contains("Load ", window.Wait().Text, StringComparison.Ordinal);
        window.Click("It is on the car");
        Assert.Equal(TestPhase.Drive, evening.View.Test!.Phase);
    }

    [Fact]
    public void The_hint_about_the_wheel_goes_away_with_the_last_of_the_four_buttons()
    {
        var evening = Two();
        var window = new SetupWindow(evening.Lab, height: 1200);
        Assert.Contains("\"Feels better\", \"Feels the same\", \"Feels worse\", \"Next test step\"", window.Sentences, StringComparison.Ordinal);
        foreach (var command in new[] { "better-than-before", "same-as-before", "worse-than-before" }) window.Settings.Buttons.Profiles[0].Mappings.Add(new Mapping { Input = "x", Action = new() { Kind = ActionKind.App, Command = command } });
        Assert.DoesNotContain("Feels better", window.Wait().Sentences, StringComparison.Ordinal);
        Assert.Contains("Next test step", window.Sentences, StringComparison.Ordinal);
        window.Settings.Buttons.Always.Add(new Mapping { Input = "x", Action = new() { Kind = ActionKind.App, Command = "next-test-step" } });
        Assert.DoesNotContain("Next test step", window.Wait().Sentences, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(860, 560, 1f)]
    [InlineData(1180, 820, 1.5f)]
    [InlineData(1600, 1000, 1f)]
    public void Nothing_is_cut_off_in_any_window(int width, int height, float scale)
    {
        var evening = Two();
        KnowCorners(evening);
        var window = new SetupWindow(evening.Lab, width, height, scale);
        Look();
        foreach (var tab in new[] { "Setups", "Results", "Test" }) Look(tab);
        Look("Changes");
        Look("One corner");
        window.ScrollUp();
        evening.Lab.Start(TestPlanner.Plan(Whole(0), [Recipes.Make(Fixed, "rear-wing", -1, Facts)!, Whole(1)], 90, thorough: false, 60, 0.35), 90, Feeling.Understeer, FeelingPhase.Everywhere);
        Look();
        evening.Drive(3);
        Look();
        evening.Load(Recipes.Make(Fixed, "rear-wing", -1, Facts)!.Sheet with { Name = "less wing" });
        evening.Drive(3, 59.5);
        foreach (var command in new[] { Better, Better, Same })
        {
            Look();
            Press(evening, window, command);
        }
        Look();
        window.ScrollUp().Click("Results");
        Look();

        Contender Whole(int setup) => new(evening.View.Setups[setup].Setup.Name, evening.View.Setups[setup].Setup.Sheet, [], "");

        void Look(string? click = null)
        {
            if (click is not null) window.ScrollUp().Click(click);
            window.Wait();
            for (var i = 0; i < 6; i++)
            {
                Assert.Empty(window.CutOff());
                window.ScrollDown();
            }
        }
    }

    [Fact]
    public void Before_the_first_drive_and_in_the_search_the_page_is_calm()
    {
        var window = new SetupWindow(new SetupLab(new MemoryKnowledge(), new StageCars(), RunAtOnce.Instance));
        Assert.Contains("Get into a car once", window.Text, StringComparison.Ordinal);
        window = new SetupWindow(Two().Lab).Search("bought");
        Assert.Contains("The engineer may see them", window.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Start", window.Text, StringComparison.Ordinal);
    }
}
