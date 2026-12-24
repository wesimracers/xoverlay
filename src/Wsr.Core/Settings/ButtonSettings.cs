using Wsr.Core.Buttons;

namespace Wsr.Core.Settings;

public sealed class ButtonSettings
{
    public const int MaxLayer = 3;

    public bool On = true;
    public string ActiveProfile = "Default";
    public List<ButtonProfile> Profiles = [new()];
    /// <summary>Switches all mappings on or off, from anywhere.</summary>
    public string ToggleHotkey = "Ctrl+Alt+F12";
    /// <summary>How long a turn of a knob or a wheel click holds a key, in milliseconds. Games miss shorter ones.</summary>
    public int TapMilliseconds = 60;
}
