using System.Globalization;
using System.Text;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Proof;

/// <summary>The result of a trial as a page to read, result.md, and for programs, result.json.</summary>
/// <param name="missing">Why no AI takes part. Empty = one does.</param>
internal sealed class TalkSheet(string folder, decimal limit, string missing)
{
    private readonly DateTime _began = DateTime.Now;

    /// <summary>After every question: whoever ends it early has all that came until then.</summary>
    /// <param name="end">How it has ended. Empty = it goes on.</param>
    public void Write(IReadOnlyList<TalkAnswer> answers, decimal usd, string end)
    {
        SafeFile.Write(Path.Combine(folder, "result.md"), Encoding.UTF8.GetBytes(Page(answers, usd, end)), keepOld: false);
        SafeFile.Write(Path.Combine(folder, "result.json"), AiJson.Write(json => Fill(json, answers, usd, end)).ToArray(), keepOld: false);
    }

    private string Page(IReadOnlyList<TalkAnswer> answers, decimal usd, string end)
    {
        var page = new StringBuilder();
        Line("# The engineer on trial");
        Line();
        Line($"{_began.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture)}, wesimracers {typeof(TalkSheet).Assembly.GetName().Version?.ToString(3)}. An invented race and a practice; nobody has heard a word of it.");
        if (missing.Length > 0) Line($"\n**No AI took part: there is no login for one on this PC.** {missing} What stands here is what the PC answers alone.");
        Line();
        Line(end.Length > 0 ? end : "It is not over yet, or it was ended early.");
        var (first, last) = (Order(answers.Select(answer => answer.First)), Order(answers.Select(answer => answer.Last)));
        var fates = answers.SelectMany(answer => answer.Fates).ToList();
        Line();
        Line($"- {answers.Count} questions: {answers.Count(IsByAi)} answered by the AI, {answers.Count(answer => !answer.IsEmpty && !IsByAi(answer))} by the PC, {answers.Count(answer => answer.IsEmpty)} without an answer");
        foreach (var how in answers.SelectMany(answer => answer.Runs).GroupBy(run => run.How)) Line($"- asked: {how.Key}, {how.Count()} times");
        if (answers.Any(IsByAi)) Line($"- of the AI: first sentence after {Middle([.. answers.Where(IsByAi).Select(answer => answer.First)])}, all of it after {Middle([.. answers.Where(IsByAi).Select(answer => answer.Last)])}. The time for hearing him and for the first sound of the voice comes on top");
        else if (first.Count > 0) Line($"- first sentence after {Middle(first)}, all of it after {Middle(last)}");
        Line($"- the check: {fates.Count} sentences written, {fates.Count(fate => fate is { IsStopped: false, IsChanged: false })} spoken as they were, {fates.Count(fate => fate is { IsStopped: false, IsChanged: true })} with other words, {fates.Count(fate => fate.IsStopped)} not spoken");
        Line($"- {usd * 100:0.00} cents of {limit * 100:0}, {(answers.Count == 0 ? 0 : usd * 100 / answers.Count):0.00} a question; {Tokens([.. answers.SelectMany(answer => answer.Used)])}");
        Line();
        Line("| | question | by | first | all | not spoken | cents |");
        Line("|---|---|---|---|---|---|---|");
        for (var i = 0; i < answers.Count; i++)
        {
            var answer = answers[i];
            Line($"| {i + 1} | {Cell(answer.Question.Text)} | {(answer.IsEmpty ? "nobody" : IsByAi(answer) ? "AI" : "PC")} | {Seconds(answer.First)} | {Seconds(answer.Last)} | {answer.Fates.Count(fate => fate.IsStopped)} | {answer.Usd * 100:0.00} |");
        }
        for (var i = 0; i < answers.Count; i++)
        {
            var answer = answers[i];
            if (i == 0 || answers[i - 1].Moment != answer.Moment) Line($"\n## {answer.Scene.Name}, {answer.Moment.Name}, minute {answer.Moment.At / 60:0}");
            Line($"\n**{i + 1}. {answer.Question.Text}**{(answer.Question.Certainty < 0.9f ? $" (heard with {answer.Question.Certainty * 100:0} % certainty)" : "")}  \n*meant: {answer.Question.Meant}*\n");
            Line($"> {(answer.IsEmpty ? "(nothing)" : answer.Said)}\n");
            Line($"- {(answer.IsEmpty ? "nobody has answered" : IsByAi(answer) ? "the AI" : $"the PC, {answer.By}")}; first sentence after {Seconds(answer.First)} s, all of it after {Seconds(answer.Last)} s");
            foreach (var run in answer.Runs) Line($"- asked: {run.How}{(run.Calls.Count > 0 ? $"; it wanted {string.Join(", ", run.Calls)}" : "")}{(run.Because.Length > 0 ? $"; once more, because {run.Because}" : "")}");
            foreach (var fate in answer.Fates.Where(fate => fate.IsStopped)) Line($"- not spoken: \"{fate.Written}\"");
            foreach (var fate in answer.Fates.Where(fate => fate is { IsStopped: false, IsChanged: true })) Line($"- written: \"{fate.Written}\", spoken: \"{fate.Spoken}\"");
            if (answer.Used.Count > 0) Line($"- {answer.Usd * 100:0.00} cents; {Tokens(answer.Used)}");
        }
        return page.ToString();

        void Line(string text = "") => page.Append(text).Append('\n');
    }

    private void Fill(System.Text.Json.Utf8JsonWriter json, IReadOnlyList<TalkAnswer> answers, decimal usd, string end)
    {
        json.WriteStartObject();
        json.WriteString("began", _began);
        json.WriteString("end", end);
        json.WriteString("missing", missing);
        json.WriteNumber("cents", Math.Round(usd * 100, 3));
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
            json.WriteString("by", answer.IsEmpty ? "nobody" : IsByAi(answer) ? "ai" : answer.By);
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
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteNumber("tokens_new", answer.Used.Sum(used => used.FreshTokens + used.CacheWriteTokens));
            json.WriteNumber("tokens_from_cache", answer.Used.Sum(used => used.CachedTokens));
            json.WriteNumber("tokens_written", answer.Used.Sum(used => used.OutputTokens));
            json.WriteNumber("cents", Math.Round(answer.Usd * 100, 3));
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

    private static bool IsByAi(TalkAnswer answer) => answer is { IsEmpty: false, By.Length: 0 };

    private static List<double> Order(IEnumerable<double> values) => [.. values.Where(value => !double.IsNaN(value)).Order()];

    /// <summary>The middle one, and what nine of ten stay below.</summary>
    private static string Middle(IReadOnlyList<double> values) => Order(values) is { Count: > 0 } all ? $"{Seconds(all[all.Count / 2])} s (nine of ten within {Seconds(all[(int)(all.Count * 0.9)])} s)" : "-";

    private static string Seconds(double value) => double.IsNaN(value) ? "-" : value.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Tokens(IReadOnlyList<AiUsage> used) =>
        $"tokens: {used.Sum(use => use.FreshTokens + use.CacheWriteTokens)} new, {used.Sum(use => use.CachedTokens)} from the cache, {used.Sum(use => use.OutputTokens)} written";

    private static string Cell(string text) => text.Replace("|", "/", StringComparison.Ordinal);
}
