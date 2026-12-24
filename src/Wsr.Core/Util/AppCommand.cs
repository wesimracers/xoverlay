namespace Wsr.Core.Util;

/// <summary>Everything a button, the tray, the settings screen or a phone can ask the app to do.</summary>
public enum CommandKind : byte
{
    None,
    // Overlays. Argument: overlay id.
    ToggleOverlay, ToggleAllOverlays, EditLayout, NextLayout,
    // Engineer
    /// <summary>Held: listens while the button is down. The release arrives as <see cref="StopTalking"/>.</summary>
    Talk, StopTalking, Mark, RepeatLast, QuietEngineer, ProveIt,
    /// <summary>A fixed question answered from data at once. Argument: fuel, gap-ahead, gap-behind, position, last-lap, tyres, pit, weather, damage.</summary>
    QuickAsk,
    /// <summary>Agree with what the engineer proposes on the card (pit settings).</summary>
    Confirm, Dismiss,
    // Setup testing
    NextTestStep, BetterThanBefore, SameAsBefore, WorseThanBefore,
    // Chat. RecordReply: each press starts or stops, at most 30 seconds.
    RecordReply, SendReply, ReadChat,
    // Protection
    ProtectionOff, ProtectionOn,
    // App
    OpenSettings, ToggleButtons,
    /// <summary>Saves the last minute for a report. Argument: what looked wrong, for example "relative:12" (overlay and car index); empty from a button.</summary>
    SaveEvidence, StartRecording, StopRecording, Quit,
}

public readonly record struct AppCommand(CommandKind Kind, string Argument = "")
{
    /// <summary>Text form for files, "toggle-overlay:relative". Unknown text gives <see cref="CommandKind.None"/>.</summary>
    public static AppCommand Parse(string text)
    {
        var split = text.IndexOf(':', StringComparison.Ordinal);
        var name = (split < 0 ? text : text[..split]).Replace("-", "", StringComparison.Ordinal);
        return Enum.TryParse<CommandKind>(name, ignoreCase: true, out var kind) && !char.IsDigit(name.FirstOrDefault())
            ? new AppCommand(kind, split < 0 ? "" : text[(split + 1)..])
            : default;
    }

    public override string ToString()
    {
        var name = new System.Text.StringBuilder();
        foreach (var letter in Kind.ToString())
        {
            if (char.IsUpper(letter) && name.Length > 0) name.Append('-');
            name.Append(char.ToLowerInvariant(letter));
        }
        return Argument.Length == 0 ? name.ToString() : $"{name}:{Argument}";
    }
}
