namespace Wsr.Core.Util;

/// <summary>Everything a button, the tray, the settings screen or a phone can ask the app to do.</summary>
public enum CommandKind : byte
{
    None,
    // Overlays. Argument: overlay id.
    ToggleOverlay, ToggleAllOverlays, EditLayout, NextLayout,
    // Engineer
    /// <summary>Held: listens while the button is down. The release arrives as the same command with <see cref="AppCommand.Released"/>.</summary>
    Talk, Mark, RepeatLast, QuietEngineer, ProveIt,
    /// <summary>A fixed question answered from data at once. Argument: fuel, gap-ahead, gap-behind, position, last-lap, tyres, pit, weather, damage.</summary>
    QuickAsk,
    /// <summary>Agree with what the engineer proposes on the card (pit settings).</summary>
    Confirm, Dismiss,
    // Setup testing
    NextTestStep, BetterThanBefore, SameAsBefore, WorseThanBefore,
    // Chat
    RecordReply, SendReply, ReadChat,
    /// <summary>Stops reading aloud at once and for ten minutes.</summary>
    SilenceChat,
    // Protection
    ProtectionOff, ProtectionOn,
    // App
    OpenSettings, ToggleButtons, SaveEvidence, StartRecording, StopRecording, Quit,
}

/// <param name="Released">The button of a held command was let go.</param>
public readonly record struct AppCommand(CommandKind Kind, string Argument = "", bool Released = false)
{
    /// <summary>Lasts as long as the button is down: comes once when pressed and once more with <see cref="Released"/>. All others come once.</summary>
    public bool Holds => Kind is CommandKind.Talk or CommandKind.RecordReply;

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
