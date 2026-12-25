using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <summary>The button that he holds to talk with his engineer. It is one line of the button table like all others, so the page of the engineer and the page Buttons show the same.</summary>
public static class TalkButton
{
    /// <summary>The line that works, null when there is none.</summary>
    public static Mapping? Of(ButtonSettings settings) => Lines(settings).FirstOrDefault(line => line is { On: true, Input.Length: > 0 } && IsTalk(line));

    /// <summary>What this button does already, in any profile. Empty = nothing, or it is the one to talk with.</summary>
    public static string TakenFor(ButtonSettings settings, string input, IEnumerable<AppJob> jobs) =>
        Others(settings, input).Select(line => ButtonWords.Does(line.Action, jobs)).FirstOrDefault() ?? "";

    /// <summary>Why it cannot be this one, null = it can.</summary>
    public static string? Problem(ButtonSettings settings, string input) => ButtonCheck.Problem(LineFor(input), settings, always: true);

    /// <summary>From now on it is this one, instead of the one he had. Whatever else it did is switched off and stays in the table.</summary>
    public static void Set(ButtonSettings settings, string input)
    {
        foreach (var other in Others(settings, input).ToList()) other.On = false;
        if (Of(settings) is { } line) (line.Input, line.When, line.Layer) = (input, Trigger.Press, 0);
        else settings.Always.Add(LineFor(input));
    }

    private static Mapping LineFor(string input) => new() { Input = input, Action = new ButtonAction { Kind = ActionKind.App, Command = new AppCommand(CommandKind.Talk).ToString() } };

    private static IEnumerable<Mapping> Lines(ButtonSettings settings) => settings.On ? settings.Always.Concat(settings.Profiles.SelectMany(profile => profile.Mappings)) : settings.Always;

    /// <summary>A long press or a second job of the same button would come in between as well: he holds it while he talks.</summary>
    private static IEnumerable<Mapping> Others(ButtonSettings settings, string input) =>
        settings.Always.Concat(settings.Profiles.SelectMany(profile => profile.Mappings)).Where(line => line.On && line.Layer == 0 && !IsTalk(line) && line.Input.Equals(input, StringComparison.OrdinalIgnoreCase));

    private static bool IsTalk(Mapping line) => line.Action.Kind == ActionKind.App && AppCommand.Parse(line.Action.Command).Kind == CommandKind.Talk;
}
