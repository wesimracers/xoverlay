using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using static Wsr.Core.Tests.ButtonsBench;

namespace Wsr.Core.Tests;

/// <summary>Names of keys and buttons, what the keyboard hook does with a key, which profile is used, listening for a press.</summary>
public sealed class ButtonsTableTests
{
    [Theory]
    [InlineData("Key:Enter")]
    [InlineData("Key:F13")]
    [InlineData("Key:Ctrl+Shift+F5")]
    [InlineData("Key:RCtrl")]
    [InlineData("Key:VK0xE8")]
    [InlineData("Mouse:X1")]
    [InlineData("Mouse:WheelDown")]
    [InlineData("Joy:left-box:Button 5")]
    [InlineData("Joy:Wheel hub:Button 512")]
    [InlineData("Joy:*:POV1 Up")]
    [InlineData("Joy:Weird:Name:With:Colons:POV4 Left")]
    public void Buttons_are_written_and_read_the_same(string text)
    {
        Assert.True(InputId.TryParse(text, out var input));
        Assert.Equal(text, input.ToString());
    }

    [Theory]
    [InlineData("key:return", "Key:Enter")]
    [InlineData("Key:Shift+Ctrl+a", "Key:Ctrl+Shift+A")]
    [InlineData("Key: ;", "Key:Semicolon")]
    [InlineData("mouse:x2", "Mouse:X2")]
    [InlineData("joy:Dev:button 3", "Joy:Dev:Button 3")]
    [InlineData("Joy:Dev:pov2 down", "Joy:Dev:POV2 Down")]
    public void Hand_written_buttons_are_understood(string text, string clean)
    {
        Assert.True(InputId.TryParse(text, out var input));
        Assert.Equal(clean, input.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Key:")]
    [InlineData("Key:Nope")]
    [InlineData("Key:A+B")]
    [InlineData("Key:Ctrl+Alt")]
    [InlineData("Mouse:Button9")]
    [InlineData("Mouse:3")]
    [InlineData("Joy:Dev:Button 0")]
    [InlineData("Joy:Dev:Button 513")]
    [InlineData("Joy::Button 1")]
    [InlineData("Joy:Dev:POV1 Sideways")]
    [InlineData("Pad:Dev:Button 1")]
    public void Nonsense_is_not_a_button(string text) => Assert.False(InputId.TryParse(text, out _));

    [Fact]
    public void Every_key_that_can_be_chosen_survives_the_settings_file()
    {
        var keys = Keys.ForChoosing().ToArray();
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.All(keys, key => Assert.Equal(key, Keys.Parse(Keys.NameOf(key))));
        Assert.Equal(keys.Length, keys.Select(key => Keys.TitleOf(key)).Distinct().Count());
    }

    [Theory]
    [InlineData("F1", 0x3B)]
    [InlineData("F10", 0x44)]
    [InlineData("F11", 0x57)]
    [InlineData("F12", 0x58)]
    [InlineData("F13", 0x64)]
    [InlineData("F23", 0x6E)]
    [InlineData("F24", 0x76)]
    [InlineData("RCtrl", 0xE01D)]
    [InlineData("Up", 0xE048)]
    [InlineData("Num5", 0x4C)]
    [InlineData("MediaNext", 0)]
    [InlineData("A", 0)]
    public void Games_get_the_right_scan_code(string name, int scan) => Assert.Equal(scan, Keys.ScanOf(Keys.Parse(name)));

    // ---- what the hook does ----

    private static ButtonPlan Plan(params Mapping[] mappings)
    {
        var settings = new ButtonSettings { Profiles = [new ButtonProfile { Mappings = [.. mappings] }] };
        return new ButtonPlan(settings, settings.Profiles[0]);
    }

    private static byte Ask(ButtonPlan plan, string key, int layer = 0, bool mayType = true) => plan.KeyAnswers(layer, mayType) is { } answers ? answers[((Id(key).Code & 0xFF) * 16) + (int)Id(key).Mods] : (byte)0;

    [Fact]
    public void The_start_settings_need_no_hook_and_no_controller()
    {
        var plan = new ButtonPlan(new ButtonSettings(), new ButtonProfile());
        Assert.False(plan.Uses(InputKind.Key, true) || plan.Uses(InputKind.Mouse, true));
        Assert.Null(plan.KeyAnswers(0, true));
        Assert.Empty(plan.Devices);
        Assert.Equal(4, plan.HotKeys(true).Count());
    }

    [Fact]
    public void The_keys_that_switch_the_app_work_without_anything_running()
    {
        var settings = new ButtonSettings();
        Assert.Equal(new AppCommand(CommandKind.ToggleButtons), new ButtonPlan(settings, null).DirectCommand(Id("Key:Ctrl+Alt+F12")));
        Assert.False(ButtonPlan.NeedsEngine(settings));
        settings.Always.Add(Send("Key:Ctrl+Alt+K", "F13"));
        Assert.Equal(default, new ButtonPlan(settings, null).DirectCommand(Id("Key:Ctrl+Alt+K")));
        Assert.True(ButtonPlan.NeedsEngine(settings));
        settings.Always[^1] = Map("Joy:wheel:Button 4", ActionKind.App, "talk");
        settings.On = false;
        Assert.True(ButtonPlan.NeedsEngine(settings));
    }

    [Fact]
    public void A_mapped_key_is_kept_from_others_only_when_wanted_and_only_in_its_layer()
    {
        var plan = Plan(Send("Key:F13", "A"), Send("Key:F14", "B", block: false), Send("Key:F15", "C", layer: 1));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:F13"));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:Shift+F13"));
        Assert.Equal(ButtonPlan.Tell, Ask(plan, "Key:F14"));
        Assert.Equal(0, Ask(plan, "Key:F15"));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:F15", layer: 1));
        Assert.Equal(0, Ask(plan, "Key:A"));
    }

    [Fact]
    public void A_line_for_F12_alone_does_not_swallow_the_combination_that_switches_everything_off()
    {
        var plan = Plan(Send("Key:F12", "A"));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:F12"));
        Assert.Equal(0, Ask(plan, "Key:Ctrl+Alt+F12"));
        Assert.Contains(Id("Key:Ctrl+Alt+F12"), plan.HotKeys(true));
    }

    [Fact]
    public void Away_from_the_game_blocked_keys_work_as_usual()
    {
        var plan = Plan(Send("Key:F13", "A"), Map("Key:F14", ActionKind.App, "mark"), Send("Mouse:X1", "B"), Send("Key:Ctrl+P", "C"));
        Assert.Equal(0, Ask(plan, "Key:F13", mayType: false));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:F14", mayType: false));
        Assert.True(plan.Blocks(InputKind.Mouse, true));
        Assert.False(plan.Uses(InputKind.Mouse, false));    // no mouse hook while the driver writes in a chat
        Assert.Contains(Id("Key:Ctrl+P"), plan.HotKeys(true));
        Assert.DoesNotContain(Id("Key:Ctrl+P"), plan.HotKeys(false));
    }

    /// <summary>Each step: how many presses the hook has counted when raw input tells about the next one.</summary>
    [Theory]
    [InlineData("1 2 3 4 5", 0)]            // the hook is asked first
    [InlineData("0 1 2 3 4", 0)]            // raw input is faster
    [InlineData("1 1 3 3 5", 0)]            // the input thread was busy
    [InlineData("5 9 20 21", 0)]            // keys that only the hook has seen
    [InlineData("1 2 3 3 3", 5)]            // gone after the third
    [InlineData("0 1 2 2 2", 4)]
    public void A_hook_that_Windows_took_away_is_noticed_within_two_keys(string counted, int noticedAt)
    {
        var witness = new HookWitness();
        witness.Start(0);
        var steps = counted.Split(' ').Select(int.Parse).ToArray();
        Assert.Equal(noticedAt, Array.FindIndex(steps, witness.SawPress) + 1);
    }

    [Fact]
    public void Only_a_blocked_mouse_button_needs_the_mouse_hook()
    {
        Assert.False(Plan(Send("Mouse:X1", "A", block: false)).Blocks(InputKind.Mouse, true));
        Assert.True(Plan(Send("Mouse:X1", "A", block: false)).Uses(InputKind.Mouse, true));
        Assert.Equal([0, 0, 0, 3, 0, 0, 0, 0, 0], Plan(Send("Mouse:X1", "A")).MouseAnswers(0, true)!);
    }

    [Fact]
    public void Either_ctrl_key_counts_when_the_line_says_ctrl()
    {
        var plan = Plan(Send("Key:Ctrl", "A"));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:LCtrl"));
        Assert.Equal(ButtonPlan.Tell | ButtonPlan.Block, Ask(plan, "Key:RCtrl"));
    }

    [Theory]
    [InlineData("Key:F12", ActionKind.App, "mark")]
    [InlineData("Key:Ctrl+Alt+K", ActionKind.SendKeys, "Alt+Ctrl+K")]
    [InlineData("Mouse:WheelUp", ActionKind.ShiftHold, "1")]
    [InlineData("Key:F13", ActionKind.ShiftHold, "7")]
    [InlineData("Key:F13", ActionKind.SwitchProfile, "Gone")]
    [InlineData("Key:F13", ActionKind.App, "fly")]
    [InlineData("Key:F13", ActionKind.Launch, " ")]
    [InlineData("Key:F13", ActionKind.TypeText, "")]
    public void Lines_that_cannot_work_say_why(string input, ActionKind kind, string value) => Assert.NotNull(ButtonCheck.Problem(Map(input, kind, value), new ButtonSettings(), always: true));

    // ---- which profile ----

    private static readonly ButtonSettings Many = new()
    {
        ActiveProfile = "Desk",
        Profiles =
        [
            new() { Name = "iRacing", When = new UseWhen { Game = Sim.IRacing } }, new() { Name = "Desk" }, new() { Name = "Stream" },
            new() { Name = "Race", When = new UseWhen { Game = Sim.IRacing, Sessions = [SessionKind.Race] } }, new() { Name = "LMU", When = new UseWhen { Game = Sim.LeMansUltimate } },
        ],
    };

    [Fact]
    public void The_profile_follows_the_game_and_a_choice_by_hand_holds_until_something_changes()
    {
        var chooser = new ProfileChooser();
        string Now() => chooser.Choose(Many)!.Name;
        Assert.Equal("Desk", Now());
        chooser.Situation = new Situation(Sim.IRacing);
        Assert.Equal("iRacing", Now());
        chooser.Situation = new Situation(Sim.IRacing, SessionKind.Race);
        Assert.Equal("Race", Now());
        Assert.Equal("LMU", chooser.ChooseByHand(Many, ButtonAction.NextProfile)!.Name);
        chooser.Situation = new Situation(Sim.IRacing, SessionKind.Race);
        Assert.Equal("LMU", Now());
        chooser.Situation = Situation.None;
        Assert.Equal("Desk", Now());
    }

    [Fact]
    public void Next_and_previous_go_round_and_an_unknown_name_changes_nothing()
    {
        var chooser = new ProfileChooser();
        Assert.Equal("iRacing", chooser.ChooseByHand(Many, ButtonAction.PreviousProfile)!.Name);
        Assert.Equal("LMU", chooser.ChooseByHand(Many, ButtonAction.PreviousProfile)!.Name);
        Assert.Equal("iRacing", chooser.ChooseByHand(Many, ButtonAction.NextProfile)!.Name);
        Assert.Equal("iRacing", chooser.ChooseByHand(Many, "Gone")!.Name);
    }

    [Fact]
    public void A_profile_that_belongs_to_a_game_is_not_used_on_the_desktop() =>
        Assert.Null(new ProfileChooser().Choose(new ButtonSettings { ActiveProfile = "LMU", Profiles = [new() { Name = "LMU", When = new UseWhen { Game = Sim.LeMansUltimate } }] }));

    // ---- listening ----

    private static string Hear(ListenFor what, params string[] events)
    {
        var listener = new InputListener(what);
        foreach (var text in events) listener.Hear(Id(text[1..]), text[0] == '+');
        return listener.Answer;
    }

    [Fact]
    public void The_next_button_or_key_is_heard()
    {
        Assert.Equal("Joy:wheel:Button 8", Hear(ListenFor.Input, "+Mouse:Left", "-Mouse:Left", "+Joy:wheel:Button 8"));
        Assert.Equal("Key:Esc", Hear(ListenFor.Input, "+Key:Esc"));
        Assert.Equal("Key:Ctrl+Shift+F5", Hear(ListenFor.Input, "+Key:LShift", "+Key:RCtrl", "+Key:F5"));
        Assert.Equal("Key:RCtrl", Hear(ListenFor.Input, "-Key:Enter", "+Key:RCtrl", "+Key:RCtrl", "-Key:RCtrl"));
        Assert.Equal("Mouse:WheelUp", Hear(ListenFor.Input, "+Mouse:WheelUp"));
        Assert.Equal("", Hear(ListenFor.Input, "+Key:LCtrl"));
        Assert.Equal("Joy:wheel:Button 8", Hear(ListenFor.Controller, "+Key:F13", "+Mouse:X1", "+Joy:wheel:Button 8"));
    }

    [Fact]
    public void Keys_pressed_together_are_complete_when_the_last_one_is_up()
    {
        Assert.Equal("", Hear(ListenFor.Keys, "+Key:LCtrl", "+Key:LAlt", "+Key:1", "-Key:1", "-Key:LAlt"));
        Assert.Equal("Ctrl+Alt+1", Hear(ListenFor.Keys, "+Key:LAlt", "+Key:LCtrl", "+Key:1", "-Key:1", "-Key:LAlt", "-Key:LCtrl"));
        Assert.Equal("RCtrl", Hear(ListenFor.Keys, "+Key:RCtrl", "-Key:RCtrl"));
        Assert.Equal("F13", Hear(ListenFor.Keys, "+Joy:wheel:Button 1", "+Key:F13", "-Key:F13"));
    }
}
