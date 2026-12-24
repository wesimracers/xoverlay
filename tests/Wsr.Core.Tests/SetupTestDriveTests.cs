using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>A test evening from the wheel: four buttons, and everything that goes wrong on a real one.</summary>
public sealed class SetupTestDriveTests
{
    private const CommandKind Better = CommandKind.BetterThanBefore, Same = CommandKind.SameAsBefore, Worse = CommandKind.WorseThanBefore, Next = CommandKind.NextTestStep;
    private readonly Bench _bench = new();
    private readonly Contender _first = new("fixed", Gt3("fixed"), [], "");

    /// <summary>The lab as far as a test sees it. The numbers are what the test wants to see.</summary>
    private sealed class Bench : ITestBench
    {
        public ShelfSetup? Car;
        public Verdict Says = Verdict.LeaningBetter;
        public readonly Dictionary<long, float> Complaints = [];
        public readonly List<(Feeling Feeling, FeelingPhase Phase)> Notes = [];
        public readonly List<(string First, string Second)> Compared = [];
        public double Clock { get; set; }
        public double LapSeconds => 100;
        public bool ShowsSetups { get; set; } = true;
        public ShelfSetup? OnCar(Contender asked) => ShowsSetups ? Car : Known(asked.Sheet);
        public Evidence Compare(ShelfSetup first, ShelfSetup second)
        {
            Compared.Add((first.Name, second.Name));
            return Evidence.Nothing(Measure.LapTime) with { Verdict = Says, Gain = Says is Verdict.LeaningBetter or Verdict.LikelyBetter or Verdict.ProvenBetter ? 0.2f : -0.2f };
        }

        public float SizeOf(Feeling complaint, FeelingPhase phase, ShelfSetup setup) => Complaints.GetValueOrDefault(setup.Print, float.NaN);
        public Contender? OnTopOf(Contender change, SetupSheet setup) => Recipes.Make(setup, change.SettingId, change.Up, Facts);
        public void Note(Feeling feeling, FeelingPhase phase) => Notes.Add((feeling, phase));
        public void Check(Feeling answer, FeelingPhase phase, Evidence found) { }

        public static ShelfSetup Known(SetupSheet sheet) => new(SetupReader.PrintOf(sheet), sheet.Name, SetupOrigin.Own, 0, true, "", default, default, 0, sheet);

        public void Load(TestDrive test, SetupSheet sheet)
        {
            Car = Known(sheet);
            test.SetupChanged();
        }
    }

    private static readonly Contender Other = new("race_v3", Gt3("race_v3", 1, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/LeftRear/SpringRate", "180 N/mm"), ("Chassis/RightRear/SpringRate", "180 N/mm")), [], "");
    private static readonly Contender Wing = Recipes.Make(Gt3("fixed"), "rear-wing", 1, Facts)!, Bar = Recipes.Make(Gt3("fixed"), "rear-bar", 1, Facts)!, Diff = Recipes.Make(Gt3("fixed"), "diff-preload", 1, Facts)!;

    private TestDrive Begin(IReadOnlyList<Contender> others, int minutes = 60, bool thorough = false, Feeling complaint = Feeling.Good, FeelingPhase where = FeelingPhase.Everywhere)
    {
        _bench.Car ??= Bench.Known(_first.Sheet);
        return new TestDrive(_bench, TestPlanner.Plan(_first, others, minutes, thorough, 100, 0.35), minutes, complaint, where);
    }

    /// <summary>Out, a lap on cold tyres, laps that count, and in.</summary>
    private void Run(TestDrive test, int laps, string spoiled = "")
    {
        test.Lap("out lap", isOut: true);
        test.Lap("first lap on fresh tyres", isOut: false);
        for (var i = 0; i < laps; i++) test.Lap(spoiled, isOut: false);
        test.Lap("in lap", isOut: false);
        _bench.Clock += 90 + ((laps + 2) * 100);
    }

    private static string Order(TestDrive test) => string.Join(' ', test.View().Runs.Select(run => run.Who.Name));

    [Fact]
    public void A_whole_evening_works_with_the_buttons_of_the_wheel()
    {
        var test = Begin([Other], 32);
        Assert.Equal((TestPhase.Drive, 0, true), (test.View().Phase, test.View().At, test.View().Loaded));
        Run(test, 3);
        Assert.Equal((TestPhase.Load, "race_v3"), (test.View().Phase, test.View().Now.Name));
        _bench.Load(test, Other.Sheet);
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        Run(test, 3);
        Assert.Equal(TestPhase.Ask, test.View().Phase);
        Assert.True(test.Press(Better));
        Assert.Equal((TestPhase.Choose, Worse), (test.View().Phase, test.View().Suggested));
        Assert.True(test.Press(Next));                    // as planned: back to the first one
        _bench.Load(test, _first.Sheet);
        Run(test, 3);
        Assert.True(test.Press(Worse));
        Assert.Equal((TestPhase.Choose, Better), (test.View().Phase, test.View().Suggested));      // it leans to better: keep it
        Assert.True(test.Press(Next));
        Assert.True(test.IsDone);
        Assert.Equal("race_v3", test.View().First.Name);
        Assert.Equal([(Feeling.Better, FeelingPhase.Everywhere), (Feeling.Worse, FeelingPhase.Everywhere)], _bench.Notes);
    }

    [Fact]
    public void No_number_is_shown_before_the_driver_has_said_how_it_felt()
    {
        var test = Begin([Other]);
        Run(test, 3);
        _bench.Load(test, Other.Sheet);
        Run(test, 3);
        Assert.Null(test.View().Found);
        Assert.Empty(test.View().Results);
        test.Press(Same);
        Assert.NotNull(test.View().Found);
        test.Press(Next);
        _bench.Load(test, _first.Sheet);
        Assert.Single(test.View().Results);
        Run(test, 3);
        Assert.Empty(test.View().Results);                // the way back is a new question about the same setup
    }

    [Fact]
    public void Laps_with_the_old_setup_do_not_count_for_the_new_one()
    {
        var test = Begin([Other]);
        Run(test, 3);
        Assert.Equal("", test.View().LapNote);            // rolling in with the old one is no mistake
        test.Lap("out lap", isOut: true);
        test.Lap("", isOut: false);
        test.Lap("", isOut: false);
        Assert.Equal((TestPhase.Load, 0, "still the setup from before"), (test.View().Phase, test.View().Laps, test.View().LapNote));
    }

    [Fact]
    public void A_ride_height_is_ticked_when_the_garage_shows_it_and_not_when_a_screw_has_moved()
    {
        var car = Prototype("race");
        var (first, higher) = (new Contender("race", car, [], ""), Recipes.Make(car, "rear-ride-height", 1, null)!);
        _bench.Car = Bench.Known(car);
        var test = new TestDrive(_bench, TestPlanner.Plan(first, [higher], 30, thorough: false, 100, 0.35), 30);
        Run(test, 3);
        Assert.Equal((TestPhase.Load, "until the rear ride height shows 51.8 mm"), (test.View().Phase, Assert.Single(test.View().ToDo).Change.To));
        _bench.Load(test, Turned("-22.0 mm", "50.1 mm"));
        Assert.Equal((TestPhase.Load, false), (test.View().Phase, test.View().ToDo[0].Done));
        _bench.Load(test, Turned("-20.5 mm", "51.7 mm"));
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        Assert.Empty(test.View().Also);
        Run(test, 3);
        test.Press(Better);
        test.Press(Next);
        // On the way back the numbers are known, and the driver may load the first setup or turn the screw.
        Assert.Equal(("-20.5 mm", "-24.0 mm"), Assert.Single(test.View().ToDo).Change is var back ? (back.From, back.To) : default);

        static SetupSheet Turned(string pushrod, string height) => Prototype("race", 2, ("Chassis/Rear/PushrodLengthOffset", pushrod), ("Chassis/LeftRear/RideHeight", height), ("Chassis/RightRear/RideHeight", height));
    }

    [Fact]
    public void Lost_laps_only_take_longer()
    {
        var test = Begin([Other]);
        Run(test, 3);
        _bench.Load(test, Other.Sheet);
        Run(test, 2, "another car was just ahead");
        Assert.Equal((TestPhase.Drive, 0, "in lap"), (test.View().Phase, test.View().Laps, test.View().LapNote));
        Run(test, 3);
        Assert.Equal(TestPhase.Ask, test.View().Phase);
    }

    [Fact]
    public void When_time_runs_out_the_last_contenders_go_and_the_way_back_stays()
    {
        var test = Begin([Other, Wing, Bar], 60);
        var before = test.View().Runs.Count;
        Run(test, 3);
        _bench.Load(test, Other.Sheet);
        _bench.Clock += 25 * 60;                          // the phone rang
        Run(test, 3);
        test.Press(Better);
        test.Press(Next);
        Assert.Equal(7, before);
        Assert.Equal("fixed race_v3 fixed", Order(test));
    }

    [Fact]
    public void What_the_driver_really_changed_is_what_gets_tested()
    {
        var test = Begin([Wing]);
        Run(test, 3);
        Assert.Equal([("rear-wing", false), ("rear-ride-height", false)], test.View().ToDo.Select(item => (item.Change.SettingId, item.Done)));
        // The wing is done, the ride height forgotten, and the toe was moved by the way.
        _bench.Load(test, Gt3("fixed", 2, ("Chassis/Rear/RearWingAngle", "8 degrees"), ("TiresAero/AeroBalanceCalc/RearWingAngle", "8 degrees"), ("Chassis/FrontBrakes/TotalToeIn", "-0.8 mm")));
        var view = test.View();
        Assert.Equal([("rear-wing", true), ("rear-ride-height", false)], view.ToDo.Select(item => (item.Change.SettingId, item.Done)));
        Assert.Equal("front-toe", Assert.Single(view.Also).SettingId);
        Assert.Equal(TestPhase.Load, view.Phase);
        Run(test, 3);
        Assert.Equal(TestPhase.Ask, test.View().Phase);   // he drove it like that, so it counts like that
    }

    [Fact]
    public void Keep_it_builds_the_next_change_on_top_of_it()
    {
        var test = Begin([Wing, Bar], 60);
        Run(test, 3);
        var wing = Wing.Sheet with { Name = "fixed + wing" };
        _bench.Load(test, wing);
        Run(test, 3);
        test.Press(Better);
        test.Press(Better);                               // keep it, without the way back
        var view = test.View();
        Assert.Equal(("fixed + wing", "Rear anti-roll bar: 2 steps stiffer", TestPhase.Load), (view.First.Name, view.Now.Name, view.Phase));
        Assert.Equal("8 degrees", view.Now.Sheet.Values["Chassis/Rear/RearWingAngle"]);
        Assert.Equal(["3 > 5"], view.ToDo.Select(item => $"{item.Change.From} > {item.Change.To}"));
        // After it the way back leads to the new first setup, not to the old one.
        Assert.Equal("fixed + wing", view.Runs[view.At + 1].Who.Name);
    }

    [Fact]
    public void Another_amount_of_fuel_is_asked_for_every_time_the_file_is_loaded()
    {
        var full = new Contender("shop", Gt3("shop", 1, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/Rear/FuelLevel", "104.0 L")), [], "");
        var light = full.Sheet with { Values = new Dictionary<string, string>(full.Sheet.Values) { ["Chassis/Rear/FuelLevel"] = "50.0 L" } };
        var test = Begin([full], 90, thorough: true);
        for (var round = 0; round < 2; round++)
        {
            Run(test, test.View().Runs[0].Laps);
            if (round > 0) test.Press(Same);
            if (round > 0) test.Press(Same);
            _bench.Load(test, full.Sheet);
            Assert.Equal((TestPhase.Load, "104.0 L", "50.0 L", false), test.View() is var view && view.ToDo.Single(item => item.Change.SettingId == "fuel") is var fuel ? (view.Phase, fuel.Change.From, fuel.Change.To, fuel.Done) : default);
            _bench.Load(test, light);
            Assert.Equal(TestPhase.Drive, test.View().Phase);
            Run(test, test.View().Runs[0].Laps);
            test.Press(Same);
            test.Press(Next);
            _bench.Load(test, _first.Sheet);
        }
    }

    [Fact]
    public void A_change_that_was_not_saved_under_a_new_name_still_gets_one_here()
    {
        var test = Begin([Wing, Bar], 60);
        Run(test, 3);
        _bench.Load(test, Wing.Sheet);
        Run(test, 3);
        test.Press(Better);
        test.Press(Better);
        Assert.Equal("fixed, rear wing 1 step more wing", test.View().First.Name);
    }

    [Fact]
    public void Keep_it_after_the_way_back_lists_both_changes_because_the_old_setup_is_on_the_car()
    {
        var test = Begin([Wing, Bar], 60);
        Run(test, 3);
        _bench.Load(test, Wing.Sheet);
        Run(test, 3);
        test.Press(Better);
        test.Press(Next);
        _bench.Load(test, _first.Sheet);
        Run(test, 3);
        test.Press(Worse);
        test.Press(Better);
        Assert.Equal(["rear-wing", "rear-ride-height", "rear-bar"], test.View().ToDo.Select(item => item.Change.SettingId).Order(StringComparer.Ordinal).Reverse());
    }

    [Fact]
    public void Once_more_adds_a_run_and_go_back_after_the_way_back_drops_the_contender()
    {
        var test = Begin([Other, Bar], 120, thorough: true);
        Assert.StartsWith("fixed race_v3 fixed race_v3 fixed", Order(test), StringComparison.Ordinal);
        Run(test, 5);
        _bench.Load(test, Other.Sheet);
        Run(test, 5);
        test.Press(Same);
        test.Press(Next);
        _bench.Load(test, _first.Sheet);
        Run(test, 5);
        test.Press(Same);
        Assert.Equal(Same, test.View().Suggested);        // the plan goes on with it until it is proven
        test.Press(Worse);
        Assert.Equal(("Rear anti-roll bar: 2 steps stiffer", 3), (test.View().Now.Name, test.View().At));
    }

    [Fact]
    public void A_proof_ends_the_turns_early()
    {
        var test = Begin([Other], 120, thorough: true);
        foreach (var sheet in (SetupSheet[])[_first.Sheet, Other.Sheet, _first.Sheet])
        {
            _bench.Load(test, sheet);
            Run(test, 5);
            if (sheet == _first.Sheet && test.View().At > 0) _bench.Says = Verdict.ProvenBetter;
            test.Press(Better);
            if (test.View().Phase == TestPhase.Choose && test.View().At == 1) test.Press(Next);
        }
        Assert.Equal((TestPhase.Choose, Better), (test.View().Phase, test.View().Suggested));
        test.Press(Next);
        Assert.True(test.IsDone);
    }

    [Fact]
    public void Somebody_who_never_answers_still_gets_through_the_evening()
    {
        var test = Begin([Other, Bar], 60);
        foreach (var sheet in (SetupSheet[])[_first.Sheet, Other.Sheet, _first.Sheet, Bar.Sheet, _first.Sheet])
        {
            _bench.Load(test, sheet);
            Run(test, 3);
        }
        Assert.Equal((4, TestPhase.Ask), (test.View().At, test.View().Phase));
        Assert.Equal(2, test.View().Runs.Take(4).Count(run => run.Who != _first && run.Who.Name is "race_v3" or "Rear anti-roll bar: 2 steps stiffer"));
        Assert.Empty(_bench.Notes);
    }

    [Fact]
    public void A_run_can_be_ended_early_or_skipped_with_the_same_button()
    {
        var test = Begin([Other, Bar], 60);
        Run(test, 1);
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        test.Press(Next);                                 // one lap is enough for him
        Assert.Equal(("race_v3", TestPhase.Load), (test.View().Now.Name, test.View().Phase));
        test.Press(Next);                                 // "it is loaded"
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        test.Press(Next);                                 // not this one: on to the next, without a way back from nothing
        Assert.Equal("Rear anti-roll bar: 2 steps stiffer", test.View().Now.Name);
    }

    [Fact]
    public void An_answer_given_while_still_driving_is_not_asked_again()
    {
        var test = Begin([Other]);
        Run(test, 3);
        _bench.Load(test, Other.Sheet);
        test.Lap("out lap", isOut: true);
        test.Lap("", isOut: false);
        Assert.True(test.Press(Worse));
        test.Lap("", isOut: false);
        test.Lap("", isOut: false);
        Assert.Equal(TestPhase.Choose, test.View().Phase);
        Assert.Single(_bench.Notes);
    }

    [Fact]
    public void One_question_splits_the_two_likely_causes_and_both_answers_are_on_the_wheel()
    {
        var test = Begin([Bar], complaint: Feeling.Understeer);
        Run(test, 3);
        _bench.Load(test, Bar.Sheet);
        Run(test, 3);
        test.Press(Better);
        var view = test.View();
        Assert.Equal((TestPhase.AskWhere, "Before or after you touch the throttle?"), (view.Phase, view.Question));
        Assert.Equal([(Better, "Before"), (Worse, "After")], view.Answers);
        test.Press(Worse);
        Assert.Contains((Feeling.Understeer, FeelingPhase.Exit), _bench.Notes);
        Assert.Equal(TestPhase.Choose, test.View().Phase);
    }

    // ---- "stop changing the car" ----

    [Theory]
    [InlineData(0.9f, true)]        // a tenth less of it is nothing
    [InlineData(0.6f, false)]       // more than a third less: it works, go on
    public void After_the_third_change_without_a_third_less_of_it_the_car_is_left_alone_and_not_before(float left, bool stops)
    {
        _bench.Says = Verdict.TooEarly;
        var test = Begin([Wing, Bar, Diff, Other], 200, complaint: Feeling.Understeer, where: FeelingPhase.Middle);
        _bench.Complaints[Bench.Known(_first.Sheet).Print] = 1.5f;
        foreach (var change in (Contender[])[Wing, Bar, Diff]) _bench.Complaints[Bench.Known(change.Sheet).Print] = 1.5f * left;
        Run(test, 3);
        var tried = 0;
        foreach (var change in (Contender[])[Wing, Bar, Diff])
        {
            Assert.False(test.StopChanging);
            _bench.Load(test, change.Sheet);
            Run(test, 3);
            test.Press(Same);
            tried++;
            Assert.Equal(stops && tried == 3, test.StopChanging);
            test.Press(Worse);
            _bench.Load(test, _first.Sheet);
            Run(test, 3);
            test.Press(Same);
            test.Press(Worse);
        }
        Assert.Equal(stops, test.IsDone);
        Assert.Equal(stops, test.View().StopChanging);
    }

    [Fact]
    public void Where_nothing_can_be_measured_the_drivers_word_counts()
    {
        var test = Begin([Wing, Bar, Diff], 200, complaint: Feeling.Bouncy, where: FeelingPhase.Kerbs);
        Run(test, 3);
        foreach (var (change, answer) in ((Contender, CommandKind)[])[(Wing, Same), (Bar, Better), (Diff, Worse)])
        {
            _bench.Load(test, change.Sheet);
            Run(test, 3);
            test.Press(answer);
            test.Press(Worse);
            _bench.Load(test, _first.Sheet);
            Run(test, 3);
            test.Press(Same);
            test.Press(Worse);
        }
        Assert.False(test.StopChanging);
    }

    // ---- games and cars that show nothing ----

    [Fact]
    public void In_a_game_that_does_not_show_its_setups_the_driver_says_what_he_has_loaded()
    {
        _bench.ShowsSetups = false;
        var test = Begin([Other], 32);
        Assert.Equal(TestPhase.Load, test.View().Phase);
        test.Press(Next);
        Run(test, 3);
        Run(test, 3);                                     // he loaded the other one and simply drove out
        test.Press(Worse);
        Assert.Equal(("fixed", "race_v3"), Assert.Single(_bench.Compared));
    }

    [Fact]
    public void As_long_as_the_setup_is_not_known_no_lap_counts()
    {
        var test = Begin([Other]);
        _bench.Car = null;
        Run(test, 3);
        Assert.Equal((0, "the game has not shown the setup yet"), (test.View().Laps, test.View().LapNote));
    }

    [Fact]
    public void Buttons_that_mean_nothing_now_are_left_to_others()
    {
        var test = Begin([Other]);
        Assert.False(test.Press(Better));                 // nothing to compare with yet
        Assert.False(test.Press(CommandKind.Talk));
        Assert.True(test.Press(Next) || test.View().At == 0);
    }
}
