using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The page on which a driver says what is wrong in the app, and the app is changed.</summary>
public sealed class WorkshopPageTests
{
    private readonly StandInWorkshop _desk = new();
    private readonly StandInApp _app = new();

    public WorkshopPageTests()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Extras.Insert(0, _desk);
    }

    private Stage Open(int width = 1180, int height = 1100, float scale = 1) => new Stage(_app, [new HomePage(), new WorkshopPage(), new EngineerPage()], width, height, scale).Open("Workshop").Wait();

    [Fact]
    public void He_says_what_he_wants_and_it_is_ordered_with_what_he_sees()
    {
        var stage = Open();
        Assert.Contains("289 MB", stage.Read(), StringComparison.Ordinal);
        // With nothing in the box there is nothing to do.
        stage.Click("Do it");
        Assert.Empty(_desk.Asked);
        stage.Click("For example: show two decimals in the column INT of Relative").Type("Two decimals in INT").Click("Do it");
        Assert.Equal(["order True: Two decimals in INT"], _desk.Asked);
    }

    [Fact]
    public void Without_a_key_he_is_led_to_the_place_for_it()
    {
        _desk.Worker = "";
        var stage = Open();
        Assert.DoesNotContain("Do it", stage.Read(), StringComparison.Ordinal);
        stage.Click("Go to Engineer").Wait();
        Assert.Contains("Engineer", stage.Read(), StringComparison.Ordinal);
    }

    /// <summary>No key is needed for that, only an AI that works on this PC.</summary>
    [Fact]
    public void Another_AI_gets_the_source_and_the_order()
    {
        _desk.Worker = "";
        var stage = Open().Click("With another AI on this PC").Click("Get the source ready");
        Assert.Empty(_desk.Asked);
        stage.Click("For example: show two decimals in the column INT of Relative").Type("Three rows").Click("Get the source ready");
        Assert.Equal(["hand: Three rows"], _desk.Asked);
        (_desk.State, _desk.Wish) = (new(WorkshopStep.Waits, "The source is ready."), "Three rows");
        stage = Open().Click("Copy the order");
        Assert.Equal("Another AI, please: Three rows", stage.Clipboard);
    }

    [Theory]
    [InlineData(WorkshopStep.Asks, "Answer", "answer: Four")]
    [InlineData(WorkshopStep.Asks, "Stop", "stop")]
    [InlineData(WorkshopStep.Works, "Stop", "stop")]
    [InlineData(WorkshopStep.Fetches, "Stop", "stop")]
    [InlineData(WorkshopStep.Builds, "Stop", "stop")]
    [InlineData(WorkshopStep.Rests, "Go on", "go on")]
    [InlineData(WorkshopStep.Rests, "Stop and take it back", "stop")]
    [InlineData(WorkshopStep.Waits, "Build it", "take")]
    [InlineData(WorkshopStep.Waits, "Stop", "stop")]
    [InlineData(WorkshopStep.Ready, "Start it now", "take")]
    [InlineData(WorkshopStep.Ready, "Take it back", "stop")]
    public void In_every_step_he_can_do_what_fits(WorkshopStep step, string button, string asked)
    {
        (_desk.State, _desk.Wish) = (new(step, "Three rows or four?", 0.4f, "$0.84"), "More rows in Relative");
        var stage = Open();
        // His engineer may have written the order down for him, so he sees which one it is.
        Assert.Contains("More rows in Relative", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("Three rows or four?", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("$0.84", stage.Read(), StringComparison.Ordinal);
        if (button == "Answer") stage.Click("Your answer").Type("Four");
        stage.Click(button);
        Assert.Equal([asked], _desk.Asked);
    }

    [Fact]
    public void What_a_change_could_do_stands_there_before_he_starts_it()
    {
        _desk.State = new(WorkshopStep.Ready, "It starts your music.", Powers: "starts other programs");
        var stage = Open();
        Assert.Contains("the change starts other programs", stage.Read(), StringComparison.Ordinal);
        stage.Click("Allow it");
        Assert.Equal(["take"], _desk.Asked);
        // Without a change nothing new can happen, but he may have thought better of it.
        _desk.State = new(WorkshopStep.Ready, "Built without this change.", IsUndo: true);
        Open().Click("Keep the change");
        Assert.Equal(["take", "stop"], _desk.Asked);
    }

    /// <summary>He has paid for half of it, or waited for it. One click, and it is ordered again.</summary>
    [Fact]
    public void An_order_that_ended_with_the_app_is_offered_again()
    {
        (_desk.Said, _desk.Unfinished) = ("The app was closed while your order was at work.", "Three rows");
        Open().Click("Do it again");
        Assert.Equal(["order True: Three rows"], _desk.Asked);
    }

    [Fact]
    public void After_the_new_start_he_sees_his_change_and_can_undo_the_newest_one()
    {
        var day = new DateTime(2026, 12, 25);
        _desk.All.Add(new(3, day, "Four rows", "Four rows now.", 2, "$1.10"));
        _desk.All.Add(new(2, day, "Three rows", "Three rows now.", 1, "$0.60"));
        _desk.All.Add(new(1, day, "Pink", "All is pink.", 1, "") { IsBack = true });
        _desk.Fresh = _desk.All[0];
        var stage = Open();
        Assert.Contains("Your change is in: Four rows now.", stage.Read(), StringComparison.Ordinal);
        stage.Click("Good").Click("Undo");
        Assert.Equal(["seen", "undo"], _desk.Asked);
        Assert.Contains("taken out again", stage.Read(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1180, 820, 1f)]
    [InlineData(860, 560, 1f)]
    [InlineData(860, 560, 1.5f)]
    [InlineData(2000, 1200, 2f)]
    public void No_word_is_cut_off_in_any_step(int width, int height, float scale)
    {
        _desk.All.Add(new(2, new DateTime(2026, 12, 25), "Show the gaps in Relative with two decimals, and make the class colours stronger", "INT has two decimals now, and the plates of the classes are brighter in both tables.", 3, "$1.10"));
        _desk.All.Add(new(1, new DateTime(2026, 11, 2), "Hide the clock", "The clock is gone from Info.", 1, "") { IsGone = true });
        foreach (var step in Enum.GetValues<WorkshopStep>())
        {
            _desk.State = new(step, "Shall the two decimals only stand in Relative, or in the standings as well? Both tables show the same kind of number.", 0.3f, "$1.10", step == WorkshopStep.Ready ? "talks to the internet, starts other programs" : "");
            var stage = Open(width, height, scale);
            var seen = "";
            while (seen != stage.Read())
            {
                seen = stage.Read();
                Assert.True(stage.Send(default).Passes == 1, "The page asks to be drawn again and again.");
                Assert.Empty(stage.CutOff());
                stage.Move((int)((width - 200) * scale), (int)((height - 60) * scale)).Send(new UiEvent(UiEventKind.Wheel, (int)((width - 200) * scale), (int)((height - 60) * scale), Wheel: -480));
            }
        }
    }
}
