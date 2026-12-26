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
        public readonly List<string> Refused = [];
        public double Clock { get; set; }
        public double LapSeconds => 100;
        public bool ShowsSetups { get; set; } = true;
        public ShelfSetup OnCar(Contender asked) => ShowsSetups ? Car! : Known(asked.Sheet);
        public Evidence Compare(ShelfSetup first, ShelfSetup second)
        {
            Compared.Add((first.Name, second.Name));
            return Evidence.Nothing with { Verdict = Says, Gain = Says is Verdict.LeaningBetter or Verdict.LikelyBetter or Verdict.ProvenBetter ? 0.2f : -0.2f };
        }

        public Evidence? Compare(ShelfSetup first, ShelfSetup second, Feeling complaint, FeelingPhase phase) => null;
        public float SizeOf(Feeling complaint, FeelingPhase phase, ShelfSetup setup) => Complaints.GetValueOrDefault(setup.Print, float.NaN);
        public Contender? OnTopOf(Contender change, SetupSheet setup) => Recipes.OnTopOf(change, setup, Facts);
        public Contender? Further(Contender change, SetupSheet setup) => Recipes.OnTopOf(change, setup, Facts, isFurther: true);
        public void Note(Feeling feeling, FeelingPhase phase) => Notes.Add((feeling, phase));
        public void Refuse(Contender change, Feeling complaint) => Refused.Add(change.SettingId);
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

    /// <summary>He reads what is asked and presses a button.</summary>
    private bool Press(TestDrive test, CommandKind command)
    {
        _bench.Clock += 2;
        return test.Press(command);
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

    private static string Order(TestDrive test) => string.Join(' ', test.View().Runs.Select(who => who.Name));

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
        Assert.True(Press(test, Better));
        Assert.Equal((TestPhase.Choose, Worse), (test.View().Phase, test.View().Suggested));
        Assert.True(Press(test, Next));                    // as planned: back to the first one
        _bench.Load(test, _first.Sheet);
        Run(test, 3);
        Assert.True(Press(test, Worse));
        Assert.Equal((TestPhase.Choose, Better), (test.View().Phase, test.View().Suggested));      // it leans to better: keep it
        Assert.True(Press(test, Next));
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
        Press(test, Same);
        Assert.NotNull(test.View().Found);
        Press(test, Next);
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
        Press(test, Better);
        Press(test, Next);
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
        Press(test, Better);
        Press(test, Next);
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
        Press(test, Better);
        Press(test, Better);                               // keep it, without the way back
        var view = test.View();
        Assert.Equal(("fixed + wing", "Rear anti-roll bar: 2 steps stiffer", TestPhase.Load), (view.First.Name, view.Now.Name, view.Phase));
        Assert.Equal("8 degrees", view.Now.Sheet.Values["Chassis/Rear/RearWingAngle"]);
        Assert.Equal(["3 > 5"], view.ToDo.Select(item => $"{item.Change.From} > {item.Change.To}"));
        // After it the way back leads to the new first setup, not to the old one.
        Assert.Equal("fixed + wing", view.Runs[view.At + 1].Name);
    }

    [Fact]
    public void Another_amount_of_fuel_is_asked_for_every_time_the_file_is_loaded()
    {
        var full = new Contender("shop", Gt3("shop", 1, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/Rear/FuelLevel", "104.0 L")), [], "");
        var light = full.Sheet with { Values = new Dictionary<string, string>(full.Sheet.Values) { ["Chassis/Rear/FuelLevel"] = "50.0 L" } };
        var test = Begin([full], 90, thorough: true);
        for (var round = 0; round < 2; round++)
        {
            Run(test, test.View().Wanted);
            if (round > 0) Press(test, Same);
            if (round > 0) Press(test, Same);
            _bench.Load(test, full.Sheet);
            Assert.Equal((TestPhase.Load, "104.0 L", "50.0 L", false), test.View() is var view && view.ToDo.Single(item => item.Change.SettingId == "fuel") is var fuel ? (view.Phase, fuel.Change.From, fuel.Change.To, fuel.Done) : default);
            _bench.Load(test, light);
            Assert.Equal(TestPhase.Drive, test.View().Phase);
            Run(test, test.View().Wanted);
            Press(test, Same);
            Press(test, Next);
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
        Press(test, Better);
        Press(test, Better);
        Assert.Equal("fixed, rear wing 1 step more wing", test.View().First.Name);
    }

    [Fact]
    public void Keep_it_after_the_way_back_lists_both_changes_because_the_old_setup_is_on_the_car()
    {
        var test = Begin([Wing, Bar], 60);
        Run(test, 3);
        _bench.Load(test, Wing.Sheet);
        Run(test, 3);
        Press(test, Better);
        Press(test, Next);
        _bench.Load(test, _first.Sheet);
        Run(test, 3);
        Press(test, Worse);
        Press(test, Better);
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
        Press(test, Same);
        Press(test, Next);
        _bench.Load(test, _first.Sheet);
        Run(test, 5);
        Press(test, Same);
        Assert.Equal(Same, test.View().Suggested);        // the plan goes on with it until it is proven
        Press(test, Worse);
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
            Press(test, Better);
            if (test.View().Phase == TestPhase.Choose && test.View().At == 1) Press(test, Next);
        }
        Assert.Equal((TestPhase.Choose, Better), (test.View().Phase, test.View().Suggested));
        Press(test, Next);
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
        Assert.Equal(2, test.View().Runs.Take(4).Count(who => who != _first && who.Name is "race_v3" or "Rear anti-roll bar: 2 steps stiffer"));
        Assert.Empty(_bench.Notes);
    }

    [Fact]
    public void On_the_way_back_only_the_very_same_setup_counts()
    {
        _bench.Says = Verdict.TooEarly;
        var test = Begin([Bar], 60);
        Run(test, 3);
        _bench.Load(test, Bar.Sheet);
        Run(test, 3);
        Press(test, CommandKind.SameAsBefore);
        Press(test, CommandKind.WorseThanBefore);
        // The bar is back, but he has turned the wing as well: that comes on the list, and such laps say nothing about the bar.
        _bench.Load(test, Gt3("fixed", 1, ("Chassis/Rear/RearWingAngle", "9 degrees")));
        Assert.Contains(test.View().ToDo, open => open is { Change.SettingId: "rear-wing", Done: false });
        Run(test, 3);
        Assert.Equal((TestPhase.Load, 0, "another setup is on the car", true), (test.View().Phase, test.View().Laps, test.View().LapNote, test.View().IsOtherSetup));
        _bench.Load(test, _first.Sheet);
        // Now it is right, and nothing is left of the complaint.
        Assert.Equal((TestPhase.Drive, "", false), (test.View().Phase, test.View().LapNote, test.View().IsOtherSetup));
        Run(test, 3);
        Assert.Equal((TestPhase.Ask, 3), (test.View().Phase, test.View().Laps));
        Press(test, CommandKind.SameAsBefore);
        // Compared are the laps on the setups that were really wanted.
        Assert.All(_bench.Compared, pair => Assert.Equal(_first.Name, pair.First));
        Assert.DoesNotContain(test.View().Runs, who => who.Sheet.Values["Chassis/Rear/RearWingAngle"] == "9 degrees");
    }

    [Fact]
    public void Something_turned_after_the_list_was_done_opens_the_list_again()
    {
        _bench.Says = Verdict.TooEarly;
        var test = Begin([Bar], 60);
        Run(test, 3);
        _bench.Load(test, Bar.Sheet);
        Run(test, 3);
        Press(test, CommandKind.SameAsBefore);
        Press(test, CommandKind.WorseThanBefore);
        _bench.Load(test, _first.Sheet);
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        _bench.Load(test, Gt3("fixed", 1, ("Chassis/Rear/RearWingAngle", "9 degrees")));
        Assert.Equal(TestPhase.Load, test.View().Phase);
        Assert.Contains(test.View().ToDo, open => open is { Change.SettingId: "rear-wing", Done: false });
    }

    [Fact]
    public void A_run_can_be_ended_early_or_skipped_with_the_same_button()
    {
        var test = Begin([Other, Bar], 60);
        Run(test, 1);
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        Press(test, Next);                                 // one lap is enough for him
        Assert.Equal(("race_v3", TestPhase.Load), (test.View().Now.Name, test.View().Phase));
        Press(test, Next);                                 // "it is loaded"
        Assert.Equal(TestPhase.Drive, test.View().Phase);
        Press(test, Next);                                 // not this one: on to the next, without a way back from nothing
        Assert.Equal("Rear anti-roll bar: 2 steps stiffer", test.View().Now.Name);
    }

    // ---- the wrong button, or the right one twice ----

    /// <summary>The first run and the one with something new, up to the question.</summary>
    private TestDrive Asked(IReadOnlyList<Contender> others, int minutes = 60)
    {
        var test = Begin(others, minutes);
        Run(test, 3);
        _bench.Load(test, others[0].Sheet);
        Run(test, 3);
        Assert.Equal(TestPhase.Ask, test.View().Phase);
        return test;
    }

    [Fact]
    public void A_button_hit_twice_is_one_answer_and_does_not_keep_the_setup()
    {
        var test = Asked([Other]);
        Press(test, Better);
        Assert.True(test.Press(Better));                  // half a moment later: nobody has read the numbers yet
        Assert.Equal((TestPhase.Choose, "fixed"), (test.View().Phase, test.View().First.Name));
        Press(test, Worse);                               // back to the first one
        _bench.Load(test, _first.Sheet);
        test.Press(Worse);
        Press(test, Worse);                               // nothing was driven yet, so there is nothing to say
        Run(test, 3);
        Assert.Equal(TestPhase.Ask, test.View().Phase);
    }

    [Fact]
    public void Who_does_not_want_the_extra_run_after_all_still_drives_back()
    {
        var test = Asked([Other], 32);
        Press(test, Same);
        Press(test, Same);                                // once more
        Assert.Equal("fixed race_v3 race_v3 fixed", Order(test));
        Press(test, Next);                                // or rather not
        Assert.Equal(("fixed race_v3 fixed", "fixed"), (Order(test), test.View().Now.Name));
    }

    [Fact]
    public void Once_more_is_driven_there_and_back_also_when_the_time_is_over()
    {
        var test = Asked([Other], 32);
        _bench.Clock += 3600;
        Press(test, Same);
        Press(test, Same);
        Assert.Equal("fixed race_v3 race_v3 fixed", Order(test));
    }

    [Fact]
    public void An_evening_that_starts_late_still_brings_one_comparison()
    {
        var test = Begin([Other, Bar], 60);
        _bench.Clock += 3600;                             // dinner was ready
        Run(test, 3);
        Assert.Equal("fixed race_v3 fixed", Order(test));
    }

    [Fact]
    public void A_setup_is_never_compared_with_itself()
    {
        var test = Begin([Other]);
        Run(test, 3);
        Press(test, Next);                                // "it is on the car", but he has forgotten to load it
        Run(test, 3);
        Assert.Equal((0, "still the setup from before"), (test.View().Laps, test.View().LapNote));
        _bench.Load(test, Other.Sheet);
        Run(test, 3);
        Assert.Equal(TestPhase.Ask, test.View().Phase);
    }

    [Fact]
    public void Who_turns_something_in_the_middle_of_a_run_needs_laps_with_that()
    {
        var test = Begin([Other]);
        Run(test, 3);
        _bench.Load(test, Other.Sheet);
        Run(test, 2);
        _bench.Load(test, Gt3("race_v3", 2, ("Chassis/Rear/ArbBlades", "6"), ("Chassis/LeftRear/SpringRate", "180 N/mm"), ("Chassis/RightRear/SpringRate", "180 N/mm")));
        Run(test, 1);
        Assert.Equal((TestPhase.Drive, 1), (test.View().Phase, test.View().Laps));
        Run(test, 2);
        Assert.Equal(TestPhase.Ask, test.View().Phase);
    }

    [Fact]
    public void What_he_says_answers_the_question_and_never_decides_what_happens_next()
    {
        var test = Asked([Bar, Wing]);
        test.Say(Feeling.Better, FeelingPhase.Exit);
        Assert.Equal(TestPhase.Choose, test.View().Phase);
        test.Say(Feeling.Better, FeelingPhase.Entry);     // he goes on talking about it
        test.Say(Feeling.Worse, FeelingPhase.Exit);
        Assert.Equal((TestPhase.Choose, "fixed"), (test.View().Phase, test.View().First.Name));

        // The question where it happens is answered by the place he names, not by "better".
        test = new TestDrive(_bench, TestPlanner.Plan(_first, [Bar], 60, thorough: false, 100, 0.35), 60, Feeling.Understeer);
        _bench.Load(test, _first.Sheet);
        Run(test, 3);
        _bench.Load(test, Bar.Sheet);
        Run(test, 3);
        test.Say(Feeling.Same, FeelingPhase.Everywhere);
        test.Say(Feeling.Better, FeelingPhase.Everywhere);
        Assert.Equal(TestPhase.AskWhere, test.View().Phase);
        test.Say(Feeling.Understeer, FeelingPhase.Exit);
        Assert.Equal(TestPhase.Choose, test.View().Phase);
    }

    /// <summary>Somebody presses anything, loads anything and loses laps. Whatever happens, the evening does not end on something new, or a driver who is getting better would take that for a better setup.</summary>
    [Fact]
    public void Whatever_he_does_the_way_back_is_never_lost()
    {
        for (var seed = 0; seed < 60; seed++)
        {
            var random = new Random(seed);
            (_bench.Car, _bench.Clock) = (Bench.Known(_first.Sheet), 0);
            var test = Begin([.. new[] { Other, Wing, Bar, Diff }.OrderBy(_ => random.Next()).Take(1 + random.Next(3))], 40 + random.Next(100), random.Next(2) == 0, random.Next(2) == 0 ? Feeling.Good : Feeling.Understeer);
            // What the last lap was driven with that counted, and what the last run that was finished; the first setup counts as well.
            var (story, refused, driven, end, isBack) = ("", false, _first.Sheet, _first.Sheet, true);
            for (var step = 0; step < 60 && !test.IsDone; step++)
            {
                var before = test.View();
                switch (random.Next(8))
                {
                    case 0:
                        test.Lap("off the track", isOut: false);
                        break;
                    case < 4:
                        test.Lap("out lap", isOut: true);
                        before = test.View();
                        test.Lap("", isOut: false);
                        if (before.Phase is TestPhase.Load or TestPhase.Drive && test.View().LapNote.Length == 0) driven = _bench.Car!.Sheet;
                        break;
                    case < 6:
                        var command = new[] { Better, Same, Worse, Next }[random.Next(4)];
                        refused |= command == Next && before is { Phase: TestPhase.Drive, Laps: 0 } && before.Now == before.First;
                        _bench.Says = (Verdict)random.Next(9);
                        Press(test, command);
                        story += $"{command} in {before.Phase} {before.At}, ";
                        break;
                    case 6:
                        _bench.Load(test, random.Next(4) == 0 ? Gt3("fixed", 7, ("Chassis/Rear/ArbBlades", $"{random.Next(1, 8)}")) : before.Now.Sheet);
                        break;
                    default:
                        _bench.Clock += random.Next(900);
                        break;
                }
                var now = test.View();
                if (before.Phase is TestPhase.Load or TestPhase.Drive && now.Phase is TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose) (end, isBack) = (driven, before.Now == before.First);
                Assert.True(test.IsDone || now.Runs[^1] == now.First || refused, $"{seed}: {story}{Order(test)}");
            }
            Assert.True(!test.IsDone || refused || isBack || test.View().First.Sheet == end, $"{seed}: {story}{Order(test)}");
        }
    }

    [Fact]
    public void An_answer_given_while_still_driving_is_not_asked_again()
    {
        var test = Begin([Other]);
        Run(test, 3);
        _bench.Load(test, Other.Sheet);
        test.Lap("out lap", isOut: true);
        test.Lap("", isOut: false);
        Assert.True(Press(test, Worse));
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
        Press(test, Better);
        var view = test.View();
        Assert.Equal((TestPhase.AskWhere, "Before or after you touch the throttle?"), (view.Phase, view.Question));
        Assert.Equal([(Better, "Before"), (Worse, "After")], view.Answers);
        Press(test, Worse);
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
            Press(test, Same);
            tried++;
            Assert.Equal(stops && tried == 3, test.StopChanging);
            Press(test, Worse);
            // The way back after the third one needs no laps any more: it only has to go on the car.
            Assert.Equal(stops && tried == 3, test.IsDone);
            if (test.IsDone) Assert.Equal((false, 1), (test.View().Loaded, test.View().ToDo.Count));
            _bench.Load(test, _first.Sheet);
            if (test.IsDone) break;
            Run(test, 3);
            Press(test, Same);
            Press(test, Worse);
        }
        Assert.Equal((stops, stops), (test.IsDone, test.View().Loaded));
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
            Press(test, answer);
            Press(test, Worse);
            _bench.Load(test, _first.Sheet);
            Run(test, 3);
            Press(test, Same);
            Press(test, Worse);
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
        Press(test, Next);
        Run(test, 3);
        Run(test, 3);                                     // he loaded the other one and simply drove out
        Press(test, Worse);
        Assert.Equal(("fixed", "race_v3"), Assert.Single(_bench.Compared));
    }

    [Fact]
    public void Buttons_that_mean_nothing_now_are_left_to_others()
    {
        var test = Begin([Other]);
        Assert.False(Press(test, Better));                 // nothing to compare with yet
        Assert.False(Press(test, CommandKind.Talk));
        Assert.True(Press(test, Next) || test.View().At == 0);
    }

    // ---- by feel: one thing after the other, and nothing is driven twice ----

    private TestDrive BeginByFeel(params Contender[] others)
    {
        _bench.Car = Bench.Known(_first.Sheet);
        return new TestDrive(_bench, new Route(_first, others, 2, float.NaN, float.NaN, 600) { ByFeel = true }, 600, Feeling.Understeer, FeelingPhase.Exit);
    }

    [Fact]
    public void By_feel_the_first_change_comes_at_once_and_the_first_setup_is_never_driven_again()
    {
        var test = BeginByFeel(Wing, Bar, Diff);
        var view = test.View();
        Assert.Equal((TestPhase.Load, "fixed", true, 2), (view.Phase, view.First.Name, view.IsByFeel, view.Wanted));
        Assert.Equal(["fixed", Wing.Name, Bar.Name, Diff.Name], view.Runs.Select(who => who.Name));
        _bench.Load(test, Wing.Sheet);
        // For what he feels the first lap on cold tyres is good enough, and so is a slow one. He sees all his times.
        test.Lap("out lap", isOut: true);
        test.Lap("first lap on fresh tyres", isOut: false, 109);
        Assert.Equal((TestPhase.Drive, 1, false), (test.View().Phase, test.View().Laps, test.View().FeelsFirst));
        // And one behind another car.
        test.Lap("another car was just ahead", isOut: false, 100);
        Assert.Equal((TestPhase.Ask, 0), (test.View().Phase, test.View().Lost));
    }

    [Fact]
    public void By_feel_what_is_better_stays_and_the_next_one_comes_on_top_of_it()
    {
        var test = BeginByFeel(Wing, Bar);
        _bench.Load(test, Wing.Sheet);
        Run(test, 1);
        Press(test, Better);
        Assert.Equal((TestPhase.Choose, "One more", "Good now", "Take it off"), test.View() is { Answers: [var one, var two, var three] } asks ? (asks.Phase, one.Text, two.Text, three.Text) : default);
        Assert.Equal(("It stays. One more step of it, or is it good now?", true), (test.View().Question, test.View().HasFurther));
        Press(test, Better);
        // It has helped, so first the same goes one step further.
        Assert.Equal((TestPhase.Load, Wing.Name, "9 degrees"), (test.View().Phase, test.View().Now.Name, test.View().Now.Sheet.Values["Chassis/Rear/RearWingAngle"]));
        Assert.Empty(_bench.Refused);
        _bench.Load(test, test.View().Now.Sheet);
        Run(test, 1);
        Press(test, Same);
        // That was one too many. The first step stays, and the next thing comes on top of it.
        Assert.Equal((TestPhase.Load, Bar.Name, "8 degrees"), (test.View().Phase, test.View().Now.Name, test.View().Now.Sheet.Values["Chassis/Rear/RearWingAngle"]));
        Assert.Contains("rear-bar", test.View().ToDo.Select(item => item.Change.SettingId));
        Assert.Equal(["rear-wing"], _bench.Refused);
    }

    /// <summary>"Better. No, take it off": then nobody asks for more of it.</summary>
    [Fact]
    public void By_feel_what_he_takes_off_again_does_not_go_further()
    {
        var test = BeginByFeel(Wing, Bar);
        _bench.Load(test, Wing.Sheet);
        Run(test, 1);
        Press(test, Better);
        Press(test, Worse);
        Assert.Equal((TestPhase.Load, Bar.Name, "7 degrees"), (test.View().Phase, test.View().Now.Name, test.View().Now.Sheet.Values["Chassis/Rear/RearWingAngle"]));
    }

    /// <summary>One list: what goes again, and what comes.</summary>
    [Theory]
    [InlineData(Same)]
    [InlineData(Worse)]
    [InlineData(Next)]
    public void By_feel_what_is_not_better_goes_again_with_the_next_change(CommandKind answer)
    {
        var test = BeginByFeel(Wing, Bar);
        _bench.Load(test, Wing.Sheet);
        Run(test, 1);
        Press(test, answer);
        Assert.Equal((TestPhase.Load, Bar.Name, "7 degrees"), (test.View().Phase, test.View().Now.Name, test.View().Now.Sheet.Values["Chassis/Rear/RearWingAngle"]));
        Assert.Equal(["rear-bar", "rear-ride-height", "rear-wing"], test.View().ToDo.Select(item => item.Change.SettingId).Order(StringComparer.Ordinal));
        Assert.Equal(["rear-wing"], _bench.Refused);
    }

    /// <summary>He says it before the laps are driven: nobody has to drive on with something that he has judged.</summary>
    [Fact]
    public void By_feel_he_may_judge_after_half_a_lap()
    {
        var test = BeginByFeel(Wing, Bar);
        _bench.Load(test, Wing.Sheet);
        test.Say(Feeling.Worse, FeelingPhase.Everywhere);
        Assert.Equal((TestPhase.Load, Bar.Name), (test.View().Phase, test.View().Now.Name));
        _bench.Load(test, Bar.Sheet);
        test.Say(Feeling.Better, FeelingPhase.Everywhere);
        Assert.Equal(TestPhase.Choose, test.View().Phase);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void By_feel_he_can_end_it_at_any_time_and_what_he_has_driven_stays(bool isDriven)
    {
        var test = BeginByFeel(Wing, Bar);
        if (isDriven)
        {
            _bench.Load(test, Wing.Sheet);
            Run(test, 1);
        }
        test.Finish();
        Assert.Equal((TestPhase.Done, true, isDriven ? "8 degrees" : "7 degrees"), (test.View().Phase, test.View().Loaded, test.View().First.Sheet.Values["Chassis/Rear/RearWingAngle"]));
        Assert.Empty(test.View().ToDo);
        // It is over: nothing that comes later changes it.
        test.Finish();
        test.Lap("", isOut: false);
        Assert.Equal(TestPhase.Done, test.View().Phase);
    }

    [Fact]
    public void By_feel_three_things_that_were_no_better_are_enough()
    {
        var test = BeginByFeel(Wing, Bar, Diff);
        foreach (var next in new[] { Wing, Bar, Diff })
        {
            Assert.Equal(next.Name, test.View().Now.Name);
            _bench.Load(test, next.Sheet);
            Run(test, 1);
            Press(test, Same);
        }
        Assert.Equal((TestPhase.Done, true, "fixed", false), (test.View().Phase, test.View().StopChanging, test.View().First.Name, test.View().Loaded));
        // The last one has to come off again.
        Assert.Equal(["diff-preload"], test.View().ToDo.Select(item => item.Change.SettingId));
    }

    /// <summary>"None of it helped, so it's not the car" is not true when only the step after the one that has helped was one too many.</summary>
    [Fact]
    public void By_feel_one_step_too_many_is_no_sign_that_it_is_not_the_car()
    {
        var test = BeginByFeel(Wing, Bar, Diff);
        foreach (var answer in new[] { Better, Same, Same, Same })
        {
            _bench.Load(test, test.View().Now.Sheet);
            Run(test, 1);
            Press(test, answer);
            if (answer == Better) Press(test, Better);
        }
        Assert.Equal((TestPhase.Done, false, "8 degrees"), (test.View().Phase, test.View().StopChanging, test.View().First.Sheet.Values["Chassis/Rear/RearWingAngle"]));
    }

    [Fact]
    public void By_feel_he_can_refuse_one_thing_and_gets_the_next()
    {
        var test = BeginByFeel(Wing, Bar);
        test.LeaveOut();
        Assert.Equal((TestPhase.Load, Bar.Name), (test.View().Phase, test.View().Now.Name));
        Assert.Equal(["rear-bar"], test.View().ToDo.Select(item => item.Change.SettingId));
        test.LeaveOut();
        Assert.Equal((TestPhase.Done, true), (test.View().Phase, test.View().Loaded));
        Assert.Equal(["rear-wing", "rear-bar"], _bench.Refused);
    }
}
