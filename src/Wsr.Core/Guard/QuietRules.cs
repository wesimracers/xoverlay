using Wsr.Core.Settings;

namespace Wsr.Core.Guard;

/// <summary>A window of another program that appeared, or came to the front, while the game was being played.</summary>
/// <param name="Program">Name without ".exe"; empty when Windows does not tell, for example for programs with more rights than ours.</param>
/// <param name="CameToFront">It took the keyboard from the game.</param>
/// <param name="OverGame">It covers a part of the game's monitor.</param>
/// <param name="Overlay">Clicks go through it: somebody else's overlay.</param>
/// <param name="SinceUserActed">Seconds since the user last touched mouse or keyboard. Keys that our own button mapping sends do not count.</param>
/// <param name="AskedFor">A button of the driver has started something a moment ago, or this program came with it.</param>
/// <param name="Elsewhere">It covers a part of another monitor.</param>
/// <param name="IsNew">It has opened just now. What stood on the other monitor before belongs there.</param>
/// <param name="Passive">It lies on top and never takes the keyboard: an overlay, or a notification that a program draws itself.</param>
// public readonly record struct StrangerWindow(string Program, string Path, string Class, bool CameToFront, bool OverGame, bool Overlay, bool FillsScreen, double SinceUserActed, bool AskedFor = false);  // 261226-174142 CLA
public readonly record struct StrangerWindow(string Program, string Path, string Class, bool CameToFront, bool OverGame, bool Overlay, bool FillsScreen, double SinceUserActed, bool AskedFor = false, bool Elsewhere = false, bool IsNew = false,  // 261226-174142 CLA
    bool Passive = false);

/// <summary><see cref="SendOff"/> is for a notification of Windows: out of sight, and Windows itself puts the next one in its place again.</summary>
// public enum QuietAction : byte { LeaveAlone, MoveAway, Hide }  // 261226-174142 CLA
public enum QuietAction : byte { LeaveAlone, MoveAway, Hide, SendOff }  // 261226-174142 CLA

/// <param name="ReturnFocus">Give the keyboard back to the game.</param>
public readonly record struct QuietDecision(QuietAction Action, bool ReturnFocus)
{
    public static readonly QuietDecision Nothing = new(QuietAction.LeaveAlone, false);
}

/// <summary>
/// Decides what happens to a window that disturbs a race. It only ever moves or hides ordinary windows and puts them back
/// later. Questions of Windows about security, sign-in and administrator rights are never touched, and neither is
/// anything the user has just done himself.
/// </summary>
public static class QuietRules
{
    /// <summary>Security and system parts of Windows, tools for emergencies, protection of the games.</summary>
    private static readonly HashSet<string> Untouchable = new(StringComparer.OrdinalIgnoreCase)
    {
        "consent", "CredentialUIBroker", "CredDialogHost", "LogonUI", "LockApp", "SecurityHealthHost", "SecurityHealthSystray", "SecHealthUI", "MsMpEng", "smartscreen", "CHXSmartScreen",
        "bdeunlock", "fveprompt", "fvenotify", "EhStorAuthn", "Microsoft.AAD.BrokerPlugin", "UserOOBEBroker", "AccountsControlHost", "BioEnrollmentHost", "wlrmdr",
        // The firewall asks through the first one, in older versions of Windows through the second one.
        "PickerHost", "rundll32",
        // "Taskmgr", "WerFault", "WerFaultSecure", "TextInputHost", "osk", "Narrator", "Magnify", "AtBroker", "dwm", "csrss", "winlogon",  // 261226-174142 CLA
        "Taskmgr", "WerFaultSecure", "TextInputHost", "osk", "Narrator", "Magnify", "AtBroker", "dwm", "csrss", "winlogon",  // 261226-174142 CLA
        "StartMenuExperienceHost", "SearchHost", "ShellHost", "ShellExperienceHost", "EasyAntiCheat", "EasyAntiCheat_EOS", "start_protected_game",
    };

    /// <summary>Overlays that others draw. They come when he gets into the car, and that is no interruption.</summary>
    private static readonly HashSet<string> Overlays = new(StringComparer.OrdinalIgnoreCase) { "SimHubWPF", "RacelabApps", "Racelab", "iOverlay", "TinyPedal", "irdashies", "OverlayApp", "NVIDIA Overlay", "CrewChiefV4" };

    /// <summary>Parts of the games themselves.</summary>
    private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "iRacingUI", "iRacingLauncher64", "iRacingService64", "Launch Le Mans Ultimate", "AssettoCorsa", "acShowroom",
    };

    /// <summary>The desktop, the task bar, Alt+Tab, the edge of the screen for a finger, and notifications of Windows.</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TaskSwitcherWnd", "Windows.UI.Core.CoreWindow",
        "EdgeUiInputTopWndClass", "EdgeUiInputWndClass",
    };

    public static QuietDecision For(in StrangerWindow window, ShieldSettings settings, bool otherMonitor)
    {
        // if (!settings.On || window.Program.Length == 0 || window.Overlay) return QuietDecision.Nothing;  // 261226-174142 CLA
        if (!settings.On || window.Program.Length == 0 || window.Overlay || (window.Passive && (!settings.EveryMonitor || Overlays.Contains(window.Program)))) return QuietDecision.Nothing;  // 261226-174142 CLA
        if (window.AskedFor || window.SinceUserActed < settings.OwnActionGrace) return QuietDecision.Nothing;
        if (IsNotification(window)) return settings is { EveryMonitor: true, CatchPopups: true } ? new QuietDecision(QuietAction.SendOff, false) : QuietDecision.Nothing;
        if (Untouchable.Contains(window.Program) || Launchers.Contains(window.Program) || ShellClasses.Contains(window.Class) || IsGame(window.Program, settings)) return QuietDecision.Nothing;
        if (!settings.BlockAll && Allowed(window, settings)) return QuietDecision.Nothing;
        // var disturbs = window.CameToFront || window.OverGame;  // 261226-174142 CLA
        // removed  261226-174142 CLA
        var isInTheWay = window.OverGame || (settings.EveryMonitor && window is { Elsewhere: true, IsNew: true });
        // if (!disturbs) return QuietDecision.Nothing;  // 261226-174142 CLA
        if (!window.CameToFront && !isInTheWay) return QuietDecision.Nothing;  // 261226-174142 CLA
        // var action = !settings.CatchPopups || !window.OverGame ? QuietAction.LeaveAlone  // 261226-174142 CLA
        var action = !settings.CatchPopups || !isInTheWay ? QuietAction.LeaveAlone  // 261226-174142 CLA
            // : settings.MovePopupsToOtherMonitor && otherMonitor && !window.FillsScreen ? QuietAction.MoveAway : QuietAction.Hide;  // 261226-174142 CLA
            : settings is { EveryMonitor: false, MovePopupsToOtherMonitor: true } && otherMonitor && !window.FillsScreen ? QuietAction.MoveAway : QuietAction.Hide;  // 261226-174142 CLA
        return new QuietDecision(action, window.CameToFront && settings.ReturnFocus);
    }

    /// <summary>The window in which Windows shows the notifications of all programs, and its own. It also holds the calendar and the notification centre, but those he opens himself.</summary>
    public static bool IsNotification(in StrangerWindow window) => window.Class == "Windows.UI.Core.CoreWindow" && window.Program.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase);

    public static bool IsGame(string program, ShieldSettings settings)
    {
        foreach (var game in settings.Games)
            if (game.Equals(program, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool Allowed(in StrangerWindow window, ShieldSettings settings)
    {
        foreach (var app in settings.AllowedApps)
            if (app.Path.Length > 0 ? app.Path.Equals(window.Path, StringComparison.OrdinalIgnoreCase) : app.Process.Equals(window.Program, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>Something that disturbed a race, for the list "what interrupted you". Kept in memory only.</summary>
/// <param name="Times">How often since the app was started.</param>
public sealed record Interruption(DateTimeOffset Last, string Program, string Path, InterruptionResult Result, int Times);

public enum InterruptionResult : byte
{
    MovedAway, Hidden, FocusReturned,
    /// <summary>Windows refused, usually because the program runs with administrator rights.</summary>
    Refused,
    /// <summary>Windows asked for administrator rights or a password. We only note it: such questions are never suppressed.</summary>
    SecurityQuestion,
}

/// <summary>How to stop a known troublemaker where it starts, in one sentence.</summary>
public static class InterruptionAdvice
{
    /// <summary>In the list in place of the program that draws them for all others.</summary>
    public const string Notifications = "Windows notifications";

    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [Notifications] = "You find them in the notification centre of Windows after the race: Windows key and N.",
        ["Discord"] = "In Discord: User Settings, Notifications, switch off desktop notifications. The overlay has its own switch.",
        ["steamwebhelper"] = "In Steam: Settings, Notifications, choose what may appear while you play.",
        ["steam"] = "In Steam: Settings, Interface, switch off the news window at start.",
        ["EpicGamesLauncher"] = "Quit the Epic Games Launcher after the game has started, or switch off its notifications in its settings.",
        ["OneDrive"] = "Right-click the OneDrive cloud and pause syncing for two hours before a race.",
        ["Teams"] = "In Teams: Settings, Notifications, or quit it before a race.",
        ["ms-teams"] = "In Teams: Settings, Notifications, or quit it before a race.",
        ["NVIDIA Overlay"] = "In the NVIDIA app: Settings, Notifications.",
        ["AppleMobileDeviceHelper"] = "Unplug the phone, or switch off automatic sync in the Apple app.",
        ["GameBar"] = "In Windows: Settings, Gaming, Game Bar.",
        ["explorer"] = "A folder has opened by itself, often because of a USB stick. In Windows: Settings, Bluetooth & devices, AutoPlay.",
    };

    public static string For(string program, InterruptionResult result) =>
        result == InterruptionResult.SecurityQuestion ? "A program asked for administrator rights, often an updater. Start updates before the race, or switch the program off in the list of programs that start with Windows."
        : Known.TryGetValue(program, out var known) ? known
        : "Close it before the race, or remove it from the programs that start with Windows.";
}

/// <summary>What the page needs from the running guard.</summary>
public interface IQuietList
{
    /// <summary>Newest first.</summary>
    IReadOnlyList<Interruption> Interruptions { get; }

    /// <summary>This Windows does not let a program switch "Do not disturb" on.</summary>
    bool WindowsRefuses => false;
}
