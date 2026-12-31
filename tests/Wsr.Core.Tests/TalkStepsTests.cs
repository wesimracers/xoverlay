using Wsr.Core.Buttons;
using Wsr.Core.Doctor;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>From a fresh start to "he has answered me", used like a person does it: only the first line of the engineer's page, one step after the other.</summary>
public sealed class TalkStepsTests
{
    private const string Get = "Get his free ears", Choose = "Choose the button", Hold = "Hold and speak", Wheel = "Joy:wheel-hub:Button 8";
    private readonly StandInEars _ears = new();
    private readonly StandInWheel _wheel = new();
    private readonly StandInApp _app = new();

    private Stage Page(EarsState? state = null, string button = Wheel)
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Settings.Engineer.WarningAccepted = EngineerPage.WarningVersion;
        _app.Extras.InsertRange(0, [_ears, _wheel]);
        _ears.State = state ?? new(EarsStep.Missing);
        // _wheel.Now = ButtonsNow.Empty with { Controllers = [new ControllerNow(new InputDevice { Id = "wheel-hub", Name = "SC-Link Hub" }, new FoundDevice("hid", 0x16D0, 0x0D5A, "1", "SC-Link Hub"), Known: false)] };  // 261226-225430 CLA
        _wheel.Now = ButtonsNow.Empty with { Controllers = [new ControllerNow(new InputDevice { Id = "wheel-hub", Name = "Button Hub" }, new FoundDevice("hid", 0x1209, 0x0001, "1", "Button Hub"), Known: false)] };  // 261226-225430 CLA
        if (button.Length > 0) TalkButton.Set(_app.Settings.Buttons, button);
        return new Stage(_app, [new EngineerPage(), new ButtonsPage()]).Open("Engineer");
    }

    private static readonly EarsState There = new(EarsStep.Ready), Coming = new(EarsStep.Waiting, "The server is busy. It goes on by itself in 20 seconds.", 0.37f, 498_226_007);

    // ---- the whole way ----

    /// <summary>What nobody has found out by himself on the first evening: everything he needs stands in the first line, and nothing has to be looked for.</summary>
    [Fact]
    public void Whoever_follows_the_first_line_talks_with_him_a_moment_later()
    {
        _app.Extras.InsertRange(0, [_ears, _wheel]);
        var stage = new Stage(_app, [new FirstRunPage(), new HomePage(), new EngineerPage(), new ButtonsPage()]).Open("Home");
        stage.Click("Next").Click("I understand, start");
        Assert.True(stage.Shows("Step 1 of 3") && stage.Shows("He cannot hear you yet"), stage.Read());
        stage.Click(Get);
        _ears.State = There;
        Assert.True(stage.Send(default).Shows("Step 2 of 3") && stage.Shows("Choose the button you hold to talk"), stage.Read());
        stage.Click(Choose);
        Assert.True(stage.Shows("Press the button or key now"));
        _wheel.Answer(Wheel);
        Assert.True(stage.Send(default).Shows("Step 3 of 3") && stage.Shows("Hold Button 8 on wheel-hub and say something"), stage.Read());
        _app.Talk = new(TalkPhase.Listening);
        Assert.True(stage.Send(default).Shows("Speak now, then let go"));
        _app.Talk = new(TalkPhase.Speaking, "How is my fuel?", "I hear you. No game is running: ask me again on the track.");
        Assert.True(stage.Send(default).Shows("He hears you") && stage.Shows("You: \"How is my fuel?\"") && stage.Shows("ask me again on the track.\"") && !stage.Shows("Step "), stage.Read());
        Assert.Equal(["get"], _ears.Asked);
    }

    [Fact]
    public void The_note_comes_before_everything_else()
    {
        var stage = Page();
        _app.Settings.Engineer.WarningAccepted = 0;
        Assert.True(stage.Send(default).Shows("Before you race with him"));
        Assert.False(stage.Shows("Step "));
        stage.Click("I understand");
        Assert.True(stage.Shows("Step 1 of 3") && !stage.Shows("Before you race with him"));
    }

    // ---- his ears ----

    [Fact]
    public void One_click_gets_them_and_what_they_cost_stands_before_it()
    {
        var stage = Page();
        Assert.True(stage.Shows("500 MB") && stage.Shows("your voice stays here"));
        Assert.Empty(_ears.Asked);
        stage.Click(Get);
        Assert.Equal(["get"], _ears.Asked);
    }

    /// <summary>He had a key of Claude, saw "Thinks. Key saved." and waited for an answer that could not come.</summary>
    [Fact]
    public void A_key_that_only_thinks_is_no_ear_and_the_page_says_so_twice()
    {
        (_app.Secrets["anthropic"], _app.Crew) = ("x", new("Windows voice", "", "Claude", "Claude", ""));
        var stage = Page();
        Assert.True(stage.Shows("He cannot hear you yet") && stage.Shows("Claude lets him think, but it cannot hear."), stage.Read());
        Assert.True(stage.Shows("He thinks with it, but it cannot hear you and it cannot speak. To hear you he needs his free ears"), stage.Read());
        (_ears.State, _app.Crew) = (There, _app.Crew with { Ears = "This PC" });
        Assert.True(stage.Send(default).Shows("His free ears hear you. He speaks with the voice of Windows."), stage.Read());
        _app.Crew = _app.Crew with { Ears = "Gemini", Voice = "Grok" };
        Assert.True(stage.Send(default).Shows("Gemini hears you. He speaks with the voice of Grok."), stage.Read());
    }

    [Fact]
    public void Whoever_pastes_such_a_key_hears_it_at_once()
    {
        var stage = Page();
        stage.Clipboard = "sk-ant-only-for-tests-0123456789";
        stage.Click("Paste a key here. That is all it needs.").Key(UiKey.V, ctrl: true).Key(UiKey.Enter);
        Assert.True(stage.Shows("Key of Claude saved. He thinks with it, but it cannot hear you."), stage.Read());
    }

    [Fact]
    public void On_their_way_they_tell_how_much_is_here_and_can_be_cancelled()
    {
        var stage = Page(Coming);
        Assert.True(stage.Shows("184 of 498 MB") && stage.Shows("It goes on by itself in 20 seconds."));
        Assert.False(stage.Shows(Get));
        stage.Click("Cancel");
        Assert.Equal(["remove"], _ears.Asked);
    }

    [Fact]
    public void While_they_are_on_their_way_he_can_choose_his_button_already()
    {
        var stage = Page(Coming, button: "");
        Assert.True(stage.Shows("Choose the button you hold to talk") && stage.Shows("184 of 498 MB"));
        stage.Click(Choose);
        _wheel.Answer(Wheel);
        Assert.True(stage.Send(default).Shows("His ears are on their way"), stage.Read());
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
        Page(new(EarsStep.Stopped, "The drive is full.", 0.3f, 498_226_007)).Click("Remove what has arrived");
        Assert.Equal(["remove"], _ears.Asked);
    }

    /// <summary>He had once chosen Gemini to listen, and has no key for it: it would go on being asked, and he would stay deaf with the best ears.</summary>
    [Theory]
    [InlineData(false, Get)]
    [InlineData(true, "Use his free ears")]
    public void A_service_without_a_key_does_not_stand_in_their_way(bool areThere, string button)
    {
        _app.Settings.Engineer.Ears.Provider = "google";
        Page(areThere ? There : null).Click(button);
        Assert.Equal("", _app.Settings.Engineer.Ears.Provider);
        Assert.Equal(areThere ? [] : ["get"], _ears.Asked);
    }

    [Fact]
    public void Removed_they_are_no_longer_his_choice()
    {
        _app.Settings.Engineer.Ears.Provider = "pc";
        Page(There).Click("Remove");
        Assert.Equal(["remove"], _ears.Asked);
        Assert.Equal("", _app.Settings.Engineer.Ears.Provider);
    }

    [Fact]
    public void When_a_service_with_a_key_hears_him_he_can_change_that_with_one_click()
    {
        (_app.Secrets["openai"], _app.Crew) = ("x", _app.Crew with { Ears = "ChatGPT" });
        var stage = Page(There);
        Assert.True(stage.Shows("ChatGPT hears you now"));
        stage.Click("Use them");
        Assert.Equal("pc", _app.Settings.Engineer.Ears.Provider);
    }

    [Fact]
    public void Whoever_pays_a_service_hears_that_it_would_be_free()
    {
        (_app.Secrets["openai"], _app.Crew) = ("x", _app.Crew with { Ears = "ChatGPT" });
        var stage = Page();
        Assert.True(stage.Shows("Hold Button 8") && stage.Shows("Free ears on this PC cost nothing"), stage.Read());
        stage.Click(Get);
        Assert.Equal(["get"], _ears.Asked);
        _ears.State = Coming;
        stage.Send(default).Click("Cancel");
        Assert.Equal(["get", "remove"], _ears.Asked);
    }

    /// <summary>He got them weeks ago. Nothing is missing, and nothing is fetched before he wants it.</summary>
    [Fact]
    public void Whoever_has_his_former_ears_is_heard_and_learns_that_there_are_better_ones()
    {
        _ears.HasFormer = true;
        var stage = Page();
        Assert.True(stage.Shows("Hold Button 8") && stage.Shows("There are better ears now") && !stage.Shows("Step 1"), stage.Read());
        stage.Click("Get his better ears");
        Assert.Equal(["get"], _ears.Asked);
        _ears.State = Coming;
        Assert.True(stage.Send(default).Shows("184 of 498 MB") && stage.Shows("Hold Button 8"), stage.Read());
        _ears.State = There;
        Assert.True(stage.Send(default).Shows("His former ears are still here") && !stage.Shows("There are better ears now"), stage.Read());
    }

    [Theory]
    [InlineData(0, "remove", "pc")]
    [InlineData(1, "remove the former ones", "pc")]
    public void With_both_he_goes_back_to_the_former_ones_or_takes_them_away(int which, string asked, string listens)
    {
        (_ears.HasFormer, _app.Settings.Engineer.Ears.Provider) = (true, "pc");
        Page(There).Click("Remove", which);
        Assert.Equal([asked], _ears.Asked);
        Assert.Equal(listens, _app.Settings.Engineer.Ears.Provider);
    }

    [Fact]
    public void Without_the_better_ones_the_former_ones_can_go_too()
    {
        (_ears.HasFormer, _app.Settings.Engineer.Ears.Provider) = (true, "pc");
        Page().Click("Remove");
        Assert.Equal(["remove the former ones"], _ears.Asked);
        Assert.Equal("", _app.Settings.Engineer.Ears.Provider);
    }

    // ---- his button ----

    [Fact]
    public void The_button_he_presses_is_the_one_on_both_pages()
    {
        var stage = Page(There, button: "");
        Assert.False(stage.Shows("Remove"));
        stage.Click(Choose);
        _wheel.Answer(Wheel);
        // Assert.True(stage.Send(default).Shows("You talk with Button 8 on SC-Link Hub"), stage.Read());  // 261226-225430 CLA
        Assert.True(stage.Send(default).Shows("You talk with Button 8 on Button Hub"), stage.Read());  // 261226-225430 CLA
        Assert.Contains(_app.Settings.Buttons.Always, line => line.Input == Wheel && line.Action.Command == "talk");
        // The wheel that has got its first job is remembered.
        // Assert.Contains(_app.Settings.Buttons.Devices, device => device is { Id: "wheel-hub", Name: "SC-Link Hub" });  // 261226-225430 CLA
        Assert.Contains(_app.Settings.Buttons.Devices, device => device is { Id: "wheel-hub", Name: "Button Hub" });  // 261226-225430 CLA
        Assert.True(stage.Open("Buttons").Shows("Button 8") && stage.Shows("Talk to the engineer"), stage.Read());
        // And the other way round.
        _app.Settings.Buttons.Always.RemoveAll(line => line.Input == Wheel);
        Assert.True(stage.Open("Engineer").Shows("Choose the button you hold to talk"));
        _app.Settings.Buttons.Profiles[0].Mappings.Add(new Mapping { Input = "Key:F9", Action = new() { Kind = ActionKind.App, Command = "talk" } });
        Assert.True(stage.Send(default).Shows("Hold F9 and say something"), stage.Read());
    }

    /// <summary>The one that he has in the profile for another game does nothing now, and "hold it and say something" would be a riddle.</summary>
    [Fact]
    public void A_button_of_another_profile_does_not_count()
    {
        var stage = Page(There, button: "");
        _app.Settings.Buttons.Profiles.Add(new ButtonProfile { Name = "Rain", Mappings = [new Mapping { Input = Wheel, Action = new() { Kind = ActionKind.App, Command = "talk" } }] });
        _wheel.Now = _wheel.Now with { Profile = "Default" };
        Assert.True(stage.Send(default).Shows("Choose the button you hold to talk"), stage.Read());
        _wheel.Now = _wheel.Now with { Profile = "Rain" };
        Assert.True(stage.Send(default).Shows("Hold Button 8"), stage.Read());
    }

    [Fact]
    public void Another_button_takes_the_place_of_the_first_one()
    {
        var stage = Page(There);
        stage.Click("Take another button");
        _wheel.Answer("Key:F9");
        Assert.True(stage.Send(default).Shows("Hold F9 and say something"), stage.Read());
        Assert.Single(_app.Settings.Buttons.Always, line => line.Action.Command == "talk");
    }

    /// <summary>Two jobs on one button would both happen while he talks.</summary>
    [Fact]
    public void A_button_that_has_a_job_already_is_named_with_it()
    {
        var stage = Page(There, button: "");
        _app.Settings.Buttons.Always.Add(new Mapping { Input = Wheel, Action = new() { Kind = ActionKind.App, Command = "toggle-all-overlays" } });
        _app.Save();
        stage.Click(Choose);
        _wheel.Answer(Wheel);
        // Assert.True(stage.Send(default).Shows("This button has a job already") && stage.Shows("Button 8 on SC-Link Hub: Show or hide all overlays."), stage.Read());  // 261226-225430 CLA
        Assert.True(stage.Send(default).Shows("This button has a job already") && stage.Shows("Button 8 on Button Hub: Show or hide all overlays."), stage.Read());  // 261226-225430 CLA
        Assert.False(_app.Settings.Buttons.Has(CommandKind.Talk));
        stage.Click("Take another button");
        _wheel.Answer(Wheel);
        stage.Send(default).Click("Use it to talk");
        Assert.True(stage.Shows("Hold Button 8") && stage.Shows("\"Show or hide all overlays\" has no button now."), stage.Read());
        Assert.False(_app.Settings.Buttons.Has(CommandKind.ToggleAllOverlays));
        stage.Click("Undo");
        Assert.Equal((true, false), (_app.Settings.Buttons.Has(CommandKind.ToggleAllOverlays), _app.Settings.Buttons.Has(CommandKind.Talk)));
    }

    [Theory]
    [InlineData("", "Nothing came. Is the wheel switched on and connected?")]
    [InlineData("Key:F12", "Windows keeps F12 for itself.")]
    [InlineData("Mouse:WheelUp", "A mouse wheel cannot be held down.")]
    public void A_press_that_does_not_work_says_why(string pressed, string why)
    {
        var stage = Page(There, button: "");
        stage.Click(Choose);
        _wheel.Answer(pressed);
        Assert.True(stage.Send(default).Shows(why) && stage.Shows(Choose), stage.Read());
        Assert.False(_app.Settings.Buttons.Has(CommandKind.Talk));
    }

    /// <summary>He has one already: a press that does not work must not cost it, and must not be silent either.</summary>
    [Fact]
    public void Whoever_wanted_another_one_and_pressed_nothing_keeps_the_one_he_has()
    {
        var stage = Page(There);
        stage.Click("Take another button");
        _wheel.Answer("");
        Assert.True(stage.Send(default).Shows("Nothing came."), stage.Read());
        stage.Click("Keep the one I have");
        Assert.True(stage.Shows("Hold Button 8") && !stage.Shows("Nothing came."), stage.Read());
    }

    [Fact]
    public void Escape_and_Cancel_leave_everything_as_it_was()
    {
        var stage = Page(There);
        stage.Click("Take another button");
        _wheel.Answer("Key:Escape");
        Assert.True(stage.Send(default).Shows("Hold Button 8"), stage.Read());
        stage.Click("Take another button").Click("Cancel");
        Assert.Equal((ListenFor.Nothing, Wheel), (_wheel.Now.Listening, TalkButton.Of(_app.Settings.Buttons)!.Input));
    }

    [Fact]
    public void A_wheel_that_is_switched_off_is_named()
    {
        var stage = Page(There);
        _wheel.Now = _wheel.Now with { Missing = ["wheel-hub"] };
        Assert.True(stage.Send(default).Shows("Your button is not connected"), stage.Read());
    }

    // ---- his microphone ----

    [Fact]
    public void The_microphone_has_a_name_and_the_bar_follows_his_voice()
    {
        var stage = Page(There);
        Assert.True(stage.Shows("Headset"));
        Assert.Equal((1, 0), (stage.RefreshEvery, Lit(stage)));
        (_app.Talk, _app.Loudness) = (new(TalkPhase.Listening), 0.5f);
        stage.Send(default);
        Assert.Equal((0.05, 8), (stage.RefreshEvery, Lit(stage)));
        _app.Loudness = 1;
        Assert.Equal(16, Lit(stage.Send(default)));

        static int Lit(Stage stage)
        {
            var lit = 0;
            foreach (ref readonly var command in stage.List.Commands)
                if (command.Kind == Drawing.DrawKind.Fill && (command.Box.Width, command.Box.Height) == (6, 14) && command.Color != UiTheme.Border) lit++;
            return lit;
        }
    }

    [Fact]
    public void Without_a_microphone_he_is_told_that_one_is_missing()
    {
        var stage = Page(There);
        _app.Microphone = "";
        Assert.True(stage.Send(default).Shows("There is no microphone"), stage.Read());
        stage.Click("Open the sound settings of Windows");
        Assert.Equal(["ms-settings:sound"], stage.Links);
        // Windows takes a moment to answer: until then nothing is claimed.
        _app.Microphone = null;
        Assert.True(stage.Send(default).Shows("Hold Button 8"));
    }

    [Fact]
    public void A_microphone_that_Windows_keeps_closed_or_that_is_silent_is_told_with_the_way_out()
    {
        var stage = Page(There);
        _app.Talk = new(TalkPhase.Silent, "", "I can't hear you. Check your microphone.",
            "Windows does not let programs use the microphone. Change it in Windows Settings > Privacy & security > Microphone > Let desktop apps access your microphone.");
        Assert.True(stage.Send(default).Shows("He does not hear you") && stage.Shows("Windows does not let programs use the microphone."), stage.Read());
        stage.Click("Open the microphone settings of Windows");
        Assert.Equal(["ms-settings:privacy-microphone"], stage.Links);
    }

    /// <summary>He is understood and there is an answer, but nothing comes out of the speaker: then it is not done, and the page says so.</summary>
    [Theory]
    [InlineData("wesimracers is turned down in the volume mixer of Windows. Right-click the speaker in the task bar to open it.", "Open the volume settings of Windows", "ms-settings:apps-volume")]
    [InlineData("No speaker or headset found. Plug one in, or switch it on in the Windows sound settings.", "Open the sound settings of Windows", "ms-settings:sound")]
    public void Whoever_cannot_hear_his_answer_is_told_why_with_the_way_out(string mute, string link, string place)
    {
        var stage = Page(There);
        _app.Mute = mute;
        // Nobody has tried it yet: one thing after the other.
        Assert.True(stage.Send(default).Shows("Hold Button 8") && !stage.Shows(link), stage.Read());
        _app.Talk = new(TalkPhase.Silent, "How is my fuel?", "I hear you. No game is running: ask me again on the track.");
        Assert.True(stage.Send(default).Shows("Step 3 of 3") && stage.Shows("He hears you, but you may not hear him") && stage.Shows(mute.Split('.')[0]), stage.Read());
        stage.Click(link);
        Assert.Equal([place], stage.Links);
        _app.Mute = "";
        Assert.True(stage.Send(default).Shows("He hears you") && !stage.Shows("may not") && !stage.Shows("Step "), stage.Read());
    }

    /// <summary>"Windows voice is better than nothing, but should also install portuguese and spanish": the button stands where he learns that nobody speaks his language.</summary>
    [Fact]
    public void Without_a_voice_for_his_language_there_is_a_button_that_gets_one()
    {
        var voices = new StandInVoices { State = new(VoicesStep.Missing, "Portuguese and Spanish", 160) };
        _app.Extras.Insert(0, voices);
        var stage = Page(There);
        _app.Mute = $"{VoicesState.NoVoice} The page Engineer has a button for it, under How he talks.";
        _app.Talk = new(TalkPhase.Silent, "Como está o combustível?", "I hear you. No game is running: ask me again on the track.");
        Assert.True(stage.Send(default).Shows("He hears you, but you may not hear him") && stage.Shows("Voices for Portuguese and Spanish"), stage.Read());
        stage.Click("Install");
        Assert.Equal(["install"], voices.Asked);
    }

    [Theory]
    [InlineData("His ears on this PC have stopped. They start again by themselves.")]
    [InlineData("Windows does not let his free ears start. A virus scanner may be the reason.")]
    [InlineData("There is no connection to Gemini.")]
    public void What_the_settings_of_Windows_cannot_repair_sends_nobody_there(string trouble)
    {
        var stage = Page(There);
        _app.Talk = new(TalkPhase.Silent, "", "I lost you there. Ask me again in a moment.", trouble);
        Assert.True(stage.Send(default).Shows("He does not hear you") && stage.Shows(trouble) && !stage.Shows("settings of Windows"), stage.Read());
    }

    // ---- the try ----

    /// <summary>It goes the same way as the button on the wheel, so what works here works in the car.</summary>
    [Fact]
    public void To_try_it_the_button_on_the_page_is_held_or_pressed_twice_with_the_keyboard()
    {
        AppCommand down = new(CommandKind.Talk), up = down with { Released = true };
        var stage = Page(There);
        var button = stage.Find(Hold)!.Value;
        stage.Move(button.X + 5, button.Y + 5).Press();
        Assert.Equal([down], _app.Commands);
        stage.Release();
        Assert.Equal([down, up], _app.Commands);
        stage.Key(UiKey.Enter);
        Assert.Equal([down, up, down], _app.Commands);
        stage.Key(UiKey.Enter);
        Assert.Equal([down, up, down, up], _app.Commands);
    }

    [Fact]
    public void Whoever_lets_go_beside_the_button_has_let_go_too()
    {
        var stage = Page(There);
        var button = stage.Find(Hold)!.Value;
        stage.Move(button.X + 5, button.Y + 5).Press().Move(300, 700).Release();
        Assert.Equal([new(CommandKind.Talk), new(CommandKind.Talk, Released: true)], _app.Commands);
    }

    // ---- elsewhere ----

    [Fact]
    public void Home_and_a_report_say_which_part_of_the_memory_they_have()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Status = AppStatus.Empty with { Connected = true, CpuPercent = 0.4f, MemoryMb = 1012, EarsMb = 940 };
        Assert.True(new Stage(_app, [new HomePage()]).Open("Home").Shows("1012 MB of memory, 940 MB of it for the free ears of your engineer."));
        Assert.Contains("1012 MB memory, 940 MB of it for the free ears\n", new ProblemReport { Windows = new(10, 0, 26200), MemoryMb = 1012, EarsMb = 940 }.Write(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("recognition")]
    [InlineData("offline")]
    [InlineData("free ears")]
    [InlineData("talk button")]
    [InlineData("microphone")]
    public void The_search_knows_it(string word) => Assert.True(Page().Click("Find a setting").Type(word).Shows(TalkCard.Title));
}
