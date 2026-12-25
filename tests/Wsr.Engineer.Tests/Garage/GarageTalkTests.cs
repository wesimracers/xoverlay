using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>Conversations that take another way than the plan: a no, second thoughts, late answers, other cars, games that show little.</summary>
public sealed class GarageTalkTests
{
    private static GarageStage Garage(Sim sim = Sim.IRacing, SessionKind kind = SessionKind.Testing, Dictionary<string, string>? setup = null)
    {
        var stage = new GarageStage(setup ?? GarageSetups.Gt3(), sim, kind, car: "bmwm4gt3", cars: new CarLibrary(), manual: static _ => "RACER | GARAGE\nFRONT\nHEAVE SPRING\nIt holds the nose up.\nTIRE DATA\nCOLD PRESSURES\nStart with 152 kPa.\nRACER | USER MANUAL\t1\n");
        stage.IsOwn();
        return stage;
    }

    /// <summary>He listens until he has heard this, and to its end.</summary>
    private static void Hear(GarageStage stage, string call, int from = 0, double within = 60)
    {
        Assert.True(stage.Until(() => stage.Said.Skip(from).Contains(call), within), $"No {call} in: {string.Join(", ", stage.Said.Skip(from))}");
        stage.Live(5);
    }

    private static void Say(GarageStage stage, string words, string answer)
    {
        var from = stage.Line.Heard.Count;
        Assert.True(stage.Tell(words), $"\"{words}\" is not understood");
        Hear(stage, answer, from);
    }

    private static string Text(GarageStage stage, string call) => stage.Line.Heard.Last(heard => heard.Call.Name == call).Text;

    /// <summary>A run to the last lap that counts, and back into the garage.</summary>
    private static void Run(GarageStage stage)
    {
        var from = stage.Line.Heard.Count;
        stage.GoOut();
        Hear(stage, "test.enough", from, 2000);
        stage.ComeIn();
        stage.Live(4);
    }

    /// <summary>The first change is asked for.</summary>
    private static GarageStage AtFirstChange(Sim sim = Sim.IRacing, int minutes = 45)
    {
        var stage = Garage(sim);
        Say(stage, $"Let's test the setup, I have {minutes} minutes and it pushes on exit.", "setup.offer");
        Say(stage, "Quick.", "test.first-run");
        Run(stage);
        Hear(stage, "test.change");
        return stage;
    }

    /// <summary>He has worked off the list.</summary>
    private static void DoTheList(GarageStage stage)
    {
        stage.Change([.. stage.Desk.Card.Steps.SelectMany(step => GarageSetups.PathsOf(step.Text, stage.Values).Select(path => (path, step.To.Replace("about ", "", StringComparison.Ordinal))))]);
        stage.Live(8);
    }

    /// <summary>The first change was driven, and he is asked how it feels.</summary>
    internal static GarageStage AtFirstChangeDriven()
    {
        var stage = AtFirstChange();
        DoTheList(stage);
        Run(stage);
        return stage;
    }

    /// <summary>The new version and then the old one again were driven, and he is asked what to keep.</summary>
    internal static GarageStage AtTheDecision()
    {
        var stage = AtFirstChange();
        DoTheList(stage);
        Run(stage);
        Say(stage, "Better.", "test.choose");
        Say(stage, "Yes.", "test.back");
        DoTheList(stage);
        Run(stage);
        Say(stage, "Worse.", "test.choose");
        return stage;
    }

    private static TestForAi Test(GarageStage stage) => stage.Lab.ForAi().Test!;

    // ---- what he does not want ----

    [Fact]
    public void Whoever_does_not_want_to_keep_it_is_asked_what_he_wants()
    {
        var stage = AtTheDecision();
        Say(stage, "I don't want to keep it.", "test.instead");
        Assert.Equal(TestPhase.Choose, Test(stage).Phase);
        Say(stage, "The setup from before.", "test.change");
        Assert.Empty(Test(stage).Kept!);
    }

    /// <summary>The old one is on the car: "keep it" without a word more would be a riddle, "leave it like that" is none.</summary>
    [Theory]
    [InlineData("Leave it like that.", 0)]
    [InlineData("Keep the old one.", 0)]
    [InlineData("Take the new one.", 2)]
    public void On_the_way_back_the_one_stays_that_he_means(string said, int kept)
    {
        var stage = AtTheDecision();
        Assert.Equal(["The new version", "Once more", "As it is now"], Test(stage).Answers);
        Say(stage, said, "test.change");
        Assert.Equal(kept, Test(stage).Kept!.Count);
    }

    [Fact]
    public void A_change_that_he_does_not_want_goes_and_he_hears_the_next_one()
    {
        foreach (var said in new[] { "Skip this one.", "No, not the wing.", "" })
        {
            var stage = AtFirstChange(minutes: 90);
            Assert.Contains("rear wing", Text(stage, "test.change"), StringComparison.Ordinal);
            var from = stage.Line.Heard.Count;
            if (said.Length > 0) Assert.True(stage.Tell(said));
            else stage.Press(CommandKind.Dismiss);
            Hear(stage, "test.change", from);
            Assert.DoesNotContain("test.ready", stage.Said);
            Assert.DoesNotContain("rear wing", Text(stage, "test.change"), StringComparison.Ordinal);
            Assert.Equal((TestPhase.Load, 2), (Test(stage).Phase, Test(stage).Run));
            Assert.DoesNotContain(stage.Desk.Card.Steps, step => step.Text == "Rear wing");
        }
    }

    [Fact]
    public void Whoever_stops_in_the_middle_hears_that_the_change_is_still_on_the_car()
    {
        var stage = AtFirstChange();
        DoTheList(stage);
        stage.GoOut();
        stage.Live(200);
        stage.ComeIn();
        Say(stage, "Stop the test.", "test.done");
        Assert.StartsWith("The test is over. The last change is still on the car", Text(stage, "test.done"), StringComparison.Ordinal);
        Assert.Null(stage.Lab.ForAi().Test);
    }

    /// <summary>He knows the question by now and presses before it is over.</summary>
    [Theory]
    [InlineData(CommandKind.Dismiss, "setup.later")]
    [InlineData(CommandKind.Confirm, "setup.complaint")]
    public void An_answer_in_the_middle_of_a_question_is_one_and_the_question_does_not_come_back(CommandKind button, string answer)
    {
        var stage = new GarageStage(GarageSetups.Gt3(), car: "bmwm4gt3", cars: new CarLibrary());
        Assert.True(stage.Tell("I want to test something."));
        // He is at "How long ..." now.
        Assert.True(stage.Until(() => stage.Line.State == LineState.Speaking, 10));
        stage.Press(button);
        stage.Live(90);
        Assert.Contains(answer, stage.Said);
        Assert.DoesNotContain("setup.time", stage.Said.SkipWhile(call => call != answer));
    }

    // ---- the right moment to ask for his time ----

    private static GarageStage Test(Action<GarageStage> begins) => new(GarageSetups.Gt3(), car: "bmwm4gt3", cars: new CarLibrary(), begins: begins);

    [Fact]
    public void Whoever_sits_down_in_the_car_at_once_is_asked_there_how_long_he_has()
    {
        var stage = Test(stage => stage.Sits = true);
        Hear(stage, "setup.open", within: 15);
        Say(stage, "About 45 minutes.", "lead.time");
        Assert.Equal(1, stage.Said.Count(call => call == "setup.open"));
    }

    [Fact]
    public void Sitting_down_does_not_end_the_question_and_driving_off_leaves_time_for_the_answer()
    {
        var stage = Test(stage => stage.Live(5));
        stage.Sits = true;
        stage.Live(10);
        Assert.Equal(1, stage.Said.Count(call => call == "setup.open"));
        Assert.True(stage.Director.Handle(new AppCommand(CommandKind.Confirm), stage.Race));
        Hear(stage, "lead.time");
        stage = Test(stage => stage.Sits = true);
        Hear(stage, "setup.open", within: 15);
        stage.GoOut();
        stage.Live(60);
        Assert.False(stage.Desk.TakesButtons);
        Say(stage, "About 45 minutes.", "lead.time");
    }

    /// <summary>Without a word: two buttons make the time longer or shorter, one agrees, and the card shows what it is.</summary>
    [Fact]
    public void His_time_can_be_set_with_buttons_too()
    {
        var stage = Test(stage => stage.Sits = true);
        stage.Settings.Buttons.Always.Add(new Mapping { Input = "Joy:wheel:1", Action = new() { Kind = ActionKind.App, Command = new AppCommand(CommandKind.BetterThanBefore).ToString() } });
        stage.Settings.Buttons.Always.Add(new Mapping { Input = "Joy:wheel:2", Action = new() { Kind = ActionKind.App, Command = new AppCommand(CommandKind.WorseThanBefore).ToString() } });
        Hear(stage, "setup.open", within: 15);
        Assert.Equal("45 minutes", stage.Desk.Card.Proposal);
        Assert.Contains(stage.Desk.Card.Keys, key => key.Meaning == "Longer");
        Assert.Contains(stage.Desk.Card.Keys, key => key.Meaning == "Shorter");
        Assert.True(stage.Director.Handle(new AppCommand(CommandKind.BetterThanBefore), stage.Race));
        stage.Live(1);
        Assert.Equal("60 minutes", stage.Desk.Card.Proposal);
        Assert.True(stage.Director.Handle(new AppCommand(CommandKind.Confirm), stage.Race));
        Hear(stage, "lead.time");
        Assert.Contains("one hour", Text(stage, "lead.time"), StringComparison.Ordinal);
    }

    /// <summary>A driver came back from a test session to leave it, and was asked how long he had, one second before the game was closed.</summary>
    [Fact]
    public void Whoever_comes_back_from_the_track_is_not_asked_how_long_he_has()
    {
        var stage = Test(stage => stage.GoOut());
        stage.Live(100);
        stage.ComeIn();
        stage.Live(120);
        Assert.DoesNotContain("setup.open", stage.Said);
        // He can still begin it himself, and the next session is a new one.
        stage.IsOwn();
        Say(stage, "I have 45 minutes and it pushes on exit.", "setup.offer");
        var next = Test(stage => stage.GoOut());
        next.Live(100);
        next.NextSession();
        Hear(next, "setup.open");
    }

    // ---- second thoughts and late answers ----

    [Fact]
    public void Whoever_thinks_again_does_not_lose_the_plan()
    {
        var stage = Garage();
        stage.WantsTest();
        Say(stage, "About 45 minutes.", "setup.complaint");
        Say(stage, "The rear.", "test.when");
        var from = stage.Line.Heard.Count;
        Assert.True(stage.Tell("No, the front."));
        Hear(stage, "test.when", from);
        Say(stage, "After.", "setup.offer");
        Say(stage, "Quick.", "test.first-run");
        Assert.Equal((Feeling.Understeer, FeelingPhase.Exit), (Test(stage).Complaint, stage.Lab.View.Test!.Where));
    }

    [Fact]
    public void Whoever_answers_after_minutes_is_still_understood()
    {
        var stage = Garage();
        stage.WantsTest();
        stage.Live(200);
        Say(stage, "About 45 minutes.", "setup.complaint");
        // One moment: the question stays, and nothing is asked again meanwhile.
        Say(stage, "One moment.", "radio.copy");
        stage.Live(100);
        Assert.Equal("radio.copy", stage.Said.Last());
        Say(stage, "It pushes on exit.", "setup.offer");
        // Half an hour later "yes" is about something else.
        stage.Live(1800);
        stage.Tell("Yes.");
        stage.Live(20);
        Assert.Equal("setup.offer", stage.Said.Last(call => call.StartsWith("setup.", StringComparison.Ordinal) || call.StartsWith("test.", StringComparison.Ordinal)));
        Assert.Null(stage.Lab.ForAi().Test);
    }

    [Fact]
    public void Laps_are_a_time_too_and_all_evening_is_a_long_one()
    {
        foreach (var (said, least, most) in new[] { ("Twenty laps.", 30, 45), ("All evening.", 120, 120), ("Three quarters of an hour.", 45, 45) })
        {
            var stage = Garage();
            stage.WantsTest();
            Say(stage, said, "setup.complaint");
            Say(stage, "It pushes on exit.", "setup.offer");
            Say(stage, "Quick.", "test.first-run");
            Assert.InRange((stage.Lab.View.Test!.EndsAt - stage.Lab.Clock) / 60, least - 2, most + 1);
        }
    }

    /// <summary>His word decides what may leave this PC, so it counts for the setup that he was asked about and for no other.</summary>
    [Fact]
    public void Whose_setup_it_is_he_says_of_the_one_he_was_asked_about()
    {
        var stage = new GarageStage(GarageSetups.Gt3(), car: "bmwm4gt3", cars: new CarLibrary());
        stage.WantsTest();
        Say(stage, "45 minutes, and it pushes on exit.", "setup.origin");
        stage.Load(new(GarageSetups.Gt3()) { ["Chassis/FrontBrakes/ArbBlades"] = "6" });
        Say(stage, "It's my own.", "setup.origin");
        Assert.True(stage.Lab.ForAi().OnCar!.IsRestricted);
        Say(stage, "It's my own.", "setup.offer");
        Assert.False(stage.Lab.ForAi().OnCar!.IsRestricted);
    }

    [Fact]
    public void In_the_next_session_a_running_test_goes_on_and_one_that_is_over_is_not_told_again()
    {
        var stage = AtFirstChange();
        var from = stage.Line.Heard.Count;
        stage.NextSession();
        Hear(stage, "test.change", from);
        DoTheList(stage);
        Run(stage);
        Say(stage, "Better.", "test.choose");
        Say(stage, "Stop the test.", "test.done");

        var driver = new GarageDriver(stage = Garage()).Evening(90);
        Assert.Contains("test.done", driver.Calls);
        from = stage.Line.Heard.Count;
        stage.NextSession();
        stage.Live(60);
        Assert.DoesNotContain(stage.Said.Skip(from), call => call.StartsWith("test.", StringComparison.Ordinal));
    }

    /// <summary>Practice ends in the middle of a test, and then comes the race: there he hears and sees all his times, and nobody asks him about a setup.</summary>
    [Fact]
    public void In_the_race_after_it_an_open_test_waits()
    {
        var stage = AtFirstChange();
        DoTheList(stage);
        Assert.True(stage.Race.FeelsFirst);
        var from = stage.Line.Heard.Count;
        stage.NextSession(SessionKind.Race);
        Assert.False(stage.Race.FeelsFirst);
        stage.GoOut();
        stage.Live(4.2 * stage.UsualLap);
        Say(stage, "What was my last lap?", "answer.last-lap");
        Assert.DoesNotContain(stage.Director.Calls.All, remark => remark.Why.StartsWith("a setup test was running", StringComparison.Ordinal));
        stage.ComeIn();
        stage.Live(60);
        Assert.DoesNotContain(stage.Said.Skip(from), call => call.StartsWith("test.", StringComparison.Ordinal));

        stage.NextSession();
        Run(stage);
        Hear(stage, "test.feeling");
        Assert.True(stage.Race.FeelsFirst);
    }

    /// <summary>The game goes on to the next session while he is speaking.</summary>
    [Fact]
    public void A_session_that_ends_in_the_middle_of_his_sentence_does_not_leave_him_without_a_word()
    {
        var stage = new GarageStage(GarageSetups.Gt3(), car: "bmwm4gt3", cars: new CarLibrary());
        Assert.True(stage.Tell("I want to test something."));
        Assert.True(stage.Until(() => stage.Line.State == LineState.Speaking, 10));
        stage.NextSession();
        stage.IsOwn();
        stage.Live(30);
        Say(stage, "45 minutes, and it pushes on exit.", "lead.try");
    }

    // ---- on the track ----

    [Fact]
    public void A_test_that_is_planned_on_the_track_begins_there()
    {
        var stage = Garage();
        stage.GoOut();
        stage.Live(200);
        Say(stage, "Let's test the setup, I have 45 minutes and it pushes on exit.", "setup.first");
        Say(stage, "Quick.", "radio.copy");
        Hear(stage, "test.first-run", within: 120);
    }

    [Theory]
    [InlineData("Second or third gear in turn five?")]
    [InlineData("Let me try second gear in turn five.")]
    public void Two_ways_through_a_corner_are_tried_in_practice_and_never_in_a_race(string said)
    {
        var stage = Garage(kind: SessionKind.Practice);
        stage.GoOut();
        stage.Live(400);
        Say(stage, said, "trial.start");
        Assert.Equal((TrialKind.Gear, 3, 2), stage.Lab.ForAi().Trial is { } trial ? (trial.Kind, trial.First, trial.Second) : default);

        stage = Garage(kind: SessionKind.Race);
        stage.GoOut();
        stage.Live(400);
        Say(stage, said, "setup.race");
        Assert.Null(stage.Lab.ForAi().Trial);
    }

    [Theory]
    [InlineData("The car in front is sliding all over the place.")]
    [InlineData("He keeps running wide.")]
    [InlineData("The guy ahead is really loose.")]
    public void What_another_car_does_is_no_complaint_about_his_own(string said)
    {
        var stage = Garage(kind: SessionKind.Race);
        stage.GoOut();
        stage.Live(300);
        Assert.False(stage.Tell(said));
        stage.Live(20);
        Assert.DoesNotContain(stage.Said, call => call.StartsWith("feel.", StringComparison.Ordinal));
        Assert.Empty(stage.Lab.ForAi().Said);
        // His own car is another matter.
        Say(stage, "It keeps pushing on exit.", "feel.cockpit");
    }

    /// <summary>No list of cars is always right. The game itself shows what can be turned in the one he sits in.</summary>
    [Theory]
    [InlineData("bmwm4gt3", InCarControl.TractionControl, true, "From the seat you can increase the traction control")]
    [InlineData("bmwm4gt3", InCarControl.Abs, true, "Noted.")]
    // On this one the second of two dials is the gain, and its setup shows no slip.
    [InlineData("porsche963gtp", InCarControl.TractionControl2, true, "From the seat you can increase the traction control gain")]
    [InlineData("porsche963gtp", InCarControl.TractionControl, true, "Noted.")]
    // A game that shows no dial at all says nothing about the car.
    [InlineData("bmwm4gt3", InCarControl.TractionControl, false, "From the seat you can increase the traction control")]
    public void Only_what_the_game_shows_in_the_cockpit_is_advised_in_a_race(string car, InCarControl dial, bool isShown, string answer)
    {
        var stage = new GarageStage(car == "bmwm4gt3" ? GarageSetups.Gt3() : GarageSetups.Prototype(), kind: SessionKind.Race, car: car, cars: new CarLibrary())
        {
            Dials = player =>
            {
                Array.Fill(player.Controls, float.NaN);
                if (isShown) (player.Controls[(int)InCarControl.BrakeBias], player.Controls[(int)dial]) = (52, 4);
            },
        };
        stage.IsOwn();
        stage.GoOut();
        stage.Live(400);
        Say(stage, "No traction out of the corners.", "feel.cockpit");
        Assert.StartsWith(answer, Text(stage, "feel.cockpit"), StringComparison.Ordinal);
    }

    // ---- games that show little ----

    /// <summary>"What each car allow to change inside the car and what can change on pit": the crews of iRacing's LMP3 change the flap of its wing and the dive planes.</summary>
    [Fact]
    public void What_the_crew_can_change_at_a_stop_is_advised_in_a_race_too()
    {
        // With a fixed setup nobody knows whether he may.
        Assert.DoesNotContain("stop", Answer(isFixed: true), StringComparison.Ordinal);
        Assert.Equal("Now move the brake bias rearward, at the stop lower the wing flap.", Answer(isFixed: false));

        static string Answer(bool isFixed)
        {
            var stage = new GarageStage(new(GarageSetups.Prototype()) { ["TiresAero/AeroSettings/RearWingFlapAngle"] = "5 degrees", ["TiresAero/AeroSettings/FrontDivePlanes"] = "MDF" }, kind: SessionKind.Race, car: "ligierjsp320", cars: new CarLibrary(), isFixed: isFixed)
            {
                // The game shows a dial for the brakes, and nothing that helps against this.
                Dials = player =>
                {
                    Array.Fill(player.Controls, float.NaN);
                    (player.Controls[(int)InCarControl.BrakeBias], player.Controls[(int)InCarControl.ThrottleShape]) = (52, 3);
                },
            };
            stage.GoOut();
            stage.Live(300);
            Say(stage, "It pushes in the fast corners.", "feel.cockpit");
            return Text(stage, "feel.cockpit");
        }
    }

    [Fact]
    public void In_LMU_he_takes_his_word_until_the_car_is_out()
    {
        var stage = AtFirstChange(Sim.LeMansUltimate);
        DoTheList(stage);
        Say(stage, "It's done.", "test.seen-later");
        Assert.DoesNotContain("test.still-open", stage.Said);
        stage.GoOut();
        Hear(stage, "test.ready");
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Whoever_drives_off_with_half_of_the_list_hears_that_and_not_that_all_of_it_is_on_the_car(Sim sim)
    {
        var stage = AtFirstChange(sim);
        Assert.Equal(["Rear wing", "Front ride height"], stage.Desk.Card.Steps.Select(step => step.Text));
        stage.Change(("Chassis/LeftFront/RideHeight", "51.5 mm"), ("Chassis/RightFront/RideHeight", "51.5 mm"));
        stage.GoOut();
        Hear(stage, "test.part");
        Assert.True(stage.Until(() => stage.Said.Last() == "test.enough", 2000));
        Assert.DoesNotContain("test.ready", stage.Said);
        Assert.DoesNotContain("test.wrong", stage.Said);
    }

    [Fact]
    public void Where_a_game_shows_no_setup_he_says_that_and_not_that_there_is_no_car()
    {
        var stage = Garage(Sim.RFactor2, setup: []);
        stage.GoOut();
        stage.Live(200);
        stage.ComeIn();
        Say(stage, "Let's test the setup.", "setup.no-car");
        Assert.StartsWith("This game doesn't show me your setup.", Text(stage, "setup.no-car"), StringComparison.Ordinal);
    }

    // ---- the manual ----

    [Fact]
    public void The_passage_of_the_manual_never_hides_what_there_is_to_do()
    {
        var stage = Garage();
        stage.WantsTest();
        Say(stage, "What does the manual say about the heave spring?", "manual.found");
        Assert.StartsWith("It holds the nose up.", stage.Desk.Card.Passage, StringComparison.Ordinal);
        Say(stage, "45 minutes, and it pushes on exit.", "setup.offer");
        Assert.Equal("", stage.Desk.Card.Passage);
        Assert.NotEmpty(stage.Desk.Card.Steps);
    }

    [Fact]
    public void While_he_drives_the_passage_waits_for_him()
    {
        var stage = Garage(kind: SessionKind.Practice);
        stage.GoOut();
        stage.Live(300);
        Say(stage, "What does the manual say about the heave spring?", "manual.found");
        Assert.Equal("Page one of the manual. You can read it in the garage.", Text(stage, "manual.found"));
        stage.Live(300);
        stage.ComeIn();
        stage.Live(5);
        Assert.StartsWith("It holds the nose up.", stage.Desk.Card.Passage, StringComparison.Ordinal);
    }
}
