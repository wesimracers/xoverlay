using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The pages before and after the race, used like a person does.</summary>
public sealed class ReviewPageTests : WithFolder
{
    private readonly RaceMemory _memory;

    public ReviewPageTests() => _memory = new RaceMemory(_folder, RunAtOnce.Instance);

    // ---- after the race ----

    [Fact]
    public void The_result_comes_first_then_what_decided_it_then_every_line()
    {
        var stage = After(ReviewStage.Race());
        var text = stage.Read();
        string[] order = ["P4", "96.4 s behind the winner.", "Pace cost the most", "Where the time went", "Slow laps", "At the line after 112 laps"];
        var places = order.Select(words => text.IndexOf(words, StringComparison.Ordinal)).ToList();
        Assert.All(places, place => Assert.True(place >= 0, text));
        Assert.Equal(places.Order(), places);
        Assert.True(stage.Shows("+78.4 s"));
        Assert.True(stage.Shows("~ In all this, other classes cost you about 31 s, the winner about 22 s."));
        Assert.True(stage.Shows("P1  #10  Bernhard Keller"));
    }

    [Fact]
    public void Traffic_that_cost_nobody_anything_is_not_worth_a_line()
    {
        var race = ReviewStage.Race();
        var bill = race.Bills[0];
        var stage = After(race with { Bills = [bill with { Lines = [.. bill.Lines.Select(line => line.Part == BillPart.Traffic ? line with { Mine = 0.3f, Theirs = 0 } : line)] }] });
        Assert.True(stage.Shows("At the line after 112 laps"));
        Assert.False(stage.Shows("In all this"));
    }

    [Fact]
    public void Another_car_can_be_chosen_and_the_next_race_begins_with_the_winner_again()
    {
        var stage = After(ReviewStage.Race());
        stage.Click("P1  #10  Bernhard Keller").Click("P2  #17  Eva Silva");
        Assert.True(stage.Shows("+41.2 s"));
        Assert.True(stage.Shows("96.4 s behind the winner."));      // the result does not change with it
        _memory.History.Add(ReviewStage.Race() with { Id = "261225-203015", Track = "Watkins Glen", At = DateTimeOffset.Now.Date.AddHours(9) });
        stage.Send(default).Send(default);      // the first drawing asks for it, the second one has it
        Assert.True(stage.Shows("P1  #10  Bernhard Keller"));
        Assert.True(stage.Shows("+96.4 s"));
        Assert.True(stage.Shows("Watkins Glen, today"));
        stage.Click("Watkins Glen, today").Click("Road Atlanta, today");
        Assert.False(stage.Shows("Watkins Glen, today"));
    }

    /// <summary>In LMU everybody may drive the same livery, and the number belongs to that.</summary>
    [Fact]
    public void Two_cars_with_the_same_number_are_not_mixed_up()
    {
        var race = ReviewStage.Race();
        var stage = After(race with { Bills = [.. race.Bills.Select(bill => bill with { Number = "61" })] });
        stage.Click("P1  #61  Bernhard Keller").Click("P2  #61  Eva Silva");
        Assert.True(stage.Shows("+41.2 s"));
        Assert.True(stage.Shows("P2  #61  Eva Silva"));
    }

    /// <summary>In a race of a day he has hundreds of calls.</summary>
    [Fact]
    public void A_long_list_draws_only_what_is_in_sight()
    {
        var stage = After(ReviewStage.Race() with { Calls = [.. Enumerable.Range(1, 1000).Select(i => new CallNote(i, "Hold. Thirty seconds each way.", "", i % 3 == 0 ? true : null))] });
        stage.ScrollTo("All of them", 600, 700).Click("All of them").Send(new UiEvent(UiEventKind.Wheel, 600, 700, Wheel: -6000));
        Assert.True(stage.Shows("Hold. Thirty seconds each way."));
        Assert.InRange(stage.List.Commands.Length, 50, 400);
    }

    /// <summary>Every part of the bill can cost the most and every other one can work against it, over 24 hours too.</summary>
    [Fact]
    public void Whatever_decided_a_race_fits_into_the_picture()
    {
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var parts = Enum.GetValues<BillPart>().Where(part => part < BillPart.Traffic).ToList();
        foreach (var end in (SessionEnd[])[SessionEnd.Finished, SessionEnd.Retired])
        {
            foreach (var (most, back) in parts.SelectMany(most => parts.Where(back => back != most).Select(back => (most, back))))
            {
                var bill = new RaceBill { Place = 11, Laps = 812, TheirLaps = 813, Gap = 700.4f, Lines = [new(most, 1234.5f, 101.4f, 100.9f, 12, 31), new(back, -534.1f, 99.4f, 120.9f, 101, 112)] };
                AssertFits(ReviewPicture.Compose(ReviewStage.Race() with { End = end, Laps = 812, ClassPlace = 14, Track = "Autodromo Internazionale Enzo e Dino Ferrari Grand Prix", Car = "Lamborghini Hurac\u00E1n GT3 EVO", Bills = [bill] }, bill, fonts), fonts);
            }
        }
    }

    private static void AssertFits(DisplayList list, FontSet fonts)
    {
        foreach (ref readonly var command in list.Commands)
        {
            if (command.Kind != DrawKind.Text) continue;
            Assert.True(fonts.ById(command.Resource).Measure(list.TextOf(command)) <= command.Box.Width + 1, list.TextOf(command).ToString());
            Assert.Equal(command.Box, command.Box.Intersect(new Box(0, 0, list.Width, list.Height)));
        }
    }

    [Fact]
    public void The_picture_for_others_names_nobody()
    {
        var race = ReviewStage.Race();
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        foreach (var bill in race.Bills)
        {
            var list = ReviewPicture.Compose(race, bill, fonts);
            AssertFits(list, fonts);
            var texts = new List<string>();
            foreach (ref readonly var command in list.Commands)
                if (command.Kind == DrawKind.Text) texts.Add(list.TextOf(command).ToString());
            var all = string.Join('\n', texts);
            Assert.Contains("P4", all, StringComparison.Ordinal);
            Assert.All(race.People, person => Assert.DoesNotContain(person.Name, all, StringComparison.OrdinalIgnoreCase));
            Assert.All(race.People, person => Assert.DoesNotContain($"#{person.Number}", all, StringComparison.Ordinal));
            Assert.DoesNotContain($"car {bill.Number}", all, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_picture_is_copied_or_saved_and_the_page_says_where()
    {
        var stage = After(ReviewStage.Race());
        stage.Click("Copy as a picture");
        Assert.Equal(1200, stage.Picture.Width);
        Assert.True(stage.Shows("Copied. No names of others are on it."));
        stage.Click("Save the picture").Send(default);
        Assert.True(stage.Shows("The picture is saved. No names of others are on it."));
        Assert.StartsWith("261224-203015", Path.GetFileName(Assert.Single(Directory.GetFiles(_memory.Reports, "*.png"))), StringComparison.Ordinal);
        stage.Click("Open the folder");
        Assert.Equal(_memory.Reports, Assert.Single(stage.Links));
    }

    [Fact]
    public void A_full_disk_is_told_and_not_hidden()
    {
        var stage = After(ReviewStage.Race());
        Directory.CreateDirectory(Path.GetDirectoryName(_memory.Reports)!);
        File.WriteAllText(_memory.Reports, "a file where the folder should be");
        stage.Click("Save the picture").Send(default);
        Assert.True(stage.Shows("The picture could not be saved. Is the disk full?"));
    }

    [Fact]
    public void Whoever_was_there_is_one_click_away()
    {
        var stage = After(ReviewStage.Race());
        stage.ScrollTo("Who was there, and all your other races", 600, 600).Click("Who was there, and all your other races");
        Assert.True(stage.Shows("Who was there"));
        Assert.False(stage.Shows("96.4 s behind the winner."));
    }

    [Fact]
    public void An_old_race_is_opened_from_the_list_of_all_races_and_one_that_is_erased_meanwhile_is_not_waited_for()
    {
        SessionRecord[] many = [.. Enumerable.Range(1, 20).Select(day => ReviewStage.Race() with { Id = $"2611{day:00}-203015", Track = $"Track {day:00}", At = new DateTimeOffset(2026, 11, day, 20, 30, 15, default), ClassPlace = day == 2 ? 9 : 4 })];
        var stage = After(many);
        Assert.True(stage.Shows("Track 20, "));
        stage.Open("Races").ScrollTo("Track 02", 600, 200).Click("Track 02").Send(default);
        stage.ScrollTo("Where the time went", 600, 700).Click("Where the time went").Send(default);
        Assert.True(stage.Shows("P9"), stage.Read());
        Assert.True(stage.Shows("Track 02, "));
        _memory.Erase(_memory.History.All.Single(race => race.Track == "Track 02"));
        stage.Send(default).Send(default);
        Assert.True(stage.Shows("P4"), stage.Read());
        Assert.True(stage.Shows("Track 20, "));
    }

    [Fact]
    public void A_race_that_ended_early_says_when()
    {
        var stage = After(ReviewStage.Out());
        Assert.True(stage.Shows("Your race ended on lap 46."));
        Assert.True(stage.Shows("At that time: 12.8 s behind P3."));
        Assert.True(stage.Shows("The other car drove 67 more laps after that."));
    }

    [Fact]
    public void Races_from_before_there_was_a_bill_show_what_is_known()
    {
        var stage = After(ReviewStage.Race() with { Bills = [], Calls = [], Smoothness = null });
        Assert.True(stage.Shows("P4"));
        Assert.True(stage.Shows("The app has seen too little of this race."));
        Assert.False(stage.Shows("Your engineer"));
        Assert.False(stage.Shows("Did the game run smoothly?"));
    }

    [Fact]
    public void Without_a_race_the_page_says_what_will_come()
    {
        Assert.True(After().Shows("After your first race you see here where every second went."));
        Assert.True(After([], app => app.Settings.Recording.On = false).Shows("The data of your races is not kept now"));
    }

    [Fact]
    public void Nobody_is_told_that_there_are_no_races_while_they_are_being_read()
    {
        _memory.History.Add(ReviewStage.Race());
        var worker = new Later();
        var memory = new RaceMemory(_folder, worker);
        var stage = Open("After the race", app => app.Extras.Add(memory));
        Assert.True(stage.Shows("One moment."));
        for (var i = 0; i < 3; i++)
        {
            worker.Finish();
            stage.Send(default);
        }
        Assert.True(stage.Shows("96.4 s behind the winner."));
    }

    // ---- before the race ----

    [Fact]
    public void Without_a_game_it_says_that_the_pc_is_ready()
    {
        var stage = Before(ReviewStage.Practice(), app => app.Status = AppStatus.Empty);
        Assert.True(stage.Shows("This PC is ready."));
        Assert.False(stage.Shows("What is still missing"));
    }

    [Fact]
    public void Until_the_race_thread_has_looked_nothing_wrong_is_shown()
    {
        var preparation = new StandInPreparation(null);
        var stage = Open("Before the race", app => app.Extras.Add(preparation));
        Assert.False(stage.Shows("This PC is ready."));
        preparation.Now = ReviewStage.Grid();
        Assert.True(stage.Send(default).Shows("Ready."));
    }

    [Fact]
    public void Something_wrong_with_the_pc_comes_before_everything_else()
    {
        var stage = Before(ReviewStage.Practice(), app => app.Extras.Insert(0, new StandInDesk
        {
            CheckUp = new CheckUp([new Finding(true, "The microphone is blocked", "Windows does not let this app hear you.", "ms-settings:privacy-microphone"), new Finding(true, "A monitor is not connected", "Switch it on.", "Overlays")]),
        }));
        Assert.True(stage.Shows("The microphone is blocked."));
        Assert.False(stage.Shows("Three things are still missing."));
        Assert.True(stage.Shows("What is still missing"));
        stage.Click("Show");
        Assert.Equal("ms-settings:privacy-microphone", Assert.Single(stage.Links));
        stage.Click("One more to look at");
        Assert.True(stage.Shows("Ready to race?"));
    }

    [Fact]
    public void In_practice_the_most_valuable_thing_stands_on_top_and_the_list_moves_with_the_laps()
    {
        var preparation = new StandInPreparation(ReviewStage.Practice());
        var stage = Open("Before the race", app => app.Extras.Add(preparation));
        Assert.True(stage.Shows("Three things are still missing."));
        Assert.True(stage.Shows("First: drive through the pit lane once. In all about 9 minutes."));
        Assert.True(stage.Shows("2 of 5 laps"));
        Assert.True(stage.Shows("measured, 3 December") || stage.Shows("measured, 3 Dec 2026"));
        preparation.Now = ReviewStage.Practice() with { Needs = [new(NeedKind.Fuel, new(Trust.Estimated, 4), 5, 12), new(NeedKind.PitLane, new(Trust.Measured, 1), 1, 0)] };
        stage.Send(default);
        Assert.True(stage.Shows("One thing is still missing."));
        Assert.True(stage.Shows("4 of 5 laps"));
        preparation.Now = ReviewStage.Known();
        stage.Send(default);
        Assert.True(stage.Shows("Ready for the race."));
        Assert.True(stage.Shows("Plan A: one stop, on lap 56."));
    }

    [Fact]
    public void On_the_grid_nobody_is_asked_to_drive_laps()
    {
        var stage = Before(ReviewStage.Practice() with { Stage = RaceStage.BeforeStart });
        Assert.True(stage.Shows("Ready."));
        Assert.True(stage.Shows("The app does not know this car on this track well yet. It learns while you drive."));
        Assert.False(stage.Shows("Drive through the pit lane once."));
        Assert.True(Before(ReviewStage.Grid()).Shows("Plan A: two stops, on laps 38 and 75."));
    }

    [Fact]
    public void After_the_flag_it_is_one_click_to_the_bill()
    {
        _memory.History.Add(ReviewStage.Race());
        var stage = Before(ReviewStage.Grid() with { Stage = RaceStage.Over });
        Assert.True(stage.Shows("The race is over."));
        Assert.False(stage.Shows("Your plans"));
        stage.Click("Where every second went").Send(default);
        Assert.True(stage.Shows("96.4 s behind the winner."));
    }

    [Fact]
    public void Every_plan_is_one_line_with_its_price()
    {
        var stage = Before(ReviewStage.Grid());
        foreach (var words in (string[])["81 L and new tyres", "the quickest", "11 s slower", "asks for 0.12 L less a lap", "better when it rains within 25 min", "60 L and wet tyres"]) Assert.True(stage.Shows(words), words);
        // Never less than it takes, and the same as on the overlays: 81 L are 21.398 gallons.
        stage.App.Settings.Look.MetricUnits = false;
        Assert.True(stage.Send(default).Shows("21.4 gal and new tyres"));
        Assert.True(Before(ReviewStage.Grid() with { Plans = [('A', new StopOption { Stops = [new(38, 62.2f, float.NaN, 'D')] })] }).Shows("63 L and new tyres"));
    }

    [Fact]
    public void A_rule_is_switched_on_set_and_holds_only_where_it_means_something()
    {
        // Everything in one window, nobody has to scroll.
        var grid = ReviewStage.Grid() with { Trouble = [] };
        var preparation = new StandInPreparation(grid);
        var stage = Open("Before the race", app => app.Extras.Add(preparation));
        List<OwnRule> Rules() => stage.App.Settings.Race.OwnRules;
        Assert.True(stage.Shows("Leave room at turn 1"));
        Switch(stage, "Leave room at turn");
        Assert.Equal((OwnRuleKind.LeaveRoomAtTurn, 1, "iracing-127"), (Rules()[0].Kind, Rules()[0].Value, Rules()[0].Track));
        Node(stage, UiRole.Slider, "Leave room at turn");
        stage.Ui.Focus(Node(stage, UiRole.Slider, "Leave room at turn").Id);
        stage.Key(UiKey.Right).Key(UiKey.Right);
        Assert.Equal(3, Rules()[0].Value);
        Switch(stage, "Calm until lap");
        Assert.Equal("", Rules()[1].Track);

        // On another track turn 3 is another corner; to stay calm is right everywhere.
        preparation.Now = grid with { TrackKey = "iracing-1", Track = "Watkins Glen" };
        stage.Send(default);
        Assert.False(Node(stage, UiRole.Switch, "Leave room at turn").On);
        Assert.True(Node(stage, UiRole.Switch, "Calm until lap").On);
        Switch(stage, "Calm until lap");
        Assert.Equal("iracing-127", Assert.Single(Rules()).Track);
        stage.App.Undo();
        Assert.Equal(2, Rules().Count);
    }

    /// <summary>Without a key nobody understands what he says, so he must be able to order it here.</summary>
    [Fact]
    public void What_the_engineer_shall_tell_in_every_race_is_chosen_from_a_list()
    {
        var stage = Open("Before the race", app => app.Status = AppStatus.Empty);
        List<TellMe> Wishes() => stage.App.Settings.Race.TellMe;
        Switch(stage, "When the car behind is within");
        Assert.Equal((TellMeKind.BehindWithin, 2), (Assert.Single(Wishes()).Kind, Wishes()[0].Value));
        stage.Ui.Focus(Node(stage, UiRole.Slider, "When the car behind is within").Id);
        stage.Key(UiKey.Left);
        Assert.Equal(1.5f, Wishes()[0].Value);
        Assert.True(stage.Shows("1.5 s"));
        Switch(stage, "The gap ahead every");
        Assert.Equal((TellMeKind.AheadEvery, 5), (Wishes()[1].Kind, Wishes()[1].Value));
        Switch(stage, "When the car behind is within");
        Assert.Equal(TellMeKind.AheadEvery, Assert.Single(Wishes()).Kind);
        stage.App.Undo();
        Assert.Equal(2, Wishes().Count);
    }

    [Fact]
    public void Places_where_it_keeps_going_wrong_are_shown_with_what_they_have_in_common()
    {
        var stage = Before(ReviewStage.Known());
        foreach (var text in (string[])["Where it keeps going wrong", "Turn 5", "9 times in 5 sessions, 9 incident points", "Much more often on cold tyres.", "Perhaps more often with another car close.", "At 57 % of the lap",
            "The engineer reminds you on the first two laps."]) Assert.True(stage.Shows(text), text);
        Assert.False(Before(ReviewStage.Known(), app => app.Settings.Engineer.On = false).Shows("The engineer reminds you"));
        Assert.False(Before(ReviewStage.Practice()).Shows("Where it keeps going wrong"));
    }

    /// <summary>At Le Mans a race of 45 minutes has twelve laps: calm until lap ten is no rule for it.</summary>
    [Fact]
    public void The_rules_fit_a_short_race()
    {
        var stage = Before(ReviewStage.Practice() with { Laps = 12 });
        Assert.True(stage.Shows("Calm until lap 2") && stage.Shows("Stop no later than lap 8"));
        Assert.True(Before(ReviewStage.Practice() with { Laps = 112 }).Shows("Calm until lap 10"));
    }

    [Fact]
    public void Rules_that_cannot_work_are_not_offered()
    {
        var parked = Before(Preparation.Empty);
        Assert.True(parked.Shows("Calm until lap 10"));
        Assert.False(parked.Shows("Leave room at turn 1"));
        Assert.True(parked.Shows("Rules for a turn or for your stop belong to a track."));
        Assert.False(Before(ReviewStage.Grid() with { PointsLimit = -1 }).Shows("Careful from incident point"));      // this game counts none
        Assert.True(Before(ReviewStage.Grid()).Shows("Careful from incident point 16"));
        Assert.True(Before(ReviewStage.Grid() with { PointsLimit = 4 }).Shows("Careful from incident point 2"));
    }

    [Fact]
    public void The_search_finds_the_rules()
    {
        var stage = Before(ReviewStage.Grid());
        stage.Click("Find a setting").Type("calm until");
        Assert.True(stage.Shows("Calm until lap 10"));
        Assert.False(stage.Shows("Leave room at turn 1"));
        Assert.False(stage.Shows("Your plans"));
    }

    [Fact]
    public void The_race_is_only_looked_at_while_somebody_looks_at_the_page()
    {
        var (simulator, frame, race, watch) = (new RaceSimulator(DemoScript.Dry), new Frame(), new RaceState(new KnowledgeStore(_folder, RunAtOnce.Instance)), new PreparationWatch());
        void Drive(double until) => simulator.RunUntil(until, 0.2, frame, _ =>
        {
            race.Update(frame, simulator.Info);
            watch.Follow(race);
        });
        Drive(5);
        Assert.Null(watch.Now);         // the first look only says that somebody is there
        Drive(7);
        var first = watch.Now;
        Assert.Equal((RaceStage.BeforeStart, "Demo Park Full"), (first!.Stage, first.Track));
        Assert.InRange(first.Laps, 35, 45);     // an hour
        Drive(DemoScript.Dry.Formation + 60);
        var second = watch.Now;
        Assert.NotSame(first, second);
        Assert.Equal(RaceStage.BeforeStart, second!.Stage);     // it was made right after the first one, then nobody asked for a minute
        Drive(DemoScript.Dry.Formation + 62);
        Assert.Equal(RaceStage.Racing, watch.Now!.Stage);
    }

    // ---- both ----

    [Theory]
    [InlineData(1180, 820, 1f)]
    [InlineData(860, 560, 1f)]
    [InlineData(1180, 820, 1.5f)]
    public void The_pages_come_to_rest_and_cut_no_word_off(int width, int height, float scale)
    {
        Func<Stage>[] scenes =
        [
            () => After([ReviewStage.Race()], null, width, height, scale), () => After([ReviewStage.Won()], null, width, height, scale), () => After([ReviewStage.Out()], null, width, height, scale),
            () => After([], null, width, height, scale), () => Before(ReviewStage.Practice(), null, width, height, scale), () => Before(ReviewStage.Grid(), app => app.Settings.Race.OwnRules = ReviewStage.Rules(), width, height, scale), () => Before(Preparation.Empty, null, width, height, scale),
        ];
        foreach (var scene in scenes)
        {
            var stage = scene();
            foreach (var fold in (string[])["How it is counted", "Every one of them", "All of them"])
                if (stage.ScrollTo(fold, stage.Width / 2, stage.Height - 40).Shows(fold)) stage.Click(fold);
            for (var turn = 0; turn < 20; turn++)
            {
                Assert.True(stage.Passes < 4, "The page asks to be drawn again and again.");
                Assert.Empty(stage.CutOff());
                stage.Send(new UiEvent(UiEventKind.Wheel, stage.Width / 2, stage.Height - 40, Wheel: turn < 10 ? 480 : -240));
            }
        }
    }

    private Stage After(params SessionRecord[] races) => After(races, null);

    private Stage After(SessionRecord[] races, Action<StandInApp>? prepare, int width = 1180, int height = 820, float scale = 1)
    {
        foreach (var known in _memory.History.All.ToList()) _memory.Erase(known);
        foreach (var race in races) _memory.History.Add(race);
        return Open("After the race", app =>
        {
            app.Extras.Add(_memory);
            prepare?.Invoke(app);
        }, width, height, scale);
    }

    private Stage Before(Preparation? now, Action<StandInApp>? prepare = null, int width = 1180, int height = 820, float scale = 1) => Open("Before the race", app =>
    {
        app.Extras.AddRange([new StandInPreparation(now), _memory]);
        prepare?.Invoke(app);
    }, width, height, scale);

    private static Stage Open(string page, Action<StandInApp> prepare, int width = 1180, int height = 820, float scale = 1)
    {
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = "iRacing" } };
        prepare(app);
        return new Stage(app, [new HomePage(), new BeforeRacePage(), new AfterRacePage(), new RacesPage(), new UpdatesPage()], width, height, scale).Open(page).Send(default);
    }

    private static UiNode Node(Stage stage, UiRole role, string name)
    {
        stage.Ui.Nodes ??= [];
        stage.Send(default);
        return stage.Ui.Nodes.First(node => node.Role == role && node.Name == name);
    }

    private static void Switch(Stage stage, string name)
    {
        var box = Node(stage, UiRole.Switch, name).Box;
        stage.Click(box.X + (box.Width / 2), box.Y + (box.Height / 2));
    }
}
