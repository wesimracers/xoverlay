using System.Text.Json;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>The lab in a practice session that is really driven: out of the garage, laps, back in, another setup.</summary>
public sealed class SetupLabTests
{
    private const CommandKind Better = CommandKind.BetterThanBefore, Same = CommandKind.SameAsBefore, Worse = CommandKind.WorseThanBefore, Next = CommandKind.NextTestStep;

    private static readonly SetupSheet Fixed = Gt3("fixed"), Other = Gt3("race_v3", 1, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/LeftRear/SpringRate", "180 N/mm"), ("Chassis/RightRear/SpringRate", "180 N/mm"));

    private static Contender Complete(LabView view, string name) => view.Setups.First(entry => entry.Setup.Name == name) is var entry ? new Contender(entry.Setup.Name, entry.Setup.Sheet, [], "") : null!;

    private static void Start(SetupEvening evening, IReadOnlyList<Contender> others, int minutes = 60, Feeling complaint = Feeling.Good) =>
        evening.Lab.Start(TestPlanner.Plan(Complete(evening.View, "fixed"), others, minutes, thorough: false, 60, 0.35), minutes, complaint, FeelingPhase.Everywhere);

    [Fact]
    public void An_evening_is_driven_judged_and_still_there_after_a_restart()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Other);
        evening.Load(Fixed);
        Start(evening, [Complete(evening.View, "race_v3")], 25);
        Assert.Equal((TestPhase.Drive, 3), (evening.View.Test!.Phase, evening.View.Test.Runs.Count));

        evening.Drive(3);
        Assert.Equal((TestPhase.Load, "race_v3"), (evening.View.Test!.Phase, evening.View.Test.Now.Name));
        evening.Load(Other);
        evening.Drive(3, 59);
        Assert.Equal(TestPhase.Ask, evening.View.Test!.Phase);
        evening.Press(Better);
        Assert.Equal(TestPhase.Choose, evening.View.Test!.Phase);
        evening.Press(Next);
        evening.Load(Fixed);
        evening.Drive(3);
        evening.Press(Worse);
        var found = evening.View.Test!.Found!;
        Assert.Equal((6 + 3, 2, 1), (found.Laps, found.Switches, found.Sessions));
        Assert.True(found.Verdict is Verdict.LikelyBetter, found.ToString());
        Assert.InRange(found.Gain, 0.5f, 1.2f);
        evening.Press(Next);
        Assert.Equal(("race_v3", TestPhase.Done), (evening.View.Test!.First.Name, evening.View.Test.Phase));
        evening.Press(Next);
        Assert.Null(evening.View.Test);

        // The next day, without the game.
        var view = new SetupLab(evening.Knowledge, new StageCars(Facts), RunAtOnce.Instance).View;
        Assert.Equal(("Demo GT3", "Demo Park"), (view.Place!.CarName, view.Place.TrackName));
        var result = Assert.Single(view.Results);
        Assert.Equal(("race_v3", found.Verdict), (result.Setup.Name, result.Time.Verdict));
        Assert.Equal(found.Gain, result.Time.Gain, 0.15f);
        Assert.InRange(view.Lap, 58, 61);
        Assert.Equal(2, view.Setups.Count);
    }

    [Fact]
    public void What_everything_is_compared_with_stays_the_same_from_run_to_run()
    {
        var evening = new SetupEvening(Other);
        evening.Drive(3);
        evening.Load(Fixed);
        for (var run = 0; run < 3; run++)
        {
            evening.Drive(3);
            Assert.Equal("race_v3", evening.View.Entry(evening.View.Reference)!.Title);     // the older one, also with fewer laps
            if (run == 0) evening.Load(Other);
            if (run == 1) evening.Load(Fixed);
        }
        Start(evening, [Complete(evening.View, "race_v3")]);
        Assert.Equal("fixed", evening.View.Entry(evening.View.Reference)!.Title);           // the test begins with this one
        evening.Lab.Stop();
        // The next day the fixed setup of the series is the natural one, however old it is.
        evening.Load(Fixed with { Origin = SetupOrigin.Series });
        var tomorrow = new SetupLab(evening.Knowledge, new StageCars(Facts), RunAtOnce.Instance).View;
        Assert.Equal("fixed", tomorrow.Entry(tomorrow.Reference)!.Title);
    }

    [Fact]
    public void While_the_driver_is_asked_how_it_felt_no_number_changes_anywhere()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Other);
        evening.Load(Fixed);
        Start(evening, [Complete(evening.View, "race_v3")]);
        // In the first run there is nothing to compare yet.
        evening.Drive(3, each: _ => Assert.False(evening.Stage.Race.FeelsFirst));
        evening.Load(Other);
        evening.Drive(3, 57);
        Assert.Equal(TestPhase.Ask, evening.View.Test!.Phase);
        Assert.True(evening.Stage.Race.FeelsFirst);
        Assert.Empty(evening.View.Results);
        Assert.Empty(evening.Lab.ForAi().Results);
        Assert.Null(evening.Lab.ForAi().Test!.Found);
        evening.Press(Same);
        Assert.Single(evening.View.Results);
        Assert.NotNull(evening.Lab.ForAi().Test!.Found);
        evening.Lab.Follow(evening.Stage.Race);
        Assert.False(evening.Stage.Race.FeelsFirst);
    }

    [Fact]
    public void Races_are_not_test_runs()
    {
        var evening = new SetupEvening(Fixed, SessionKind.Race);
        evening.Drive(4);
        Assert.Empty(evening.View.Results);
        Assert.True(double.IsNaN(evening.View.Noise));
        Assert.DoesNotContain(evening.Knowledge.Files.Keys, key => key.Topic is "test-runs" or "test-run-now");
    }

    [Fact]
    public void Laps_of_a_team_mate_in_the_same_car_are_not_his()
    {
        var evening = new SetupEvening(Fixed);
        evening.Stage.Cockpit = player => (player.FuelLitres, player.Driving) = (40, false);
        evening.Drive(4);
        Assert.DoesNotContain(evening.Knowledge.Files.Keys, key => key.Topic is "test-runs" or "test-run-now");
        evening.Stage.Cockpit = evening.Sit;
        evening.Drive(2);
        Assert.Equal(4, Assert.Single(new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs).Laps.Count);
    }

    [Fact]
    public void A_run_that_the_app_or_the_power_has_cut_short_goes_on_after_a_restart()
    {
        var evening = new SetupEvening(Fixed);
        evening.Drive(4, stays: true);
        evening.Crash();
        Assert.Equal(6, Assert.Single(new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs).Laps.Count);
        evening.GoOn(3);
        evening.NewSession(evening.Stage.Info);
        var run = Assert.Single(new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs);
        Assert.Equal(9, run.Laps.Count);
        Assert.Equal(9, evening.View.Setups[0].Setup.Laps);

        // He does not come back to that session: then the run is over, with all that was driven.
        evening.Drive(2, stays: true);
        evening.Crash();
        evening.NewSession(evening.Stage.Info);
        evening.Drive(1);
        Assert.Equal([9, 4, 3], new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs.Select(run => run.Laps.Count));
        evening.NewSession(evening.Stage.Info);
        Assert.Equal(16, evening.View.Setups[0].Setup.Laps);
    }

    [Fact]
    public void A_turn_at_a_knob_begins_a_new_run_and_so_does_every_way_out_of_the_garage()
    {
        var evening = new SetupEvening(Fixed);
        var bias = 52.5f;
        evening.Stage.Cockpit = player =>
        {
            evening.Sit(player);
            player.Controls[(int)InCarControl.BrakeBias] = bias;
        };
        evening.Drive(5, each: lap => bias = lap >= 5 ? 53f : 52.5f);
        evening.Drive(2);
        var runs = new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs;
        Assert.Equal([4, 3, 4], runs.Select(run => run.Laps.Count));
        Assert.Equal([52.5f, 53f, 53f], runs.Select(run => run.Controls[(int)InCarControl.BrakeBias]));
        Assert.True(float.IsNaN(runs[0].Controls[(int)InCarControl.Abs]));
        Assert.Equal("fixed#1", runs[0].Setup);
    }

    [Fact]
    public void A_setup_that_is_known_only_after_the_way_out_still_gets_its_laps()
    {
        var evening = new SetupEvening(Lmu("first"), sim: Sim.LeMansUltimate, car: "demolmu");
        evening.Drive(3);
        evening.Drive(3, late: Lmu("first", 2, ("SUSPENSION/RearAntiSway", "P4", 4)));
        var view = evening.View;
        Assert.Equal([3, 3], view.Setups.Select(entry => entry.LapsHere));
        Assert.Equal(view.Setups[0].Setup.Print, view.OnCar);
    }

    [Fact]
    public void Corners_that_come_after_the_lap_find_their_run_even_when_it_is_over()
    {
        var evening = new SetupEvening(Fixed);
        evening.Drive(2);
        var last = evening.Stage.Laps(0).All[^2].Number;
        typeof(DrivingAnalysis).GetProperty(nameof(DrivingAnalysis.LastPasses))!.SetValue(evening.Stage.Race.Driving, new[] { new CornerPass { Corner = 3, Lap = last, Time = 7.5f, Gear = 2, BalanceMiddle = 1.25f, SlideSeconds = 0.4f } });
        evening.Stage.Race.Events.Add(RaceEventKind.LapAnalysed, 0);
        evening.Lab.Follow(evening.Stage.Race);
        var run = new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs[0];
        var pass = Assert.Single(run.Passes);
        Assert.Equal((3, last, 7.5f, (sbyte)2, 1.25f, 0.4f), (pass.Corner, pass.Lap, pass.Time, pass.Gear, pass.BalanceMiddle, pass.SlideSeconds));
    }

    [Fact]
    public void Another_car_ends_the_test_and_another_session_with_the_same_one_does_not()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Other);
        evening.Load(Fixed);
        Start(evening, [Complete(evening.View, "race_v3")]);
        evening.Drive(3);
        evening.NewSession(evening.Stage.Info with { Setup = Other });
        Assert.Equal((TestPhase.Drive, "race_v3"), (evening.View.Test!.Phase, evening.View.Test.Now.Name));
        evening.NewSession(evening.Stage.Info with { PlayerCar = new PlayerCarInfo { Path = "othercar", Name = "Other" }, Setup = null });
        Assert.Null(evening.View.Test);
        Assert.Equal(["Other", "Demo GT3"], evening.View.Places.Select(place => place.CarName));
    }

    [Fact]
    public void What_the_driver_says_is_kept_word_for_word_with_corner_and_phase()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Other);
        evening.Load(Fixed);
        Start(evening, [Complete(evening.View, "race_v3")]);
        evening.Drive(3);
        evening.Load(Other);
        evening.Drive(3, each: lap =>
        {
            if (lap == 4) evening.Lab.Feel(new FeelingNote(evening.Time.Now, 5, FeelingPhase.Entry, Feeling.Understeer, 2, 9, "o carro sai de frente na cinco, \"empurra\" muito"));
        });
        evening.Lab.Feel(new FeelingNote(evening.Time.Now, 0, FeelingPhase.Everywhere, Feeling.Better, 1, 0, "um pouco melhor"));
        Assert.Equal(TestPhase.Choose, evening.View.Test!.Phase);           // his voice has answered the question, from the garage
        var notes = new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs[1].Feelings;
        Assert.Equal([(5, FeelingPhase.Entry, Feeling.Understeer, 9), (0, FeelingPhase.Everywhere, Feeling.Better, notes[1].Lap)], notes.Select(note => (note.Corner, note.Phase, note.Feeling, note.Lap)));
        Assert.Equal(["o carro sai de frente na cinco, \"empurra\" muito", "um pouco melhor"], notes.Select(note => note.Words));
        Assert.True(notes[1].Lap > 0);
        // He finds his words again beside the numbers, and so does the engineer.
        Assert.Equal(notes.Select(note => note.Words), evening.View.Setups.Single(entry => entry.Title == "race_v3").Said.Select(note => note.Words));
        Assert.Equal(notes.Select(note => note.Words), evening.Lab.ForAi().Said.Select(said => said.Note.Words));
        Assert.All(evening.Lab.ForAi().Said, said => Assert.EndsWith("of unknown origin", said.Setup, StringComparison.Ordinal));
        Assert.Contains("You said: \"o carro sai de frente", new SetupWindow(evening).Click("Results").Click("race_v3", right: -42).Sentences, StringComparison.Ordinal);   // the arrow before the name
    }

    [Fact]
    public void When_he_says_better_while_the_numbers_are_on_the_screen_nothing_is_decided()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Other);
        evening.Load(Fixed);
        Start(evening, [Complete(evening.View, "race_v3")]);
        evening.Drive(3);
        evening.Load(Other);
        evening.Drive(3, 59);
        evening.Lab.Feel(new FeelingNote(evening.Time.Now, 0, FeelingPhase.Everywhere, Feeling.Better, 2, 0, "much better"));
        evening.Lab.Feel(new FeelingNote(evening.Time.Now, 0, FeelingPhase.Exit, Feeling.Better, 2, 0, "yes, better on the way out"));
        Assert.Equal((TestPhase.Choose, "fixed"), (evening.View.Test!.Phase, evening.View.Test.First.Name));
        Assert.Equal(["much better", "yes, better on the way out"], evening.View.Setups.Single(entry => entry.Title == "race_v3").Said.Select(note => note.Words));
    }

    [Fact]
    public void When_the_game_closes_with_the_driver_in_the_car_his_run_is_kept_and_shown()
    {
        var evening = new SetupEvening(Fixed);
        evening.Load(Other);
        evening.Drive(3);
        evening.Load(Fixed);
        evening.Drive(3, stays: true);
        Assert.Empty(evening.View.Results);                               // he drives, and nobody compares anything
        evening.Stage.Race.GoSilent();
        evening.Stage.Race.Keep();
        Assert.Single(evening.View.Results);
        Assert.Equal([5, 5], new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs.Select(run => run.Laps.Count));
    }

    [Fact]
    public void A_click_in_a_lonely_practice_is_measured_against_nothing_but_his_own_laps()
    {
        var evening = new SetupEvening(Fixed);
        var knob = 4f;
        evening.Stage.Cockpit = player =>
        {
            evening.Sit(player);
            player.Controls[(int)InCarControl.TractionControl] = knob;
        };
        // From the click on he is a whole second faster. The class is he alone, so its pace gets faster with him.
        evening.Drive(16, stays: true, each: lap =>
        {
            knob = lap >= 10 ? 3 : 4;
            evening.Stage.Cars[0].LapTime = lap > 10 ? 59 : 60;
        });
        var click = Assert.Single(evening.View.Clicks);
        Assert.Equal((InCarControl.TractionControl, 4f, 3f), (click.Control, click.From, click.To));
        Assert.InRange(click.Gain, 0.6f, 1.1f);
    }

    /// <summary>In LMU the setup on the car stands in a file. When a version of the game does not write it, old recordings may still know his setups.</summary>
    [Fact]
    public void When_the_game_never_shows_what_is_on_the_car_the_drivers_word_counts()
    {
        var evening = new SetupEvening(null, sim: Sim.LeMansUltimate, car: "demolmu");
        foreach (var name in (string[])["fixed", "race_v3"]) evening.Lab.Learn(Sim.LeMansUltimate, "demolmu", "stage", SetupStage.Drive(new Random(1), "A", new Truth())[0].Run with { At = evening.Time.Now.AddDays(name == "fixed" ? -2 : -1), Session = name.Length }, Lmu(name, 1, ("REARWING/RW", "7.9 deg", name == "fixed" ? 19 : 16)));
        Start(evening, [Complete(evening.View, "race_v3"), Recipes.Make(Complete(evening.View, "fixed").Sheet, "front-spring", 1, null)!], 90);
        evening.Press(Next);                                              // "it is on the car"
        evening.Drive(3);
        evening.Drive(3, 59);
        evening.Press(Better);
        Assert.Equal((TestPhase.Choose, 6), (evening.View.Test!.Phase, evening.View.Test.Found!.Laps));
        evening.Press(Worse);
        evening.Drive(3);
        evening.Press(Worse);
        evening.Press(Worse);
        Assert.Equal("Front spring: 1 step stiffer", evening.View.Test!.Now.Name);
        evening.Drive(3);                                                  // the setup with the change stands on the shelf from now on
        Assert.Equal(3, evening.View.Setups.Count);
    }

    [Fact]
    public void In_a_session_with_a_fixed_setup_no_change_in_the_garage_is_proposed()
    {
        var evening = new SetupEvening(Fixed with { Origin = SetupOrigin.Series });
        Assert.NotNull(evening.Lab.Propose(setups: false, 60, thorough: false));
        evening.NewSession(evening.Stage.Info with { Rules = evening.Stage.Info.Rules with { FixedSetup = true } });
        Assert.Null(evening.Lab.Propose(setups: false, 60, thorough: false));
        var window = new SetupWindow(evening).Click("Changes");
        Assert.Contains("fixed setup", window.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Start", window.Text, StringComparison.Ordinal);
        // The rule can be known some moments after the session.
        evening.Stage.Info = evening.Stage.Info with { Rules = evening.Stage.Info.Rules with { FixedSetup = false }, Version = evening.Stage.Info.Version + 1 };
        evening.Load(Fixed);
        Assert.NotNull(evening.Lab.Propose(setups: false, 60, thorough: false));
    }

    [Fact]
    public void A_driver_who_talks_a_lot_does_not_lose_his_laps_over_it()
    {
        var knowledge = new MemoryKnowledge();
        var book = new RunBook(knowledge, Sim.IRacing, "stage", "demogt3");
        for (var i = 0; i < 200; i++)
        {
            var run = SetupStage.Drive(new Random(i), "A", new Truth(), laps: 2)[0].Run;
            book.Take(run with { At = run.At.AddDays(i), Feelings = [.. Enumerable.Range(0, 20).Select(note => new FeelingNote(run.At, 5, FeelingPhase.Entry, Feeling.Understeer, 2, 4, string.Concat(Enumerable.Repeat("the front pushes ", 30))))] });
        }
        book.Save();
        Assert.InRange(knowledge.Files.Single().Value.Length, 200_000, 800_000);
        var again = new RunBook(knowledge, Sim.IRacing, "stage", "demogt3").Runs;
        Assert.Equal((200, 20), (again.Count, again[^1].Feelings.Count));
        Assert.StartsWith("the front pushes the front", again[^1].Feelings[0].Words, StringComparison.Ordinal);
    }

    [Fact]
    public void Runs_from_old_recordings_count_like_those_we_watched()
    {
        var evening = new SetupEvening(Fixed);
        var sides = SetupStage.Drive(new Random(1), "ABA ABA", new Truth(Gain: 1, Noise: 0.2));
        foreach (var side in sides) evening.Lab.Learn(Sim.IRacing, "demogt3", "stage", side.Run, side.Other ? Other : Fixed);
        evening.Lab.Learn(Sim.IRacing, "demogt3", "stage", sides[0].Run with { At = sides[0].Run.At.AddDays(9), Laps = [] }, Fixed);     // out and in again
        Assert.Equal((Verdict.ProvenBetter, 2), (evening.View.Results.Single().Time.Verdict, evening.View.Results.Single().Time.Sessions));
        Assert.False(double.IsNaN(evening.View.Noise));
    }

    [Fact]
    public void A_run_whose_setup_is_only_known_by_its_number_counts_as_soon_as_that_setup_is_seen()
    {
        var evening = new SetupEvening(Fixed);
        foreach (var side in SetupStage.Drive(new Random(1), "ABA ABA", new Truth(Gain: 1, Noise: 0.2))) evening.Lab.Learn(Sim.IRacing, "demogt3", "stage", side.Run with { Print = SetupReader.PrintOf(side.Other ? Other : Fixed) }, null);
        Assert.Empty(evening.View.Results);
        evening.Load(Other);
        Assert.Equal(Verdict.ProvenBetter, evening.View.Results.Single().Setup.Name == "race_v3" ? evening.View.Results.Single().Time.Verdict : Verdict.TooEarly);
    }

    [Fact]
    public void Old_recordings_read_later_do_not_push_the_present_aside()
    {
        var evening = new SetupEvening(Fixed);
        evening.Drive(3);
        var old = SetupStage.Drive(new Random(1), "AB", new Truth()).Select(side => side.Run with { At = side.Run.At.AddDays(-200), GameBuild = "2026.06.09.01" }).ToList();
        foreach (var run in old.Concat(old)) evening.Lab.Learn(Sim.IRacing, "demogt3", "stage", run, run.Setup == "a#1" ? Fixed with { Name = "an old name", UpdateCount = 7 } : Other);
        var runs = new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs;
        Assert.Equal(["a#1", "b#1", "fixed#1"], runs.Select(run => run.Setup));
        Assert.Equal([("fixed", "2026.12.16.02", 6), ("race_v3", "2026.06.09.01", 3)], evening.View.Setups.Select(entry => (entry.Setup.Name, entry.Setup.Build, entry.LapsHere)));
        Assert.Equal(5, evening.View.Setups[1].Setup.Laps);                // read twice, counted once
    }

    [Fact]
    public void What_was_erased_does_not_come_back_and_new_things_are_kept_again_in_the_next_session()
    {
        var evening = new SetupEvening(Fixed);
        evening.Drive(3);
        evening.Knowledge.Erase();
        evening.NewSession(evening.Stage.Info with { Setup = Other });
        Assert.Equal(["race_v3"], evening.View.Setups.Select(entry => entry.Setup.Name));
        Assert.Empty(new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs);
        evening.Drive(3);
        Assert.Single(new RunBook(evening.Knowledge, Sim.IRacing, "stage", "demogt3").Runs);
    }

    /// <summary>After more laps the app may know another corner in between, and then all the others behind it have new numbers.</summary>
    [Fact]
    public void When_the_corners_are_counted_anew_the_older_runs_follow()
    {
        var knowledge = new MemoryKnowledge();
        var book = new RunBook(knowledge, Sim.IRacing, "stage", "demogt3");
        Assert.Null(book.Know([At(1, 0.1f, 1), At(2, 0.5f), At(3, 0.99f)]));
        book.Take(new TestRun("", default, "", [], [], [.. Enumerable.Range(1, 3).Select(corner => new CornerPass { Corner = corner, Time = corner })], [.. Enumerable.Range(0, 4).Select(corner => new FeelingNote(default, corner, FeelingPhase.Entry, Feeling.Understeer, 2, 1, ""))]));
        book.Save();

        book = new RunBook(knowledge, Sim.IRacing, "stage", "demogt3");
        Assert.Null(book.Know([At(1, 0.102f, 1), At(2, 0.495f), At(3, 0.001f)]));      // the slowest point is not in the same place every evening
        Assert.Equal([(1, 1), (2, 4), (3, 0)], book.Know([At(1, 0.1f, 1), At(2, 0.3f, 2), At(3, 0.33f, 2), At(4, 0.5f)])!.Select(corner => (corner.Key, corner.Value)));
        var run = Assert.Single(book.Runs);
        Assert.Equal([(1, 1f), (4, 2f)], run.Passes.Select(pass => (pass.Corner, pass.Time)));
        Assert.Equal([0, 1, 4, 0], run.Feelings.Select(note => note.Corner));
        Assert.Equal(["Turn 1", "Turn 2, part 1", "Turn 2, part 2", "Right-hander at 50 % of the lap"], book.Corners.Values.Select(corner => corner.Name));

        static Corner At(int number, float place, int official = 0) => new() { Number = number, Official = official, Apex = place };
    }

    /// <summary>The store never reads files above a megabyte again.</summary>
    [Fact]
    public void Even_after_years_the_files_stay_small_and_the_newest_runs_are_whole()
    {
        var knowledge = new MemoryKnowledge();
        var book = new RunBook(knowledge, Sim.IRacing, "long", "demogt3");
        for (var i = 0; i < 400; i++)
        {
            var laps = Enumerable.Range(1, i % 40 == 0 ? 45 : i > 390 ? 8 : 2).Select(lap => new LapRecord(lap, 123.456f, LapMarks.None, 86400.4, 'D', 1, (short)lap, (short)lap, 2.345f, 45.678f, float.NaN, 31.234f, 0.123f)).ToList();
            book.Take(new TestRun("a setup with a long name#12", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i), "2026.12.16.02", new float[(int)InCarControl.Count], laps,
                [.. laps.SelectMany(lap => Enumerable.Range(1, 30).Select(corner => new CornerPass { Corner = corner, Lap = lap.Number, Time = 12.345f, BalanceEntry = -1.234f, BalanceMiddle = 1.234f, BalanceExit = 0.123f, SlideSeconds = 0.234f, BrakePoint = 123.456f, Gear = 3 }))], []) { Print = long.MaxValue - i });
        }
        book.Save();
        var shelf = new SetupShelf(knowledge, NoCars.Instance);
        for (var i = 0; i < 50; i++) shelf.Take(Sim.LeMansUltimate, Lmu($"a setup with a long name {i}", 1, [("REARWING/RW", "6.7 deg", i + 1), .. Enumerable.Range(0, 140).Select(line => ($"SUSPENSION/SomethingLong{line:000}", "123.4 N/mm (soft)", 1 + ((i + line) % 20)))]), null, "1.5.0.2", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i));
        Assert.InRange(shelf.Of(Sim.LeMansUltimate, "demolmu").Count, 25, 40);
        Assert.All(knowledge.Files, file => Assert.InRange(file.Value.Length, 10_000, 800_000));

        var again = new RunBook(knowledge, Sim.IRacing, "long", "demogt3").Runs;
        Assert.Equal(200, again.Count);
        Assert.Equal(8 * 30, again[^1].Passes.Count);
        Assert.Empty(again[0].Passes);
        Assert.NotEmpty(again[0].Laps);
    }

    [Fact]
    public void A_game_without_setups_is_tested_with_names()
    {
        var evening = new SetupEvening(null, sim: Sim.RFactor2, car: "rf2car");
        evening.Lab.AddByName("fixed");
        evening.Lab.AddByName("softer rear");
        Start(evening, [Complete(evening.View, "softer rear")], 25);
        evening.Press(Next);
        evening.Drive(3);
        evening.Drive(3, 59);
        evening.Press(Better);
        evening.Press(Next);
        evening.Drive(3);
        evening.Press(Worse);
        Assert.Equal((9, Verdict.LikelyBetter), (evening.View.Test!.Found!.Laps, evening.View.Test.Found.Verdict));
    }

    // ---- towards the AI ----

    private const string Secret = "SECRET";
    private static readonly JsonSerializerOptions WithNaN = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    [Fact]
    public void With_a_bought_setup_no_value_name_or_difference_of_it_is_in_anything_an_ai_can_get()
    {
        // Every value is marked, so that a leak cannot hide.
        var marked = Gt3($"{Secret} shop file", 1, ("Chassis/FrontBrakes/BrakePads", $"{Secret} pads"), ("Chassis/Rear/ArbBlades", "7"), ("Chassis/Rear/RearWingAngle", "11 degrees"), ("TiresAero/AeroBalanceCalc/RearWingAngle", "11 degrees"),
            ("Chassis/GearsDifferential/DiffPreload", "145 Nm"), ("Chassis/LeftRear/SpringRate", "281 N/mm"), ("Chassis/RightRear/SpringRate", "281 N/mm"));
        string[] leaks = [Secret, "11 degrees", "10 degrees", "145 Nm", "281", "step", "wing"];
        var evening = new SetupEvening(marked);
        evening.Load(Fixed with { Origin = SetupOrigin.Game });
        evening.Load(marked);
        var bought = evening.View.Setups.Single(entry => entry.Setup.Name.StartsWith(Secret, StringComparison.Ordinal));
        evening.Lab.Tell([bought.Setup.Print], SetupOrigin.Bought);
        evening.Lab.Apply(new SetupLabSettings());
        var first = new Contender(bought.Setup.Name, bought.Setup.Sheet, [], "");
        var change = Recipes.Make(marked, "rear-wing", -1, Facts)!;
        evening.Lab.Start(TestPlanner.Plan(first, [change, Complete(evening.View, "fixed")], 60, thorough: false, 60, 0.35), 60, Feeling.Good, FeelingPhase.Everywhere);

        foreach (var setups in (bool[])[true, false])
        {
            var plan = evening.Lab.Propose(setups, 90, thorough: false, Feeling.Understeer)!;
            Assert.All(leaks, leak => Assert.DoesNotContain(leak, JsonSerializer.Serialize(plan, WithNaN).Replace("\"Steps\"", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase));
            Assert.Equal((bought.Setup.Sheet, "bought setup 1"), (plan.Route.First.Sheet, plan.Plan.Steps[0].Setup));
        }

        var seen = new HashSet<TestPhase>();
        Look();
        evening.Drive(3);
        Look();
        evening.Load(change.Sheet with { UpdateCount = 2 });
        Look();
        evening.Drive(3);
        Look();
        evening.Press(Better);
        Look();
        evening.Press(Next);
        evening.Load(marked);
        evening.Drive(3);
        evening.Press(Same);
        Look();
        evening.Press(Worse);
        Look();
        Assert.Equal(4, seen.Count);
        Assert.NotEmpty(evening.Lab.ForAi().Results);

        // The driver has allowed it: then, and only then, the same questions are answered.
        evening.Lab.Apply(new SetupLabSettings { BoughtSetupsAllowed = true });
        Assert.Contains(Secret, Everything(evening.Lab.ForAi()), StringComparison.Ordinal);

        void Look()
        {
            var view = evening.Lab.ForAi();
            seen.Add(view.Test!.Phase);
            var text = Everything(view);
            Assert.All(leaks, leak => Assert.DoesNotContain(leak, text.Replace("Fast corners and braking", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase));
            Assert.Null(view.Test.ToDo);
        }

        static string Everything(LabForAi view) => JsonSerializer.Serialize(view, WithNaN);
    }

    [Fact]
    public void The_engineer_plans_and_starts_a_test_when_the_driver_agrees()
    {
        var evening = new SetupEvening(Fixed with { Origin = SetupOrigin.Game });
        Assert.Null(evening.Lab.Propose(setups: true, 60, thorough: false));                                  // there is only one
        evening.Load(Other with { Origin = SetupOrigin.Own });
        evening.Load(Fixed with { Origin = SetupOrigin.Game });
        Assert.Null(evening.Lab.Propose(setups: true, 5, thorough: false));
        Assert.Equal(["fixed", "race_v3", "fixed"], evening.Lab.Propose(setups: true, 25, thorough: false)!.Plan.Steps.Select(step => step.Setup));

        var plan = evening.Lab.Propose(setups: false, 60, thorough: false, Feeling.Understeer, FeelingPhase.Middle)!;
        Assert.Equal(["fixed", "Rear wing: 1 step less wing", "fixed", "Rear ride height: 6 steps higher", "fixed"], plan.Plan.Steps.Select(step => step.Setup).Take(5));
        Assert.Equal("6 degrees", plan.Plan.Steps[1].Changes[0].To);
        evening.Lab.Start(plan);
        Assert.Equal((TestPhase.Drive, plan.Route.Runs.Count), (evening.View.Test!.Phase, evening.View.Test.Runs.Count));
        evening.Lab.Stop();
        Assert.Null(evening.Lab.ForAi().Test);
    }

    /// <summary>Two bars are nearly the same try, and after three of a kind nobody can say that it is not the car.</summary>
    [Fact]
    public void By_feel_one_thing_from_every_part_of_the_car_comes_first()
    {
        var evening = new SetupEvening(Fixed with { Origin = SetupOrigin.Game });
        Assert.Equal(["rear-wing", "rear-ride-height", "front-bar", "rear-bar"], Tried(byFeel: false, 4));
        Assert.Equal(["rear-wing", "rear-ride-height", "front-bar", "front-spring"], Tried(byFeel: true, 4));
        // Nothing gets lost by it.
        Assert.Equal(Tried(byFeel: false, 50).Order(), Tried(byFeel: true, 50).Order());

        IEnumerable<string> Tried(bool byFeel, int most) => evening.Lab.Propose(setups: false, 600, thorough: false, Feeling.Understeer, FeelingPhase.Middle, most, byFeel)!.Route.Turns.Select(one => one.SettingId).Distinct();
    }

    /// <summary>
    /// His words: "fixed setup only allows changes on brake bias, not on TC or ABS". So the brake bias is all there is, with the number from the cockpit and not
    /// that of the garage, and where only TC would help there is nothing to turn.
    /// </summary>
    [Fact]
    // public void With_a_fixed_setup_he_gets_the_dials_with_the_numbers_from_the_cockpit()  // 261227-120102 CLA
    public void With_a_fixed_setup_he_gets_the_brake_bias_with_the_number_from_the_cockpit_and_nothing_else()  // 261227-120102 CLA
    {
        var sheet = Fixed with { CarPath = "bmwm4gt3", Origin = SetupOrigin.Series };
        var evening = new SetupEvening(sheet, car: "bmwm4gt3");
        var lab = new SetupLab(new MemoryKnowledge(), new CarLibrary(), RunAtOnce.Instance, evening.Time);
        var shown = new float[(int)InCarControl.Count];
        Array.Fill(shown, float.NaN);
        (shown[(int)InCarControl.BrakeBias], shown[(int)InCarControl.TractionControl]) = (54.5f, 9);
        lab.Follow(evening.Stage.Race);
        Assert.Empty(lab.AtTheDials(Feeling.Understeer, FeelingPhase.Entry, shown));                          // the setup is open
        evening.Stage.Info = evening.Stage.Info with { Rules = evening.Stage.Info.Rules with { FixedSetup = true }, Version = evening.Stage.Info.Version + 1 };
        evening.Stage.Run(1);
        lab.Follow(evening.Stage.Race);

        Assert.Equal([("brake-bias", InCarControl.BrakeBias, 54.5f, 53.5f)], Turns(Feeling.Understeer, FeelingPhase.Entry));
        // Assert.Equal([("traction-control", InCarControl.TractionControl, 9f, 8f)], Turns(Feeling.Understeer, FeelingPhase.Exit));  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Assert.Equal([("traction-control", InCarControl.TractionControl, 9f, 10f)], Turns(Feeling.NoTraction, FeelingPhase.Everywhere));  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Assert.Empty(Turns(Feeling.Bottoms, FeelingPhase.Everywhere));  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // shown[(int)InCarControl.TractionControl] = 1;  // 261227-120102 CLA
        // removed  261227-120102 CLA
        Assert.Empty(Turns(Feeling.Understeer, FeelingPhase.Exit));
        Assert.Empty(Turns(Feeling.NoTraction, FeelingPhase.Everywhere));
        Assert.Empty(Turns(Feeling.Bottoms, FeelingPhase.Everywhere));
        Assert.DoesNotContain(lab.InTheCar(Feeling.NoTraction, FeelingPhase.Everywhere, shown), static change => change.SettingId != SetupLab.OpenWhenFixed);
        // Assert.All(lab.AtTheDials(Feeling.NoTraction, FeelingPhase.Everywhere, shown), turn => Assert.Equal(("", "", ""), (turn.Change.Path, turn.Change.From, turn.Change.To)));  // 261227-120102 CLA
        Assert.All(lab.AtTheDials(Feeling.Understeer, FeelingPhase.Entry, shown), turn => Assert.Equal(("", "", ""), (turn.Change.Path, turn.Change.From, turn.Change.To)));  // 261227-120102 CLA

        IEnumerable<(string, InCarControl, float, float)> Turns(Feeling complaint, FeelingPhase where) => lab.AtTheDials(complaint, where, shown).Select(turn => (turn.Change.SettingId, turn.Dial!.Value, turn.From, turn.To));
    }

    // ---- the race thread ----

    [Fact]
    public void An_ordinary_frame_costs_the_race_thread_no_memory()
    {
        var evening = new SetupEvening(Fixed);
        evening.Drive(1);
        var race = evening.Stage.Race;
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 1000; i++) evening.Lab.Follow(race);
        }));
    }

    [Fact]
    public void A_broken_store_does_not_stop_the_lab()
    {
        var lab = new SetupLab(NoKnowledge.Instance, new StageCars(), RunAtOnce.Instance);
        Assert.Null(lab.View.Place);
        Assert.True(lab.Handle(new AppCommand(Better)));
        Assert.False(lab.Handle(new AppCommand(CommandKind.Talk)));
        Assert.Null(lab.ForAi().OnCar);
    }
}
