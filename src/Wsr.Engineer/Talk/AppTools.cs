using System.Text;
using System.Text.Json;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>The program itself, for a driver who says what he would like to be different in it. Any thread.</summary>
public interface IAppHands
{
    /// <summary>The settings that these words are about, the best first. When there are none: the places where settings are.</summary>
    Task<(IReadOnlyList<PageSetting> Found, string Places)> FindAsync(string words, CancellationToken stop);

    /// <summary>Everything that can be set, one line for each, for somebody who cannot ask.</summary>
    Task<string> ListAsync(CancellationToken stop);

    Task<PageChange> SetAsync(string id, string value, CancellationToken stop);

    /// <summary>Gives the workshop his wish.</summary>
    /// <param name="wish">As an AI has written it down, <paramref name="said"/> what he has said himself just before.</param>
    /// <returns>Why it cannot take it now. Empty = the work has begun.</returns>
    Task<string> OrderAsync(string wish, string said, CancellationToken stop);

    /// <summary>Writes down what he shall know in every talk, see <see cref="Core.Knowledge.DriverBook"/>.</summary>
    /// <param name="instead">The line that it replaces. Without a note that line goes.</param>
    /// <returns>Why it was not done. Empty = it stands there.</returns>
    Task<string> RememberAsync(string note, string instead, CancellationToken stop);
}

/// <summary>
/// What a brain can do with the program when the driver asks for it: change a setting, which is done at once and taken back as easily, write down what it shall know
/// from now on, or hand his wish to the workshop, where an AI changes the source. Settings that cost money, send something away or delete are his alone, see <see cref="Hands"/>.
/// </summary>
public static class AppTools
{
    public const string Find = "find_setting", Change = "change_setting", Repair = "change_program", Remember = "remember";
    private const int MostFound = 14, LongestLine = 420;

    /// <summary>The two for settings. The workshop has them too: what a switch can do needs no new program.</summary>
    public static IReadOnlyList<ToolSpec> Settings { get; } =
    [
        new(Find, "Looks for settings of this program: overlays with their columns, rows, sizes and colours, units, warnings, how the engineer talks. Gives their names, what they are set to and what they can be.",
            JsonElement.Parse("""{"type":"object","properties":{"words":{"type":"string","description":"A few English words for what it is about, for example: relative cars ahead."}},"required":["words"],"additionalProperties":false}""")),
        new(Change, "Changes one setting at once and saves it. Only when the driver has asked for it.",
            JsonElement.Parse("""{"type":"object","properties":{"setting":{"type":"string","description":"Its whole name, letter by letter as find_setting gave it."},"value":{"type":"string","description":"on or off, a number, or one of the values it can have."}},"required":["setting","value"],"additionalProperties":false}""")),
    ];

    private static readonly ToolSpec Workshop = new(Repair,
        "Lets an AI change the program itself: something in it is wrong, or he wants something that no setting can do. It takes some minutes and can cost him about half a dollar, and the program starts again with the change when he is out of the car. Only when he wants it changed.",
        JsonElement.Parse("""{"type":"object","properties":{"wish":{"type":"string","description":"His whole wish in his own language and words: which overlay or call it is about, what he sees, and what it should be."}},"required":["wish"],"additionalProperties":false}"""));

    private static readonly ToolSpec Notes = new(Remember, "Writes one thing down that you shall know in every talk from now on, and it stands in his_notes then: how he drives, what he likes, what you shall leave out. Only when he wants you to remember it, or to forget it.",
        JsonElement.Parse("""{"type":"object","properties":{"note":{"type":"string","description":"One short sentence in his language that still says it in a month, as he would say it: I like a calm rear. Empty = the other line goes."},"instead_of":{"type":"string","description":"The line of his_notes that it replaces, letter by letter. Empty = it is a new one."}},"required":["note","instead_of"],"additionalProperties":false}"""));

    public static bool Owns(string tool) => tool is Find or Change or Repair or Remember;

    /// <summary>The same knowledge, and hands for the program beside it.</summary>
    public static Knowledge With(this Knowledge knows, IAppHands hands)
    {
        // Every change has a name of its own: with two of them in one answer "now" would be the number of the other one.
        var changes = 0;
        return knows with
        {
            LookUps = [.. knows.LookUps, .. Settings, Workshop, Notes], HasHands = true,
            LookUpAsync = (call, race, rules, stop) => Owns(call.Name) ? AnswerAsync(call, hands, new FactSheet(rules.Units, rules.Names).Block(call.Name is Change or Remember ? $"program_{++changes}" : "program"), stop)
                : knows.LookUpAsync(call, race, rules, stop),
        };
    }

    private static async Task<FactSheet> AnswerAsync(ToolCall call, IAppHands hands, FactSheet sheet, CancellationToken stop)
    {
        try
        {
            if (call.Name == Remember)
            {
                var because = await hands.RememberAsync(Given(call, "note"), Given(call, "instead_of"), stop).ConfigureAwait(false);
                return because.Length > 0 ? sheet.Read("not_done", because, LongestLine) : sheet.Word("done", "yes");
            }
            if (call.Name != Repair) return await SettingAsync(call, hands, sheet, stop).ConfigureAwait(false);
            var why = Given(call, "wish").Trim() is { Length: > 5 } wish ? await hands.OrderAsync(wish, Given(call, "said"), stop).ConfigureAwait(false) : "The wish is missing.";
            return why.Length > 0 ? sheet.Read("not_done", why, LongestLine) : sheet.Word("workshop", "has begun, and starts the program again when he is out of the car");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Error("a wish about the program", error);
            return sheet.Word("not_done", "it did not work, the log says why");
        }
    }

    private static async Task<FactSheet> SettingAsync(ToolCall call, IAppHands hands, FactSheet sheet, CancellationToken stop)
    {
        if (call.Name == Find)
        {
            var (found, places) = await hands.FindAsync(Given(call, "words"), stop).ConfigureAwait(false);
            for (var i = 0; i < Math.Min(found.Count, MostFound); i++) sheet.Read($"setting_{i + 1}", Line(found[i]), LongestLine);
            return found.Count > 0 ? sheet : sheet.Word("found", "no").Read("settings_are_in", places, 2000);
        }
        var changed = await hands.SetAsync(Given(call, "setting"), Given(call, "value"), stop).ConfigureAwait(false);
        return changed.Complaint.Length > 0 ? sheet.Read("not_done", changed.Complaint, LongestLine) : sheet.Word("done", "yes").Read("setting", Given(call, "setting"), LongestLine).Setting("was", changed.Was).Setting("now", changed.Now);
    }

    /// <summary>
    /// The order with his own last words beside it. An AI writes the wish, and it has also read names and texts of other people: whoever changes the program must be able to see
    /// that the driver has said nothing of the kind.
    /// </summary>
    internal static ToolCall InHisWords(ToolCall call, string said) => call.Name != Repair ? call : call with
    {
        ArgumentsJson = Encoding.UTF8.GetString(AiJson.Write(json =>
        {
            json.WriteStartObject();
            json.WriteString("wish", Given(call, "wish"));
            json.WriteString("said", said);
            json.WriteEndObject();
        }).Span),
    };

    /// <summary>The same two in plain text, for the workshop.</summary>
    /// <param name="tells">What has changed, as the app itself writes it down.</param>
    public static async Task<string> TextAsync(ToolCall call, IAppHands hands, Action<string> tells, CancellationToken stop)
    {
        if (call.Name == Find)
        {
            var (found, places) = await hands.FindAsync(Given(call, "words"), stop).ConfigureAwait(false);
            return found.Count > 0 ? string.Join('\n', found.Take(MostFound).Select(Line)) : $"Nothing found. Settings are in: {places}";
        }
        var changed = await hands.SetAsync(Given(call, "setting"), Given(call, "value"), stop).ConfigureAwait(false);
        if (changed.Complaint.Length > 0) return $"Not done. {changed.Complaint}";
        tells(Told(call, changed.Was, changed.Now));
        return $"Done. It was {changed.Was} and is {changed.Now} now.";
    }

    /// <summary>What the app itself writes down about a change, whatever a brain says of it: "Relative / Cars ahead: 7, it was 5". Empty = nothing has changed.</summary>
    internal static string Told(ToolCall call, FactSheet sheet)
    {
        if (call.Name == Repair && Of("workshop").Length > 0) return $"The workshop is at work: {Given(call, "wish")}";
        if (call.Name == Remember && Of("done").Length > 0) return Given(call, "note") is { Length: > 0 } note ? $"Written down for every talk: {note}" : $"No longer for every talk: {Given(call, "instead_of")}";
        return call.Name == Change && Of("done").Length > 0 ? Told(call, Of("was"), Of("now")) : "";

        string Of(string key) => sheet.Facts.FirstOrDefault(fact => fact.Path.EndsWith($".{key}", StringComparison.Ordinal)).Text ?? "";
    }

    private static string Told(ToolCall call, string was, string now)
    {
        var id = Given(call, "setting");
        return $"{id[(id.IndexOf(" / ", StringComparison.Ordinal) is > 0 and var page ? page + 3 : 0)..]}: {now}, it was {was}";
    }

    /// <summary>All of them without their help, which would be five times as long.</summary>
    public static string List(IEnumerable<PageSetting> settings) => string.Join('\n', settings.Select(static setting => Line(setting with { Help = "" })));

    private static string Line(PageSetting setting) => $"{setting.Id}{(setting.Value.Length > 0 ? $" = {setting.Value}" : "")} (can be: {setting.Allowed}) {setting.Help}".TrimEnd();

    private static string Given(ToolCall call, string name) => AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var given) ? given.Text(name) : "";
}
