using Wsr.Core.Buttons;
using Wsr.Core.Settings;
using static Wsr.Core.Tests.ButtonsBench;

namespace Wsr.Core.Tests;

public sealed class ButtonsEngineTests
{
    private const string One = "Joy:wheel:Button 1", Two = "Joy:wheel:Button 2", Three = "Joy:wheel:Button 3", OtherBox = "Joy:box:Button 1";

    [Fact]
    public void A_key_is_held_as_long_as_the_button() => Assert.Equal("0 +F13, 700 -F13", new ButtonsBench(Send(One, "F13")).Click(One, 700));

    [Fact]
    public void A_pulse_of_a_knob_holds_the_key_long_enough_for_a_game() => Assert.Equal("0 +F13, 60 -F13", new ButtonsBench(Send(One, "F13")).Click(One, 3));

    [Fact]
    public void Fast_turns_arrive_as_separate_presses()
    {
        var bench = new ButtonsBench(Send(One, "F13"));
        for (var i = 0; i < 3; i++)
        {
            bench.Press(One);
            bench.Wait(4);
            bench.Release(One);
            bench.Wait(6);
        }
        bench.Wait(1000);
        Assert.Equal("0 +F13, 60 -F13, 96 +F13, 156 -F13, 192 +F13, 252 -F13", bench.Log);
    }

    [Fact]
    public void A_knob_that_is_turned_like_mad_stops_soon_after_the_hand()
    {
        var bench = new ButtonsBench(Send(One, "F13"));
        for (var i = 0; i < 40; i++)
        {
            bench.Press(One);
            bench.Wait(10);
            bench.Release(One);
            bench.Wait(15);
        }
        bench.Restart();
        bench.Wait(620);
        Assert.Empty(bench.Down);
        Assert.InRange(bench.Log.Split('+').Length - 1, 4, 6);
        Assert.Equal(double.PositiveInfinity, bench.Engine.NextDue);
    }

    [Fact]
    public void Modifiers_go_first_and_leave_last() => Assert.Equal("0 +Ctrl, 0 +Shift, 20 +Esc, 300 -Esc, 300 -Shift, 300 -Ctrl", new ButtonsBench(Send(One, "Ctrl+Shift+Esc")).Click(One, 300));

    [Fact]
    public void Keys_with_different_modifiers_never_mix()
    {
        var bench = new ButtonsBench(Send(One, "Ctrl+1"), Send(Two, "Alt+2"), Send(Three, "F5"));
        bench.Press(One);
        bench.Press(Two);
        bench.Press(Three);
        bench.Wait(5);
        bench.Release(One);
        bench.Release(Two);
        bench.Release(Three);
        bench.Wait(1000);
        Assert.Equal("0 +Ctrl, 20 +1, 80 -1, 80 -Ctrl, 80 +Alt, 100 +2, 160 -2, 160 -Alt, 160 +F5, 220 -F5", bench.Log);
    }

    [Fact]
    public void Keys_without_modifiers_do_not_wait_for_each_other()
    {
        var bench = new ButtonsBench(Send(One, "F13"), Send(Two, "F14"));
        bench.Press(One);
        Assert.Equal("0 +F13, 0 +F14", bench.Press(Two));
    }

    [Fact]
    public void A_button_held_for_long_does_not_keep_others_waiting()
    {
        var bench = new ButtonsBench(Send(One, "Ctrl+T"), Send(Two, "F5"));
        bench.Press(One);
        bench.Wait(2000);
        bench.Restart();
        Assert.Equal("2000 +F5", bench.Press(Two));
    }

    [Fact]
    public void A_knob_with_waiting_steps_does_not_keep_other_buttons_waiting()
    {
        var bench = new ButtonsBench(Send(One, "Ctrl+K"), Send(Two, "F5"));
        for (var i = 0; i < 6; i++)
        {
            bench.Press(One);
            bench.Release(One);
        }
        bench.Wait(10);
        bench.Press(Two);
        bench.Wait(100);
        Assert.Contains("+F5", bench.Log);
    }

    [Fact]
    public void Two_buttons_may_share_a_key_and_it_stays_down_until_both_are_up()
    {
        var bench = new ButtonsBench(Send(One, "Ctrl+C"), Send(Two, "Ctrl+V"), Send(Three, "Ctrl+C"));
        bench.Press(One);
        bench.Wait(200);
        bench.Press(Two);
        bench.Press(Three);
        bench.Wait(200);
        bench.Restart();
        Assert.Equal("", bench.Release(One));
        Assert.Equal("400 -C", bench.Release(Three));
        Assert.Equal("400 -C, 400 -V, 400 -Ctrl", bench.Release(Two));
    }

    [Fact]
    public void Talk_lasts_as_long_as_the_button_and_other_commands_come_once()
    {
        Assert.Equal("0 talk, 900 talk ends", new ButtonsBench(Map(One, ActionKind.App, "talk")).Click(One, 900));
        Assert.Equal("0 toggle-overlay:relative", new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative")).Click(One, 900));
    }

    [Fact]
    public void Programs_and_text_start_once_with_the_press()
    {
        Assert.Equal("0 start C:\\tool.exe", new ButtonsBench(Map(One, ActionKind.Launch, "C:\\tool.exe")).Click(One, 900));
        var chat = Map(One, ActionKind.TypeText, "thanks");
        chat.Action.Enter = true;
        Assert.Equal("0 \"thanks\", 50 +Enter, 110 -Enter", new ButtonsBench(chat).Click(One, 900));
    }

    [Fact]
    public void Text_is_not_typed_while_a_modifier_of_ours_is_down()
    {
        var bench = new ButtonsBench(Send(One, "Ctrl+1"), Map(Two, ActionKind.TypeText, "gg"));
        bench.Press(One);
        bench.Wait(5);
        bench.Release(One);
        bench.Press(Two);
        bench.Wait(500);
        Assert.Equal("0 +Ctrl, 20 +1, 80 -1, 80 -Ctrl, 80 \"gg\"", bench.Log);
    }

    [Fact]
    public void A_mouse_click_is_held_and_a_wheel_notch_is_not()
    {
        var click = Map(One, ActionKind.MouseButton);
        var scroll = Map(Two, ActionKind.MouseButton);
        scroll.Action.Button = MouseButton.WheelDown;
        var bench = new ButtonsBench(click, scroll);
        Assert.Equal("0 +LeftClick, 300 -LeftClick", bench.Click(One, 300));
        Assert.Equal("3300 WheelDown", bench.Click(Two, 300));
    }

    // ---- layers ----

    private static ButtonsBench Layered(params Mapping[] more) => new([Map(One, ActionKind.ShiftHold, "1"), Send(Two, "Esc"), Send(Two, "F14", layer: 1), Send(Three, "Enter"), .. more]);

    [Fact]
    public void While_a_shift_button_is_held_others_do_their_second_job()
    {
        var bench = Layered();
        bench.Press(One);
        Assert.Equal(1, bench.Engine.Layer);
        Assert.Equal("0 +F14, 80 -F14", bench.Click(Two));
        Assert.Equal("3080 +Enter, 3160 -Enter", bench.Click(Three));      // has no second job
        bench.Release(One);
        Assert.Equal(0, bench.Engine.Layer);
        Assert.Equal("6160 +Esc, 6240 -Esc", bench.Click(Two));
    }

    [Fact]
    public void Letting_go_undoes_what_the_press_did_also_when_the_layer_has_changed()
    {
        var bench = Layered();
        bench.Press(Two);
        bench.Wait(100);
        bench.Press(One);
        Assert.Equal("0 +Esc, 100 -Esc", bench.Release(Two));
    }

    [Fact]
    public void The_shift_button_pressed_last_wins()
    {
        var bench = new ButtonsBench(Map(One, ActionKind.ShiftHold, "1"), Map(Two, ActionKind.ShiftHold, "2"));
        bench.Press(One);
        bench.Press(Two);
        Assert.Equal(2, bench.Engine.Layer);
        bench.Release(Two);
        Assert.Equal(1, bench.Engine.Layer);
        bench.Release(One);
        Assert.Equal(0, bench.Engine.Layer);
    }

    [Fact]
    public void A_layer_can_be_switched_on_and_off()
    {
        var bench = new ButtonsBench(Map(One, ActionKind.ShiftToggle, "2"), Send(Two, "Tab", layer: 2), Send(Two, "Enter"));
        bench.Click(One);
        Assert.Contains("+Tab", bench.Click(Two));
        bench.Click(One);
        Assert.Contains("+Enter", bench.Click(Two));
    }

    [Fact]
    public void A_shift_button_with_a_job_of_its_own_does_it_only_when_used_alone()
    {
        var bench = Layered(Send(One, "Home", when: Trigger.Release));
        Assert.Equal("80 +Home, 140 -Home", bench.Click(One));
        bench.Press(One);
        bench.Click(Two);
        bench.Release(One);
        bench.Wait(500);
        Assert.Equal("", bench.Log);
        Assert.Equal("", bench.Click(One, 900));       // held, thought about it, let go
    }

    [Fact]
    public void A_shift_button_that_is_in_use_does_not_do_its_long_job()
    {
        var bench = Layered(Send(One, "Home", when: Trigger.LongPress));
        Assert.Equal("500 +Home, 900 -Home", bench.Click(One, 900));
        bench.Press(One);
        bench.Wait(100);
        Assert.DoesNotContain("Home", bench.Click(Two));
    }

    // ---- short, long, let go ----

    [Fact]
    public void One_button_can_have_a_short_and_a_long_press()
    {
        var bench = new ButtonsBench(Send(One, "F13"), Send(One, "F14", when: Trigger.LongPress));
        Assert.Equal("120 +F13, 180 -F13", bench.Click(One, 120));
        bench.Restart();
        Assert.Equal("3620 +F14, 4020 -F14", bench.Click(One, 900));
    }

    [Fact]
    public void A_short_press_on_a_button_with_only_a_long_job_does_nothing() => Assert.Equal("", new ButtonsBench(Send(One, "F14", when: Trigger.LongPress)).Click(One, 200));

    [Fact]
    public void Both_sides_of_a_toggle_switch_can_do_something()
    {
        var bench = new ButtonsBench(Send(One, "L", tap: true), Send(One, "K", when: Trigger.Release));
        Assert.Equal("0 +L, 60 -L, 5000 +K, 5060 -K", bench.Click(One, 5000));
    }

    [Fact]
    public void A_switch_that_is_on_at_the_start_does_nothing_until_it_is_moved()
    {
        var bench = new ButtonsBench(Send(One, "L", tap: true), Send(One, "K", when: Trigger.Release), Send(One, "M", when: Trigger.LongPress));
        bench.Do(engine => engine.WasDown(Id(One), 100));
        bench.Wait(5000);
        Assert.Equal("", bench.Log);
        bench.Release(One);
        bench.Wait(500);
        Assert.Equal("5000 +K, 5060 -K", bench.Log);
    }

    [Fact]
    public void When_a_switch_and_a_new_press_cannot_be_told_apart_the_release_decides()
    {
        var bench = new ButtonsBench(Send(One, "L", tap: true), Send(One, "K", when: Trigger.Release), Send(Two, "F13"));
        bench.Do(engine => engine.MayBeDown(Id(One), 100));
        bench.Do(engine => engine.MayBeDown(Id(Two), 100));
        bench.Wait(110);
        bench.Release(Two);
        bench.Wait(9000);
        bench.Release(One);
        bench.Wait(500);
        Assert.Equal("110 +F13, 170 -F13, 9110 +K, 9170 -K", bench.Log);
    }

    [Fact]
    public void A_switch_that_stays_on_through_a_change_of_profile_still_goes_off()
    {
        var bench = new ButtonsBench(Send(One, "L", tap: true), Send(One, "K", when: Trigger.Release));
        bench.Click(Two);
        bench.Press(One);
        bench.Wait(1000);
        bench.Restart();
        bench.Use(new ButtonProfile { Mappings = [Send(One, "F20", when: Trigger.Release)] });
        bench.Release(One);
        Assert.Contains("+F20", bench.Log);
    }

    // ---- the keyboard as input ----

    [Fact]
    public void A_held_key_repeats_its_new_key_without_the_modifiers()
    {
        var bench = new ButtonsBench(Send("Key:F13", "Ctrl+C"));
        bench.Press("Key:F13");
        bench.Wait(500);
        bench.Restart();
        Assert.Equal("500 +C again", bench.Press("Key:F13"));
        bench.Wait(33);
        Assert.Equal("500 +C again, 533 -C, 533 -Ctrl", bench.Release("Key:F13"));
    }

    [Fact]
    public void A_pressed_combination_does_not_change_the_keys_it_stands_for()
    {
        var bench = new ButtonsBench(Send("Key:Ctrl+Alt+P", "Ctrl+F5"), Send("Key:P", "F6"));
        bench.Press("Key:Ctrl+Alt+P");
        bench.Wait(30);
        Assert.Equal("0 lift Alt, 0 +Ctrl, 20 +F5", bench.Log);
        bench.Do(engine => engine.Release(Id("Key:P"), 100.1));       // Ctrl and Alt came up first
        bench.Wait(500);
        Assert.Empty(bench.Down);
        Assert.Contains("+F6", bench.Click("Key:Shift+P"));           // no line for this combination: the key counts
    }

    // ---- lost releases ----

    [Fact]
    public void After_ctrl_alt_del_nothing_is_held_and_a_finger_still_on_the_key_does_not_fire_again()
    {
        var bench = new ButtonsBench(Send("Key:F13", "W"), Map("Key:F14", ActionKind.App, "talk"), Map("Key:F15", ActionKind.ShiftHold, "1"));
        bench.Press("Key:F13");
        bench.Press("Key:F14");
        bench.Press("Key:F15");
        bench.Wait(10);
        bench.Restart();
        bench.Do(engine => engine.LetGo(input => input.Kind != InputKind.Controller, 100.01));
        Assert.Equal("10 -W, 10 talk ends", bench.Log);
        Assert.Equal(0, bench.Engine.Layer);
        for (var i = 0; i < 60; i++)
        {
            bench.Wait(33);
            Assert.Equal("", bench.Press("Key:F13"));
        }
        Assert.Equal("", bench.Release("Key:F13"));
        Assert.Contains("+W", bench.Press("Key:F13"));
    }

    [Fact]
    public void A_button_that_waited_behind_a_key_gets_its_turn_when_the_key_is_let_go()
    {
        var bench = new ButtonsBench(Send("Key:F13", "Ctrl+1"), Send(One, "F5"));
        bench.Press("Key:F13");
        bench.Press(One);
        bench.Wait(10);
        bench.Do(engine => engine.LetGo(input => input.Kind != InputKind.Controller, 100.01));
        Assert.Equal("0 +Ctrl, 10 -Ctrl, 10 +F5", bench.Log);
    }

    [Fact]
    public void A_key_whose_release_got_lost_works_again_with_the_next_press()
    {
        var bench = new ButtonsBench(Send("Key:F13", "W"));
        bench.Press("Key:F13");
        bench.Wait(4000);
        Assert.Equal("0 +W, 4000 -W, 4036 +W", bench.Press("Key:F13") + After(bench, 40));
        bench.Do(engine => engine.LetGo(_ => true, 104.04));
        bench.Wait(2000);
        bench.Restart();
        Assert.Contains("+W", bench.Press("Key:F13"));
    }

    private static string After(ButtonsBench bench, double milliseconds)
    {
        var before = bench.Do(_ => { }).Length;
        bench.Wait(milliseconds);
        return bench.Do(_ => { })[before..];
    }

    [Fact]
    public void A_pulled_plug_lets_go_of_its_own_buttons_only()
    {
        var bench = new ButtonsBench(Send(One, "F13"), Send(OtherBox, "F14"), Map(Two, ActionKind.App, "talk"));
        bench.Press(One);
        bench.Press(OtherBox);
        bench.Press(Two);
        bench.Wait(200);
        bench.Restart();
        bench.Do(engine => engine.Lost("wheel", 100.2));
        Assert.Equal("200 -F13, 200 talk ends", bench.Log);
        bench.Wait(800);
        Assert.Equal("1000 +F13", bench.Press(One));    // it is back
        Assert.Contains("F14", bench.Down);
    }

    [Fact]
    public void Switching_profiles_lets_everything_go_and_the_button_that_did_it_stays_quiet()
    {
        var next = Map(One, ActionKind.SwitchProfile, ButtonAction.NextProfile);
        var settings = new ButtonSettings
        {
            Always = [], Profiles = [new ButtonProfile { Mappings = [next, Send(Two, "Ctrl+F13")] }, new ButtonProfile { Name = "Other", Mappings = [Send(One, "F1"), Send(Two, "F2")] }],
        };
        var bench = new ButtonsBench(settings);
        bench.Press(Two);
        bench.Wait(100);
        bench.Restart();
        Assert.Equal("100 profile <next>", bench.Press(One));
        bench.Use(settings.Profiles[1]);
        Assert.Empty(bench.Down);
        bench.Restart();
        bench.Release(One);
        bench.Release(Two);
        bench.Wait(500);
        Assert.Equal("", bench.Log);
        Assert.Contains("+F2", bench.Press(Two));
    }

    // ---- on, off, always, game in front ----

    [Fact]
    public void While_mappings_are_off_only_the_always_list_works()
    {
        var settings = new ButtonSettings { Always = [Map(Two, ActionKind.App, "talk")], Profiles = [new ButtonProfile { Mappings = [Send(One, "F13")] }] };
        var bench = new ButtonsBench(settings);
        bench.Use(null);
        Assert.Equal("", bench.Click(One));
        Assert.Contains("talk", bench.Click(Two));
    }

    [Fact]
    public void A_line_of_the_profile_wins_over_the_always_list()
    {
        var bench = new ButtonsBench(new ButtonSettings { Always = [Map(One, ActionKind.App, "talk")], Profiles = [new ButtonProfile { Mappings = [Send(One, "F13", layer: 1), Map(Two, ActionKind.ShiftHold, "1")] }] });
        Assert.Contains("talk", bench.Click(One));
        bench.Press(Two);
        Assert.DoesNotContain("talk", bench.Click(One));
    }

    [Fact]
    public void Away_from_the_game_no_keys_are_written_but_the_app_still_listens()
    {
        var bench = new ButtonsBench(Send(One, "Ctrl+F13"), Map(Two, ActionKind.App, "talk"), Send(Two, "F14", when: Trigger.Release));
        bench.Press(One);
        bench.Wait(200);
        bench.Restart();
        bench.Do(engine => engine.AllowTyping(false, 100.2));
        Assert.Equal("200 -F13, 200 -Ctrl", bench.Log);
        bench.Release(One);
        bench.Restart();
        Assert.Equal("", bench.Click(One));
        Assert.Equal("3280 talk, 3360 talk ends", bench.Click(Two));
        bench.Do(engine => engine.AllowTyping(true, 200));
        Assert.Contains("+F13", bench.Click(One));
    }

    [Theory]
    [InlineData("VolumeUp", true)]
    [InlineData("Win+D", true)]
    [InlineData("Win", true)]
    [InlineData("Ctrl+VolumeUp", false)]
    [InlineData("Enter", false)]
    [InlineData("BrowserBack", false)]
    public void Keys_that_Windows_takes_itself_work_with_any_program_in_front(string keys, bool works)
    {
        var bench = new ButtonsBench(Send(One, keys));
        bench.Do(engine => engine.AllowTyping(false, 100));
        Assert.Equal(works, bench.Click(One).Length > 0);
    }

    [Fact]
    public void A_switch_set_on_the_desktop_still_goes_off_in_the_game()
    {
        var bench = new ButtonsBench(Send(One, "L", tap: true), Send(One, "K", when: Trigger.Release));
        bench.Do(engine => engine.AllowTyping(false, 100));
        bench.Do(engine => engine.WasDown(Id(One), 100));
        bench.Do(engine => engine.AllowTyping(true, 100));
        bench.Release(One);
        Assert.Equal("0 +K", bench.Log);
    }

    [Fact]
    public void Lines_that_work_everywhere_press_keys_also_away_from_the_game()
    {
        var bench = new ButtonsBench(new ButtonSettings { Always = [Send(One, "F13")], Profiles = [new ButtonProfile { Mappings = [Send(Two, "F14")] }] });
        bench.Do(engine => engine.AllowTyping(false, 100));
        Assert.Equal("0 +F13, 80 -F13", bench.Click(One));
        Assert.Equal("", bench.Click(Two));
    }

    [Fact]
    public void A_key_that_works_everywhere_stays_down_when_another_program_comes_to_the_front()
    {
        var bench = new ButtonsBench(new ButtonSettings { Always = [Send(One, "F13")], Profiles = [new ButtonProfile { Mappings = [Send(Two, "F14"), Send(Three, "VolumeUp")] }] });
        bench.Press(One);
        bench.Press(Two);
        bench.Press(Three);
        bench.Wait(200);
        bench.Restart();
        bench.Do(engine => engine.AllowTyping(false, 100.2));
        Assert.Equal("200 -F14", bench.Log);
        Assert.Equal("200 -F13", bench.Release(One));
    }

    [Fact]
    public void Any_controller_is_the_fallback_for_a_certain_one()
    {
        var bench = new ButtonsBench(Send("Joy:*:Button 1", "Esc"), Send(One, "Enter"));
        Assert.Contains("+Enter", bench.Click(One));
        Assert.Contains("+Esc", bench.Click(OtherBox));
    }

    [Fact]
    public void Unfinished_and_unreadable_lines_are_left_out_and_the_first_of_two_wins()
    {
        var bench = new ButtonsBench(Send(One, ""), Send(One, "Ctrl+Bogus"), Send("Joy:wheel", "F1"), Send(One, "F13"), Send(One, "F14"), new Mapping { Input = Two, On = false, Action = { Keys = "F15" } });
        Assert.Equal("0 +F13, 80 -F13", bench.Click(One));
        Assert.Equal("", bench.Click(Two));
    }

    /// <summary>A whole evening of random presses, pulled plugs, lock screens and profile changes.</summary>
    [Fact]
    public void Nothing_ever_stays_down()
    {
        string[] inputs = [One, Two, Three, OtherBox, "Key:F13", "Key:F14", "Mouse:X1", "Joy:box:POV1 Up"];
        string[] keys = ["F1", "Ctrl+1", "Alt+2", "Ctrl+Shift+Esc", "Ctrl", "W"];
        var random = new Random(20261224);
        for (var evening = 0; evening < 60; evening++)
        {
            var profiles = new List<ButtonProfile>();
            for (var p = 0; p < 2; p++)
            {
                var profile = new ButtonProfile();
                foreach (var input in inputs)
                    for (var layer = 0; layer < 2; layer++)
                        foreach (var when in Enum.GetValues<Trigger>())
                            if (random.Next(3) == 0) profile.Mappings.Add(random.Next(5) switch { 0 => Map(input, ActionKind.App, "talk", layer, when), 1 => Map(input, ActionKind.ShiftHold, "1", layer, when), 2 => Map(input, ActionKind.ShiftToggle, "1", layer, when), _ => Send(input, keys[random.Next(keys.Length)], layer, when, random.Next(4) == 0) });
                profiles.Add(profile);
            }
            var bench = new ButtonsBench(new ButtonSettings { Always = [], Profiles = profiles });
            var now = 100.0;
            for (var step = 0; step < 400; step++)
            {
                var input = Id(inputs[random.Next(inputs.Length)]);
                var at = now;
                switch (random.Next(24))
                {
                    case < 11: bench.Do(engine => engine.Press(input, at)); break;
                    case < 20: bench.Do(engine => engine.Release(input, at)); break;
                    case 20: bench.Do(engine => engine.LetGo(each => each.Kind != InputKind.Controller, at)); break;
                    case 21: bench.Do(engine => engine.Lost("box", at)); break;
                    case 22: bench.Use(profiles[random.Next(2)]); break;
                    default: bench.Do(engine => engine.AllowTyping(random.Next(2) == 0, at)); break;
                }
                var pause = random.Next(1, 120);
                bench.Wait(pause);
                now += pause / 1000.0;
            }
            foreach (var input in inputs) bench.Release(input);
            bench.Wait(3000);
            Assert.Empty(bench.Down);
            Assert.Equal(0, bench.Talking);
            Assert.DoesNotContain("-F1 again", bench.Log);
            Assert.Equal(double.PositiveInfinity, bench.Engine.NextDue);
        }
    }
}
