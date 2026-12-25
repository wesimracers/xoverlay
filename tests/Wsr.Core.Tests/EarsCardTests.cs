using Wsr.Core.Buttons;
using Wsr.Core.Doctor;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The free ears on the page of the engineer, used like a person does it.</summary>
public sealed class EarsCardTests
{
    private const string Get = "Get his free ears", Hold = "Hold and speak";
    private readonly StandInEars _ears = new();
    private readonly StandInApp _app = new();

    private Stage Page(EarsState? state = null)
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Settings.Engineer.WarningAccepted = EngineerPage.WarningVersion;
        _app.Extras.Insert(0, _ears);
        _ears.State = state ?? new(EarsStep.Missing);
        return new Stage(_app, [new EngineerPage(), new Buttons()]).Open("Engineer");
    }

    [Fact]
    public void One_click_gets_them_and_what_they_cost_stands_before_it()
    {
        var stage = Page();
        Assert.True(stage.Shows("680 MB") && stage.Shows("your voice stays here"));
        Assert.Empty(_ears.Asked);
        stage.Click(Get);
        Assert.Equal(["get"], _ears.Asked);
    }

    [Fact]
    public void On_their_way_they_tell_how_much_is_here_and_can_be_cancelled()
    {
        var stage = Page(new(EarsStep.Waiting, "The server is busy. It goes on by itself in 20 seconds.", 0.37f, 680_658_249));
        Assert.True(stage.Shows("251 of 680 MB") && stage.Shows("It goes on by itself in 20 seconds."));
        Assert.False(stage.Shows(Get));
        stage.Click("Cancel");
        Assert.Equal(["remove"], _ears.Asked);
    }

    [Fact]
    public void His_own_limit_for_memory_is_named_before_the_download()
    {
        _app.Settings.Limits.MaxMemoryMb = 512;
        var stage = Page();
        Assert.True(stage.Shows("Your limit for memory on the page General is 512 MB."));
        Assert.False(stage.Shows(Get));
        stage.Click("Raise the limit to 2 GB");
        Assert.Equal((2048, true), (_app.Settings.Limits.MaxMemoryMb, stage.Shows(Get)));
    }

    [Fact]
    public void A_drive_without_room_is_named_before_the_download()
    {
        _ears.Lacks = 511_500_000;
        var stage = Page();
        Assert.True(stage.Shows("Please make 512 MB free first."));
        Assert.False(stage.Shows(Get));
    }

    [Fact]
    public void What_went_wrong_is_said_and_can_be_tried_again()
    {
        var stage = Page(new(EarsStep.Stopped, "One of the files was damaged."));
        Assert.True(stage.Shows("One of the files was damaged."));
        Assert.False(stage.Shows("Remove"));
        stage.Click("Try again");
        Assert.Equal(["get"], _ears.Asked);
    }

    /// <summary>Hundreds of MB would lie there for good, and nothing on the page would take them away.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(600_000_000)]
    public void Whoever_gives_up_after_a_part_of_it_gets_his_room_back(long lacks)
    {
        _ears.Lacks = lacks;
        Page(new(EarsStep.Stopped, "The drive is full.", 0.3f, 680_658_249)).Click("Remove what has arrived");
        Assert.Equal(["remove"], _ears.Asked);
    }

    [Fact]
    public void To_try_them_the_button_is_held_or_pressed_twice_with_the_keyboard()
    {
        var stage = Page(new(EarsStep.Ready));
        var button = stage.Find(Hold)!.Value;
        stage.Move(button.X + 5, button.Y + 5).Press();
        Assert.Equal(["listen"], _ears.Asked);
        Assert.True(stage.Shows("Speak now, then let go."));
        stage.Release();
        Assert.Equal(["listen", "let go"], _ears.Asked);
        _ears.Heard = "He has heard: \"How is my fuel?\"";
        Assert.True(stage.Wait().Shows("How is my fuel?"));
        stage.Key(UiKey.Enter);
        Assert.Equal(["listen", "let go", "listen"], _ears.Asked);
        stage.Key(UiKey.Enter);
        Assert.Equal("let go", _ears.Asked[^1]);
    }

    [Fact]
    public void Whoever_lets_go_beside_the_button_has_let_go_too()
    {
        var stage = Page(new(EarsStep.Ready));
        var button = stage.Find(Hold)!.Value;
        stage.Move(button.X + 5, button.Y + 5).Press().Move(300, 700).Release();
        Assert.Equal(["listen", "let go"], _ears.Asked);
    }

    [Fact]
    public void Removed_they_are_no_longer_his_choice()
    {
        _app.Settings.Engineer.Ears.Provider = "pc";
        Page(new(EarsStep.Ready)).Click("Remove");
        Assert.Equal(["remove"], _ears.Asked);
        Assert.Equal("", _app.Settings.Engineer.Ears.Provider);
    }

    [Fact]
    public void When_a_service_with_a_key_hears_him_he_can_change_that_with_one_click()
    {
        (_app.Secrets["openai"], _app.Crew) = ("x", _app.Crew with { Ears = "ChatGPT" });
        var stage = Page(new(EarsStep.Ready));
        Assert.True(stage.Shows("ChatGPT hears you now"));
        stage.Click("Use them");
        Assert.Equal("pc", _app.Settings.Engineer.Ears.Provider);
    }

    [Fact]
    public void Without_a_button_to_talk_with_he_is_shown_where_to_choose_one()
    {
        var stage = Page(new(EarsStep.Ready));
        stage.Click("Choose a button");
        Assert.True(stage.Shows("Here they are."));
        _app.Settings.Buttons.Always.Add(new Mapping { Input = "Key:F9", Action = new() { Kind = ActionKind.App, Command = "talk" } });
        Assert.False(stage.Open("Engineer").Shows("Choose a button"));
    }

    [Fact]
    public void Home_and_a_report_say_which_part_of_the_memory_they_have()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Status = AppStatus.Empty with { Connected = true, CpuPercent = 0.4f, MemoryMb = 1012, EarsMb = 940 };
        Assert.True(new Stage(_app, [new HomePage()]).Open("Home").Shows("1012 MB of memory, 940 MB of it for the free ears of your engineer."));
        Assert.Contains("1012 MB memory, 940 MB of it for the free ears\n", new ProblemReport { Windows = new(10, 0, 26200), MemoryMb = 1012, EarsMb = 940 }.Write(), StringComparison.Ordinal);
    }

    private sealed class Buttons : Page
    {
        public override string Title => "Buttons";
        public override int Icon => 0;
        public override void Draw(Wsr.Core.Ui.Ui ui, IAppModel app) => ui.Paragraph("Here they are.");
    }

    [Theory]
    [InlineData("recognition")]
    [InlineData("offline")]
    [InlineData("free ears")]
    public void The_search_knows_them(string word) => Assert.True(Page().Click("Find a setting").Type(word).Shows(EarsCard.Title));
}
