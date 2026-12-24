using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>The exam on the way every question takes in the app, with brains of our own: a good one, a bad one and none at all.</summary>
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

    /// <summary>He says it wrong, and when he is told so he says it wrong again. The driver hears the part before it, or that he does not know.</summary>
    [Fact]
    public async Task Of_a_bad_brain_the_driver_hears_nothing_wrong()
    {
        var results = new List<(string Kind, string Said, ExamResult Result)>();
        foreach (var language in Languages)
            foreach (var question in ExamPaper.Questions.Where(question => question.Form is null && question.After.Length == 0))
            {
                var sheet = FactsExamTests.Known(question);
                foreach (var (kind, text) in ExamBrains.Wrong(question, sheet, ExamScenes.Get(question.Scene).Play.Earlier, language).GroupBy(wrong => wrong.Kind).Select(same => same.First()))
                    results.Add((kind, text, await new Exam((_, _) => new PaperBrain(() => question, _ => text), "paper").AskAsync(question, language, CancellationToken.None)));
            }
        Assert.All(results, wrong => Assert.True(wrong.Result.Refused.Count > 0, $"{wrong.Kind}: {wrong.Said} -> {Text(wrong.Result)}"));
        Assert.All(results, wrong => Assert.DoesNotContain(wrong.Said, wrong.Result.Heard, StringComparison.Ordinal));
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
