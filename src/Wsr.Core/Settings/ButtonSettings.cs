using Wsr.Core.Buttons;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

public sealed class ButtonSettings
{
    public const int MaxLayer = 3;

    public bool On = true;
    public string ActiveProfile = "Default";
    public List<ButtonProfile> Profiles = [new()];
    public List<InputDevice> Devices = [];
    /// <summary>Work in every profile and layer and also while the mappings are switched off: talk, confirm, show and hide, protection off. A line of the active profile for the same input wins.</summary>
    public List<Mapping> Always = [Key("Ctrl+Alt+F12", "toggle-buttons"), Key("Ctrl+Alt+F9", "record-reply"), Key("Ctrl+Alt+F10", "read-chat"), Key("Ctrl+Alt+F11", "send-reply")];

    private static Mapping Key(string keys, string command) => new() { Input = "Key:" + keys, Action = new() { Kind = ActionKind.App, Command = command } };

    /// <summary>How long a turn of a knob or a wheel click holds a key, in milliseconds. Games miss shorter ones.</summary>
    public int TapMilliseconds = 60;
    /// <summary>A button held for so many milliseconds does its long job.</summary>
    public int LongPressMilliseconds = 500;

    /// <summary>One of these jobs is on a button, in whatever profile.</summary>
    public bool Has(params CommandKind[] jobs) => (On ? Always.Concat(Profiles.SelectMany(profile => profile.Mappings)) : Always)
        .Any(line => line is { On: true, Input.Length: > 0, Action.Kind: ActionKind.App } && Array.IndexOf(jobs, AppCommand.Parse(line.Action.Command).Kind) >= 0);
}
