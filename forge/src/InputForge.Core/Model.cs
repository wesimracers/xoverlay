using System.Text.Json.Serialization;

namespace InputForge.Core;

public enum ActionType
{
    /// <summary>Press a key or combo ("Enter", "Ctrl+Shift+Esc", "MediaNext"). Held while the input is held.</summary>
    SendKeys,
    /// <summary>Type literal text (any characters).</summary>
    TypeText,
    /// <summary>Start a program, open a file, folder or URL.</summary>
    Launch,
    /// <summary>Press a mouse button or scroll the wheel.</summary>
    MouseButton,
    /// <summary>While held, inputs use the mappings of the given shift layer.</summary>
    ShiftHold,
    /// <summary>Each press turns the given shift layer on/off.</summary>
    ShiftToggle,
    /// <summary>Switch to another profile (by name, or "&lt;next&gt;" / "&lt;previous&gt;").</summary>
    SwitchProfile,
    /// <summary>Do nothing (useful together with Block to disable a key/button).</summary>
    None,
}

public sealed class ActionSpec
{
    public ActionType Type { get; set; } = ActionType.SendKeys;
    public string? Keys { get; set; }
    public string? Text { get; set; }
    public string? Path { get; set; }
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public MouseButton? Button { get; set; }
    public int? Layer { get; set; }
    public string? Profile { get; set; }

    public ActionSpec Clone() => (ActionSpec)MemberwiseClone();

    public const string NextProfile = "<next>";
    public const string PreviousProfile = "<previous>";

    public string Describe() => Type switch
    {
        ActionType.SendKeys => "Keys: " + (Keys ?? ""),
        ActionType.TypeText => "Type: \"" + Truncate(Text ?? "", 40) + "\"",
        ActionType.Launch => "Launch: " + (Path ?? "") + (string.IsNullOrWhiteSpace(Arguments) ? "" : " " + Arguments),
        ActionType.MouseButton => "Mouse: " + (Button?.ToString() ?? "?"),
        ActionType.ShiftHold => "Shift layer " + (Layer ?? 1) + " (hold)",
        ActionType.ShiftToggle => "Shift layer " + (Layer ?? 1) + " (toggle)",
        ActionType.SwitchProfile => "Profile: " + (Profile ?? ""),
        ActionType.None => "Do nothing",
        _ => Type.ToString(),
    };

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

public sealed class Mapping
{
    /// <summary>Input text form, see <see cref="InputId"/>.</summary>
    public string Input { get; set; } = "";
    /// <summary>0 = base layer, 1..MaxLayer = shift layers.</summary>
    public int Layer { get; set; }
    public ActionSpec Action { get; set; } = new();
    /// <summary>Stop the original key/mouse event from reaching other apps. Ignored for wheel/controller buttons.</summary>
    public bool Block { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public string? Note { get; set; }

    public Mapping Clone()
    {
        var m = (Mapping)MemberwiseClone();
        m.Action = Action.Clone();
        return m;
    }
}

public sealed class Profile
{
    public string Name { get; set; } = "Default";
    public List<Mapping> Mappings { get; set; } = new();

    public Profile Clone() => new() { Name = Name, Mappings = Mappings.Select(m => m.Clone()).ToList() };
}

public sealed class AppConfig
{
    public const int CurrentVersion = 1;
    public const int MaxLayer = 3;

    public int Version { get; set; } = CurrentVersion;
    public string ActiveProfile { get; set; } = "Default";
    /// <summary>Global hotkey that turns all mappings on/off. Empty = none.</summary>
    public string ToggleHotkey { get; set; } = "Ctrl+Alt+F12";
    public bool StartMinimized { get; set; }
    public bool ShowNotifications { get; set; } = true;
    /// <summary>How often controllers (wheel, button boxes) are read, in milliseconds (1..50).</summary>
    public int JoystickPollMs { get; set; } = 4;
    public List<Profile> Profiles { get; set; } = new();

    [JsonIgnore]
    public Profile? Active => Profiles.FirstOrDefault(p => string.Equals(p.Name, ActiveProfile, StringComparison.OrdinalIgnoreCase));

    public AppConfig Clone()
    {
        var c = (AppConfig)MemberwiseClone();
        c.Profiles = Profiles.Select(p => p.Clone()).ToList();
        return c;
    }

    /// <summary>Repairs nulls, missing/duplicate profiles and out-of-range values so the rest of the app can trust the config.</summary>
    public void Normalize()
    {
        Profiles ??= new List<Profile>();
        Profiles.RemoveAll(p => p is null);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Profiles)
        {
            p.Name = string.IsNullOrWhiteSpace(p.Name) ? "Profile" : p.Name.Trim();
            var baseName = p.Name;
            for (int i = 2; !seen.Add(p.Name); i++) p.Name = $"{baseName} ({i})";
            p.Mappings ??= new List<Mapping>();
            p.Mappings.RemoveAll(m => m is null);
            foreach (var m in p.Mappings)
            {
                m.Input ??= "";
                m.Action ??= new ActionSpec();
                m.Layer = Math.Clamp(m.Layer, 0, MaxLayer);
            }
        }
        if (Profiles.Count == 0) Profiles.Add(new Profile { Name = "Default" });
        if (Active is null) ActiveProfile = Profiles[0].Name;
        ToggleHotkey ??= "";
        JoystickPollMs = Math.Clamp(JoystickPollMs, 1, 50);
    }
}
