using Wsr.Core.Guard;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class QuietTests
{
    /// <summary>As it was before there was "On every monitor", and as it is without.</summary>
    private static ShieldSettings OverTheGame() => new() { EveryMonitor = false };
    private static readonly StrangerWindow Popup = new("Updater", @"C:\Tools\Updater.exe", "#32770", CameToFront: true, OverGame: true, Overlay: false, FillsScreen: false, SinceUserActed: 60);

    [Fact]
    public void A_popup_goes_to_the_other_monitor_and_the_game_gets_the_keyboard_back() =>
        // Assert.Equal(new QuietDecision(QuietAction.MoveAway, true), QuietRules.For(Popup, new ShieldSettings(), otherMonitor: true));  // 261226-174142 CLA
        Assert.Equal(new QuietDecision(QuietAction.MoveAway, true), QuietRules.For(Popup, OverTheGame(), otherMonitor: true));  // 261226-174142 CLA

    [Fact]
    public void With_one_monitor_a_popup_is_hidden() =>
        Assert.Equal(new QuietDecision(QuietAction.Hide, true), QuietRules.For(Popup, new ShieldSettings(), otherMonitor: false));

    [Theory]
    [InlineData("consent")]
    [InlineData("CredentialUIBroker")]
    [InlineData("SecHealthUI")]
    [InlineData("LogonUI")]
    // The firewall asks through the first one, in older versions of Windows through the second one.
    [InlineData("PickerHost")]
    [InlineData("rundll32")]
    [InlineData("CHXSmartScreen")]
    [InlineData("bdeunlock")]
    // They ask for the password of a locked stick or drive, for the account of an app, or say that the password of Windows ends soon.
    [InlineData("EhStorAuthn")]
    [InlineData("fveprompt")]
    [InlineData("AccountsControlHost")]
    [InlineData("wlrmdr")]
    [InlineData("Taskmgr")]
    [InlineData("EasyAntiCheat_EOS")]
    public void Security_questions_and_emergency_tools_are_never_touched(string program)
    {
        foreach (var all in (bool[])[false, true])
            Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup with { Program = program }, new ShieldSettings { BlockAll = all }, otherMonitor: true));
    }

    /// <summary>Whenever another window comes in front of the game, Windows brings back what waits at the edges for a finger. That interrupts nobody.</summary>
    [Theory]
    [InlineData("Shell_TrayWnd")]
    [InlineData("EdgeUiInputTopWndClass")]
    [InlineData("EdgeUiInputWndClass")]
    public void The_parts_of_the_desktop_belong_to_Windows(string type) =>
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup with { Program = "explorer", Class = type }, new ShieldSettings { BlockAll = true }, otherMonitor: false));

    [Fact]
    public void What_the_user_just_did_himself_is_left_alone() =>
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup with { SinceUserActed = 1 }, new ShieldSettings(), otherMonitor: true));

    [Fact]
    public void What_a_button_of_the_driver_has_started_is_left_alone_even_when_nobody_may_come() =>
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup with { AskedFor = true }, new ShieldSettings { BlockAll = true }, otherMonitor: true));

    [Fact]
    public void Allowed_programs_may_come_to_the_front_until_nobody_may()
    {
        // var settings = new ShieldSettings { AllowedApps = [new AllowedApp { Name = "Updater", Process = "updater" }] };  // 261226-174142 CLA
        var settings = new ShieldSettings { EveryMonitor = false, AllowedApps = [new AllowedApp { Name = "Updater", Process = "updater" }] };  // 261226-174142 CLA
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup, settings, otherMonitor: true));
        settings.BlockAll = true;
        Assert.Equal(QuietAction.MoveAway, QuietRules.For(Popup, settings, otherMonitor: true).Action);
    }

    [Fact]
    public void An_allowed_path_does_not_open_the_door_for_a_namesake() =>
        // Assert.Equal(QuietAction.MoveAway, QuietRules.For(Popup, new ShieldSettings { AllowedApps = [new AllowedApp { Process = "Updater", Path = @"C:\Other\Updater.exe" }] }, otherMonitor: true).Action);  // 261226-174142 CLA
        Assert.Equal(QuietAction.MoveAway, QuietRules.For(Popup, new ShieldSettings { EveryMonitor = false, AllowedApps = [new AllowedApp { Process = "Updater", Path = @"C:\Other\Updater.exe" }] }, otherMonitor: true).Action);  // 261226-174142 CLA

    [Fact]
    public void Windows_on_another_monitor_stay_where_they_are_but_may_not_keep_the_keyboard()
    {
        // Assert.Equal(new QuietDecision(QuietAction.LeaveAlone, true), QuietRules.For(Popup with { OverGame = false }, new ShieldSettings(), otherMonitor: true));  // 261226-174142 CLA
        Assert.Equal(new QuietDecision(QuietAction.LeaveAlone, true), QuietRules.For(Popup with { OverGame = false }, OverTheGame(), otherMonitor: true));  // 261226-174142 CLA
        // Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup with { OverGame = false, CameToFront = false }, new ShieldSettings(), otherMonitor: true));  // 261226-174142 CLA
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(Popup with { OverGame = false, CameToFront = false }, OverTheGame(), otherMonitor: true));  // 261226-174142 CLA
    }

    [Fact]
    public void Other_overlays_the_task_switcher_and_unknown_programs_are_left_alone()
    {
        foreach (var window in (StrangerWindow[])[Popup with { Overlay = true }, Popup with { Class = "XamlExplorerHostIslandWindow" }, Popup with { Program = "explorer", Class = "EdgeUiInputTopWndClass" }, Popup with { Program = "" }, Popup with { Program = "iRacingSim64DX11" }, Popup with { Program = "iracingui" }])
            Assert.Equal(QuietDecision.Nothing, QuietRules.For(window, new ShieldSettings { BlockAll = true }, otherMonitor: true));
    }

    /// <summary>"The lock-up of pop-ups is not per monitor but the whole system: zero interruption, even from Windows, from PowerShell, from you, Claude, or any other app".</summary>
    [Theory]
    [InlineData("powershell", "ConsoleWindowClass")]
    [InlineData("WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("claude", "Chrome_WidgetWin_1")]
    [InlineData("WerFault", "#32770")]
    [InlineData("explorer", "CabinetWClass")]
    [InlineData("explorer", "#32770")]
    [InlineData("steamwebhelper", "SDL_app")]
    public void What_opens_by_itself_is_hidden_on_every_monitor(string program, string type)
    {
        var there = Popup with { Program = program, Class = type, OverGame = false, Elsewhere = true, IsNew = true };
        foreach (var other in (bool[])[false, true])
        {
            Assert.Equal(new QuietDecision(QuietAction.Hide, true), QuietRules.For(there, new ShieldSettings(), other));
            Assert.Equal(new QuietDecision(QuietAction.Hide, false), QuietRules.For(there with { CameToFront = false }, new ShieldSettings(), other));
            // Drawn on top without taking the keyboard, as many programs do with their own notifications.
            Assert.Equal(QuietAction.Hide, QuietRules.For(there with { CameToFront = false, Passive = true }, new ShieldSettings(), other).Action);
        }
        // His own click, his own button, and what he has always there on the second monitor: only the keyboard goes back.
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(there with { SinceUserActed = 1 }, new ShieldSettings(), otherMonitor: true));
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(there with { AskedFor = true }, new ShieldSettings(), otherMonitor: true));
        Assert.Equal(new QuietDecision(QuietAction.LeaveAlone, true), QuietRules.For(there with { IsNew = false }, new ShieldSettings(), otherMonitor: true));
    }

    [Fact]
    public void Notifications_of_Windows_are_sent_out_of_sight_and_nothing_else_of_it()
    {
        var toast = new StrangerWindow("ShellExperienceHost", @"C:\Windows\SystemApps\ShellExperienceHost.exe", "Windows.UI.Core.CoreWindow", CameToFront: false, OverGame: false, Overlay: false, FillsScreen: false, SinceUserActed: 60, Elsewhere: true, IsNew: true);
        Assert.Equal(new QuietDecision(QuietAction.SendOff, false), QuietRules.For(toast, new ShieldSettings(), otherMonitor: true));
        Assert.Equal(QuietAction.SendOff, QuietRules.For(toast with { OverGame = true, Passive = true }, new ShieldSettings(), otherMonitor: false).Action);
        // He opens the notification centre or the calendar himself.
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(toast with { SinceUserActed = 1 }, new ShieldSettings(), otherMonitor: true));
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(toast, OverTheGame(), otherMonitor: true));
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(toast, new ShieldSettings { CatchPopups = false }, otherMonitor: true));
        foreach (var program in (string[])["consent", "CredentialUIBroker", "SecHealthUI", "SearchHost", "StartMenuExperienceHost"])
            Assert.Equal(QuietDecision.Nothing, QuietRules.For(toast with { Program = program }, new ShieldSettings(), otherMonitor: true));
    }

    /// <summary>They come when he gets into the car.</summary>
    [Fact]
    public void Overlays_of_others_stay()
    {
        var overlay = Popup with { Program = "SimHubWPF", Class = "HwndWrapper", CameToFront = false, Passive = true, IsNew = true };
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(overlay, new ShieldSettings { BlockAll = true }, otherMonitor: true));
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(overlay with { Program = "Any", Overlay = true }, new ShieldSettings { BlockAll = true }, otherMonitor: true));
        Assert.Equal(QuietDecision.Nothing, QuietRules.For(overlay with { Program = "Any" }, OverTheGame(), otherMonitor: true));
    }

    /// <summary>Whoever closes Explorer has no task bar any more.</summary>
    [Fact]
    public void Nobody_is_told_to_close_a_part_of_Windows()
    {
        Assert.Contains("Close it before the race", InterruptionAdvice.For("SomeUpdater", InterruptionResult.Hidden), StringComparison.Ordinal);
        Assert.DoesNotContain("Close it", InterruptionAdvice.For("explorer", InterruptionResult.Hidden), StringComparison.Ordinal);
    }
}
