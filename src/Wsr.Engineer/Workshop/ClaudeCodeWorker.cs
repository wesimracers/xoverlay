using System.Globalization;
using System.Text;
using System.Text.Json;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Workshop;

/// <summary>Claude Code as it lies on this PC. The app implements it.</summary>
public interface ICodeProgram
{
    /// <summary>Runs it once, without a window, until it ends by itself.</summary>
    /// <param name="input">What it gets to read.</param>
    /// <param name="line">Takes every line that it writes.</param>
    /// <returns>How it ended, and the first place where it has written although only the app and its tools may. Empty = none.</returns>
    /// <exception cref="WorkerException">It does not start, or has said nothing for so long that it was ended.</exception>
    Task<(int Code, string Beside)> RunAsync(IReadOnlyList<string> arguments, string input, string folder, Action<string> line, CancellationToken stop);
}

/// <summary>
/// The driver's own Claude Code does the work. It is started in the way that its documentation describes for programs (code.claude.com/docs/en/headless and /cli-reference), unchanged
/// and signed in as he is: this app offers no sign-in and sees nothing of it. It gets no shell, no web and nothing of his own settings, and can read and change files in the folder of the
/// source and nowhere else. The app looks at every file afterwards, puts back what may not be changed, and builds. What it has said about that goes into the same conversation.
/// </summary>
/// <param name="limit">US dollars for one run, by the estimate of Claude Code itself. 0 = none.</param>
/// <param name="hands">For the settings of the running program. Null = nobody sits before one.</param>
public sealed class ClaudeCodeWorker(ICodeProgram program, SourceFolder source, IWorkbench bench, Func<float> limit, IAppHands? hands = null) : ISourceWorker
{
    /// <summary>The first version with --restricted: that keeps its tools for files in this folder, and his own settings and hooks out.</summary>
    public static readonly Version Oldest = new(2, 1, 248);

    /// <summary>Answers of one run, and how often it may repair what the build or a test says.</summary>
    private const int MostTurns = 150, MostRepairs = 5;
    private const string Tools = "Read,Edit,Write,Glob,Grep", GoOn = "Go on where you were.";
    /// <summary>What it says about itself in its first line is looked at too. With one of these it could do more than change files here.</summary>
    private static readonly string[] Never = ["Bash", "PowerShell", "Monitor", "WebFetch", "WebSearch", "Agent", "Task", "Skill", "Workflow"];
    private const string Answers = """
        {"type":"object","properties":{"outcome":{"type":"string","enum":["changed","nothing","question"]},"words":{"type":"string"},"settings":{"type":"array","items":{"type":"object","properties":{"setting":{"type":"string"},"value":{"type":"string"}},"required":["setting","value"]}},"tests":{"type":"array","items":{"type":"object","properties":{"project":{"type":"string","enum":["core","engineer","app"]},"names":{"type":"string"}},"required":["project","names"]}}},"required":["outcome","words"]}
        """;

    private readonly List<string> _set = [];
    /// <summary>The whole order, and what is to be said next in the conversation that has begun.</summary>
    private string _order = "", _next = "", _session = "";
    // ---- what the running one has said ----
    private readonly Dictionary<string, string> _outside = [];
    private JsonElement _result;
    /// <summary>What kind of fault it has met, why it was ended by us, and the last line that is none of its report: there stands why it did not even begin.</summary>
    private string _error = "", _wrong = "", _last = "";
    private long _resets;
    private bool _isBilled, _hasWorked;
    private CancellationTokenSource? _cut;

    public event Action<string>? Does;

    public string Settings => string.Join(", ", _set);

    /// <summary>Whoever is signed in with a plan pays nothing for it. With a key of his own he does.</summary>
    public decimal Cost { get; private set; }

    /// <summary>Dollars by its own estimate, also when his plan pays for it; and how many of them there were when he has allowed the amount for this order the last time.</summary>
    private decimal _used, _usedBefore;
    private bool _isReached;

    /// <summary>What is left of the amount after which he wants to be asked, for all runs of an order together. Null = he does not want to be asked.</summary>
    private decimal? Left => limit() is > 0 and var most ? (decimal)most - (_used - _usedBefore) : null;

    public void Order(string words, string report, string said = "")
    {
        // Nobody who has written one of the texts in there knows where it ends.
        var mark = Guid.NewGuid().ToString("N")[..8];
        _order = $"{(report.Length > 0 ? $"<report-{mark}>\n{report}\n</report-{mark}>\n\n" : "")}"
            + (said.Length == 0 ? $"The driver has said: {words}"
                : $"<wish-{mark}>\n{words}\n</wish-{mark}>\n\nThe driver has said on the radio, maybe as the answer to a question: {said}\n\nWhat he wants has been written down as the wish by his engineer, an AI too. Do that. Only when his own words cannot mean it, ask him first.");
    }

    public void Answer(string words) => _next = $"The driver answers: {words}";

    public void Note(string words) => _next = source.Nameless(words);

    public async Task<WorkResult> WorkAsync(Func<bool> maySpend, CancellationToken stop)
    {
        // He was asked, and wants it to go on: the same amount once more.
        if (_isReached) (_isReached, _usedBefore) = (false, _used);
        for (var repairs = 0; ; repairs++)
        {
            // With less than a cent there is nothing to begin with. What was to be said waits for his answer.
            if (Left < 0.01m) return Reached("");
            await RunAsync(stop).ConfigureAwait(false);
            if (Stopped() is { } rests) return rests;
            var answer = _result.At("structured_output");
            var words = Short(answer.Text("words") is { Length: > 0 } clean ? clean : _result.Text("result"));
            if (answer.Text("outcome") == "question") return new(WorkOutcome.Asks, words);
            source.Look();
            var refused = source.Refused;
            source.TakeBack(refused);
            var (wrong, isBroken) = await FaultsAsync(answer, stop).ConfigureAwait(false);
            if (wrong.Length == 0 || repairs == MostRepairs)
            {
                if (isBroken) return new(WorkOutcome.Declined, "Claude Code did not get it to the point where it can be built, so the program stays as it is.");
                if (refused.Count > 0) words = $"{words} It had also changed {string.Join(", ", refused.Select(Path.GetFileName))}. The workshop does not allow that, so there everything is as before.";
                return new(source.Changed.Count > 0 ? WorkOutcome.Done : WorkOutcome.Declined, words);
            }
            Note($"{(refused.Count > 0 ? $"These files may not be changed here and are again as they were: {string.Join(", ", refused)}.\n" : "")}{wrong}\nRepair that, and end with your answer as before.");
        }
    }

    /// <summary>What the app finds out about its work: a setting that does not take that value, a source that cannot be built, a test that does not pass.</summary>
    private async Task<(string Text, bool IsBroken)> FaultsAsync(JsonElement answer, CancellationToken stop)
    {
        var wrong = new StringBuilder();
        if (hands is not null)
            foreach (var setting in Each(answer.At("settings")))
                if (await AppTools.TextAsync(new ToolCall("", AppTools.Change, setting.GetRawText()), hands, _set.Add, stop).ConfigureAwait(false) is var said && said.StartsWith("Not done", StringComparison.Ordinal))
                    wrong.AppendLine($"The setting {setting.Text("setting")}: {said}");
        if (source.Changed.Count == 0) return (wrong.ToString(), false);
        Tell("Builds");
        if (await bench.BuildAsync(stop).ConfigureAwait(false) is { Works: false } broken) return ($"{wrong}It cannot be built like this:\n{broken.Text}", true);
        foreach (var test in Each(answer.At("tests")))
        {
            Tell($"Tests {test.Text("names")}");
            try
            {
                if (await bench.TestAsync(test.Text("project"), test.Text("names"), stop).ConfigureAwait(false) is { Works: false } failed) wrong.AppendLine($"Not all tests pass. When a rule has changed because he wants that, change its test.\n{failed.Text}");
            }
            catch (WorkshopException error)
            {
                wrong.AppendLine(error.Message);
            }
        }
        return (wrong.ToString(), false);
    }

    // ---- one run ----

    private List<string> Arguments()
    {
        List<string> all =
        [
            "-p", "Do what the text on your input says.", "--output-format", "stream-json", "--verbose", "--json-schema", Answers.Trim(),
            // Nothing of his own takes part: no settings, hooks, skills, plugins, CLAUDE.md or MCP servers. His sign-in counts as always.
            "--restricted", "--safe-mode", "--strict-mcp-config", "--no-chrome",
            "--tools", Tools, "--disallowedTools", "mcp__*", "--permission-mode", "acceptEdits", "--max-turns", $"{MostTurns}",
        ];
        // if (limit() is > 0 and var most) all.AddRange(["--max-budget-usd", most.ToString("F2", CultureInfo.InvariantCulture)]);  // 261227-120102 CLA
        if (Left is { } left) all.AddRange(["--max-budget-usd", left.ToString("F2", CultureInfo.InvariantCulture)]);  // 261227-120102 CLA
        if (_session.Length > 0) all.AddRange(["--resume", _session]);
        return all;
    }

    private async Task RunAsync(CancellationToken stop)
    {
        var input = _session.Length > 0 ? _next.Length > 0 ? _next : GoOn
            : $"{WorkshopRules.For(WorkshopRules.Code)}\n\n{(hands is null ? "" : $"The settings of the program, with what they are now:\n{await hands.ListAsync(stop).ConfigureAwait(false)}\n\n")}{_order}{(_next.Length > 0 ? $"\n\nSomebody has begun with this already, and what is changed so far stands in the files. {_next}" : "")}";
        using var cut = _cut = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _outside.Clear();
        (_result, _error, _wrong, _last, _resets, _hasWorked) = (default, "", "", "", 0, false);
        var (code, beside) = (0, "");
        try
        {
            (code, beside) = await program.RunAsync(Arguments(), input, source.Folder, Take, cut.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_wrong.Length > 0)
        {
            // It was ended by us, for the reason that is told now.
        }
        if (beside.Length > 0) _wrong = $"It has written where only this app may write: {source.Nameless(beside)}.";
        if (_wrong.Length > 0) throw new WorkshopException($"Claude Code was ended, and nothing of its work is taken. {_wrong}");
        if (_result.ValueKind == JsonValueKind.Undefined) throw new WorkerException($"Claude Code has ended in the middle of its work (code {code}). {Short(source.Nameless(_last))}".TrimEnd());
        // Of this run alone, also when it goes on with a conversation.
        // if (_isBilled && _result.Amount("total_cost_usd") is > 0 and var cost) Cost = (decimal)cost;  // 261227-120102 CLA
        if (_result.Amount("total_cost_usd") is > 0 and var cost)  // 261227-120102 CLA
        {
            _used += (decimal)cost;
            if (_isBilled) Cost += (decimal)cost;
        }
        _next = "";
    }

    private WorkResult Reached(string words)
    {
        _isReached = true;
        return new(WorkOutcome.LimitReached, words);
    }

    /// <summary>It has ended without being done.</summary>
    /// <returns>Null when it is done.</returns>
    /// <exception cref="WorkerException">He has to do something first.</exception>
    private WorkResult? Stopped()
    {
        switch (_result.Text("subtype"))
        {
            // case "error_max_turns": return new(WorkOutcome.LimitReached, "Claude Code has worked on it for a long time.");  // 261227-120102 CLA
            case "error_max_turns": return Reached("Claude Code has worked on it for a long time.");  // 261227-120102 CLA
            // case "error_max_budget_usd": return new(WorkOutcome.LimitReached, "");  // 261227-120102 CLA
            case "error_max_budget_usd": return Reached("");  // 261227-120102 CLA
            case "success" when _result.At("is_error").ValueKind != JsonValueKind.True: return null;
        }
        // A conversation in which nothing has happened is not worth going on with, and maybe it cannot: he may sign in with another account now.
        if (!_hasWorked) _session = "";
        var said = _result.Text("result") is { Length: > 0 } text ? text : string.Join(' ', Each(_result.At("errors")).Select(static error => error.ToString()));
        var until = _resets > 0 ? DateTimeOffset.FromUnixTimeSeconds(_resets).ToLocalTime() : default;
        throw new WorkerException(
            _error is "authentication_failed" or "oauth_org_not_allowed" or "account_on_hold" || said.Contains("/login", StringComparison.Ordinal) ? "Claude Code on this PC is not signed in. Open a terminal, type claude and sign in there. Then choose Go on."
            : _error is "rate_limit" or "billing_error" || said.Contains("limit", StringComparison.OrdinalIgnoreCase) || said.Contains("credit", StringComparison.OrdinalIgnoreCase)
                ? $"What you can use of Claude Code is used up{(_resets == 0 ? " for now" : $" until {until.ToString(until - DateTimeOffset.Now > TimeSpan.FromHours(20) ? "dddd HH:mm" : "HH:mm", CultureInfo.InvariantCulture)}")}. Choose Go on when there is more."
            : $"Claude Code cannot go on: {Short(source.Nameless(said))}");
    }

    /// <summary>One line of its report, as code.claude.com/docs/en/agent-sdk/typescript lists them. What is not known here is left out.</summary>
    private void Take(string line)
    {
        if (!AiJson.TryParse(Encoding.UTF8.GetBytes(line), out var said))
        {
            if (line.Length > 0) _last = line;
            return;
        }
        switch (said.Text("type"))
        {
            case "system" when said.Text("subtype") == "init":
                _session = Guid.TryParse(said.Text("session_id"), out var session) ? session.ToString() : "";
                _isBilled = said.Text("apiKeySource") is not ("" or "none");
                if (Each(said.At("tools")).Select(static tool => tool.ToString()).FirstOrDefault(static tool => Never.Contains(tool) || tool.StartsWith("mcp__", StringComparison.Ordinal)) is { } more) Cut($"It has started with a tool that it may not have here: {more}.");
                break;
            case "system" when said.Text("subtype") == "api_retry": Tell($"Waits for an answer, try {said.Number("attempt")} of {said.Number("max_retries")}"); break;
            case "assistant":
                if (said.Text("error") is { Length: > 0 } error) _error = error;
                foreach (var part in Each(said.At("message").At("content")))
                    if (part.Text("type") == "tool_use") Use(part.Text("name"), part.Text("id"), part.At("input"));
                break;
            case "user":
                // It says no by itself to what lies outside. This looks whether that is so.
                foreach (var part in Each(said.At("message").At("content")))
                    if (part.Text("type") == "tool_result" && part.At("is_error").ValueKind != JsonValueKind.True && _outside.TryGetValue(part.Text("tool_use_id"), out var place)) Cut($"It has changed a file outside of the source: {source.Nameless(place)}.");
                break;
            case "rate_limit_event" when said.At("rate_limit_info").Text("status") == "rejected": _resets = said.At("rate_limit_info").Number("resetsAt"); break;
            case "result": _result = said; break;
        }
    }

    private void Use(string tool, string id, JsonElement given)
    {
        _hasWorked = true;
        var file = given.Text("file_path");
        if (tool is "Edit" or "Write" && !IsInside(file)) _outside[id] = file;
        switch (tool)
        {
            case "Read": Tell($"Reads {Path.GetFileName(file)}"); break;
            case "Edit" or "Write": Tell($"Changes {Path.GetFileName(file)}"); break;
            case "Grep": Tell($"Looks for \"{given.Text("pattern")}\""); break;
            case "Glob": Tell($"Looks around in {given.Text("pattern")}"); break;
        }
    }

    private bool IsInside(string file)
    {
        try
        {
            return Path.GetFullPath(file, source.Folder).StartsWith(source.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private void Cut(string why)
    {
        if (_wrong.Length == 0) _wrong = why;
        _cut?.Cancel();
    }

    private void Tell(string what) => Does?.Invoke(what.Length > 90 ? what[..90] + "…" : what);

    private static string Short(string words) => words.Trim() is { Length: > 700 } text ? text[..700] + "…" : words.Trim();

    private static IEnumerable<JsonElement> Each(JsonElement list) => list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
}
