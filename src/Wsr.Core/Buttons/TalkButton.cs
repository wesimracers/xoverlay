using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <summary>The button that he holds to talk with his engineer, or that of another job which a card explains. It is one line of the button table like all others, so the page of the engineer and the page Buttons show the same.</summary>
public static class TalkButton
{
    /// <summary>The line that works, null when there is none.</summary>
    /// <param name="profile">The one in use. Empty = nobody knows, then each of them counts.</param>
    /// <param name="job">Which one it is about.</param>
    public static Mapping? Of(ButtonSettings settings, string profile = "", CommandKind job = CommandKind.Talk) => Lines(settings, profile).FirstOrDefault(line => line is { On: true, Input.Length: > 0 } && Does(line, job));

    /// <summary>What this button does already, in any profile. Empty = nothing, or it is the one to talk with.</summary>
    public static string TakenFor(ButtonSettings settings, string input, IEnumerable<AppJob> jobs, CommandKind job = CommandKind.Talk) =>
        Others(settings, input, job).Select(line => ButtonWords.Does(line.Action, jobs)).FirstOrDefault() ?? "";

    /// <summary>Why it cannot be this one, null = it can.</summary>
    public static string? Problem(ButtonSettings settings, string input, CommandKind job = CommandKind.Talk) => ButtonCheck.Problem(LineFor(input, job), settings, always: true);

    /// <summary>From now on it is this one, instead of the one he had. Whatever else it did is switched off and stays in the table.</summary>
    /// <param name="profile">See <see cref="Of"/>.</param>
    public static void Set(ButtonSettings settings, string input, string profile = "", CommandKind job = CommandKind.Talk)
    {
        foreach (var other in Others(settings, input, job).ToList()) other.On = false;
        if (Of(settings, profile, job) is { } line) (line.Input, line.When, line.Layer) = (input, Trigger.Press, 0);
        else settings.Always.Add(LineFor(input, job));
    }

    private static Mapping LineFor(string input, CommandKind job) => new() { Input = input, Action = new ButtonAction { Kind = ActionKind.App, Command = new AppCommand(job).ToString() } };

    private static IEnumerable<Mapping> Lines(ButtonSettings settings, string profile) =>
        settings.On ? settings.Always.Concat(settings.Profiles.Where(each => profile.Length == 0 || each.Name == profile).SelectMany(each => each.Mappings)) : settings.Always;

    /// <summary>A long press or a second job of the same button would come in between as well: he holds it while he talks.</summary>
    private static IEnumerable<Mapping> Others(ButtonSettings settings, string input, CommandKind job) =>
        settings.Always.Concat(settings.Profiles.SelectMany(profile => profile.Mappings)).Where(line => line.On && line.Layer == 0 && !Does(line, job) && line.Input.Equals(input, StringComparison.OrdinalIgnoreCase));

    private static bool Does(Mapping line, CommandKind job) => line.Action.Kind == ActionKind.App && AppCommand.Parse(line.Action.Command).Kind == job;
}
