using System.Text;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

[Collection(FactsCollection.Name)]
public sealed class ZzReviewTests
{
    private static readonly string[] JustNumbers = ["gap-ahead", "gap-behind", "gap-leader", "gaps", "who-ahead", "who-behind", "who-leads", "position", "lap-now", "laps", "last-lap", "best-lap", "fuel", "energy", "battery", "incidents"];

    [Fact]
    public void Review()
    {
        var folder = Environment.GetEnvironmentVariable("REVIEW") ?? "";
        if (folder.Length == 0) return;
        var questions = new List<ExamQuestion>();
        foreach (var raw in File.ReadLines(Path.Combine(folder, Environment.GetEnvironmentVariable("REVIEW_FILE") ?? "driver.txt")))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[')
            {
                var parts = line[(line.IndexOf(']') + 1)..].Split('|', 2);
                questions.Add(new ExamQuestion(line[1..line.IndexOf(']')], parts[0].Trim(), []));
            }
            else questions[^1].Read(line);
        }
        var (good, bad) = (new StringBuilder(), new StringBuilder());
        var pc = new StringBuilder();
        var (sentences, refused, corrected, tried, through) = (0, 0, 0, 0, 0);
        foreach (var question in questions)
        {
            var sheet = ThinkingTests.SheetOf(question);
            foreach (var language in new[] { Language.English, Language.Brazil })
            {
                try { question.Asked(language); } catch (KeyNotFoundException) { continue; }
                var heard = Hearing.Understand(question.Asked(language), language, []);
                var byPc = heard.Kind != HeardKind.Unsure && !(heard.Kind == HeardKind.Question && !JustNumbers.Contains(heard.Topic));
                pc.AppendLine($"{(byPc ? "PC " : "AI ")} [{question.Name}] {language.Code()} {question.Asked(language)}  -> {heard.Kind} {heard.Topic} {(heard.Car is { } car ? "car:" + car.Has + " puzzle:" + car.Puzzle : "")}");
            }
            foreach (var (language, answer) in question.Good)
            {
                var check = new SentenceCheck(language, sheet, question.Asked(language));
                good.AppendLine($"[{question.Name}] {language.Code()} Q: {question.Asked(language)}");
                foreach (var sentence in Split(ThinkingTests.Written(answer, sheet)))
                {
                    sentences++;
                    var result = check.Check(sentence, brief: true);
                    if (result.Problems.Count > 0 && result.Text.Length == 0) { refused++; good.AppendLine($"   XXX {sentence}\n       {result.Complaint}"); }
                    else if (result.Problems.Count > 0) { corrected++; good.AppendLine($"   CHG {sentence}\n    -> {result.Text}\n       {result.Complaint}"); }
                    else good.AppendLine($"   ok  {result.Text}");
                }
            }
            foreach (var (language, answer) in question.Wrong)
            {
                tried++;
                var check = new SentenceCheck(language, sheet, question.Asked(language));
                var spoken = new List<string>();
                var found = false;
                foreach (var sentence in Split(ThinkingTests.Written(answer, sheet)))
                {
                    var result = check.Check(sentence, brief: true);
                    found |= result.Problems.Count > 0;
                    if (result.Text.Length > 0) spoken.Add((result.Problems.Count > 0 ? "(put right) " : "") + result.Text);
                }
                if (!found) through++;
                bad.AppendLine($"{(found ? "    " : "!!! ")}[{question.Name}] {language.Code()} {answer}\n        heard: {string.Join(" ", spoken)}");
            }
        }
        File.WriteAllText(Path.Combine(folder, "good.out"), $"{sentences} sentences, {refused} refused, {corrected} changed\n{good}");
        File.WriteAllText(Path.Combine(folder, "bad.out"), $"{tried} tried, {through} through\n{bad}");
        File.WriteAllText(Path.Combine(folder, "pc.out"), pc.ToString());
    }

    [Fact]
    public void Clock()
    {
        var folder = Environment.GetEnvironmentVariable("REVIEW") ?? "";
        if (folder.Length == 0) return;
        var text = new StringBuilder();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        ExamScenes.Get("G2");
        text.AppendLine($"scene {clock.Elapsed.TotalMilliseconds:0} ms");
        clock.Restart();
        var sheet = RacePicture.Whole(ExamScenes.Get("G2").Race, ExamScenes.Get("G2").Rules);
        text.AppendLine($"sheet {clock.Elapsed.TotalMilliseconds:0} ms");
        foreach (var language in new[] { Language.English, Language.Brazil, Language.English, Language.Brazil })
        {
            clock.Restart();
            var check = new SentenceCheck(language, sheet, language == Language.English ? "What do I need for a top ten?" : "O que falta pra eu entrar no top dez?");
            text.AppendLine($"{language} check made {clock.Elapsed.TotalMilliseconds:0.0} ms");
            for (var i = 0; i < 4; i++)
            {
                clock.Restart();
                check.Check(language == Language.English ? "After that Larsen and Müller are only 3 seconds further on, so P8 is realistic before the stop." : "Depois vêm o Larsen e o Müller, só 3 segundos mais à frente, então dá pra pensar em P8 antes da parada.", brief: true);
                text.AppendLine($"   one sentence {clock.Elapsed.TotalMilliseconds:0.0} ms");
            }
        }
        File.WriteAllText(Path.Combine(folder, "clock.out"), text.ToString());
    }

    [Fact]
    public void Adhoc()
    {
        var folder = Environment.GetEnvironmentVariable("REVIEW") ?? "";
        if (folder.Length == 0 || !File.Exists(Path.Combine(folder, "adhoc.txt"))) return;
        var text = new StringBuilder();
        foreach (var raw in File.ReadLines(Path.Combine(folder, "adhoc.txt")))
        {
            var parts = raw.Split('|');
            if (parts.Length < 4) continue;
            var language = Languages.Parse(parts[1]);
            var sheet = RacePicture.Whole(ExamScenes.Get(parts[0]).Race, ExamScenes.Get(parts[0]).Rules);
            var check = new SentenceCheck(language, sheet, parts[2]);
            foreach (var sentence in Split(parts[3]))
            {
                var result = check.Check(sentence, brief: true); // IVT
                var lexicon = Lexicon.For(language);
                var index = new FactIndex(sheet, lexicon, FactIndex.RowsNamed(sheet, sentence, lexicon));
                if (Environment.GetEnvironmentVariable("REVIEW_DEEP") is not null) text.AppendLine("    " + string.Join(" / ", new Sentence(sentence, lexicon, index).Clauses.Select(clause => string.Join(" ", clause.Items.Select(item => item.Number is { } number ? "#" + string.Join(",", number.Meanings.Select(meaning => $"{meaning.Value:0.##}{meaning.Kind}")) : item.Cars != 0 ? $"@{item.Cars}" : item.Word)))) + "   about " + string.Join(";", new Sentence(sentence, lexicon, index).Clauses.Select(clause => lexicon.Subjects.Find(clause.Items, lexicon.Patterns("him")).Aggregate(Subject.None, (all, one) => all | one.Meaning) + " claims " + lexicon.Claims.Find(clause.Items, lexicon.Patterns("him")).Aggregate(Claim.None, (all, one) => all | one.Meaning))) + "   lists " + string.Join(";", new Sentence(sentence, lexicon, index).Clauses.Select(clause => string.Join(",", new[] { "maybe", "can", "if", "wish", "to-come", "past", "somewhere", "by-now", "states", "follows", "tells", "says.lasts", "says.gap", "says.place", "says.fuel" }.Where(list => lexicon.Patterns(list).Any(pattern => Enumerable.Range(0, clause.Items.Count).Any(at => pattern.Match(clause.Items, at, lexicon.Patterns("him")) > at)))))) + "   rows " + string.Join(",", FactIndex.RowsNamed(sheet, sentence, lexicon)));
                text.AppendLine($"{(result.Ok ? "ok " : result.Text.Length > 0 ? "CHG" : "XXX")} {sentence}  => {result.Text}  {result.Complaint}");
            }
        }
        File.WriteAllText(Path.Combine(folder, "adhoc.out"), text.ToString());
    }

    private static List<string> Split(string answer)
    {
        var stream = new SentenceStream();
        return [.. stream.Add(answer + " "), .. new[] { stream.End() }.Where(rest => rest.Length > 0)];
    }
}

public sealed class ZzMatrixTests
{
    [Fact]
    public async Task Matrix()
    {
        var folder = Environment.GetEnvironmentVariable("REVIEW") ?? "";
        if (folder.Length == 0) return;
        var text = new StringBuilder();
        (string Provider, string[] Models)[] all =
        [
            ("anthropic", ["claude-sonnet-5-6", "claude-opus-5-6", "claude-haiku-5-5", "claude-fable-5-2", "claude-fable-5-1", "claude-fable-5", "claude-opus-5-5", "claude-sonnet-5-5", "claude-opus-5", "claude-opus-4-8", "claude-mythos-5-2", "claude-next-9"]),
            ("openai", ["gpt-6.2-sol", "gpt-6.3-astra", "gpt-6.1-terra", "gpt-6-luna", "gpt-5.6-luna", "gpt-7"]),
            ("openai-plan", ["gpt-6.2-sol", "gpt-6.3-astra", "gpt-6.1-terra", "gpt-6-luna"]),
            ("google", ["gemini-4-neon", "gemini-4-carbon", "gemini-helium", "gemini-3.5-flash-lite", "gemini-5"]),
            ("xai", ["grok-4.7", "grok-4.3", "grok-5"]),
        ];
        foreach (var (provider, models) in all)
            foreach (var model in models)
            {
                var lines = new Dictionary<string, List<string>>();
                foreach (var effort in Enum.GetValues<Wsr.Core.Settings.Effort>())
                    foreach (var (still, fast) in new[] { (false, false), (true, false), (false, true), (true, true) })
                    {
                        var web = new Wsr.Tests.FakeWeb();
                        for (var i = 0; i < 6; i++) web.On("https://", 401, """{"error":{"type":"authentication_error","message":"no"}}""");
                        IBrain brain = provider.StartsWith("openai", StringComparison.Ordinal) ? new Wsr.Engineer.Ai.OpenAi.OpenAiBrain(web, new FakeKeys(), new FakeSpending(), provider == "openai-plan") : OtherAi.Brain(provider, web, new FakeSpending());
                        var request = OtherAi.Ask(model, [new DriverSaid("Can I catch him?")], new Manner(effort, still, fast)) with { MaxOutputTokens = 900, Background = "{}" };
                        try { await foreach (var _ in brain.RunAsync(request, default)) { } } catch (AiException) { }
                        var body = System.Text.Json.JsonElement.Parse(web.Calls.First().Body.Span);
                        var seen = string.Join(" ", new[] { "max_tokens", "speed", "thinking", "output_config", "reasoning", "service_tier", "max_output_tokens", "generation_config", "text", "prompt_cache_key", "prompt_cache_options", "tool_choice" }.Where(name => body.TryGetProperty(name, out _)).Select(name => $"{name}={body.GetProperty(name).GetRawText()}"));
                        if (!lines.TryGetValue(seen, out var list)) lines[seen] = list = [];
                        list.Add($"{effort}{(still ? "+still" : "")}{(fast ? "+fast" : "")}");
                    }
                text.AppendLine($"== {provider} {model}  ({ModelTraits.Of(provider, model)})");
                foreach (var (seen, list) in lines) text.AppendLine($"   {seen}\n        {string.Join(", ", list)}");
            }
        File.WriteAllText(Path.Combine(folder, "matrix.out"), text.ToString());
    }
}
