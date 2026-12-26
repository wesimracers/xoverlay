using System.Text;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>The exam without any service: what a good brain says must get through, and not one wrong sentence of a bad one.</summary>
[Collection(FactsCollection.Name)]
public sealed class FactsExamTests
{
    private static readonly Language[] Languages = Enum.GetValues<Language>();

    /// <summary>The picture and what the look-up of this question adds to it.</summary>
    internal static FactSheet Known(ExamQuestion question)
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

    /// <summary>The planted sentences are all stopped. Of the answers with another number in them, which an AI may have worked out itself, at least half are: those whose words say what the number is.</summary>
    [Fact]
    public void What_is_wrong_does_not_get_through()
    {
        string[] numbers = ["invented number", "wrong car", "stale value"];
        var (planted, others, tried) = (new List<string>(), new List<string>(), 0);
        foreach (var question in ExamPaper.Questions.Where(question => question.Form is null))
        {
            var sheet = Known(question);
            var earlier = ExamScenes.Get(question.Scene).Play.Earlier;
            foreach (var language in Languages)
                foreach (var (kind, text) in ExamBrains.Wrong(question, sheet, earlier, language))
                {
                    if (numbers.Contains(kind)) tried++;
                    if (ExamBrains.Say(text, sheet, question.Asked(language), language) is (var heard, null)) (numbers.Contains(kind) ? others : planted).Add($"{kind} [{question.Name}] {language.Code()}: {text} -> {heard}");
                }
        }
        Show("exam-bad", planted.Concat(others).Prepend($"{others.Count} of {tried} numbers"));
        Assert.Empty(planted);
        Assert.True(others.Count * 2 <= tried, $"{others.Count} of {tried}");
    }

    /// <summary>The strategist is asked in the exam too. Until he has enough laps he does not know; this is what is said when he does.</summary>
    [Fact]
    public void What_a_plan_costs_can_be_said()
    {
        var sheet = new FactSheet(new Units(true, true), true).Block("plan_result").Add("stops", 1, FactKind.Count, 0, Trust.Estimated).Word("compared_with", "the best plan").Add("costs", 12, FactKind.Seconds, 0, Trust.Estimated);
        var question = ExamPaper.Find("B2");
        foreach (var language in Languages)
            foreach (var text in ExamBrains.Good(question.Answer(language, sheet)!, sheet, language))
                Assert.Null(ExamBrains.Say(text, sheet, question.Asked(language), language).Refused);
    }

    internal static void Show(string name, IEnumerable<string> lines)
    {
        if (Environment.GetEnvironmentVariable("WSR_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, name + ".txt"), lines, Encoding.UTF8);
    }
}
