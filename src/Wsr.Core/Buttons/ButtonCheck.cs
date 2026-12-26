using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <summary>Says in plain words why a line of the button table cannot work yet.</summary>
public static class ButtonCheck
{
    /// <summary>See <see cref="ButtonAction.Asks"/>.</summary>
    private const string Asks = "Waits for your yes: it came with a backup.";

    /// <summary>So many lines wait for his yes.</summary>
    public static int Waiting(ButtonSettings settings) => settings.Always.Concat(settings.Profiles.SelectMany(static profile => profile.Mappings)).Count(static line => line is { On: true, Action: { Kind: ActionKind.Launch, Asks: true } });

    /// <summary>Null = all is well.</summary>
    /// <param name="always">The line is one of <see cref="ButtonSettings.Always"/>.</param>
    public static string? Problem(Mapping mapping, ButtonSettings settings, bool always = false)
    {
        if (!InputId.TryParse(mapping.Input, out var input)) return "Press the button again: this one cannot be read.";
        if (mapping.When is Trigger.LongPress or Trigger.DoublePress && input.IsNotch) return $"A mouse wheel cannot be {(mapping.When == Trigger.LongPress ? "held down" : "pressed twice")}.";
        if (always && input == InputId.Key(0x7B)) return "Windows keeps F12 for itself. Add Ctrl, Shift or Alt.";
        var action = mapping.Action;
        switch (action.Kind)
        {
            case ActionKind.SendKeys when action.Keys.Length == 0: return "Choose the key.";
            case ActionKind.SendKeys when Chord.Parse(action.Keys) is null: return "This key is unknown. Record it again.";
            case ActionKind.SendKeys when (always || input.Mods != KeyMods.None) && InputId.TryParse($"Key:{action.Keys}", out var sent) && sent == input: return "This would press itself again and again.";
            case ActionKind.TypeText when action.Text.Length == 0: return "Write the text.";
            case ActionKind.Launch when string.IsNullOrWhiteSpace(action.Path): return "Choose a program, a file or a web page.";
            case ActionKind.Launch when action.Asks: return Asks;
            case ActionKind.ShiftHold when input.IsNotch: return "A mouse wheel cannot be held down. Let it switch instead.";
            case ActionKind.ShiftHold or ActionKind.ShiftToggle when action.Layer is < 1 or > ButtonSettings.MaxLayer: return "Choose the layer again.";
            case ActionKind.SwitchProfile when action.Profile is not (ButtonAction.NextProfile or ButtonAction.PreviousProfile) && !settings.Profiles.Exists(profile => profile.Name == action.Profile): return "Choose the profile.";
            case ActionKind.App when AppCommand.Parse(action.Command).Kind == CommandKind.None: return "Choose what the app should do.";
            case ActionKind.App when input.IsNotch && AppCommand.Parse(action.Command).Holds: return "A mouse wheel cannot be held down. Take a button for this.";
        }
        return mapping.Layer is < 0 or > ButtonSettings.MaxLayer ? "Choose the layer again." : null;
    }

    /// <summary>A line that works everywhere rests while this profile is in use, because the profile has another job for its button.</summary>
    public static bool IsReplaced(Mapping always, ButtonProfile profile, ButtonSettings settings) =>
        InputId.TryParse(always.Input, out var input) && profile.Mappings.Exists(line => line.On && line.Layer == 0 && InputId.TryParse(line.Input, out var own)
            && (own == input || own == input with { Device = InputId.AnyDevice }) && Problem(line, settings) is null);

    /// <summary>Another line above already has this button in the same layer and moment. Only the first one works.</summary>
    public static bool IsDouble(IReadOnlyList<Mapping> lines, Mapping mapping)
    {
        foreach (var other in lines)
        {
            if (ReferenceEquals(other, mapping)) return false;
            if (other.On && mapping.On && other.Layer == mapping.Layer && other.When == mapping.When && other.Input.Equals(mapping.Input, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
