using Wsr.Core.Model;

namespace Wsr.Core.Util;

/// <summary>Everything a button, the tray or the settings screen can ask the app to do.</summary>
public enum CommandKind : byte
{
    None,
    // Overlays
    /// <summary>Shows or hides one for now, also when it is off in the settings. Never stored, forgotten when the session or the layout changes. Argument: overlay id.</summary>
    ToggleOverlay, ToggleAllOverlays,
    /// <summary>Starts or ends moving the overlays on the screen. Argument: <see cref="AppCommand.PlacesOf"/>, or empty for those in use.</summary>
    EditLayout,
    /// <summary>Argument: name of the layout, "&lt;next&gt;", or empty for the automatic choice.</summary>
    SwitchLayout,
    // Engineer
    /// <summary>Held: listens while the button is down. The release arrives as the same command with <see cref="AppCommand.Released"/>.</summary>
    Talk, Mark, RepeatLast, QuietEngineer, ProveIt,
    /// <summary>A fixed question answered from data at once. Argument: update (place, gaps and stop, one after the other), fuel, gap-ahead, gap-behind, position, last-lap, tyres, pit, weather, damage, losing-time, target, what-was-that, what-did-i-miss. "drink" is an order: he says when there is time for it.</summary>
    QuickAsk,
    /// <summary>Agree with what the engineer proposes on the card (pit settings).</summary>
    Confirm, Dismiss,
    // Setup testing
    NextTestStep, BetterThanBefore, SameAsBefore, WorseThanBefore,
    // Chat. RecordReply: each press starts or stops, at most 30 seconds.
    RecordReply, SendReply, ReadChat,
    /// <summary>Stops reading aloud at once and for ten minutes.</summary>
    SilenceChat,
    // Protection
    ProtectionOff, ProtectionOn,
    // App
    OpenSettings, ToggleButtons,
    /// <summary>The ticks before a braking point, see <see cref="Settings.TargetSettings.Sound"/>.</summary>
    ToggleBrakingSound,
    /// <summary>Saves the last minute for a report. Argument: what looked wrong, for example "relative:12" (overlay and car index); empty from a button.</summary>
    SaveEvidence, StartRecording, StopRecording, Quit,
    /// <summary>Ends and starts again at once, for a change that needs it. Does nothing while a game runs.</summary>
    StartAgain,
    /// <summary>Argument: <see cref="Scripts.ScriptEntry.Id"/>.</summary>
    RunScript,
    /// <summary>Saves the film of the last seconds, see <see cref="Settings.ClipSettings"/>. Argument: what has happened, for the name of the file; then nobody has pressed anything, and nothing is said when there is no film.</summary>
    SaveClip,
    /// <summary>Everything for his stream, see <see cref="Chat.StreamDesk"/>.</summary>
    StartStream,
}

/// <param name="Released">The button of a held command was let go.</param>
public readonly record struct AppCommand(CommandKind Kind, string Argument = "", bool Released = false)
{
    /// <summary>A layout as it is in this game, whichever game runs. None = in the one that runs.</summary>
    /// <param name="layout">Its name, empty = the normal one.</param>
    public static string PlacesOf(Sim game, string layout = "") => $"<{game}>{layout}";

    /// <summary>The way back.</summary>
    public static (Sim Game, string Layout) PlacesIn(string argument)
    {
        var end = argument.IndexOf('>', StringComparison.Ordinal);
        return end > 0 && Enum.TryParse<Sim>(argument[1..end], out var game) ? (game, argument[(end + 1)..]) : (Sim.None, argument);
    }

    /// <summary>Lasts as long as the button is down: comes once when pressed and once more with <see cref="Released"/>. All others come once.</summary>
    public bool Holds => Kind is CommandKind.Talk or CommandKind.RecordReply;

    /// <summary>Does nothing while the chat is off.</summary>
    public bool IsForChat => Kind is CommandKind.RecordReply or CommandKind.SendReply or CommandKind.ReadChat or CommandKind.SilenceChat;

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
