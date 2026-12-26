using Wsr.Core.Backup;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <summary>Says in plain words why a line of the button table cannot work yet.</summary>
public static class ButtonCheck
{
    /// <summary>See <see cref="ButtonAction.Asks"/>.</summary>
    private const string Asks = "Waits for your yes: it came with a backup.";

    public static IEnumerable<Mapping> Lines(ButtonSettings settings) => settings.Always.Concat(settings.Profiles.SelectMany(static profile => profile.Mappings));

    /// <summary>With it somebody could start a program on this PC: directly, or with the key of Windows and some words.</summary>
    public static bool CanStart(ButtonAction action) => action.Kind is ActionKind.Launch or ActionKind.TypeText || (action.Kind == ActionKind.SendKeys && Chord.Parse(action.Keys) is { } keys && Array.Exists(keys.Down, static key => Keys.ModOf(key) == KeyMods.Win));

    /// <summary>The lines that wait for his yes.</summary>
    public static IEnumerable<Mapping> Waiting(ButtonSettings settings) => Lines(settings).Where(static line => line.Action.Asks && CanStart(line.Action));

    /// <summary>The same in a sentence. Empty when none waits.</summary>
    public static string Waits(ButtonSettings settings) => Waiting(settings).Count() switch { 0 => "", 1 => "One button came with your backup and waits for your yes.", var count => $"{count} buttons came with your backup and wait for your yes." };

    /// <summary>These files have come out of a backup, and a button starts one of them, or a program beside them: it waits for his yes again.</summary>
    /// <returns>False when no button does.</returns>
    public static bool AskAgain(ButtonSettings settings, IReadOnlyList<string> files)
    {
        var isNew = false;
        foreach (var action in Lines(settings).Select(static line => line.Action).Where(static action => action is { Kind: ActionKind.Launch, Asks: false } && Path.IsPathFullyQualified(action.Path)))
            if (Path.GetDirectoryName(action.Path) is { } home && files.Any(file => BackupList.IsWithin(file, home))) action.Asks = isNew = true;
        return isNew;
    }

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
            case ActionKind.ShiftHold when input.IsNotch: return "A mouse wheel cannot be held down. Let it switch instead.";
            case ActionKind.ShiftHold or ActionKind.ShiftToggle when action.Layer is < 1 or > ButtonSettings.MaxLayer: return "Choose the layer again.";
            case ActionKind.SwitchProfile when action.Profile is not (ButtonAction.NextProfile or ButtonAction.PreviousProfile) && !settings.Profiles.Exists(profile => profile.Name == action.Profile): return "Choose the profile.";
            case ActionKind.App when AppCommand.Parse(action.Command).Kind == CommandKind.None: return "Choose what the app should do.";
            case ActionKind.App when input.IsNotch && AppCommand.Parse(action.Command).Holds: return "A mouse wheel cannot be held down. Take a button for this.";
        }
        // return mapping.Layer is < 0 or > ButtonSettings.MaxLayer ? "Choose the layer again." : null;  // 261226-140050 CLA
        return mapping.Layer is < 0 or > ButtonSettings.MaxLayer ? "Choose the layer again." : action.Asks && CanStart(action) ? Asks : null;  // 261226-140050 CLA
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
