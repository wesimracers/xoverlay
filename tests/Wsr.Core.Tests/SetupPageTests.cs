using Wsr.Core.Buttons;
using Wsr.Core.Doctor;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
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
        evening.Press(command);
        window.Wait();
    }

    /// <summary>What the engineer brings in practice, one thing after the other: no minutes to go, no clean laps, and no word about a proof.</summary>
    [Fact]
    public void What_is_tried_by_feel_looks_like_no_test_evening()
    {
        var evening = new SetupEvening(Fixed, SessionKind.Practice);
        var window = new SetupWindow(evening);
        evening.Lab.Start(evening.Lab.Propose(setups: false, 600, thorough: false, Feeling.Understeer, FeelingPhase.Exit, 3, byFeel: true)!);
        var text = window.Wait().Text;
        Assert.Contains("One thing after the other, by feel", text, StringComparison.Ordinal);
        Assert.Contains("Then 2 laps.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("min left", text, StringComparison.Ordinal);
        var asked = evening.View.Test!.Now;
        evening.Load(asked.Sheet with { UpdateCount = 1 });
        Assert.Contains("Drive 2 laps", window.Wait().Text, StringComparison.Ordinal);
        evening.Drive(1);
        Assert.Contains("What feels better stays, everything else comes off again.", window.Wait().Sentences, StringComparison.Ordinal);
        Press(evening, window, Better);
        Assert.Contains("It stays. One more step of it, or is it good now?", window.Sentences, StringComparison.Ordinal);
        foreach (var word in new[] { "faster", "Too early", "So far", "clean lap", "NaN" }) Assert.DoesNotContain(word, window.Text, StringComparison.OrdinalIgnoreCase);
        Press(evening, window, Same);
        Assert.StartsWith("Go on with", window.Text[window.Text.IndexOf("Go on with", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.DoesNotContain("What feels better", window.Sentences, StringComparison.Ordinal);
    }

    [Fact]
    public void An_evening_from_the_plan_to_the_setup_to_go_on_with()
    {
        var evening = Two();
        var window = new SetupWindow(evening);
        Assert.Contains("A direction, no proof", window.Text, StringComparison.Ordinal);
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
        // The old one is on the car now, so "keep it" would be a riddle.
        window.Click("The new version");
        while (evening.View.Test!.Phase != TestPhase.Done) Press(evening, window, Next);
        Assert.Contains("Go on with race_v3", window.Wait().Text, StringComparison.Ordinal);
        Assert.Contains("Rear spring", window.Text, StringComparison.Ordinal);
        Assert.Contains("Put this on the car again. Then save it under a new name.", window.Text, StringComparison.Ordinal);
        evening.Load(Race);
        Assert.Contains("It is on the car. Then save it under a new name.", window.Wait().Text, StringComparison.Ordinal);
        window.Click("Plan the next test");
        Assert.Null(evening.View.Test);
        Assert.Contains("0.", window.Click("Results").Text, StringComparison.Ordinal);
        Assert.Contains("Likely better", window.Text, StringComparison.Ordinal);
    }

    /// <summary>"Start" stands below the plan. Whoever has scrolled down to it would look at the end of a list while the thing to do, and later the question, stands above it.</summary>
    [Fact]
    public void What_to_do_now_is_in_sight_whenever_it_changes()
    {
        var evening = Two();
        // The slider is on the right side of its line: a long evening has many runs.
        var window = new SetupWindow(evening, 860, 560).Click("How long will you drive?", right: 470);
        Down("Start").Click("Start");
        Assert.InRange(evening.View.Test!.Runs.Count, 9, 99);
        Assert.Contains("Drive 3 clean laps", window.Text, StringComparison.Ordinal);
        window.ScrollDown();
        evening.Drive(3);
        Assert.Contains("Load race_v3", window.Wait().Text, StringComparison.Ordinal);
        Down("End the test").Click("End the test");
        Assert.Contains("What shall we test?", window.Text, StringComparison.Ordinal);

        SetupWindow Down(string to)
        {
            for (var i = 0; i < 10 && !window.Text.Contains(to, StringComparison.Ordinal); i++) window.ScrollDown();
            return window;
        }
    }

    [Fact]
    public void Every_answer_of_the_wheel_can_also_be_clicked()
    {
        var evening = Two();
        var window = new SetupWindow(evening).Click("Start");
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
        var window = new SetupWindow(evening, height: 1400).Click("Changes").Click("Nothing special, make it faster").Click("It does not turn (understeer)");
        Assert.Contains("Rear wing: 1 step less wing", window.Text, StringComparison.Ordinal);
        Assert.Contains("7 degrees \u2192 6 degrees", window.Text, StringComparison.Ordinal);
        window.Click("Choose").Click("Rear ride height: 66.0 mm \u2192 63.0 mm").Click("Start");
        Assert.Equal(["fixed", "Rear ride height: 6 steps lower", "fixed"], evening.View.Test!.Runs.Take(3).Select(who => who.Name));
        evening.Drive(3);
        Assert.Contains("66.0 mm \u2192 63.0 mm", window.Wait().Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Where_the_manual_of_the_car_begins_with_something_else_the_page_says_so()
    {
        var known = new SetupEvening(Fixed).Knowledge;
        Assert.DoesNotContain("manual", Changes([]), StringComparison.Ordinal);
        Assert.DoesNotContain("manual", Changes(["rear-wing", "rear-ride-height"]), StringComparison.Ordinal);
        Assert.Contains("The manual of this car would begin with the rear ride height.", Changes(["rear-ride-height", "rear-wing"]), StringComparison.Ordinal);

        string Changes(string[] order) => new SetupWindow(new SetupLab(known, new StageCars(Facts with { ManualOrder = order }), RunAtOnce.Instance)).Click("Changes").Sentences;
    }

    [Fact]
    public void Nobody_is_ever_told_to_change_a_tyre_pressure()
    {
        var window = new SetupWindow(Two(), height: 2400).Click("Changes");
        Assert.DoesNotContain("pressure", window.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pressure", window.Click("Choose").Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Bought_setups_are_only_opened_after_the_note_about_the_shops()
    {
        var evening = Two();
        var window = new SetupWindow(evening, height: 1200).Click("Setups");
        evening.Lab.Tell([evening.View.Setups[1].Setup.Print], SetupOrigin.Bought);
        window.Wait().Click("The engineer may see them");
        Assert.False(window.Settings.SetupLab.BoughtSetupsAllowed);
        Assert.Contains("Many shops do not allow", window.Text, StringComparison.Ordinal);
        window.Click("Leave it off");
        Assert.False(window.Settings.SetupLab.BoughtSetupsAllowed);
        Assert.True(evening.View.Setups[1].Restricted);

        window.Click("The engineer may see them").Click("I have read them, allow it");
        Assert.True(window.Settings.SetupLab.BoughtSetupsAllowed);
        Assert.False(evening.View.Setups[1].Restricted);
        // Off at once, and the note comes only once.
        window.Click("The engineer may see them");
        Assert.True(evening.View.Setups[1].Restricted);
        window.Click("The engineer may see them");
        Assert.False(evening.View.Setups[1].Restricted);
        Assert.False(window.Undo().Settings.SetupLab.BoughtSetupsAllowed);
    }

    [Fact]
    public void What_the_app_keeps_after_a_drive_is_chosen_here()
    {
        var window = new SetupWindow(Two(), height: 1500).Click("Setups").Click("In testing and practice").Click("Never").Click("A summary of every session");
        Assert.Equal((RecordWhen.Never, false), (window.Settings.SetupLab.Telemetry, window.Settings.SetupLab.Summaries));
        Assert.True(window.Undo().Settings.SetupLab.Summaries);
        Assert.Equal(RecordWhen.TestingAndPractice, window.Undo().Settings.SetupLab.Telemetry);
    }

    [Fact]
    public void Another_balance_is_told_beside_the_times_once_it_is_likely()
    {
        var (evening, random) = (Two(), new Random(5));
        foreach (var side in SetupStage.Drive(random, "ABABA", new Truth()))
        {
            var (balance, slides) = side.Other ? (0.5, 1.1) : (1.0, 0.2);
            var run = side.Run with { Passes = [.. side.Run.Laps.Select(lap => (lap.Number, Balance: (float)(balance + (0.05 * Bell(random))))).Select(lap => new CornerPass { Corner = 1, Lap = lap.Number, Time = 9, BalanceEntry = lap.Balance, BalanceMiddle = lap.Balance, BalanceExit = lap.Balance, SlideSeconds = (float)(slides + (0.05 * Bell(random))) })] };
            evening.Lab.Learn(Sim.IRacing, "demogt3", "stage", run, side.Other ? Race : Fixed);
        }
        var window = new SetupWindow(evening).Click("Results");
        Assert.DoesNotContain("understeer", window.Text, StringComparison.Ordinal);
        window.Click("race_v3", right: -42);                              // the arrow before the name
        Assert.Contains("It has less understeer (proven). It slides more, by 0.", window.Sentences, StringComparison.Ordinal);
    }

    [Fact]
    public void Which_balance_suits_him_in_a_car_adds_up_over_all_tracks()
    {
        var (evening, random) = (Two(), new Random(5));
        void Go(string track) => evening.NewSession(evening.Stage.Info with { Track = evening.Stage.Info.Track with { Key = track, Name = track } });
        foreach (var track in new[] { "one", "two", "three" })
        {
            Assert.False(evening.View.Suits.IsKnown);
            Go(track);
            foreach (var side in SetupStage.Drive(random, "ABA ABA", new Truth(Gain: 1, Noise: 0.2)))
            {
                var run = side.Run with { Passes = [.. side.Run.Laps.Select(lap => new CornerPass { Corner = 1, Lap = lap.Number, Time = 9, BalanceEntry = Understeer(), BalanceMiddle = Understeer(), BalanceExit = Understeer() })] };
                evening.Lab.Learn(Sim.IRacing, "demogt3", track, run, side.Other ? Race : Fixed);
                float Understeer() => (float)((side.Other ? 1.5 : 0.5) + (0.05 * Bell(random)));
            }
        }
        Assert.Equal((new Suits(0, 3), new Suits(0, 3)), (evening.View.Suits, evening.Lab.ForAi().Suits));
        const string words = "In this car the setup with more understeer was the better one for a race 3 of 3 times, on all your tracks together.";
        Assert.Contains(words, new SetupWindow(evening).Click("Results").Sentences, StringComparison.Ordinal);
        // It is worth most where he has never been, and another car knows nothing of it.
        Go("four");
        Assert.Contains(words, new SetupWindow(evening).Click("Results").Sentences, StringComparison.Ordinal);
        evening.NewSession(evening.Stage.Info with { PlayerCar = new PlayerCarInfo { Path = "othercar", Name = "Other" }, Setup = Fixed });
        Assert.Equal(default, evening.View.Suits);
    }

    [Theory]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, true)]
    [InlineData(2, 2, false)]
    [InlineData(5, 3, false)]
    public void A_balance_is_named_only_when_two_of_three_comparisons_say_the_same(int less, int more, bool isKnown) => Assert.Equal(isKnown, new Suits(less, more).IsKnown);

    [Fact]
    public void What_the_clicks_in_the_cockpit_brought_is_listed_afterwards()
    {
        var evening = Two();
        var knob = 4f;
        evening.Stage.Cockpit = player =>
        {
            evening.Sit(player);
            player.Controls[(int)InCarControl.TractionControl] = knob;
        };
        evening.Drive(16, each: lap =>
        {
            knob = lap >= 10 ? 3 : 4;
            evening.Stage.Cars[0].LapTime = lap > 10 ? 59 : 60;
        });
        var window = new SetupWindow(evening).Click("Results");
        Assert.Contains("Traction control 4 \u2192 3", window.Text, StringComparison.Ordinal);
        Assert.Contains("Leaning better, 0.", window.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_driver_says_where_a_setup_is_from_and_a_slip_with_the_bin_can_be_undone()
    {
        var evening = new SetupEvening(Fixed);
        // Home sends him to this page, and there the question stands with its answers.
        Assert.Equal("Say where the setup on your car is from.", evening.Lab.State.Text);
        // The driver on the grid is told what can spoil his race, and this cannot.
        Assert.True(CheckUp.Of([() => Checks.Parts([new PartStatus("Setup", evening.Lab.State.Health, evening.Lab.State.Text, "Setup")])]).Ready);
        var window = new SetupWindow(evening);
        Assert.Contains("Where is \"fixed\" from?", window.Text, StringComparison.Ordinal);
        window.Click("My own");
        Assert.Equal((SetupOrigin.Own, false), (evening.View.Setups[0].Origin, evening.View.Setups[0].Restricted));
        Assert.DoesNotContain("Where is", window.Text, StringComparison.Ordinal);
        Assert.Equal("Every clean lap in practice counts.", evening.Lab.State.Text);
        window.Click("Setups");

        window.Click("My own", right: 200);                               // the bin beside it
        Assert.Empty(evening.View.Setups);
        window.Click("Undo");
        Assert.Equal(SetupOrigin.Own, evening.View.Setups[0].Origin);
    }

    /// <summary>On the first evening old telemetry brings what he has driven in months.</summary>
    [Fact]
    public void Many_setups_from_old_telemetry_are_no_reason_to_nag_and_one_answer_is_enough_for_a_folder()
    {
        var evening = new SetupEvening(Fixed with { Origin = SetupOrigin.Game });
        var laps = new[] { new LapRecord { Number = 2, Time = 60 } };
        for (var i = 1; i <= 7; i++)
            evening.Lab.Learn(Sim.IRacing, "demogt3", "stage", new TestRun("", DateTimeOffset.UnixEpoch.AddDays(i), "", [], laps, [], []) { Session = i }, Gt3($"{(i <= 4 ? "Season 3\\" : "")}old {i}", i, ("Chassis/Rear/ArbBlades", $"{i}"), ("Chassis/Rear/RearWingAngle", $"{i} degrees"), ("Chassis/FrontBrakes/ArbBlades", $"{i}"), ("Chassis/LeftFront/SpringRate", $"{100 + (20 * i)} N/mm"), ("Chassis/LeftRear/SpringRate", $"{100 + (20 * i)} N/mm")));
        Assert.Equal(7, evening.View.Setups.Count(entry => entry.Origin == SetupOrigin.Unknown));
        Assert.Equal("Every clean lap in practice counts.", evening.Lab.State.Text);

        var window = new SetupWindow(evening, height: 1400);
        Assert.DoesNotContain("Where is", window.Text, StringComparison.Ordinal);
        window.Click("Setups");
        Assert.Contains("All 4 in Season 3", window.Text, StringComparison.Ordinal);
        Assert.Contains("The other 3", window.Text, StringComparison.Ordinal);
        window.Click("Not said yet").Click("Bought");
        Assert.Equal(4, evening.View.Setups.Count(entry => entry.Setup is { Told: SetupOrigin.Bought, Name: var name } && name.StartsWith("Season 3", StringComparison.Ordinal)));
        Assert.Equal(3, evening.View.Setups.Count(entry => entry.Setup.Told == SetupOrigin.Unknown));
        window.Click("Undo");
        Assert.Equal(7, evening.View.Setups.Count(entry => entry.Origin == SetupOrigin.Unknown));
    }

    [Fact]
    public void A_long_shelf_begins_with_the_last_ones()
    {
        var evening = new SetupEvening(Fixed);
        for (var i = 1; i <= 9; i++) evening.Load(Gt3($"version {i}", i, ("Chassis/Rear/ArbBlades", $"{i}"), ("Chassis/Rear/RearWingAngle", $"{i} degrees")));
        var window = new SetupWindow(evening, height: 1400).Click("Setups");
        Assert.Contains("\nversion 9\n", window.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\nversion 1\n", window.Text, StringComparison.Ordinal);
        Assert.Contains("\nversion 1\n", window.Click("Show all 10").Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Show all", window.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void One_corner_is_tested_with_the_next_lap_in_large_letters()
    {
        var evening = Two();
        KnowCorners(evening);
        var window = new SetupWindow(evening).Click("One corner").Click("Turn 1").Click("The Loop").Click("Start");
        Assert.Contains("Next lap: gear 2", window.Text, StringComparison.Ordinal);
        for (var lap = 1; lap <= 8; lap++) Pass(evening, lap, lap is > 2 and < 7);
        Assert.Contains("From now on: gear 3", window.Wait().Text, StringComparison.Ordinal);
        Assert.Contains("Gear 3: proven better", window.Text, StringComparison.Ordinal);
        Assert.Contains("faster in this corner", window.Text, StringComparison.Ordinal);
        // The app finds one more corner before this one: the test goes on, under another number.
        KnowCorners(evening, isNew: true);
        Assert.Equal((3, 8), (evening.View.Trial!.Plan.Corner, evening.View.Trial.Done));
        Assert.Contains("The Loop", window.Wait().Text, StringComparison.Ordinal);
        // What came out of it does not vanish with the end of the test.
        window.Click("End the test");
        Assert.Contains("Gear 3: proven better", window.Text, StringComparison.Ordinal);
        window.Click("Plan the next test");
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
        var window = new SetupWindow(evening).Click("One corner");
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
        Assert.Equal(["Turn 1", "The Loop", "Right-hander at 3480 m"], tomorrow.Corners.Values);
        Assert.Equal((4, 83f), tomorrow.Habits[1]);
    }

    /// <param name="isNew">With one more corner between the first and the second.</param>
    private static void KnowCorners(SetupEvening evening, bool isNew = false)
    {
        Corner[] corners =
        [
            new() { Official = 1, BrakingStart = 0.17f, Entry = 0.18f, Apex = 0.2f, Exit = 0.23f }, .. isNew ? new[] { new Corner { BrakingStart = 0.37f, Entry = 0.38f, Apex = 0.4f, Exit = 0.42f } } : [],
            new() { Name = "The Loop", BrakingStart = 0.57f, Entry = 0.58f, Apex = 0.6f, Exit = 0.64f }, new() { BrakingStart = 0.84f, Entry = 0.85f, Apex = 0.87f, Exit = 0.9f },
        ];
        typeof(TrackModel).GetProperty(nameof(TrackModel.Corners))!.SetValue(evening.Stage.Race.Track, corners.Select((corner, i) => corner with { Number = i + 1 }).ToArray());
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
        var window = new SetupWindow(evening).Click("Its name").Type("soft rear").Click("Its name").Type("stiff rear");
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
        var window = new SetupWindow(evening, height: 1200);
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
    public void Nothing_is_cut_off_or_covered_in_any_window(int width, int height, float scale)
    {
        var evening = Two();
        KnowCorners(evening);
        var window = new SetupWindow(evening, width, height, scale);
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
                Assert.Empty(window.CutOff().Concat(window.OnTopOfEachOther()));
                window.ScrollDown();
            }
        }
    }

    [Fact]
    public void Before_the_first_drive_and_in_the_search_the_page_is_calm()
    {
        var window = new SetupWindow(new SetupLab(new MemoryKnowledge(), new StageCars(), RunAtOnce.Instance));
        Assert.Contains("Get into a car once", window.Text, StringComparison.Ordinal);
        window = new SetupWindow(Two()).Search("bought");
        Assert.Contains("The engineer may see them", window.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Start", window.Text, StringComparison.Ordinal);
    }
}
