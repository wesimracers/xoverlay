using System.Globalization;
using System.Text;
using System.Text.Json;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Proof;

/// <summary>The result of a trial as a page to read, result.md, and for programs, result.json.</summary>
/// <param name="missing">Why no AI takes part. Empty = one does.</param>
/// <param name="tell">Learns when a file could not be written.</param>
internal sealed class TalkSheet(string folder, decimal limit, string missing, Action<string> tell)
{
    private readonly DateTime _began = DateTime.Now;
    private bool _hasTold;

    /// <summary>After every question: whoever ends it early has all that came until then.</summary>
    /// <param name="end">How it has ended. Empty = it goes on.</param>
    public void Write(IReadOnlyList<TalkAnswer> answers, Money cost, string end)
    {
        Save("result.md", Encoding.UTF8.GetBytes(Page(answers, cost, end)));
        Save("result.json", AiJson.Write(json => Fill(json, answers, cost, end)).Span);
    }

    /// <summary>He may be reading it in a program that lets nobody else write. That ends no trial that has cost money already.</summary>
    private void Save(string name, ReadOnlySpan<byte> content)
    {
        try
        {
            SafeFile.Write(Path.Combine(folder, name), content, keepOld: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!_hasTold) tell($"{name} cannot be replaced now, another program may have it open. The newest state is in {name}.new.");
            _hasTold = true;
        }
    }

    private string Page(IReadOnlyList<TalkAnswer> answers, Money cost, string end)
    {
        var page = new StringBuilder();
        Line("# The engineer on trial");
        Line();
        Line($"{_began.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture)}, wesimracers {typeof(TalkSheet).Assembly.GetName().Version?.ToString(3)}. An invented race and a practice; nobody has heard a word of it. What was true at each moment stands at the end of this page, and what the AI got to see and looked up for every question in the folder debug, in ai.txt.");
        var (byAi, faults) = (answers.Where(answer => answer.IsByAi).ToList(), answers.Select(answer => answer.Fault).OfType<AiError>().ToList());
        if (missing.Length > 0) Line($"\n**No AI took part: there is no login for one on this PC.** {missing} What stands here is what the PC answers alone.");
        else if (byAi.Count == 0 && faults.Count > 0) Line($"\n**The AI has not answered once. {faults[^1].Message}** What stands here is what the PC says then, and tells nothing about the AI.");
        Line();
        Line(end.Length > 0 ? end : "It is not over yet, or it was ended early.");
        var fates = answers.SelectMany(answer => answer.Fates).ToList();
        Line();
        Line($"- {answers.Count} questions: {byAi.Count} answered by the AI, {answers.Count(answer => answer is { IsEmpty: false, IsByAi: false })} by the PC, {answers.Count(answer => answer.IsEmpty)} without an answer");
        foreach (var how in answers.SelectMany(answer => answer.Runs).GroupBy(run => run.How)) Line($"- asked: {how.Key}, {Times(how.Count())}");
        foreach (var why in faults.GroupBy(fault => fault.Message)) Line($"- **no whole answer of the AI, {Times(why.Count())}:** {why.Key}");
        if (byAi.Count > 0) Line($"- of the AI: the first sentence is ready after {Middle(byAi, answer => answer.Ready)}, all of it after {Middle(byAi, answer => answer.Last)}. He speaks after {Middle(byAi, answer => answer.First)}: in a corner he waits for its end. The time for hearing the driver and for the first sound of the voice comes on top");
        Line($"- the check: {fates.Count} sentences written, {fates.Count(fate => fate is { IsStopped: false, IsChanged: false })} spoken as they were, {fates.Count(fate => fate.IsChanged)} put right, {fates.Count(fate => fate.IsStopped)} not spoken");
        Line($"- {Cents(cost)} of {limit * 100:0.##}{(byAi.Count > 0 ? $", {answers.Where(answer => answer.Runs.Count > 0).Average(answer => answer.Cost.Usd) * 100:0.00} a question that the AI got" : "")}; {Tokens([.. answers.SelectMany(answer => answer.Used)])}. The costs in the app do not have them");
        if (IsAbout(cost)) Line("- \"about\": the service has not counted all of it, or the price of this model is not known. Then the dearest one of this service counts");
        Line();
        Line("| | question | by | ready | complete | he speaks | put right | not spoken | cents |");
        Line("|---|---|---|---|---|---|---|---|---|");
        foreach (var (number, answer) in answers.Index())
            Line($"| {number + 1} | {Cell(answer.Question.Text)} | {(answer.IsEmpty ? "nobody" : answer.IsByAi ? "AI" : "PC")}{(answer.Fault is null ? "" : ", the AI failed")} | {Seconds(answer.Ready)} | {Seconds(answer.Last)} | {Seconds(answer.First)} | {answer.Fates.Count(fate => fate.IsChanged)} | {answer.Fates.Count(fate => fate.IsStopped)} | {answer.Cost.Usd * 100:0.00} |");
        foreach (var (number, answer) in answers.Index())
        {
            if (number == 0 || answers[number - 1].Moment != answer.Moment) Line($"\n## {NameOf(answer)}");
            Line($"\n**{number + 1}. {answer.Question.Text}**{(answer.Question.Certainty < 0.9f ? $" (heard with {answer.Question.Certainty * 100:0} % certainty)" : "")}  \n*meant: {answer.Question.Meant}*\n");
            Line($"> {(answer.IsEmpty ? "(nothing)" : answer.Said)}\n");
            Line($"- {(answer.IsEmpty ? "nobody has answered" : answer.IsByAi ? "the AI" : $"the PC, {answer.By}")}; the first sentence was ready after {Seconds(answer.Ready)} s and all of it after {Seconds(answer.Last)} s, he spoke after {Seconds(answer.First)} s");
            foreach (var run in answer.Runs) Line($"- asked: {run.How}{(run.Calls.Count > 0 ? $"; it wanted {string.Join(", ", run.Calls)}" : "")}{(run.Because.Length > 0 ? $"; once more, because {run.Because}" : "")}{(run.Fault is { } fault ? $"; it failed: {fault.Message}" : "")}");
            foreach (var fate in answer.Fates.Where(fate => fate.IsStopped)) Line($"- not spoken: \"{fate.Written}\", because {(fate.Why.Length > 0 ? fate.Why : "he had talked long enough")}");
            foreach (var fate in answer.Fates.Where(fate => fate.IsChanged)) Line($"- put right: \"{fate.Written}\" is spoken as \"{fate.Spoken}\", because {fate.Why}");
            if (answer.Used.Count > 0) Line($"- {Cents(answer.Cost)}; {Tokens(answer.Used)}");
        }
        if (answers.Count > 0) Line("\n## What was true\n\nWhat the AI got to see at the beginning of each moment; the race went on while he was asked. A \"~\" is an estimate.");
        foreach (var answer in answers.DistinctBy(answer => answer.Moment))
        {
            Line($"\n### {NameOf(answer)}\n");
            foreach (var block in answer.Truth.Facts.Where(fact => fact.Kind != FactKind.NotReported).GroupBy(fact => fact.Path.Split('.')[0]))
                Line($"- {block.Key.Replace('_', ' ')}: {string.Join(", ", block.Select(fact => $"{fact.Path[(block.Key.Length + 1)..]} {(fact.Trust == Trust.Estimated ? "~" : "")}{ValueOf(fact)}"))}");
        }
        return page.ToString();

        void Line(string text = "") => page.Append(text).Append('\n');
    }

    private void Fill(Utf8JsonWriter json, IReadOnlyList<TalkAnswer> answers, Money cost, string end)
    {
        json.WriteStartObject();
        json.WriteString("began", _began);
        json.WriteString("end", end);
        json.WriteString("missing", missing);
        json.WriteNumber("cents", Math.Round(cost.Usd * 100, 3));
        json.WriteBoolean("cents_are_estimated", IsAbout(cost));
        json.WriteNumber("most_cents", limit * 100);
        json.WriteStartArray("answers");
        foreach (var answer in answers)
        {
            json.WriteStartObject();
            json.WriteString("session", answer.Scene.Name);
            json.WriteString("moment", answer.Moment.Name);
            json.WriteNumber("at_s", answer.Moment.At);
            json.WriteString("question", answer.Question.Text);
            json.WriteString("meant", answer.Question.Meant);
            json.WriteNumber("certainty", Math.Round(answer.Question.Certainty, 2));
            json.WriteString("answer", answer.Said);
            json.WriteString("by", answer.IsEmpty ? "nobody" : answer.IsByAi ? "ai" : answer.By);
            if (answer.Fault is { } fault) json.WriteString("fault", fault.Message);
            Number("ready_s", answer.Ready);
            Number("first_s", answer.First);
            Number("last_s", answer.Last);
            json.WriteStartArray("asked");
            foreach (var run in answer.Runs)
            {
                json.WriteStartObject();
                json.WriteString("how", run.How);
                json.WriteString("written", run.Written.ToString());
                json.WriteString("because", run.Because);
                json.WriteStartArray("wanted");
                foreach (var call in run.Calls) json.WriteStringValue(call);
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("check");
            foreach (var fate in answer.Fates)
            {
                json.WriteStartObject();
                json.WriteString("written", fate.Written);
                json.WriteString("spoken", fate.Spoken);
                json.WriteString("fate", fate.IsStopped ? "stopped" : fate.IsChanged ? "changed" : "spoken");
                json.WriteString("why", fate.Why);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteNumber("tokens_new", answer.Used.Sum(used => used.FreshTokens + used.CacheWriteTokens));
            json.WriteNumber("tokens_from_cache", answer.Used.Sum(used => used.CachedTokens));
            json.WriteNumber("tokens_written", answer.Used.Sum(used => used.OutputTokens));
            json.WriteNumber("cents", Math.Round(answer.Cost.Usd * 100, 3));
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("truth");
        foreach (var answer in answers.DistinctBy(answer => answer.Moment))
        {
            json.WriteStartObject();
            json.WriteString("session", answer.Scene.Name);
            json.WriteString("moment", answer.Moment.Name);
            json.WritePropertyName("data");
            json.WriteRawValue(answer.Truth.ForTalk());
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();

        void Number(string name, double value)
        {
            if (double.IsNaN(value)) json.WriteNull(name);
            else json.WriteNumber(name, Math.Round(value, 2));
        }
    }

    private static string Times(int count) => count == 1 ? "once" : $"{count} times";

    private static string NameOf(TalkAnswer answer) => $"{answer.Scene.Name}, {answer.Moment.Name}, minute {answer.Moment.At / 60:0}";

    private static string ValueOf(in Fact fact) => fact.Kind == FactKind.LapTime ? FactSheet.LapTime(fact.Value) : float.IsNaN(fact.Value) ? fact.Text : fact.Value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The middle one, and what nine of ten stay below.</summary>
    private static string Middle(IReadOnlyList<TalkAnswer> answers, Func<TalkAnswer, double> what) => answers.Select(what).Where(value => !double.IsNaN(value)).Order().ToList() is { Count: > 0 } all
        ? $"{Seconds(all[all.Count / 2])} s (nine of ten within {Seconds(all[(int)(all.Count * 0.9)])} s)" : "-";

    private static string Seconds(double value) => double.IsNaN(value) ? "-" : value.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>What is paid with a plan has no price, and nothing is estimated about that.</summary>
    private static bool IsAbout(Money cost) => cost is { About: true, Usd: > 0 };

    private static string Cents(Money cost) => string.Create(CultureInfo.InvariantCulture, $"{(IsAbout(cost) ? "about " : "")}{cost.Usd * 100:0.00} cents");

    private static string Tokens(IReadOnlyList<AiUsage> used) =>
        $"tokens: {used.Sum(use => use.FreshTokens + use.CacheWriteTokens)} new, {used.Sum(use => use.CachedTokens)} from the cache, {used.Sum(use => use.OutputTokens)} written";

    private static string Cell(string text) => text.Replace("|", "/", StringComparison.Ordinal);
}
