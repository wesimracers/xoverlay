using Wsr.Core.Knowledge;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What the driver is asked about his old telemetry, and what he reads about it later.</summary>
public sealed class DayOnePageTests
{
    private static StandInApp App(int files, bool isNew)
    {
        var app = new StandInApp { Found = (files, "iRacing and Le Mans Ultimate") };
        app.Settings.General.FirstRunDone = !isNew;
        app.Save();
        return app;
    }

    private static Stage Open(StandInApp app, string page = "", int width = 1180, int height = 820, float scale = 1)
    {
        var stage = new Stage(app, [new FirstRunPage(), new HomePage(), new GeneralPage()], width, height, scale);
        return page.Length > 0 ? stage.Open(page) : stage;
    }

    [Theory]
    [InlineData("Yes, read it", true)]
    [InlineData("No", false)]
    [InlineData("", true)]
    public void The_first_start_asks_once_and_the_answer_counts_when_he_goes_on(string answer, bool reads)
    {
        var app = App(files: 214, isNew: true);
        var stage = Open(app);
        Assert.True(stage.Shows("Read your old telemetry?") && stage.Shows("214 files of iRacing and Le Mans Ultimate from before today. Everything stays on this PC."));
        if (answer.Length > 0) stage.Click(answer);
        Assert.Null(app.Settings.Recording.OldTelemetry);
        stage.Click("Next");
        Assert.Equal(reads, app.Settings.Recording.OldTelemetry);
        Assert.False(stage.Shows("Read your old telemetry?"));
        // One step back he sees what he has said.
        stage.Click("Back").Click("Next");
        Assert.Equal(reads, app.Settings.Recording.OldTelemetry);
    }

    [Fact]
    public void Where_there_is_nothing_to_read_nobody_is_asked()
    {
        var app = App(files: 0, isNew: true);
        Assert.False(Open(app).Shows("Read your old telemetry?"));
        app.Settings.General.FirstRunDone = true;
        Assert.False(Open(app, "General").Shows("Learn from my old telemetry"));
        // Whoever wants nothing to be kept has answered already.
        app = App(files: 9, isNew: true);
        app.Settings.Recording.On = false;
        Assert.False(Open(app).Shows("Read your old telemetry?"));
        app.Settings.General.FirstRunDone = true;
        Assert.False(Open(app, "General").Shows("Learn from my old telemetry"));
    }

    [Fact]
    public void Later_it_is_a_switch_that_tells_how_far_it_is()
    {
        var app = App(files: 214, isNew: false);
        var stage = Open(app, "General");
        Assert.True(stage.Shows("it knows your fuel, corners and tracks"));
        stage.Click("Learn from my old telemetry");
        Assert.True(app.Settings.Recording.OldTelemetry);
        app.ReadSoFar = new LearningState(214, 9, 31, 48, 12, false).Text;
        Assert.True(stage.Send(default).Shows("214 sessions, 9 cars, 31 tracks. 25 % is read, the rest follows while no game runs."));
        stage.Click("Learn from my old telemetry");
        Assert.False(app.Settings.Recording.OldTelemetry);
    }

    [Theory]
    [InlineData(1180, 820, 1f)]
    [InlineData(860, 560, 1f)]
    [InlineData(860, 560, 1.5f)]
    [InlineData(2000, 1200, 2f)]
    public void The_question_fits_and_a_screen_reader_can_tell_it(int width, int height, float scale)
    {
        var stage = Open(App(files: 1, isNew: true), width: width, height: height, scale: scale).Wait();
        Assert.True(stage.Shows("1 file of iRacing"));
        Assert.Empty(stage.CutOff());
        PagesTests.Hear(stage.Ui, () => stage.Key(UiKey.Tab));
    }

    [Fact]
    public void After_a_restart_in_a_race_one_line_on_Home_says_what_is_known()
    {
        var app = App(files: 0, isNew: false);
        app.Status = new AppStatus { Game = "iRacing", Connected = true, Track = "Spa", Note = "Back after a restart: 41 laps are known again, 3 minutes are missing.", PastProblem = "The race is not being recorded (20:14)" };
        var stage = Open(app, "Home");
        Assert.True(stage.Shows("iRacing is connected") && stage.Shows("Back after a restart: 41 laps are known again, 3 minutes are missing."));
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0, false, "There is no old telemetry on this PC.")]
    [InlineData(1, 1, 1, 1, 1, false, "1 session, 1 car, 1 track. All of it is read.")]
    [InlineData(214, 9, 31, 48, 0, false, "214 sessions, 9 cars, 31 tracks. 0 % is read, the rest follows while no game runs.")]
    [InlineData(214, 9, 31, 48, 47, true, "214 sessions, 9 cars, 31 tracks. 97 % is read, that is enough for today.")]
    public void The_sentence_about_old_telemetry(int sessions, int cars, int tracks, int pairs, int read, bool enough, string text) => Assert.Equal(text, new LearningState(sessions, cars, tracks, pairs, read, enough).Text);
}
