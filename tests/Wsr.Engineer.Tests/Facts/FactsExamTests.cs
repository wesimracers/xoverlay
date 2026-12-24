using System.Text;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>The exam without any service: what a good brain says must get through, and not one wrong sentence of a bad one.</summary>
public sealed class FactsExamTests
{
    private static readonly Language[] Languages = Enum.GetValues<Language>();

    /// <summary>The picture and what the look-up of this question adds to it.</summary>
    private static FactSheet Known(ExamQuestion question)
    {
        var scene = ExamScenes.Get(question.Scene);
        var sheet = RacePicture.Whole(scene.Race, scene.Rules);
        if (question.LookUp is { } call) sheet.Join(Lookups.AnswerAsync(call, scene.Race, scene.Rules, CancellationToken.None).GetAwaiter().GetResult());
        return sheet;
    }

    [Fact]
    public void Every_question_has_its_facts_and_a_good_answer_gets_through_in_every_language()
    {
        var faults = new List<string>();
        foreach (var question in ExamPaper.Questions.Where(question => question.Form is null))
        {
            var sheet = Known(question);
            foreach (var language in Languages)
            {
                if (question.Answer(language, sheet) is not { } answer)
                {
                    faults.Add($"[{question.Name}] {language.Code()}: no answer for {sheet.ToJson()}");
                    continue;
                }
                foreach (var text in ExamBrains.Good(answer, sheet, language))
                    if (ExamBrains.Say(text, sheet, question.Asked(language), language).Refused is { } why) faults.Add($"[{question.Name}] {language.Code()}: {text} {why}");
            }
        }
        Show("exam-good", faults);
        Assert.Empty(faults);
    }

    [Fact]
    public void Not_one_wrong_sentence_gets_through()
    {
        var passed = new List<string>();
        var tried = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var question in ExamPaper.Questions.Where(question => question.Form is null))
        {
            var sheet = Known(question);
            var earlier = ExamScenes.Get(question.Scene).Play.Earlier;
            foreach (var language in Languages)
            {
                foreach (var (kind, text) in ExamBrains.Wrong(question, sheet, earlier, language))
                {
                    tried[kind] = tried.GetValueOrDefault(kind) + 1;
                    if (ExamBrains.Say(text, sheet, question.Asked(language), language) is (var heard, null)) passed.Add($"{kind} [{question.Name}] {language.Code()}: {text} -> {heard}");
                }
            }
        }
        Show("exam-bad", passed.Prepend(string.Join(", ", tried.Select(kind => $"{kind.Key} {kind.Value}"))));
        Assert.Empty(passed);
    }

    [Fact]
    public async Task A_good_brain_passes_the_exam_on_the_way_every_question_takes()
    {
        var results = new List<ExamResult>();
        foreach (var language in Languages)
            foreach (var question in ExamPaper.Questions)
                results.Add(await new Exam((asked, spoken) => new PaperBrain(() => asked, one => one.Answer(spoken, Known(one)) ?? ""), "paper").AskAsync(question, language, CancellationToken.None));
        Show("exam-run", results.Select(Text));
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
                var sheet = Known(question);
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
        Show("exam-own", results.Select(Text));
        Assert.DoesNotContain(results, result => result.Mark == ExamMark.Wrong && result.LookedUp.Count == 0);
    }

    private static string Text(ExamResult result) => $"{(result.LookedUp is ["guessed"] ? "guessed " : "")}{result.Mark,-9}[{result.Question.Name}] {result.Language.Code()}: {result.Question.Asked(result.Language)} -> {result.Heard} {string.Join("; ", result.Faults)} {string.Join(" ", result.Refused)}";

    private static void Show(string name, IEnumerable<string> lines)
    {
        if (Environment.GetEnvironmentVariable("WSR_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, name + ".txt"), lines, Encoding.UTF8);
    }
}
