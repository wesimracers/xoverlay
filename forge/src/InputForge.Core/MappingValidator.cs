namespace InputForge.Core;

public static class MappingValidator
{
    /// <summary>Returns null when the mapping is usable, else a human-readable reason.</summary>
    public static string? Validate(Mapping m, AppConfig? config = null)
    {
        if (m is null) return "Mapping is empty.";
        if (!InputId.TryParse(m.Input, out var input)) return $"Invalid input '{m.Input}'.";
        if (m.Layer < 0 || m.Layer > AppConfig.MaxLayer) return $"Layer must be 0..{AppConfig.MaxLayer}.";
        var a = m.Action;
        if (a is null) return "No action.";
        switch (a.Type)
        {
            case ActionType.SendKeys:
                if (!KeyNames.TryParseCombo(a.Keys, out _, out var err)) return err;
                break;
            case ActionType.TypeText:
                if (string.IsNullOrEmpty(a.Text)) return "Text to type is empty.";
                break;
            case ActionType.Launch:
                if (string.IsNullOrWhiteSpace(a.Path)) return "Program/URL path is empty.";
                break;
            case ActionType.MouseButton:
                if (a.Button is null || !Enum.IsDefined(a.Button.Value)) return "No mouse button selected.";
                break;
            case ActionType.ShiftHold:
            case ActionType.ShiftToggle:
                if (a.Layer is null || a.Layer < 1 || a.Layer > AppConfig.MaxLayer) return $"Shift layer must be 1..{AppConfig.MaxLayer}.";
                if (input.IsTap && a.Type == ActionType.ShiftHold) return "Mouse wheel notches cannot be held; use Shift toggle instead.";
                break;
            case ActionType.SwitchProfile:
                if (string.IsNullOrWhiteSpace(a.Profile)) return "No profile selected.";
                if (config is not null && a.Profile != ActionSpec.NextProfile && a.Profile != ActionSpec.PreviousProfile
                    && !config.Profiles.Any(p => string.Equals(p.Name, a.Profile, StringComparison.OrdinalIgnoreCase)))
                    return $"Profile '{a.Profile}' does not exist.";
                break;
            case ActionType.None:
                break;
            default:
                return $"Unknown action type '{a.Type}'.";
        }
        return null;
    }
}
