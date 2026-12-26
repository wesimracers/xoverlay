using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>The exam on the way every question takes in the app, with brains of our own: a good one, a bad one and none at all.</summary>
[Collection(FactsCollection.Name)]
public sealed class FactsExamRunTests
{
    private static readonly Language[] Languages = Enum.GetValues<Language>();

    [Fact]
    public async Task A_good_brain_passes_the_exam_on_the_way_every_question_takes()
    {
        var results = new List<ExamResult>();
        foreach (var language in Languages)
            foreach (var question in ExamPaper.Questions)
                results.Add(await new Exam((asked, spoken) => new PaperBrain(() => asked, one => one.Answer(spoken, FactsExamTests.Known(one)) ?? ""), "paper").AskAsync(question, language, CancellationToken.None));
        FactsExamTests.Show("exam-run", results.Select(Text));
        Assert.All(results, result => Assert.True(result.Mark == ExamMark.Right && result.Refused.Count == 0, Text(result)));
    }

    /// <summary>He says it wrong, and when he is told so he says it wrong again. The driver hears the part before it, or that he got it mixed up.</summary>
    [Fact]
    public async Task Of_a_bad_brain_the_driver_hears_nothing_wrong()
    {
        var results = new List<(string Kind, string Wrong, ExamResult Result)>();
        foreach (var language in Languages)
            foreach (var question in ExamPaper.Questions.Where(question => question.Form is null && question.After.Length == 0))
            {
                var sheet = FactsExamTests.Known(question);
                foreach (var mistake in ExamPaper.Mistakes.Where(mistake => mistake.While.All(condition => Phrases.Holds(condition, sheet))).GroupBy(mistake => mistake.Kind).Select(same => same.First()))
                {
                    var wrong = mistake.Texts[language];
                    results.Add((mistake.Kind, wrong, await new Exam((_, _) => new PaperBrain(() => question, _ => $"{question.Answer(language, sheet)} {wrong}"), "paper").AskAsync(question, language, CancellationToken.None)));
                }
            }
        Assert.All(results, wrong => Assert.DoesNotContain(wrong.Wrong, wrong.Result.Heard, StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_needs_somebody_who_thinks_gets_through_on_the_way_every_question_takes()
    {
        foreach (var question in ExamPaper.Thinking.Where((_, number) => number % 4 == 0))
            foreach (var (language, answer) in question.Good.Take(1))
            {
                var written = ThinkingTests.Written(answer, ThinkingTests.SheetOf(question));
                var result = await new Exam((_, _) => new PaperBrain(() => question, _ => written), "paper").AskAsync(question, language, CancellationToken.None);
                Assert.Empty(result.Refused);
                // The voice gets words: no digit is left.
                Assert.DoesNotContain(result.Heard, char.IsAsciiDigit);
                Assert.True(result.Heard.Length > answer.Length / 2, result.Heard);
            }
    }

    /// <summary>
    /// A real service goes through the same exam. Here it is a pretend one: it first makes an old number up, is told so, and then
    /// says it right. The seconds and the cents are counted, and the question went out with the picture and all look-ups.
    /// </summary>
    [Fact]
    public async Task A_service_is_examined_with_its_mistakes_and_its_costs()
    {
        var (web, till) = (new FakeWeb(), new FakeSpending());
        var (address, model) = OtherAi.Of("anthropic");
        foreach (var answer in new[] { "You can go to the end on this tank.", "Fuel for 17 laps." }) web.On(address, _ => OtherAi.Stream(
            """{"type":"message_start","message":{"usage":{"input_tokens":1000,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":1}}}""",
            """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""",
            $$$"""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"{{{answer}}}"}}""",
            """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":10}}""",
            """{"type":"message_stop"}"""));
        var exam = new Exam((_, _) => OtherAi.Brain("anthropic", web, till), model, cost: () => till.All.Sum(usage => PriceList.CostOf(usage, new DateOnly(2026, 12, 24)).Usd));

        var result = await exam.AskAsync(ExamPaper.Find("F2"), Language.English, CancellationToken.None);

        Assert.Equal((ExamMark.Right, "Fuel for seventeen laps."), (result.Mark, result.Heard));
        Assert.Contains("on this tank", Assert.Single(result.Refused), StringComparison.Ordinal);
        Assert.True(result.Seconds > 0 && result.Cents > 0.8m, $"{result.Seconds} s, {result.Cents} cents");
        var body = FakeWeb.BodyOf(web.Calls.First());
        Assert.All(Lookups.All, tool => Assert.Contains($"\"{tool.Name}\"", body, StringComparison.Ordinal));
        Assert.Contains("How many laps in the tank?", body, StringComparison.Ordinal);
        Assert.Contains("left_laps", body, StringComparison.Ordinal);
    }

    /// <summary>What the app is sure to have understood it answers without asking any service, so that must never be wrong.</summary>
    [Fact]
    public void Without_a_brain_nothing_wrong_is_said()
    {
        var results = (from language in Languages from question in ExamPaper.Questions select Exam.AskWithoutBrain(question, language)).ToList();
        FactsExamTests.Show("exam-own", results.Select(Text));
        Assert.DoesNotContain(results, result => result.Mark == ExamMark.Wrong && result.LookedUp.Count == 0);
    }

    private static string Text(ExamResult result) => $"{(result.LookedUp is ["guessed"] ? "guessed " : "")}{result.Mark,-9}[{result.Question.Name}] {result.Language.Code()}: {result.Question.Asked(result.Language)} -> {result.Heard} {string.Join("; ", result.Faults)} {string.Join(" ", result.Refused)}";
}
