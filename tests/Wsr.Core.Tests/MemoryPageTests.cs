using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The page "Races", used with mouse and keyboard.</summary>
public sealed class MemoryPageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Somebody_is_marked_with_a_switch_gets_a_note_and_can_be_brought_back()
    {
        var window = new Window(Memory());
        window.SwitchBeside("Eva Silva");
        Assert.Equal((Sim.IRacing, 1002, "Eva Silva", ""), window.Marked());
        window.Click("Note, only for you");
        window.Type("brakes late");
        Assert.Equal((Sim.IRacing, 1002, "Eva Silva", "brakes late"), window.Marked());
        window.SwitchBeside("Eva Silva");
        Assert.Empty(window.Memory.Marks.All);
        window.Click("Undo");
        Assert.Equal((Sim.IRacing, 1002, "Eva Silva", "brakes late"), window.Marked());
    }

    [Fact]
    public void Nobody_is_told_that_there_are_no_races_while_they_are_being_read()
    {
        Memory();
        var worker = new Later();
        var window = new Window(new RaceMemory(_folder, worker));
        Assert.True(window.Shows("One moment."));
        Assert.Equal(0.2, window.RefreshEvery);
        worker.Finish();
        window.Send(default);
        worker.Finish();                            // the newest one is opened at once
        window.Send(default);
        Assert.False(window.Shows("One moment."));
        Assert.True(window.Shows("Eva Silva"));
        Assert.Equal(2, window.RefreshEvery);
    }

    [Fact]
    public void One_wrong_click_erases_nothing()
    {
        var window = new Window(Memory());
        Assert.True(window.Shows("3 of 12"));
        window.Click("Erase this session");
        window.Click("Keep");
        Assert.Equal(3, window.Memory.History.All.Count);
        window.Click("Erase this session");
        window.Click("Erase for good");
        Assert.Equal(2, window.Memory.History.All.Count);
        Assert.False(window.Shows("3 of 12"));
        Assert.True(window.Shows("until lap 8"));       // the next one is open now
        Assert.True(window.Shows("Last seen"));         // his place then is no result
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
        var window = new Window(memory);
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
        var window = new Window(Memory());
        Assert.False(window.Shows(hint));
        window.Questions.Missing = "";
        window.Send(default);
        window.Click(hint);
        window.Type("Why P3?");
        Assert.Equal(new RaceAnswer("Why P3?", ""), Assert.Single(window.Questions.Answers));
        Assert.True(window.Shows("Why P3?") && window.Shows("One moment."));
        Assert.Equal(0.2, window.RefreshEvery);
        // He still thinks. The next question can be written, but not asked.
        window.Click(hint);
        window.Type("And lap 12?");
        Assert.Single(window.Questions.Answers);
        window.Questions.Answers[0] = new RaceAnswer("Why P3?", "Pace, 78 s.");
        window.Send(default);
        Assert.True(window.Shows("Pace, 78 s."));
        window.Click("Ask");
        Assert.Equal("And lap 12?", window.Questions.Answers[1].Question);
        // Leaving the box asks nothing.
        window.Questions.Answers[1] = new RaceAnswer("And lap 12?", "1:42.5.");
        window.Send(default);
        window.Click(hint);
        window.Send(new UiEvent(UiEventKind.Letter, Letter: 'x'));
        window.Click("Your sessions");
        Assert.Equal(2, window.Questions.Answers.Count);
    }

    [Fact]
    public void A_word_is_no_iracing_number()
    {
        var window = new Window(Memory());
        window.Click("for example 123456");
        window.Type("Eva");
        Assert.True(window.Shows("That is not a number. An iRacing number has only digits."));
        Assert.Empty(window.Memory.Marks.All);
        window.Click("Eva");
        window.Send(new UiEvent(UiEventKind.Key, Key: UiKey.A, Ctrl: true));
        window.Type("445566");
        Assert.Equal((Sim.IRacing, 445566, "", ""), window.Marked());
        Assert.True(window.Shows("Number 445566"));
    }

    [Fact]
    public void A_long_list_of_marked_drivers_does_not_push_the_rest_of_the_page_away()
    {
        var memory = Memory();
        memory.Marks.Add(Enumerable.Range(1, 40).Select(id => new DriverMark(Sim.IRacing, 7000 + id, "", "", DateTimeOffset.Now)));
        var window = new Window(memory);
        Assert.Equal((true, false), (window.Shows("Number 7010"), window.Shows("Number 7011")));
        window.Click("Show all 40");
        Assert.True(window.Shows("Number 7040"));
        window.Click("for example 123456");
        window.Type("7005");                        // is marked already
        window.Click("for example 123456");
        window.Type("8000");
        Assert.Equal((41, 8000), (memory.Marks.All.Count, memory.Marks.All[0].DriverId));
    }

    [Fact]
    public void What_was_learned_can_be_forgotten_for_one_track()
    {
        var memory = Memory();
        foreach (var track in (string[])["iracing-1", "iracing-2"]) memory.Knowledge.Save(new KnowledgeKey("pace", Sim.IRacing, track, "gt3car"), new Learned([1], []), LearnedJson.Default.Learned);
        var window = new Window(memory);
        Assert.True(window.Shows("From your sessions the app has learned 2 things about 2 tracks and 1 car: pace, fuel use, tyre wear, corners, your habits."));
        window.Click("All tracks");
        window.Click("Sebring", last: true);
        window.ClickBeside("Erase what was learned about Sebring", "Erase");
        window.Click("Erase for good");
        Assert.Equal("iracing-1", Assert.Single(memory.Knowledge.Places).Track);
    }

    /// <summary>On the first evening old telemetry has told about a car and a track, and no session here has a name for them.</summary>
    [Fact]
    public void What_old_telemetry_has_taught_is_counted_without_a_session()
    {
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        void Learn(string topic, string track) => memory.Knowledge.Save(new KnowledgeKey(topic, Sim.IRacing, track, "gt3car"), new Learned([1], []), LearnedJson.Default.Learned);
        Learn("tyres", "");
        Assert.True(new Window(memory).Shows("From your sessions the app has learned 1 thing about 1 car: pace, fuel use, tyre wear, corners, your habits."));
        Learn("pace", "iracing-1");
        Learn("fuel", "iracing-1");
        Assert.True(new Window(memory).Shows("From your sessions the app has learned 3 things about 1 track and 1 car: pace, fuel use, tyre wear, corners, your habits."));
    }

    [Theory]
    [InlineData(1180, 820, 1f)]
    [InlineData(860, 560, 1f)]
    [InlineData(1770, 1230, 1.5f)]
    public void The_page_comes_to_rest_and_cuts_no_word_off(int width, int height, float scale)
    {
        var memory = Memory();
        memory.Marks.Set(new DriverMark(Sim.LeMansUltimate, 0, "Ana Costa", "moves under braking", DateTimeOffset.Now));
        var window = new Window(memory, width, height, scale);
        for (var turn = 0; turn < 15; turn++)
        {
            Assert.False(window.Again, "The page asks to be drawn again and again.");
            Assert.Empty(window.CutOff());
            window.Send(new UiEvent(UiEventKind.Wheel, width / 2, height - 40, Wheel: -240));
        }
    }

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

    /// <summary>The window with this page in it. What a person finds by reading, a test finds by its text.</summary>
    private sealed class Window : IAppModel, IUiHost
    {
        private readonly FontSet _fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
        private readonly Shell _shell = new([new RacesPage()]);
        private readonly DisplayList _list = new();
        private readonly Ui.Ui _ui;
        private readonly int _width, _height;

        public Window(RaceMemory memory, int width = 1180, int height = 4000, float scale = 1)
        {
            (Memory, _width, _height) = (memory, width, height);
            _ui = new Ui.Ui(_fonts, this, scale);
            Send(default);
        }

        public RaceMemory Memory { get; }
        public bool Again => _ui.Again;
        public double RefreshEvery => _shell.RefreshEvery;
        public AppSettings Settings { get; } = new();
        public AppStatus Status => AppStatus.Empty;
        public IReadOnlyList<Overlay> Overlays => [];
        public double Clock => 0;

        /// <summary>Hands over what happened and draws until the page is at rest.</summary>
        public void Send(UiEvent happened)
        {
            _shell.Draw(_ui, this, _list, _width, _height, happened);
            // Twice at least: what the worker has read stands there with the next look.
            for (var i = 0; i < 8 && (i < 2 || _ui.Again); i++) _shell.Draw(_ui, this, _list, _width, _height, default);
        }

        public bool Shows(string text) => Find(text).Count > 0;

        public void Click(string text, bool last = false) => ClickAt(last ? Find(text)[^1] : Find(text)[0]);

        public void ClickBeside(string row, string text) => ClickAt(Find(text).MinBy(box => Math.Abs(Middle(box) - Middle(Find(row)[0]))));

        public void SwitchBeside(string name)
        {
            var row = Middle(Find(name)[0]);
            foreach (ref readonly var command in _list.Commands)
            {
                if (command.Kind != DrawKind.Fill || command.Box is not { Width: 42, Height: 22 } || Math.Abs(Middle(command.Box) - row) > 3) continue;
                ClickAt(command.Box);
                return;
            }
            Assert.Fail($"There is no switch beside {name}.");
        }

        /// <summary>Types into the box that has the focus and leaves it.</summary>
        public void Type(string text)
        {
            foreach (var letter in text) Send(new UiEvent(UiEventKind.Letter, Letter: letter));
            Send(new UiEvent(UiEventKind.Key, Key: UiKey.Enter));
        }

        public (Sim, long, string, string) Marked() => Memory.Marks.All.Select(mark => (mark.Sim, mark.DriverId, mark.Name, mark.Note)).Single();

        /// <summary>Texts of the visible part that are wider than their place. Names of tracks and cars in the table may be.</summary>
        public List<string> CutOff()
        {
            var cut = new List<string>();
            foreach (ref readonly var command in _list.Commands)
                if (command.Kind == DrawKind.Text && command.Box.Overlaps(command.Clip) && _fonts.ById(command.Resource).Measure(_list.TextOf(command)) > command.Box.Width + 1) cut.Add(_list.TextOf(command).ToString());
            return cut;
        }

        private List<Box> Find(string text)
        {
            var found = new List<Box>();
            foreach (ref readonly var command in _list.Commands)
                if (command.Kind == DrawKind.Text && _list.TextOf(command).SequenceEqual(text)) found.Add(command.Box);
            return found;
        }

        private void ClickAt(Box box)
        {
            var (x, y) = (box.X + Math.Min(20, box.Width / 2), Middle(box));
            foreach (var kind in (UiEventKind[])[UiEventKind.Move, UiEventKind.Down, UiEventKind.Up]) Send(new UiEvent(kind, x, y));
        }

        private static int Middle(Box box) => box.Y + (box.Height / 2);

        /// <summary>Who answers questions about a race. Nobody, until a test says otherwise.</summary>
        public Desk Questions { get; } = new();
        public T Service<T>() where T : class => Questions as T ?? (T)(object)Memory;
        public void Save(bool sameStep = false) { }
        public void Undo() { }
        public void Do(AppCommand command) { }
        public string ReadClipboard() => "";
        public void WriteClipboard(string text) { }
        public void OpenLink(string address) { }
        public string? PickFile(string title, string filter) => null;
        public string? PickFolder(string title) => null;
    }

    private sealed class Desk : IRaceQuestions
    {
        public string Missing { get; set; } = "With a key you can ask him.";
        public List<RaceAnswer> Answers { get; } = [];
        public IReadOnlyList<RaceAnswer> About(string session) => Answers;
        public void Ask(SessionRecord session, string question) => Answers.Add(new RaceAnswer(question, ""));
    }
}
