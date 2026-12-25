using Wsr.Core.Settings;

namespace Wsr.Core.Guard;

/// <summary>A window of another program that appeared, or came to the front, while the game was being played.</summary>
/// <param name="Program">Name without ".exe"; empty when Windows does not tell, for example for programs with more rights than ours.</param>
/// <param name="CameToFront">It took the keyboard from the game.</param>
/// <param name="OverGame">It covers a part of the game's monitor.</param>
/// <param name="Overlay">Clicks go through it or it never takes the keyboard: somebody else's overlay.</param>
/// <param name="SinceUserActed">Seconds since the user last touched mouse or keyboard. Keys that our own button mapping sends do not count.</param>
/// <param name="AskedFor">A button of the driver has started something a moment ago, or this program came with it.</param>
public readonly record struct StrangerWindow(string Program, string Path, string Class, bool CameToFront, bool OverGame, bool Overlay, bool FillsScreen, double SinceUserActed, bool AskedFor = false);

public enum QuietAction : byte { LeaveAlone, MoveAway, Hide }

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
        "bdeunlock", "Microsoft.AAD.BrokerPlugin", "UserOOBEBroker",
        // The firewall asks through the first one, in older versions of Windows through the second one.
        "PickerHost", "rundll32",
        "Taskmgr", "WerFault", "WerFaultSecure", "TextInputHost", "osk", "Narrator", "Magnify", "AtBroker", "dwm", "csrss", "winlogon",
        "StartMenuExperienceHost", "SearchHost", "ShellHost", "ShellExperienceHost", "EasyAntiCheat", "EasyAntiCheat_EOS", "start_protected_game",
    };

    /// <summary>Parts of the games themselves.</summary>
    private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "iRacingUI", "iRacingLauncher64", "iRacingService64", "Launch Le Mans Ultimate", "AssettoCorsa", "acShowroom",
    };

    /// <summary>The desktop, the task bar, Alt+Tab, the edge of the screen for a finger, and notifications of Windows.</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TaskSwitcherWnd", "Windows.UI.Core.CoreWindow",
        "EdgeUiInputTopWndClass",
    };

    public static QuietDecision For(in StrangerWindow window, ShieldSettings settings, bool otherMonitor)
    {
        if (!settings.On || window.Program.Length == 0 || window.Overlay) return QuietDecision.Nothing;
        if (window.AskedFor || window.SinceUserActed < settings.OwnActionGrace) return QuietDecision.Nothing;
        if (Untouchable.Contains(window.Program) || Launchers.Contains(window.Program) || ShellClasses.Contains(window.Class) || IsGame(window.Program, settings)) return QuietDecision.Nothing;
        if (!settings.BlockAll && Allowed(window, settings)) return QuietDecision.Nothing;
        var disturbs = window.CameToFront || window.OverGame;
        if (!disturbs) return QuietDecision.Nothing;
        var action = !settings.CatchPopups || !window.OverGame ? QuietAction.LeaveAlone
            : settings.MovePopupsToOtherMonitor && otherMonitor && !window.FillsScreen ? QuietAction.MoveAway : QuietAction.Hide;
        return new QuietDecision(action, window.CameToFront && settings.ReturnFocus);
    }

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
/// <param name="Window">Text of the window. May be private: shown on the page, never written to a file.</param>
/// <param name="Times">How often since the app was started.</param>
public sealed record Interruption(DateTimeOffset Last, string Program, string Path, string Window, InterruptionResult Result, int Times);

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
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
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
}
