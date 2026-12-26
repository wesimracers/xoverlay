using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The switch "Debug": nobody misses it, nobody forgets that it is on, and whoever switches it off is asked what shall become of the files.</summary>
public sealed class DebugPageTests
{
    private const string Switch = "Keep everything for finding a fault", Question = "Delete what was saved (1.2 GB)?";
    private readonly StandInFiles _files = new() { State = new DebugState(1234L << 20, 118.0 * (1 << 20)) };
    private readonly StandInApp _app = new();

    public DebugPageTests()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Extras.Insert(0, _files);
    }

    private Stage Open(string page, int width = 1180, int height = 820, float scale = 1) => new Stage(_app, [new HomePage(), new EngineerPage(), new GeneralPage(), new UpdatesPage()], width, height, scale).Open(page).Wait();

    /// <summary>"I do not find anywhere where is the debug=enabled": it was folded away under "More" and had another name.</summary>
    [Fact]
    public void It_stands_on_the_page_General_without_scrolling_even_in_the_smallest_window_and_is_off_at_first()
    {
        _files.State = DebugState.Nothing;
        _app.OtherUsers = [new("1", "Maria"), new("2", "Tom")];
        var stage = Open("General", 860, 560);
        Assert.True(stage.Shows("Debug") && stage.Shows(Switch), stage.Read());
        Assert.False(_app.Settings.Limits.Debug);
        // What is in the files, and how much an hour takes, he reads before he throws the switch.
        var said = stage.Read().ReplaceLineEndings(" ");
        Assert.All((string[])["the names of all drivers", "Never keys, never the chat.", "An hour in a game takes about 100 MB"], words => Assert.Contains(words, said, StringComparison.Ordinal));
        // While it is off and nothing is there, nobody has to read about files.
        Assert.False(stage.Shows("Saved so far") || stage.Shows("Delete"));
        stage.Click(Switch);
        Assert.True(_app.Settings.Limits.Debug);
        Assert.True(stage.Shows("Saved so far: nothing yet"));
    }

    [Theory]
    [InlineData("debug")]
    [InlineData("debug=enabled")]
    [InlineData("transcription")]
    [InlineData("storage")]
    [InlineData("log")]
    [InlineData("record")]
    [InlineData("save")]
    [InlineData("voice")]
    [InlineData("microphone")]
    [InlineData("stutter")]
    public void The_search_finds_it_and_it_works_there(string word)
    {
        var stage = Open("Home").Click("Find a setting").Type(word);
        // In a long list it may be further down.
        stage.ScrollTo(Switch, 600, 400).Click(Switch);
        Assert.True(_app.Settings.Limits.Debug);
    }

    [Fact]
    public void Switched_off_it_asks_what_shall_become_of_the_files()
    {
        _app.Settings.Limits.Debug = true;
        var stage = Open("General");
        Assert.True(stage.Shows("Saved so far: 1.2 GB") && !stage.Shows(Question));
        stage.Click(Switch);
        Assert.False(_app.Settings.Limits.Debug);
        Assert.True(stage.Shows(Question));
        stage.Click("Keep");
        Assert.Equal(0, _files.Deleted);
        // As long as there is something the way to be rid of it stays.
        Assert.True(!stage.Shows(Question) && stage.Shows("Saved so far: 1.2 GB"));
        stage.Click("Delete");
        Assert.True(stage.Shows(Question));
        Assert.Equal(0, _files.Deleted);
        stage.Click("Delete");
        Assert.Equal(1, _files.Deleted);
        Assert.False(stage.Shows("Saved so far") || stage.Shows("Delete what"));
    }

    [Fact]
    public void A_second_click_or_Enter_by_mistake_deletes_nothing()
    {
        var stage = Open("General");
        var delete = stage.Find("Delete")!.Value;
        stage.Click(delete.X + 5, delete.Y + 10).Click(delete.X + 5, delete.Y + 10);
        Assert.False(stage.Shows(Question));
        stage.Click("Delete").Key(UiKey.Enter).Key(UiKey.Enter);
        Assert.Equal(0, _files.Deleted);
    }

    [Fact]
    public void As_long_as_it_is_on_the_menu_and_Home_say_so_and_lead_there()
    {
        const string sign = "Debug is on: 1.2 GB";
        Assert.Equal(0, Count(Open("Home")));
        _app.Status = _app.Status with { Debug = sign };
        var stage = Open("Home");
        Assert.Equal(2, Count(stage));
        stage.Click("Show");
        Assert.True(stage.Shows(Switch));
        stage.Open("Engineer").Click(sign);
        Assert.True(stage.Shows(Switch));

        static int Count(Stage stage) => stage.FindAll(sign).Count;
    }

    [Fact]
    public void How_much_it_may_be_and_the_folder_are_at_hand_and_a_problem_is_told()
    {
        _app.Settings.Limits.Debug = true;
        var stage = Open("General");
        stage.Click("Open the folder");
        Assert.Equal([_files.Folder], stage.Links);
        stage.Click("5 GB").Click("20 GB");
        Assert.Equal(20_000, _app.Settings.Limits.DebugMaxMb);
        // Of his own hours he learns how much they take.
        Assert.Contains("An hour in a game takes about 118 MB", stage.Read().ReplaceLineEndings(" "), StringComparison.Ordinal);
        _files.State = _files.State with { Problem = "Less than 1 GB is free on this drive, so nothing more is saved." };
        _app.Status = _app.Status with { Debug = "Debug cannot save" };
        Assert.True(Open("General").Shows("Less than 1 GB is free"));
        // Nor does Home say that everything is kept.
        Assert.True(Open("Home") is var home && home.Shows("Less than 1 GB is free") && !home.Shows("Everything is kept"));
        _app.Settings.Limits.Debug = false;
        Assert.False(Open("General").Shows("Less than 1 GB is free"));
    }

    /// <summary>Where somebody looks who has a fault.</summary>
    [Fact]
    public void The_page_for_help_leads_there_as_long_as_it_is_off()
    {
        var stage = Open(UpdatesPage.Name).ScrollTo("It happens only while you drive?", 600, 400).Click("Show");
        Assert.True(stage.Shows(Switch));
        stage.Click(Switch);
        Assert.False(stage.Open(UpdatesPage.Name).Shows("It happens only while you drive?"));
    }

    [Theory]
    [InlineData(860, 560, 1f)]
    [InlineData(860, 560, 1.5f)]
    [InlineData(2000, 1200, 2f)]
    public void No_word_is_cut_off_and_the_keyboard_reaches_everything(int width, int height, float scale)
    {
        (_app.Settings.Limits.Debug, _app.Status) = (true, _app.Status with { Debug = "Debug is on: nothing yet", Game = "Le Mans Ultimate" });
        foreach (var page in (string[])["Home", "General"])
        {
            var stage = Open(page, width, height, scale);
            Assert.Empty(stage.CutOff());
            PagesTests.Hear(stage.Ui, () => stage.Key(UiKey.Tab));
        }
        var asking = Open("General", width, height, scale).Click(Switch);
        Assert.Empty(asking.CutOff());
        PagesTests.Hear(asking.Ui, () => asking.Key(UiKey.Tab));
    }

    [Theory]
    [InlineData(0, "nothing yet")]
    [InlineData(1000, "1 MB")]
    [InlineData(999L << 20, "999 MB")]
    [InlineData(1000L << 20, "1.0 GB")]
    [InlineData(1234L << 20, "1.2 GB")]
    public void Sizes_are_told_as_people_say_them(long bytes, string words) => Assert.Equal(words, new DebugState(bytes).Size);
}
