using System.Text;
using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;
using static Wsr.Core.Tests.ButtonsBench;

namespace Wsr.Core.Tests;

/// <summary>The page in the hands of a driver, with a wheel that exists only here.</summary>
public sealed class ButtonsPageTests
{
    private readonly Stage _stage;
    private readonly Wheel _wheel = new();

    public ButtonsPageTests()
    {
        _stage = Open();
    }

    private Stage Open(int width = 1180, Action<ButtonSettings>? prepare = null)
    {
        var app = new StandInApp { Extras = { _wheel } };
        prepare?.Invoke(app.Settings.Buttons);
        return new Stage(app, [new ButtonsPage()], width, height: 2600);
    }

    private ButtonSettings Buttons => _stage.App.Settings.Buttons;

    private sealed class Wheel : IButtonDesk
    {
        private static readonly FoundDevice Hub = new("path", 7, 8, "", "Wheel hub");
        private Action<string>? _heard;

        public ButtonsNow Now { get; set; } = new() { Profile = "Default", Controllers = [new ControllerNow(new InputDevice { Id = "wheel-hub", Name = "Wheel hub" }, Hub, false)] };
        public int Watched { get; private set; }

        public void Watch() => Watched++;
        public void StopListening() => (_heard, Now) = (null, Now with { Listening = ListenFor.Nothing });
        public void Assign(InputDevice entry) => Now = Now with { Listening = ListenFor.Controller };
        public void UseProfile(string name) => Now = Now with { Profile = name };
        public void Listen(ListenFor what, Action<string> heard) => (_heard, Now) = (heard, Now with { Listening = what });

        public void Press(string answer)
        {
            var heard = _heard ?? throw new InvalidOperationException("Nobody asked for a button.");
            StopListening();
            heard(answer);
        }
    }

    [Fact]
    public void A_screen_reader_hears_every_control_that_the_keyboard_can_reach()
    {
        _stage.Send(default);
        PagesTests.Hear(_stage.Ui, () => _stage.Send(new UiEvent(UiEventKind.Key, Key: UiKey.Tab)));
        _stage.Click("Press a key in the game");
        _wheel.Press("Joy:wheel-hub:Button 8");
        _stage.Send(default);
        PagesTests.Hear(_stage.Ui, () => _stage.Send(new UiEvent(UiEventKind.Key, Key: UiKey.Tab)));
    }

    /// <summary>On a new PC, with ten texts for the chat: he reads all of them at one place, and one click is enough.</summary>
    [Fact]
    public void What_came_with_a_backup_works_after_one_yes()
    {
        static Mapping Waits(string input, ButtonAction action)
        {
            action.Asks = true;
            return new Mapping { Input = input, Action = action };
        }
        var stage = Open(prepare: buttons => buttons.Always =
        [
            Waits("Key:F13", new() { Kind = ActionKind.Launch, Path = @"C:\Tools\lights.exe", Arguments = "--red" }), Waits("Key:F14", new() { Kind = ActionKind.TypeText, Text = "gg everyone", Enter = true }),
            Waits("Key:F15", new() { Kind = ActionKind.SendKeys, Keys = "Win+R" }), new() { Input = "Key:F16", Action = new() { Kind = ActionKind.SendKeys, Keys = "F" } },
        ]);
        var said = stage.Read();
        foreach (var line in (string[])[@"F13 opens C:\Tools\lights.exe --red", "F14 types \"gg everyone\" and presses Enter", "F15 presses Win + R"]) Assert.Contains(line, said, StringComparison.Ordinal);
        Assert.DoesNotContain("F16 presses", said, StringComparison.Ordinal);
        // Or one by one, and what he writes himself needs no yes.
        stage.Click("Type \"gg everyone\" and Enter");
        Assert.Contains("The button types \"gg everyone\" and presses Enter. Is that what you want?", stage.Read().ReplaceLineEndings(" "), StringComparison.Ordinal);
        stage.Click("Yes, let it work");
        Assert.Equal([true, false, true, false], stage.App.Settings.Buttons.Always.Select(static line => line.Action.Asks));
        stage = Open(prepare: buttons => buttons.Always = stage.App.Settings.Buttons.Always);
        stage.Click("Yes, let all 2 work");
        Assert.Equal((0, false), (ButtonCheck.Waiting(stage.App.Settings.Buttons).Count(), stage.Shows("From your backup")));
    }

    [Fact]
    public void A_talk_button_takes_two_clicks_and_one_press()
    {
        _stage.Click("Talk to the engineer");
        Assert.True(_stage.Shows("Press the button or key for \"Talk to the engineer\" now"));
        _wheel.Press("Joy:wheel-hub:Button 4");
        _stage.Click("Add");
        var line = Buttons.Always[^1];
        Assert.Equal(("Joy:wheel-hub:Button 4", "talk"), (line.Input, line.Action.Command));
        Assert.Equal(("wheel-hub", (ushort)7, "Wheel hub"), (Buttons.Devices[0].Id, Buttons.Devices[0].Vendor, Buttons.Devices[0].Model));
        Assert.True(_stage.Shows("Works everywhere"));
    }

    [Fact]
    public void A_key_for_the_game_is_recorded_or_chosen()
    {
        _stage.Click("Press a key in the game");
        _wheel.Press("Joy:wheel-hub:Button 8");
        _stage.Send(default);
        Assert.True(_stage.Shows("Choose the key."));
        _stage.Click("Add");                                // does nothing yet
        Assert.Empty(Buttons.Profiles[0].Mappings);
        _stage.Click("Record");
        _wheel.Press("Ctrl+Alt+1");
        _stage.Click("Shift");
        _stage.Click("Add");
        Assert.Equal("Ctrl+Shift+Alt+1", Buttons.Profiles[0].Mappings.Single().Action.Keys);
        _stage.Click("Add a button");
        _wheel.Press("Joy:wheel-hub:Button 9");
        _stage.Click("Take a free one");
        _stage.Click("Add");
        Assert.Equal("F13", Buttons.Profiles[0].Mappings[1].Action.Keys);
        Assert.Single(Buttons.Devices);
    }

    [Fact]
    public void Cancelling_leaves_nothing_behind()
    {
        _stage.Click("Press a key in the game");
        _stage.Click("Cancel");
        Assert.True(_stage.Shows("Nothing here yet"));
        _stage.Click("Press a key in the game");
        _wheel.Press("");
        _stage.Send(default);
        Assert.True(_stage.Shows("Nothing came."));
        _stage.Click("Try again");
        _wheel.Press("Joy:wheel-hub:Button 8");
        _stage.ClickBeside("New button", right: -26);             // the arrow beside it
        Assert.Equal((0, 0, 0), (_stage.App.Saves, Buttons.Devices.Count, Buttons.Profiles[0].Mappings.Count));
    }

    [Fact]
    public void A_button_that_already_has_a_job_is_shown_instead_of_doubled()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20"));
        _stage.Click("Add a button");
        _wheel.Press("Joy:wheel-hub:Button 8");
        _stage.Send(default);
        Assert.True(_stage.Shows("This button already has a job. Here it is."));
        _stage.Click("Give this button one more job");
        _stage.Click("Take a free one");
        _stage.Click("Add");
        Assert.Equal([Trigger.Press, Trigger.LongPress], Buttons.Profiles[0].Mappings.Select(line => line.When));
    }

    [Fact]
    public void Who_has_no_long_press_does_not_see_its_time_and_the_third_job_is_two_quick_presses()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20"));
        Assert.DoesNotContain("Long press", Drawn().Texts);
        foreach (var _ in (int[])[1, 2])
        {
            _stage.Click("Button 8");
            _stage.Click("Give this button one more job");
            _stage.Click("Take a free one");
            _stage.Click("Add");
            Assert.Contains("Long press", Drawn().Texts);
        }
        Assert.Equal([Trigger.Press, Trigger.LongPress, Trigger.DoublePress], Buttons.Profiles[0].Mappings.Select(line => line.When));
        Assert.Contains("pressed twice", _stage.Texts);
        _stage.Click("Button 8");
        Assert.True(Drawn().Shows("Comes a quarter of a second later"));
    }

    [Fact]
    public void Second_jobs_appear_under_the_button_that_brings_them()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20"));
        _stage.Click("Add a button");
        _wheel.Press("Joy:wheel-hub:Button 3");
        _stage.Click("Second jobs");
        _stage.Click("Add");
        Assert.DoesNotContain("While Button 3 is held", _stage.Texts);
        _stage.Click("Button 3");
        _stage.Click("Give a button a second job");
        _wheel.Press("Joy:wheel-hub:Button 8");
        _stage.Click("Take a free one");
        _stage.Click("Add");
        Assert.Contains("While Button 3 is held", _stage.Texts);
        Assert.Equal((1, "F13"), (Buttons.Profiles[0].Mappings[^1].Layer, Buttons.Profiles[0].Mappings[^1].Action.Keys));
    }

    [Fact]
    public void A_button_that_brings_second_jobs_acts_when_it_goes_down_whatever_was_chosen_before()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 3", "F20", when: Trigger.Release));
        _stage.Click("Button 3");
        _stage.Click("Second jobs");
        Assert.Equal((ActionKind.ShiftHold, Trigger.Press), (Buttons.Profiles[0].Mappings[0].Action.Kind, Buttons.Profiles[0].Mappings[0].When));
        _stage.Click("Give this button one more job");
        _stage.Click("Take a free one");
        _stage.Click("Add");
        Assert.Equal(Trigger.Release, Buttons.Profiles[0].Mappings[1].When);        // half a second is over quickly while other buttons are pressed
    }

    [Fact]
    public void Second_jobs_belong_to_the_profile_also_when_the_button_worked_everywhere_before()
    {
        Buttons.Always.Add(Map("Joy:wheel-hub:Button 3", ActionKind.App, "talk"));
        _stage.Click("Button 3");
        _stage.Click("Second jobs");
        _stage.Click("Done");
        Assert.DoesNotContain(Buttons.Always, line => line.Input == "Joy:wheel-hub:Button 3");
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20", layer: 1));
        Assert.True(Drawn().Shows("While Button 3 is held"));
    }

    [Fact]
    public void A_line_that_works_everywhere_says_when_the_profile_uses_its_button_for_something_else()
    {
        Buttons.Always.Add(Map("Joy:wheel-hub:Button 8", ActionKind.App, "talk"));
        Assert.False(Drawn().Shows("Another job under \"Your buttons\" goes first."));
        Buttons.Profiles[0].Mappings.Add(Send("Joy:*:Button 8", "F20"));
        Assert.True(Drawn().Shows("Another job under \"Your buttons\" goes first."));
        Buttons.Profiles[0].Mappings[0].On = false;
        Assert.False(Drawn().Shows("Another job under \"Your buttons\" goes first."));
    }

    [Fact]
    public void Removing_a_line_can_be_undone()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20"));
        _stage.App.Save();
        _stage.Click("Button 8");
        _stage.Click("Remove");
        Assert.Empty(Buttons.Profiles[0].Mappings);
        _stage.Click("Undo");
        Assert.Single(Buttons.Profiles[0].Mappings);
        Assert.True(_stage.Shows("Button 8"));
    }

    [Fact]
    public void A_pressed_button_shows_its_job_and_a_free_one_can_get_one_at_once()
    {
        Buttons.Profiles[0].Mappings.Add(Map("Joy:wheel-hub:Button 8", ActionKind.TypeText, "thanks"));
        Assert.True(Press("Joy:wheel-hub:Button 8").Shows("Change"));
        Assert.False(Press("Key:K").Shows("Give it a job"));        // a key of the keyboard is no riddle
        Press("Joy:wheel-hub:Button 17").Click("Give it a job");
        _stage.Click("Take a free one");
        _stage.Click("Add");
        Assert.Equal("Joy:wheel-hub:Button 17", Buttons.Profiles[0].Mappings[1].Input);
        Assert.Equal("wheel-hub", Buttons.Devices.Single().Id);

        Stage Press(string input)
        {
            _wheel.Now = _wheel.Now with { Last = Id(input), Lit = new HashSet<InputId> { Id(input) } };
            _stage.Send(default);
            return _stage;
        }
    }

    [Fact]
    public void A_pressed_button_lights_up_only_the_job_it_does_now()
    {
        const string shift = "Joy:wheel-hub:Button 3", button = "Joy:wheel-hub:Button 8";
        Buttons.Profiles[0].Mappings.AddRange([Map(shift, ActionKind.ShiftHold, "1"), Send(button, "F20"), Send(button, "F21", layer: 1), Send("Joy:*:Button 9", "F22"), Send("Key:Ctrl+F5", "F23"), Send("Key:F5", "F24")]);
        Assert.Equal(0, Lights(0));
        Assert.Equal(1, Lights(0, button));
        Assert.Equal(2, Lights(1, shift, button));
        Assert.Equal(1, Lights(0, "Joy:wheel-hub:Button 9"));
        Assert.Equal(1, Lights(0, "Key:Ctrl+F5"));

        int Lights(int layer, params string[] down)
        {
            _wheel.Now = _wheel.Now with { Layer = layer, Last = down.Length > 0 ? Id(down[^1]) : null, Lit = down.Select(input => Id(input).Plain).ToHashSet() };
            return Drawn().List.Commands.ToArray().Count(command => command.Kind == DrawKind.Fill && command.Color == UiTheme.Accent.WithAlpha(0.16f));
        }
    }

    [Fact]
    public void A_text_that_was_just_typed_is_there_when_Add_is_clicked()
    {
        _stage.Click("Press a key in the game");
        _wheel.Press("Joy:wheel-hub:Button 8");
        _stage.Click("Type a text");
        _stage.Click("gg everyone");
        _stage.Type("thanks");
        _stage.Click("Add");
        Assert.Equal("thanks", Buttons.Profiles[0].Mappings.Single().Action.Text);
    }

    [Fact]
    public void Another_profile_can_be_looked_at_while_one_is_in_use()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20"));
        Buttons.Profiles.Add(new ButtonProfile { Name = "Rain", Mappings = [Send("Joy:wheel-hub:Button 8", "VolumeUp")] });
        _wheel.Now = _wheel.Now with { Last = Id("Joy:wheel-hub:Button 8") };
        _stage.Click("Rain");
        Assert.True(Drawn().Shows("Volume up"));
        Assert.DoesNotContain("F20", _stage.Texts);
        _stage.Click("Use it now");
        Assert.True(Drawn().Shows("Rain  (in use)"));
        _wheel.Now = _wheel.Now with { Profile = "Default" };       // a button of the wheel switched back: the page follows
        Assert.Contains("F20", Drawn().Texts);
    }

    [Fact]
    public void An_open_line_stays_the_same_line_when_another_profile_comes_into_use()
    {
        Buttons.Profiles[0].Mappings.Add(Send("Joy:wheel-hub:Button 8", "F20"));
        Buttons.Profiles.Add(new ButtonProfile { Name = "Rain", Mappings = [Send("Joy:wheel-hub:Button 9", "F21")] });
        _stage.Click("Button 8");
        _wheel.Now = _wheel.Now with { Profile = "Rain" };
        _stage.Click("Take a free one");
        Assert.Equal(("F13", "F21"), (Buttons.Profiles[0].Mappings[0].Action.Keys, Buttons.Profiles[1].Mappings[0].Action.Keys));
        _stage.Click("Done");
        Assert.True(Drawn().Shows("Button 9"));
    }

    [Fact]
    public void The_only_profile_left_still_shows_that_it_belongs_to_a_game()
    {
        Buttons.Profiles.Add(new ButtonProfile { Name = "Ovals", When = new UseWhen { Game = Sim.IRacing } });
        _stage.Click("Default  (in use)");
        _stage.Click("Settings of this profile");
        _stage.Click("Remove this profile");
        Assert.True(Drawn().Shows("Switches on by itself in iRacing."));
        _stage.Click("Settings of this profile");
        Assert.DoesNotContain("Remove this profile", _stage.Texts);
    }

    [Fact]
    public void Everything_has_room_in_the_smallest_window()
    {
        const int smallest = 860, scrollBar = 12;
        var stage = Open(smallest, buttons => buttons.Profiles[0].Mappings.AddRange([Send("Joy:wheel-hub:Button 8", "Ctrl+Shift+Alt+PageDown"), Map("Joy:wheel-hub:Button 9", ActionKind.TypeText, "Leaving the pits, please be careful in the first corner")]));
        Assert.InRange(RightEnd(), 1, smallest - scrollBar);
        stage.Click("Button 8");
        Assert.InRange(RightEnd(), 1, smallest - scrollBar);

        int RightEnd() => stage.List.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Max(command => command.Box.Right);
    }

    [Fact]
    public void Problems_are_told_in_words_at_the_top()
    {
        _wheel.Now = _wheel.Now with { Problems = [ButtonWords.KeysDoNotArrive("rFactor 2", protectedByWindows: false)] };
        _stage.Send(default);
        Assert.True(_stage.Shows("rFactor 2 runs as administrator"));
    }

    [Fact]
    public void A_profile_of_its_own_for_a_game_keeps_the_others()
    {
        Buttons.Profiles[0].Mappings.Add(Map("Joy:wheel-hub:Button 8", ActionKind.SwitchProfile, "Default"));
        Assert.DoesNotContain("Profiles", Drawn().Texts);
        _stage.Click("Other buttons for a game or car");
        Assert.Contains("Profiles", Drawn().Texts);
        _stage.Click("None, by hand only");
        _stage.Click("Le Mans Ultimate");
        _stage.Click("Race");
        Assert.Equal((2, Sim.LeMansUltimate, SessionKind.Race), (Buttons.Profiles.Count, Buttons.Profiles[1].When.Game, Buttons.Profiles[1].When.Sessions.Single()));
        Assert.True(Drawn().Shows("Switches on by itself in Le Mans Ultimate, in the race."));
        _stage.Click("Default  (in use)");
        _stage.ClickBeside("Default", right: 200);                // behind the name in its box
        _stage.Type("s").Key(UiKey.Enter);
        Assert.Equal("Defaults", Buttons.Profiles[0].Name);
        Assert.Equal(("Defaults", "Defaults"), (Buttons.ActiveProfile, Buttons.Profiles[0].Mappings[0].Action.Profile));
    }

    private Stage Drawn() => _stage.Send(default);

    [Fact]
    public void The_import_adds_everything_and_says_what_is_different()
    {
        var file = Path.GetTempFileName();
        File.WriteAllBytes(file, Encoding.UTF8.GetBytes("""{ "Profiles": [ { "Name": "Old", "Mappings": [ { "Input": "Joy:Wheel hub:Button 35", "Action": { "Type": "Launch", "Path": "C:\\x\\OverlayApp.exe" } } ] } ] }"""));
        _stage.File = file;
        _stage.Click("Take over from InputForge");
        File.Delete(file);
        Assert.Equal("Old", Buttons.Profiles.Single().Name);
        Assert.True(_stage.Shows("opened the old overlay program"));
        _stage.Click("Understood");
        Assert.False(_stage.Shows("opened the old overlay program"));
    }

    [Fact]
    public void Search_finds_a_button_by_what_it_does()
    {
        Buttons.Profiles[0].Mappings.AddRange([Send("Joy:wheel-hub:Button 8", "VolumeUp"), Send("Joy:wheel-hub:Button 9", "F20")]);
        _stage.Click("Find a setting");
        _stage.Type("volume").Key(UiKey.Enter);
        Assert.True(_stage.Shows("Button 8"));
        Assert.False(_stage.Shows("Button 9"));
        Buttons.Profiles[0].Mappings.AddRange([Map("Joy:wheel-hub:Button 3", ActionKind.ShiftHold, "1"), Send("Joy:wheel-hub:Button 7", "VolumeDown", layer: 1)]);
        Assert.True(Drawn().Shows("While Button 3 is held"));
        _stage.Click("Button 8");
        Assert.True(_stage.Shows("What it does"));
        _stage.ClickBeside("volume", right: 100);
        _stage.Type("x").Key(UiKey.Enter);                                   // another search: back to the results
        Assert.False(_stage.Shows("What it does"));
    }

    [Fact]
    public void The_wheel_is_listened_to_only_while_the_page_is_there()
    {
        _stage.Send(default);
        Assert.True(_wheel.Watched > 0);
        Assert.Equal(1, new ButtonsPage().RefreshEvery);
    }
}
