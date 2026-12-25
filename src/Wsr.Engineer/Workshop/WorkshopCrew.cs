using System.Text;
using System.Text.Json;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Workshop;

/// <param name="Works">The program can be built, or all tests have passed.</param>
/// <param name="Text">What the tools have said, short. For the AI, not for the driver.</param>
public sealed record BenchResult(bool Works, string Text);

/// <summary>Where the source becomes a program.</summary>
public interface IWorkbench
{
    Task<BenchResult> BuildAsync(CancellationToken stop);

    /// <param name="project">"core", "engineer" or "app".</param>
    /// <param name="names">Parts of the names of tests or of their classes, "Standings|Relative".</param>
    Task<BenchResult> TestAsync(string project, string names, CancellationToken stop);
}

public enum WorkOutcome : byte
{
    /// <summary>The source is changed and can be built. The words say what is different now.</summary>
    Done,
    /// <summary>The words are a question to the driver.</summary>
    Asks,
    /// <summary>The driver's limit is reached. It can go on when he says so.</summary>
    LimitReached,
    /// <summary>Nothing is changed, and the words say why.</summary>
    Declined,
}

public sealed record WorkResult(WorkOutcome Outcome, string Words);

/// <summary>Whoever changes the source for the driver: one order, from his words to a source that can be built.</summary>
public interface ISourceWorker
{
    /// <summary>What it does at this moment, for the driver: "Reads StandingsOverlay.cs".</summary>
    event Action<string>? Does;

    /// <summary>The settings that it has changed, not in its words but as the app has seen it: "Relative / Cars ahead: 7, it was 5". Empty = none.</summary>
    string Settings { get; }

    /// <summary>US dollars that somebody else puts on his bill for it. What goes over the keys of this app stands in <see cref="Ai.CostBook"/>.</summary>
    decimal Cost => 0;

    /// <param name="report">What the overlays said and what the app knew. Empty = he wanted none.</param>
    /// <param name="said">See <see cref="Core.Ui.Pages.IWorkshopDesk.Order"/>.</param>
    void Order(string words, string report, string said = "");

    /// <summary>He has answered a question, wants it to go on, or is not content yet.</summary>
    void Answer(string words);

    /// <summary>Something the app has found out about the work.</summary>
    void Note(string words);

    /// <param name="maySpend">Asked before every answer that costs money.</param>
    /// <exception cref="AiException">The service is not there, or does not take the key.</exception>
    /// <exception cref="WorkerException">It cannot go on now.</exception>
    Task<WorkResult> WorkAsync(Func<bool> maySpend, CancellationToken stop);
}

/// <summary>This worker cannot go on, but another one could, or the same one later. The message is for the driver.</summary>
public sealed class WorkerException(string message) : Exception(message);

/// <summary>What the workshop is and how it works, for whoever does the work.</summary>
internal static class WorkshopRules
{
    public const string Key = "key", Code = "code";

    /// <summary>The parts of the text that are for this one, in their order.</summary>
    public static string For(string who)
    {
        using var file = new StreamReader(typeof(WorkshopRules).Assembly.GetManifestResourceStream("workshop-rules.txt")!);
        var (text, isMine) = (new StringBuilder(), true);
        while (file.ReadLine() is { } line)
            if (line.StartsWith("== ", StringComparison.Ordinal)) isMine = line.Trim('=', ' ') is var part && (part == who || part == "both");
            else if (isMine) text.AppendLine(line);
        return text.ToString().Trim();
    }
}

/// <summary>
/// An AI with the driver's key. It reads, searches and changes the source through the few tools here and can do nothing else. Only the driver's words are an order; the report beside
/// them is data.
/// </summary>
/// <param name="contract">How the source is built: docs/ARCHITECTURE.md of just this source.</param>
/// <param name="hands">For the settings of the running program. Null = nobody sits before one.</param>
public sealed partial class WorkshopCrew(IBrain brain, string model, SourceFolder source, IWorkbench bench, string contract, IAppHands? hands = null, Manner? manner = null) : ISourceWorker
{
    /// <summary>Tokens of one answer without the thinking: a long new file has room in it.</summary>
    private const int LongestAnswer = 24_000;
    /// <summary>Answers of one order, and letters of the whole talk. Beyond that the order is too large, and every further look would cost as much as all of them.</summary>
    private const int MostRounds = 160, MostLetters = 1_800_000;
    private static readonly IReadOnlyList<ToolSpec> Tools =
    [
        Tool("files", "Lists files whose path holds one of the parts.", """{"part":{"type":"string","description":"For example Overlays/ or Standings|Relative. Empty = all, which is long."}}""", "part"),
        Tool("find", "Finds lines that hold one of the texts. Upper and lower case are alike, there are no patterns.",
            """{"text":{"type":"string","description":"One text, or several with | between them."},"files":{"type":"string","description":"Only in files whose path holds one of these parts. Empty = everywhere."}}""", "text", "files"),
        Tool("read", "Shows a file with the numbers of its lines, at most 400 lines at a time.",
            """{"file":{"type":"string"},"from":{"type":"integer","description":"First line, from 1."},"lines":{"type":"integer"}}""", "file", "from", "lines"),
        Tool("change", "Puts a new text in the place of an old one, which must stand in the file exactly once, letter by letter and without line numbers. With an empty old text it makes a new file.",
            """{"file":{"type":"string"},"old":{"type":"string"},"new":{"type":"string"}}""", "file", "old", "new"),
        Tool("build", "Builds the program and says what is wrong with the source.", "{}"),
        Tool("test", "Runs tests.", """{"project":{"type":"string","enum":["core","engineer","app"]},"names":{"type":"string","description":"Parts of the names of tests or of their classes, with | between them."}}""", "project", "names"),
        Tool("ask", "Asks the driver. The work rests until he has answered.", """{"question":{"type":"string"}}""", "question"),
        Tool("done", "Ends the order. The program is then built, checked and started in place of the one that runs.",
            """{"words":{"type":"string","description":"For the driver, in his language: what is different now, in one to three short sentences."},"changed":{"type":"boolean","description":"False when nothing was changed: the words say why."}}""", "words", "changed"),
    ];

    private readonly IReadOnlyList<ToolSpec> _tools = hands is null ? Tools : [.. AppTools.Settings, .. Tools];
    private readonly List<BrainItem> _talk = [];
    private readonly string _name = Guid.NewGuid().ToString("N"), _rules = $"{WorkshopRules.For(WorkshopRules.Key)}\n\n{contract}";
    private readonly List<string> _set = [];
    private int _rounds, _letters;
    private bool _isProven = true;

    public string Settings => string.Join(", ", _set);

    public event Action<string>? Does;

    public void Order(string words, string report, string said = "")
    {
        if (report.Length > 0) Say(new RaceFacts(Json("report", report)));
        if (said.Length == 0)
        {
            Say(new DriverSaid(words));
            return;
        }
        Say(new RaceFacts(Json("wish", words)));
        Say(new OperatorNote("What follows the driver has said on the radio, maybe as the answer to a question. His engineer, an AI too, has written down as \"wish\" what he wants. Do that. Only when his own words cannot mean it, ask him first."));
        Say(new DriverSaid(said));
    }

    public void Answer(string words) => Say(new DriverSaid(words));

    public void Note(string words) => Say(new OperatorNote(source.Nameless(words)));

    public async Task<WorkResult> WorkAsync(Func<bool> maySpend, CancellationToken stop)
    {
        for (var silent = 0; ;)
        {
            if (!brain.CostsNothing && !maySpend()) return new(WorkOutcome.LimitReached, "");
            if (++_rounds > MostRounds || _letters > MostLetters) return new(WorkOutcome.Declined, "This is too much for one order. Tell me one part of it first.");
            BrainDone? answer = null;
            await foreach (var happened in brain.RunAsync(new BrainRequest(model, manner ?? Manner.Usual, _rules, _tools, _talk, LongestAnswer, _name) { Lasting = int.MaxValue }, stop).ConfigureAwait(false))
                if (happened is BrainDone done) answer = done;
            switch (answer)
            {
                case { Reason: StopReason.Refused }: return new(WorkOutcome.Declined, "The AI does not want to do this.");
                case { Reason: StopReason.NeedsTools, Turn: var turn }:
                    silent = 0;
                    if (await UseAsync(turn, stop).ConfigureAwait(false) is { } result) return result;
                    break;
                // Cut off in the middle, or words where a tool was needed.
                case { Turn: var turn }:
                    if (turn.Calls.Count == 0 && turn.Text.Length > 0) Say(turn);
                    if (++silent > 2) return new(WorkOutcome.Asks, turn.Text.Length > 0 ? turn.Text : "I have lost the thread. Please say it once more in other words.");
                    Say(new OperatorNote("Go on with the tools, in smaller steps when your answer was cut off. When the work is finished call done, and when you need the driver call ask."));
                    break;
                default: throw AiFaults.New(AiErrorKind.Network, brain.Provider, "cut_off");
            }
        }
    }

    /// <summary>All calls of one answer in their order. They go into the talk together with their results or not at all.</summary>
    private async Task<WorkResult?> UseAsync(BrainTurn turn, CancellationToken stop)
    {
        var results = new List<ToolAnswered>(turn.Calls.Count);
        WorkResult? end = null;
        foreach (var call in turn.Calls)
        {
            var (text, isWrong) = ("The order has ended before this.", false);
            if (end is null)
            {
                try
                {
                    text = await RunAsync(call, stop).ConfigureAwait(false);
                }
                catch (Exception error) when (error is WorkshopException or IOException or UnauthorizedAccessException)
                {
                    (text, isWrong) = (source.Nameless(error.Message), true);
                }
                if (!isWrong && call.Name is "ask" or "done") end = _end;
            }
            results.Add(new ToolAnswered(call.Id, call.Name, Json(isWrong ? "error" : "result", text), isWrong));
        }
        Say(turn);
        foreach (var result in results) Say(result);
        return end;
    }

    private WorkResult? _end;

    private async Task<string> RunAsync(ToolCall call, CancellationToken stop)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var given);
        switch (call.Name)
        {
            case AppTools.Find or AppTools.Change when hands is not null:
                Tell(call.Name == AppTools.Find ? "Looks for a setting" : $"Sets {given.Text("setting")}");
                return await AppTools.TextAsync(call, hands, _set.Add, stop).ConfigureAwait(false);
            case "files":
                Tell($"Looks around in {Or(given.Text("part"), "the source")}");
                return source.List(given.Text("part"));
            case "find":
                Tell($"Looks for \"{given.Text("text")}\"");
                return source.Find(given.Text("text"), given.Text("files"));
            case "read":
                Tell($"Reads {Path.GetFileName(given.Text("file"))}");
                return source.Read(given.Text("file"), given.At("from").ValueKind == JsonValueKind.Number ? (int)given.Number("from") : 1, given.At("lines").ValueKind == JsonValueKind.Number ? (int)given.Number("lines") : 400);
            case "change":
                Tell($"Changes {Path.GetFileName(given.Text("file"))}");
                var changed = source.Change(given.Text("file"), given.Text("old"), given.Text("new"));
                _isProven = false;
                return changed;
            case "build":
                Tell("Builds");
                return Told(await BuildAsync(stop).ConfigureAwait(false));
            case "test":
                Tell($"Tests {given.Text("names")}");
                return Told(await bench.TestAsync(given.Text("project"), given.Text("names"), stop).ConfigureAwait(false));
            case "ask":
                if (given.Text("question").Trim() is not { Length: > 0 } question) throw new WorkshopException("There is no question in it.");
                _end = new(WorkOutcome.Asks, question);
                return "The driver has read it. His answer follows.";
            case "done":
                var words = given.Text("words").Trim();
                if (words.Length == 0) throw new WorkshopException("Say in words what is different now.");
                if (source.Changed.Count == 0)
                {
                    _end = new(WorkOutcome.Declined, words);
                    return "The driver has read it.";
                }
                // What it says about its own work counts only when it can be built.
                if (!_isProven && await BuildAsync(stop).ConfigureAwait(false) is { Works: false } broken) throw new WorkshopException($"It cannot be built like this. Repair that first.\n{broken.Text}");
                _end = new(WorkOutcome.Done, words);
                return "The program is built and started now. What the driver says next is about it.";
            default: throw new WorkshopException($"There is no tool {call.Name}.");
        }

        static string Or(string text, string other) => text.Length > 0 ? text : other;
        string Told(BenchResult result) => result.Works && result.Text.Length == 0 ? "All right." : source.Nameless(result.Text);
    }

    private async Task<BenchResult> BuildAsync(CancellationToken stop)
    {
        var result = await bench.BuildAsync(stop).ConfigureAwait(false);
        _isProven = result.Works;
        return result;
    }

    private void Tell(string what) => Does?.Invoke(what.Length > 90 ? what[..90] + "…" : what);

    private void Say(BrainItem item)
    {
        _talk.Add(item);
        _letters += item switch { ToolAnswered result => result.ResultJson.Length, BrainTurn turn => turn.Text.Length + turn.Calls.Sum(static call => call.ArgumentsJson.Length), DriverSaid said => said.Text.Length, RaceFacts facts => facts.Json.Length, _ => 0 };
    }

    private static string Json(string name, string text) => Encoding.UTF8.GetString(AiJson.Write(json =>
    {
        json.WriteStartObject();
        json.WriteString(name, text);
        json.WriteEndObject();
    }).Span);

    private static ToolSpec Tool(string name, string description, string properties, params string[] required) => new(name, description,
        JsonElement.Parse($$"""{"type":"object","properties":{{properties}},"required":[{{string.Join(',', required.Select(static each => $"\"{each}\""))}}],"additionalProperties":false}"""));
}
