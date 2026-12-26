using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <summary>Something inside this app that a button can do.</summary>
public readonly record struct AppJob(AppCommand Command, string Group, string Title);

/// <summary>Buttons, keys and actions in plain words.</summary>
public static class ButtonWords
{
    private static readonly (string Id, string Title)[] Questions =
        [("update", "how am I doing?"), ("fuel", "fuel"), ("gap-ahead", "gap ahead"), ("gap-behind", "gap behind"), ("position", "position"), ("last-lap", "last lap"), ("tyres", "tyres"), ("pit", "next stop"), ("weather", "weather"), ("damage", "damage"),
        ("losing-time", "where am I losing time?"), ("target", "target lap"), ("what-was-that", "what was that?"), ("what-did-i-miss", "what did I miss?")];

    /// <summary>What a question or an order is about: "gap ahead" for "gap-ahead". A topic without words of its own keeps its name.</summary>
    public static string TopicOf(string id)
    {
        foreach (var (known, title) in Questions)
            if (known == id) return title;
        return id;
    }

    /// <summary>"Button 8", "Hat up", "Ctrl + F5", "Side button back".</summary>
    public static string NameOf(InputId input) => input.Kind switch
    {
        InputKind.Controller when input.Code < InputId.FirstHat => $"Button {input.Code}",
        InputKind.Controller => (input.Code - InputId.FirstHat) switch { < 4 and var direction => $"Hat {DirectionOf(direction)}", var code => $"Hat {(code / 4) + 1} {DirectionOf(code)}" },
        InputKind.Mouse => (MouseButton)input.Code switch
        {
            MouseButton.Left => "Left button", MouseButton.Right => "Right button", MouseButton.Middle => "Middle button", MouseButton.X1 => "Side button back", MouseButton.X2 => "Side button forward",
            MouseButton.WheelUp => "Wheel up", MouseButton.WheelDown => "Wheel down", MouseButton.WheelLeft => "Wheel left", _ => "Wheel right",
        },
        _ => KeysOf(input.ToString()[4..]),
    };

    private static string DirectionOf(int code) => (code % 4) switch { 0 => "up", 1 => "right", 2 => "down", _ => "left" };

    /// <summary>What the button belongs to: "Left box", "Keyboard", "Mouse".</summary>
    public static string PlaceOf(InputId input, IEnumerable<InputDevice> devices) => input.Kind switch
    {
        InputKind.Key => "Keyboard",
        InputKind.Mouse => "Mouse",
        _ => input.Device == InputId.AnyDevice ? "Any controller" : devices.FirstOrDefault(device => device.Id == input.Device)?.Name ?? input.Device,
    };

    /// <summary>"Ctrl + Alt + 1". Empty stays empty.</summary>
    public static string KeysOf(string keys) => Chord.Parse(keys) is { } chord ? string.Join(" + ", chord.Down.Select(key => Keys.TitleOf(key))) : keys;

    /// <summary>What the action does, as a short label.</summary>
    public static string Does(ButtonAction action, IEnumerable<AppJob> jobs)
    {
        switch (action.Kind)
        {
            case ActionKind.SendKeys: return KeysOf(action.Keys);
            case ActionKind.TypeText: return $"Type \"{(action.Text.Length > 40 ? action.Text[..39] + "\u2026" : action.Text)}\"{(action.Enter ? " and Enter" : "")}";
            case ActionKind.Launch: return Opens(action.Path.Trim().Trim('"'));
            case ActionKind.MouseButton:
                return action.Button switch
                {
                    MouseButton.Left => "Left click", MouseButton.Right => "Right click", MouseButton.Middle => "Middle click", MouseButton.X1 => "Side click back", MouseButton.X2 => "Side click forward",
                    MouseButton.WheelUp => "Scroll up", MouseButton.WheelDown => "Scroll down", MouseButton.WheelLeft => "Scroll left", _ => "Scroll right",
                };
            case ActionKind.ShiftHold: return $"Second jobs while held{LayerOf(action)}";
            case ActionKind.ShiftToggle: return $"Second jobs on or off{LayerOf(action)}";
            case ActionKind.SwitchProfile: return action.Profile switch { ButtonAction.NextProfile => "Next profile", ButtonAction.PreviousProfile => "Previous profile", _ => $"Profile {action.Profile}" };
            case ActionKind.App:
                var command = AppCommand.Parse(action.Command);
                return jobs.FirstOrDefault(job => job.Command == command).Title ?? action.Command;
            default: return "Nothing";
        }
    }

    /// <summary>All of it, for whoever has to say yes to it.</summary>
    public static string InFull(ButtonAction action) => action.Kind switch
    {
        ActionKind.Launch => $"opens {action.Path}{(action.Arguments.Length > 0 ? $" {action.Arguments}" : "")}{(action.Folder.Length > 0 ? $", in the folder {action.Folder}" : "")}",
        ActionKind.TypeText => $"types \"{action.Text}\"{(action.Enter ? " and presses Enter" : "")}",
        _ => $"presses {KeysOf(action.Keys)}",
    };

    /// <summary>Most drivers only ever have one layer and need not know about others.</summary>
    private static string LayerOf(ButtonAction action) => action.Layer > 1 ? $" (number {action.Layer})" : "";

    /// <summary>The game runs with rights that keep our keys out, and Windows does not say so. The driver would look for the fault for hours.</summary>
    /// <param name="protectedByWindows">Not the rights, but the protection of Windows against keys that no real keyboard sends.</param>
    public static string KeysDoNotArrive(string game, bool protectedByWindows) => protectedByWindows
        ? $"{game} only accepts keys from a real keyboard. Windows protects it, so your buttons cannot press keys in this game. Set your wheel buttons in the game itself. Buttons for this app keep working."
        : $"{game} runs as administrator, so the keys of your buttons do not reach it. Close the game. Right-click its shortcut and its program file, choose Properties, then Compatibility, and untick \"Run this program as an administrator\". Do the same for Steam. Buttons for this app keep working.";

    private static string Opens(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var link) && link.Scheme is "http" or "https") return $"Open {link.Host}";
        path = path.TrimEnd('\\', '/');
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 && name[dot..].ToUpperInvariant() is ".EXE" or ".LNK" or ".BAT" or ".CMD" ? $"Start {name[..dot]}" : $"Open {name}";
    }

    /// <summary>Everything this app can do on a button.</summary>
    /// <param name="overlays">Id and title of every overlay.</param>
    /// <param name="layouts">Names of the driver's own layouts.</param>
    /// <param name="scripts">Id and name of his scripts and programs.</param>
    // public static IReadOnlyList<AppJob> Jobs(IEnumerable<(string Id, string Title)> overlays, IEnumerable<string> layouts)  // 261226-110601 CLA
    public static IReadOnlyList<AppJob> Jobs(IEnumerable<(string Id, string Title)> overlays, IEnumerable<string> layouts, IEnumerable<(string Id, string Name)>? scripts = null)  // 261226-110601 CLA
    {
        // const string engineer = "Engineer", screen = "Overlays", chat = "Chat", tests = "Setup tests", target = "Target lap", app = "This app";  // 261226-174142 CLA
        const string engineer = "Engineer", screen = "Overlays", chat = "Chat", tests = "Setup tests", target = "Braking points", app = "This app";  // 261226-174142 CLA
        return
        [
            new(new(CommandKind.Talk), engineer, "Talk to the engineer"),
            new(new(CommandKind.Confirm), engineer, "Confirm"),
            new(new(CommandKind.Dismiss), engineer, "No, leave it"),
            new(new(CommandKind.RepeatLast), engineer, "Say it again"),
            new(new(CommandKind.ProveIt), engineer, "Why? Show the numbers"),
            new(new(CommandKind.QuietEngineer), engineer, "Engineer, be quiet"),
            new(new(CommandKind.Mark), engineer, "Mark this moment"),
            .. Questions.Select(question => new AppJob(new(CommandKind.QuickAsk, question.Id), engineer, $"Ask: {question.Title}")),
            new(new(CommandKind.QuickAsk, "drink"), engineer, "Tell me when I can drink"),
            new(new(CommandKind.ToggleAllOverlays), screen, "Show or hide all overlays"),
            .. overlays.Select(overlay => new AppJob(new(CommandKind.ToggleOverlay, overlay.Id), screen, $"Show or hide {overlay.Title}")),
            new(new(CommandKind.EditLayout), screen, "Move overlays"),
            new(new(CommandKind.SwitchLayout, "<next>"), screen, "Next layout"),
            new(new(CommandKind.SwitchLayout), screen, "Automatic layout"),
            .. layouts.Select(name => new AppJob(new(CommandKind.SwitchLayout, name), screen, $"Layout {name}")),
            new(new(CommandKind.ReadChat), chat, "Read chat aloud"),
            new(new(CommandKind.SilenceChat), chat, "Stop reading chat"),
            new(new(CommandKind.RecordReply), chat, "Speak a chat reply"),
            new(new(CommandKind.SendReply), chat, "Send the chat reply"),
            new(new(CommandKind.NextTestStep), tests, "Next test step"),
            new(new(CommandKind.BetterThanBefore), tests, "Feels better"),
            new(new(CommandKind.SameAsBefore), tests, "Feels the same"),
            new(new(CommandKind.WorseThanBefore), tests, "Feels worse"),
            new(new(CommandKind.ToggleBrakingSound), target, "Braking sound on or off"),
            new(new(CommandKind.ToggleButtons), app, "Buttons on or off"),
            new(new(CommandKind.ProtectionOff), app, "Quiet while racing off"),
            new(new(CommandKind.ProtectionOn), app, "Quiet while racing on"),
            new(new(CommandKind.SaveClip), app, "Save a clip of the last seconds"),
            new(new(CommandKind.StartStream), app, "Start my stream"),
            // new(new(CommandKind.SaveEvidence), app, "Save the last minute"),  // 261226-110601 CLA
            new(new(CommandKind.SaveEvidence), app, "Save the last minute for a report"),  // 261226-110601 CLA
            new(new(CommandKind.StartRecording), app, "Start recording"),
            new(new(CommandKind.StopRecording), app, "Stop recording"),
            new(new(CommandKind.OpenSettings), app, "Open this window"),
            new(new(CommandKind.Quit), app, "Close wesimracers"),
            new(new(CommandKind.StartAgain), app, "Start wesimracers again"),
            .. (scripts ?? []).Select(script => new AppJob(new(CommandKind.RunScript, script.Id), "Scripts", $"Run {script.Name}")),
        ];
    }
}
