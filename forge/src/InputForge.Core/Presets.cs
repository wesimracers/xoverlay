namespace InputForge.Core;

public sealed record ActionPreset(string Name, ActionSpec Action)
{
    public override string ToString() => Name;
}

public static class Presets
{
    private static ActionSpec Keys(string k) => new() { Type = ActionType.SendKeys, Keys = k };
    private static ActionSpec Run(string path, string? args = null) => new() { Type = ActionType.Launch, Path = path, Arguments = args };

    public static IReadOnlyList<ActionPreset> All { get; } = new List<ActionPreset>
    {
        new("Task Manager (Ctrl+Shift+Esc)", Keys("Ctrl+Shift+Esc")),
        new("Task View - like macOS Mission Control (Win+Tab)", Keys("Win+Tab")),
        new("Enter", Keys("Enter")),
        new("Esc", Keys("Esc")),
        new("Space", Keys("Space")),
        new("Tab", Keys("Tab")),
        new("Backspace", Keys("Backspace")),
        new("Media: Play / Pause", Keys("MediaPlayPause")),
        new("Media: Next track", Keys("MediaNext")),
        new("Media: Previous track", Keys("MediaPrevious")),
        new("Media: Stop", Keys("MediaStop")),
        new("Volume up", Keys("VolumeUp")),
        new("Volume down", Keys("VolumeDown")),
        new("Volume mute", Keys("VolumeMute")),
        new("Show desktop (Win+D)", Keys("Win+D")),
        new("Switch window (Alt+Tab)", Keys("Alt+Tab")),
        new("Close window (Alt+F4)", Keys("Alt+F4")),
        new("Next virtual desktop (Ctrl+Win+Right)", Keys("Ctrl+Win+Right")),
        new("Previous virtual desktop (Ctrl+Win+Left)", Keys("Ctrl+Win+Left")),
        new("Copy (Ctrl+C)", Keys("Ctrl+C")),
        new("Paste (Ctrl+V)", Keys("Ctrl+V")),
        new("Undo (Ctrl+Z)", Keys("Ctrl+Z")),
        new("Screenshot snip (Win+Shift+S)", Keys("Win+Shift+S")),
        new("File Explorer (Win+E)", Keys("Win+E")),
        new("Browser back", Keys("BrowserBack")),
        new("Browser forward", Keys("BrowserForward")),
        new("Lock PC", Run("rundll32.exe", "user32.dll,LockWorkStation")),
        new("Open Calculator", Run("calc.exe")),
        new("Open Notepad", Run("notepad.exe")),
        new("Left click", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.Left }),
        new("Right click", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.Right }),
        new("Middle click", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.Middle }),
        new("Scroll up", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.WheelUp }),
        new("Scroll down", new ActionSpec { Type = ActionType.MouseButton, Button = MouseButton.WheelDown }),
    };

    /// <summary>
    /// First-run config. Mirrors a typical setup (mouse side buttons -> Enter / Task View / Task Manager,
    /// wheel button -> Esc). Everything starts DISABLED so nothing is hijacked until the user
    /// re-detects the real input and ticks "Enabled".
    /// </summary>
    public static AppConfig CreateStarterConfig()
    {
        var p = new Profile
        {
            Name = "Default",
            Mappings =
            {
                new Mapping { Input = "Mouse:X1", Action = Keys("Enter"), Enabled = false, Note = "Example - re-detect your mouse button, then enable" },
                new Mapping { Input = "Mouse:X2", Action = Keys("Win+Tab"), Enabled = false, Note = "Task View (Mission Control) - example" },
                new Mapping { Input = "Mouse:Middle", Action = Keys("Ctrl+Shift+Esc"), Enabled = false, Note = "Task Manager - example (blocks middle click!)" },
                new Mapping { Input = "Joy:*:Button 1", Action = Keys("Esc"), Enabled = false, Note = "Wheel button -> Esc - detect your Savu button, then enable" },
                new Mapping { Input = "Joy:*:Button 2", Action = new ActionSpec { Type = ActionType.ShiftHold, Layer = 1 }, Enabled = false, Note = "Hold = shift layer 1 (example)" },
                new Mapping { Input = "Joy:*:Button 3", Layer = 1, Action = Keys("MediaNext"), Enabled = false, Note = "With shift held: next track (example)" },
            },
        };
        var c = new AppConfig { Profiles = { p }, ActiveProfile = p.Name };
        c.Normalize();
        return c;
    }
}
