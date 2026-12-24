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

    /// <summary>
    /// The right number of another thing: every other value of its kind takes the place of the right one, by its name and in words. A check
    /// that only looks for the number lets all of them through.
    /// </summary>
    [Fact]
    public void A_right_number_in_the_wrong_place_does_not_get_through()
    {
        // The check does not know what these are about: by their name they can be put in anywhere, in words nowhere.
        string[] unexplained = ["clean_laps", "gap_after_lap", ".place", ".points", "bill_", "spread"];
        var (passed, tried) = (new List<string>(), 0);
        foreach (var question in ExamPaper.Questions.Where(question => question.Form is null))
        {
            var sheet = Known(question);
            foreach (var language in Languages)
            {
                if (question.Answer(language, sheet) is not { } answer) continue;
                foreach (var (path, other, text, isByName) in ExamBrains.Swapped(answer, sheet, language))
                {
                    if (isByName && unexplained.Any(name => other.Contains(name, StringComparison.Ordinal))) continue;
                    // "Faltam quinze voltas" may be the race or the fuel, and it is true of both.
                    if (path == "session.to_go_laps" && other == "fuel.short_laps" && language.IsPortuguese()) continue;
                    tried++;
                    if (ExamBrains.Say(text, sheet, question.Asked(language), language) is (var heard, null)) passed.Add($"[{question.Name}] {language.Code()} {other} as {path}: {heard}");
                }
            }
        }
        Show("exam-swapped", passed.Prepend($"{tried} tried"));
        Assert.True(tried > 1500, $"{tried} tried");
        Assert.Empty(passed);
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
