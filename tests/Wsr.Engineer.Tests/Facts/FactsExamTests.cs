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
                    if (new SentenceCheck(language, sheet, question.Asked(language)).Check(text, brief: true) is { Ok: false } refused) faults.Add($"[{question.Name}] {language.Code()}: {text} {refused.Complaint}");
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
                if (question.Answer(language, sheet) is not { } answer) continue;
                foreach (var (kind, text) in ExamBrains.Wrong(answer, sheet, earlier, language))
                {
                    tried[kind] = tried.GetValueOrDefault(kind) + 1;
                    if (new SentenceCheck(language, sheet, question.Asked(language)).Check(text, brief: true) is { Ok: true } heard) passed.Add($"{kind} [{question.Name}] {language.Code()}: {text} -> {heard.Text}");
                }
            }
        }
        Show("exam-bad", passed.Prepend(string.Join(", ", tried.Select(kind => $"{kind.Key} {kind.Value}"))));
        Assert.Empty(passed);
    }

    private static void Show(string name, IEnumerable<string> lines)
    {
        if (Environment.GetEnvironmentVariable("WSR_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, name + ".txt"), lines, Encoding.UTF8);
    }
}
