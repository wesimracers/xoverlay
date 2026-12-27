using Wsr.Core.Buttons;
using Wsr.Core.Clips;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The card about the last seconds, used with the mouse and the wheel.</summary>
public sealed class ClipPageTests
{
    // The first "Choose the button" on this page is the one that starts his stream.
    private const string Wheel = "Joy:rim:Button 3";
    private readonly StandInClips _desk = new();
    private readonly StandInWheel _wheel = new();
    private readonly StandInApp _app = new();

    private Stage Page(int width = 1180, bool on = true)
    {
        _app.Extras.InsertRange(0, [_desk, _wheel, new StandInPhones()]);
        _app.Settings.Clip.On = on;
        return new Stage(_app, [new StreamPage()], width, 4000);
    }

    [Fact]
    public void Off_it_is_one_line_and_one_click_switches_it_on()
    {
        var stage = Page(on: false);
        Assert.False(stage.Shows("Right now") || stage.Shows("Your clips"));
        stage.Click("Film the last seconds");
        Assert.True(_app.Settings.Clip.On);
        Assert.True(stage.Shows("Begins when a game has a session") && stage.Shows("No button saves it yet"), stage.Read());
        // What it costs stands beside what he chooses, for his screen.
        Assert.True(stage.Shows("The last 30 seconds stay in memory, about 205 MB in all.") && stage.Shows("One clip has about 75 MB."), stage.Read());
        stage.Click("1 min").Click("60").Click("High");
        Assert.Equal((60, 60, ClipQuality.High), (_app.Settings.Clip.Seconds, _app.Settings.Clip.PerSecond, _app.Settings.Clip.Quality));
        Assert.True(stage.Shows("The last minute stay") || stage.Shows("One clip has about 455 MB."), stage.Read());
    }

    [Fact]
    public void He_chooses_the_part_of_the_screen_that_is_filmed()
    {
        var stage = Page();
        Assert.True(stage.Shows("The film is 3440 x 1440.") && !stage.Shows("From the left"), stage.Read());
        // The first choice of this kind on the page is the one for the viewers of his stream.
        stage.Click("All of it", 1).Click("The middle third");
        Assert.Equal((FilmPart.Middle, FilmPart.Whole), (_app.Settings.Clip.Part, _app.Settings.Stream.Part));
        stage.Click("The middle third").Click("A part of my own");
        Assert.Equal((FilmPart.Own, new ClipArea(0, 0, 1920, 1080)), (_app.Settings.Clip.Part, _app.Settings.Clip.AreaOn(3440, 1440)));
        Assert.True(stage.Shows("From the left") && stage.Shows("From the top") && stage.Shows("Width of the part") && stage.Shows("Of a screen with 3440 x 1440. What lies outside of it is left out."), stage.Read());
    }

    [Fact]
    public void A_press_on_the_wheel_is_all_it_takes()
    {
        var stage = Page().Click(ButtonRow.Choose, 1);
        Assert.True(stage.Shows("Press the button or key now"));
        _wheel.Answer("");
        Assert.True(stage.Send(default).Shows("Nothing came."));
        stage.Click(ButtonRow.Choose, 1).Click("Cancel");
        Assert.False(stage.Shows("Press the button or key now"));
        stage.Click(ButtonRow.Choose, 1);
        _wheel.Answer(Wheel);
        Assert.True(stage.Send(default).Shows("You save a clip with Button 3 on rim"), stage.Read());
        var line = Assert.Single(Lines());
        Assert.Equal((Wheel, "save-clip"), (line.Input, line.Action.Command));

        // The key that came from the old script does it as well, instead of the first one.
        stage.Click(ButtonRow.TakeAnother);
        _wheel.Answer("Key:F13");
        Assert.True(stage.Send(default).Shows("You save a clip with F13"));
        Assert.Equal("Key:F13", Assert.Single(Lines()).Input);

        IEnumerable<Mapping> Lines() => _app.Settings.Buttons.Always.Where(each => each.Action.Command == "save-clip");
    }

    [Fact]
    public void A_button_with_a_job_is_only_taken_when_he_says_so()
    {
        TalkButton.Set(_app.Settings.Buttons, Wheel);
        var stage = Page().Click(ButtonRow.Choose, 1);
        _wheel.Answer(Wheel);
        Assert.True(stage.Send(default).Shows("This button has a job already") && stage.Shows("Talk to the engineer"), stage.Read());
        Assert.NotNull(TalkButton.Of(_app.Settings.Buttons));
        stage.Click(ButtonRow.TakeIt);
        Assert.Null(TalkButton.Of(_app.Settings.Buttons));
        Assert.Equal(Wheel, TalkButton.Of(_app.Settings.Buttons, job: CommandKind.SaveClip)!.Input);
    }

    [Fact]
    public void It_says_what_it_does_and_what_is_wrong()
    {
        _desk.Now = new ClipNow(ClipPhase.Filming, "", @"C:\Users\Max\Videos\wesimracers\2026-12-26 20-14-03 Road America.mp4");
        var stage = Page();
        Assert.True(stage.Shows("Films. A press saves the last 30 seconds") && stage.Shows("2026-12-26 20-14-03 Road America.mp4"), stage.Read());
        stage.Click("Play").Click("Open the folder");
        Assert.Equal(["play", "folder"], _desk.Asked);
        _desk.Now = _desk.Now with { IsSaving = true };
        Assert.True(stage.Send(default).Shows("Saving"));
        _desk.Now = new ClipNow(ClipPhase.Stopped, "This graphics card has no encoder for films.");
        Assert.True(stage.Send(default).Shows("Does not film") && stage.Shows("This graphics card has no encoder for films."), stage.Read());
        // One screen: nothing to choose. Two: he may take the other one.
        Assert.False(stage.Shows("The main one"));
        _app.Screens = [.. _app.Screens, new Screen(2, "second", new Box(1920, 0, 2560, 1440), new Box(1920, 0, 2560, 1400), false, 1, 0.233f)];
        Assert.True(stage.Send(default).Shows("The main one"), stage.Read());
    }

    [Theory]
    [InlineData(860)]
    [InlineData(1180)]
    public void Nothing_lies_on_top_of_something_else(int width)
    {
        _desk.Now = new ClipNow(ClipPhase.Filming, "The last clip could not be saved. The drive is full.", @"C:\Users\Max\Videos\wesimracers\2026-12-26 20-14-03 Autodromo Internazionale Enzo e Dino Ferrari.mp4");
        var stage = Page(width);
        var boxes = stage.List.Commands.ToArray().Where(command => command.Kind is DrawKind.Text or DrawKind.Stroke && command.Clip.X > 0).Select(command => command.Box).ToList();
        for (var i = 0; i < boxes.Count; i++)
            foreach (var other in boxes.Skip(i + 1))
                Assert.True(boxes[i].Intersect(other) is var shared && (shared.IsEmpty || shared == boxes[i] || shared == other), $"{boxes[i]} and {other}");
    }

    [Fact]
    public void A_name_can_always_be_a_file()
    {
        var at = new DateTime(2026, 12, 26, 8, 11, 59);
        Assert.Equal("2026-12-26 08-11-59 Road America.mp4", ClipName.Of(at, "Road America"));
        Assert.Equal("2026-12-26 08-11-59.mp4", ClipName.Of(at, " "));
        Assert.Equal("2026-12-26 08-11-59 Monza GP Curva Grande.mp4", ClipName.Of(at, "Monza: GP/ \"Curva Grande\" . "));
        Assert.Equal(20 + 60 + 4, ClipName.Of(at, new string('x', 200)).Length);
        Assert.Equal("2026-12-26 08-11-59 Road America, incident.mp4", ClipName.Of(at, "Road America", "incident"));
    }
}
