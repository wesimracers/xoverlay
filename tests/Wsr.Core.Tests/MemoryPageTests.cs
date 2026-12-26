using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The page "Races", used with mouse and keyboard.</summary>
public sealed class MemoryPageTests : WithFolder
{
    [Fact]
    public void Somebody_is_marked_with_a_switch_gets_a_note_and_can_be_brought_back()
    {
        var memory = Memory();
        var window = Open(memory);
        window.Switch("Eva Silva");
        Assert.Equal((Sim.IRacing, 1002, "Eva Silva", ""), Marked(memory));
        window.Click("Note, only for you");
        window.Type("brakes late").Key(UiKey.Enter);
        Assert.Equal((Sim.IRacing, 1002, "Eva Silva", "brakes late"), Marked(memory));
        window.Switch("Eva Silva");
        Assert.Empty(memory.Marks.All);
        window.Click("Undo");
        Assert.Equal((Sim.IRacing, 1002, "Eva Silva", "brakes late"), Marked(memory));
    }

    [Fact]
    public void Nobody_is_told_that_there_are_no_races_while_they_are_being_read()
    {
        Memory();
        var worker = new Later();
        var window = Open(new RaceMemory(_folder, worker));
        Assert.True(window.Shows("One moment."));
        Assert.Equal(0.2, window.RefreshEvery);
        worker.Finish();
        window.Send(default);
        worker.Finish();                            // the newest one is opened at once
        window.Send(default);
        Assert.False(window.Shows("One moment."));
        Assert.True(window.Shows("Eva Silva"));
        worker.Finish();                            // and what was written about it
        window.Send(default);
        Assert.Equal(2, window.RefreshEvery);
    }

    [Fact]
    public void One_wrong_click_erases_nothing()
    {
        var memory = Memory();
        var window = Open(memory);
        Assert.True(window.Shows("3 of 12"));
        window.Click("Erase this session");
        window.Click("Keep");
        Assert.Equal(3, memory.History.All.Count);
        window.Click("Erase this session");
        window.Click("Erase for good");
        Assert.Equal(2, memory.History.All.Count);
        Assert.False(window.Shows("3 of 12"));
        window.Send(default);
        Assert.True(window.Shows("until lap 8"));       // the next one is open now
        Assert.True(window.Shows("Last seen"));         // his place then is no result
    }

    /// <summary>The disk needs a moment, and the page is drawn before it has it. Whoever erases somebody for good must not see him there a second later.</summary>
    [Theory]
    [InlineData("Erase this session", true)]
    [InlineData("Erase", false)]                        // all of them
    public void What_was_erased_is_gone_from_the_page_as_well(string button, bool othersStay)
    {
        Memory();
        var worker = new Later();
        var window = Open(new RaceMemory(_folder, worker));
        Settle();
        Assert.True(window.Shows("Eva Silva"));
        window.Click(button).Click("Erase for good");
        Settle();
        Assert.False(window.Shows("Eva Silva"));
        Assert.Equal(othersStay, window.Shows("until lap 8"));
        Assert.Equal(!othersStay, window.Shows("No race yet."));
        Assert.Equal(2, window.RefreshEvery);

        void Settle()
        {
            for (var i = 0; i < 4; i++)
            {
                worker.Finish();
                window.Send(default);
            }
        }
    }

    /// <summary>Their folder comes with the first one. Until then a click on an open button would do nothing at all.</summary>
    [Fact]
    public void Problem_reports_can_be_opened_as_soon_as_there_is_one()
    {
        const string open = "Open problem reports";
        var memory = Memory();
        var window = Open(memory).Click(open);
        Assert.Empty(window.Links);
        memory.Report(new RaceState(NoKnowledge.Instance), "", [], _ => { });
        Assert.Equal(memory.Reports, Assert.Single(window.Click(open).Links));
        Assert.True(Directory.Exists(memory.Reports));
        // Also when the app starts again.
        Assert.Single(Open(new RaceMemory(_folder, RunAtOnce.Instance)).Click(open).Links);
    }

    [Fact]
    public void What_the_engineer_has_written_stands_with_its_race_and_goes_with_it()
    {
        var memory = Memory();
        var race = memory.History.All[0] with { Numbers = ["Watkins Glen/261224-203015.json"] };
        memory.History.Add(race);
        Directory.CreateDirectory(Path.Combine(_folder, "summaries", "Watkins Glen"));
        File.WriteAllText(Path.Combine(_folder, "summaries", race.Numbers[0]), "{}");
        memory.KeepSummary(race, "Watkins Glen, Porsche 911 GT3 R\n2026-12-24 20:30, Race, P3\n\nWhat was good\nFrom P7 to P3.\n\nFor next time\nThe most to gain is in turn 5.\n");
        var window = Open(memory);
        Assert.True(window.Shows("What was good") && window.Shows("From P7 to P3.") && window.Shows("The most to gain is in turn 5."));
        Assert.True(window.Shows("With a key you can ask him."));
        // Where and when stands on the page already.
        Assert.False(window.Shows("2026-12-24 20:30, Race, P3"));
        window.Click("Sebring");
        Assert.False(window.Shows("What was good"));
        window.Click("Watkins Glen");
        window.Click("Erase this session");
        window.Click("Erase for good");
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folder, "summaries", "Watkins Glen")));
    }

    [Fact]
    public void A_question_about_a_race_is_asked_with_enter_or_the_button_and_never_twice()
    {
        const string hint = "Where did I lose the most?";
        var memory = Memory();
        var window = Open(memory);
        Assert.False(window.Shows(hint));
        window.App.Missing = "";
        window.Send(default);
        window.Click(hint);
        window.Type("Why P3?").Key(UiKey.Enter);
        Assert.Equal(new RaceAnswer("Why P3?", ""), Assert.Single(window.App.Answers));
        Assert.True(window.Shows("Why P3?") && window.Shows("One moment."));
        Assert.Equal(0.2, window.RefreshEvery);
        // He still thinks. The next question can be written, but not asked.
        window.Click(hint);
        window.Type("And lap 12?").Key(UiKey.Enter);
        Assert.Single(window.App.Answers);
        window.App.Answers[0] = new RaceAnswer("Why P3?", "Pace, 78 s.");
        window.Send(default);
        Assert.True(window.Shows("Pace, 78 s."));
        window.Click("Ask");
        Assert.Equal("And lap 12?", window.App.Answers[1].Question);
        // Leaving the box asks nothing.
        window.App.Answers[1] = new RaceAnswer("And lap 12?", "1:42.5.");
        window.Send(default);
        window.Click(hint);
        window.Send(new UiEvent(UiEventKind.Letter, Letter: 'x'));
        window.Click("Your sessions");
        Assert.Equal(2, window.App.Answers.Count);
    }

    [Fact]
    public void A_word_is_no_iracing_number()
    {
        var memory = Memory();
        var window = Open(memory);
        window.Click("for example 123456");
        window.Type("Eva").Key(UiKey.Enter);
        Assert.True(window.Shows("That is not a number. An iRacing number has only digits."));
        Assert.Empty(memory.Marks.All);
        window.Click("Eva");
        window.Send(new UiEvent(UiEventKind.Key, Key: UiKey.A, Ctrl: true));
        window.Type("445566").Key(UiKey.Enter);
        Assert.Equal((Sim.IRacing, 445566, "", ""), Marked(memory));
        Assert.True(window.Shows("Number 445566"));
    }

    [Fact]
    public void A_long_list_of_marked_drivers_does_not_push_the_rest_of_the_page_away()
    {
        var memory = Memory();
        memory.Marks.Add(Enumerable.Range(1, 40).Select(id => new DriverMark(Sim.IRacing, 7000 + id, "", "", DateTimeOffset.Now)));
        var window = Open(memory);
        Assert.Equal((true, false), (window.Shows("Number 7010"), window.Shows("Number 7011")));
        window.Click("Show all 40");
        Assert.True(window.Shows("Number 7040"));
        window.Click("for example 123456");
        window.Type("7005").Key(UiKey.Enter);                        // is marked already
        window.Click("for example 123456");
        window.Type("8000").Key(UiKey.Enter);
        Assert.Equal((41, 8000), (memory.Marks.All.Count, memory.Marks.All[0].DriverId));
    }

    [Fact]
    public void What_was_learned_can_be_forgotten_for_one_track()
    {
        var memory = Memory();
        foreach (var track in (string[])["iracing-1", "iracing-2"]) memory.Knowledge.Save(new KnowledgeKey("pace", Sim.IRacing, track, "gt3car"), new Learned([1], []), LearnedJson.Default.Learned);
        var window = Open(memory);
        Assert.True(window.Shows("The app has learned 2 things about 2 tracks. It learns pace, fuel use, tyre wear, corners and your habits."));
        // His words belong to no track, and his names for corners to this one.
        Assert.Contains("Your own words for the car and your names for corners go with it", window.Read().Replace('\n', ' '), StringComparison.Ordinal);
        window.Click("All tracks");
        window.Click("Sebring", window.FindAll("Sebring").Count - 1);
        Assert.Contains("Your names for its corners go with it", window.Read().Replace('\n', ' '), StringComparison.Ordinal);
        window.Click("Erase", 1);                   // the first one is for all sessions
        window.Click("Erase for good");
        Assert.Equal("iracing-1", Assert.Single(memory.Knowledge.Places).Track);
    }

    /// <summary>On the first evening old telemetry has told about a track, and no session here has a name for it. What is kept about a car alone is no track.</summary>
    [Fact]
    public void What_old_telemetry_has_taught_is_counted_without_a_session()
    {
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        void Learn(string topic, string track) => memory.Knowledge.Save(new KnowledgeKey(topic, Sim.IRacing, track, "gt3car"), new Learned([1], []), LearnedJson.Default.Learned);
        Learn("tyres", "");
        Assert.True(Open(memory).Shows("The app does not know any track yet. It learns pace, fuel use, tyre wear, corners and your habits while you drive."));
        Learn("pace", "iracing-1");
        Learn("fuel", "iracing-1");
        Assert.True(Open(memory).Shows("The app has learned 2 things about 1 track. It learns pace, fuel use, tyre wear, corners and your habits."));
    }

    [Theory]
    [InlineData(1180, 820, 1f)]
    [InlineData(860, 560, 1f)]
    [InlineData(1180, 820, 1.5f)]
    public void The_page_comes_to_rest_and_cuts_no_word_off(int width, int height, float scale)
    {
        var memory = Memory();
        memory.Marks.Set(new DriverMark(Sim.LeMansUltimate, 0, "Ana Costa", "moves under braking", DateTimeOffset.Now));
        var window = Open(memory, width, height, scale);
        for (var turn = 0; turn < 15; turn++)
        {
            Assert.True(window.Passes < 5, "The page asks to be drawn again and again.");
            Assert.Empty(window.CutOff());
            window.Send(new UiEvent(UiEventKind.Wheel, window.Width / 2, window.Height - 40, Wheel: -240));
        }
    }

    /// <summary>The window with only this page in it, high enough for all of it.</summary>
    private static Stage Open(RaceMemory memory, int width = 1180, int height = 4000, float scale = 1)
    {
        var app = new StandInApp { Missing = "With a key you can ask him." };
        app.Extras.Insert(0, memory);
        // What the worker has read stands there with the next look.
        return new Stage(app, [new RacesPage()], width, height, scale).Send(default).Send(default);
    }

    private static (Sim, long, string, string) Marked(RaceMemory memory) => memory.Marks.All.Select(mark => (mark.Sim, mark.DriverId, mark.Name, mark.Note)).Single();

    /// <summary>Three sessions of iRacing, newest first: a finished race, one that ended early, a practice.</summary>
    private RaceMemory Memory()
    {
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.History.Add(new SessionRecord
        {
            Id = "261224-203015", At = new DateTimeOffset(2026, 12, 24, 20, 30, 15, default), Sim = Sim.IRacing, Kind = SessionKind.Race, Track = "Watkins Glen", TrackKey = "iracing-1", Car = "Porsche 911 GT3 R", CarPath = "gt3car", Class = "GT3",
            End = SessionEnd.Finished, ClassPlace = 3, CarsInClass = 12, StartedFrom = 7, Laps = 97, BestLap = 102.318f, Stops = 3, Incidents = 6, HottestTrack = 31, Driest = 1, Wettest = 1,
            People = [new(1001, "Bernhard Keller", "", "10", "GT3", 1, [12, 40]), new(1002, "Eva Silva", "", "17", "GT3", 2, []), new(1003, "Cyril Novak", "", "24", "LMP2", 1, [])],
        });
        memory.History.Add(new SessionRecord { Id = "261223-203015", At = new DateTimeOffset(2026, 12, 23, 20, 30, 15, default), Sim = Sim.IRacing, Kind = SessionKind.Race, Track = "Sebring", TrackKey = "iracing-2", Car = "Porsche 911 GT3 R", CarPath = "gt3car", End = SessionEnd.Left, ClassPlace = 9, CarsInClass = 12, Laps = 7 });
        memory.History.Add(new SessionRecord { Id = "261222-203015", At = new DateTimeOffset(2026, 12, 22, 20, 30, 15, default), Sim = Sim.IRacing, Kind = SessionKind.Practice, Track = "Sebring", TrackKey = "iracing-2", Car = "Porsche 911 GT3 R", CarPath = "gt3car", Laps = 31 });
        return memory;
    }
}
