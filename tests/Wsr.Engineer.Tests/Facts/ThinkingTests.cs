using System.Globalization;
using System.Text.RegularExpressions;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>What a good AI says to a question that needs somebody who thinks gets through, sentence by sentence; what the facts prove wrong is stopped or put right.</summary>
[Collection(FactsCollection.Name)]
public sealed class ThinkingTests
{
    [Fact]
    public void A_good_engineer_may_talk()
    {
        var (sentences, refused) = (new HashSet<string>(), new List<string>());
        foreach (var question in ExamPaper.Thinking)
        {
            var sheet = SheetOf(question);
            foreach (var (language, answer) in question.Good)
            {
                var check = new SentenceCheck(language, sheet, question.Asked(language));
                foreach (var sentence in Split(Written(answer, sheet)))
                {
                    sentences.Add(sentence);
                    var result = check.Check(sentence, brief: true);
                    if (result.Problems.Count > 0) refused.Add($"[{question.Name}] {language.Code()}: {sentence}  {result.Complaint}");
                }
            }
        }
        FactsExamTests.Show("thinking-good", refused.Prepend($"{sentences.Count} sentences, {refused.Count} refused"));
        Assert.True(sentences.Count >= 200, $"{sentences.Count} sentences");
        Assert.True(refused.Count * 100 <= sentences.Count * 2, string.Join('\n', refused));
    }

    [Fact]
    public void Nothing_wrong_is_spoken_as_it_stands()
    {
        var (tried, passed) = (0, new List<string>());
        foreach (var question in ExamPaper.Thinking)
        {
            var sheet = SheetOf(question);
            foreach (var (language, answer) in question.Wrong)
            {
                tried++;
                var check = new SentenceCheck(language, sheet, question.Asked(language));
                if (Split(Written(answer, sheet)).All(sentence => check.Check(sentence, brief: true).Problems.Count == 0)) passed.Add($"[{question.Name}] {language.Code()}: {Written(answer, sheet)}");
            }
        }
        FactsExamTests.Show("thinking-wrong", passed.Prepend($"{tried} tried, {passed.Count} got through"));
        Assert.True(tried >= 60, $"{tried} tried");
        Assert.Empty(passed);
    }

    internal static FactSheet SheetOf(ExamQuestion question) => RacePicture.Whole(ExamScenes.Get(question.Scene).Race, ExamScenes.Get(question.Scene).Rules);

    private static List<string> Split(string answer)
    {
        var stream = new SentenceStream();
        return [.. stream.Add(answer + " "), .. new[] { stream.End() }.Where(rest => rest.Length > 0)];
    }

    /// <summary>"[ahead.gap_s+2]" is what the AI reads there and two more, "~" a whole number.</summary>
    internal static string Written(string text, FactSheet sheet) => Regex.Replace(text, @"\[([a-z_0-9.]+)(~)?([+-][0-9.]+)?\]", match =>
    {
        var fact = sheet.Facts.FirstOrDefault(fact => fact.Path == match.Groups[1].Value);
        Assert.True(fact.Path is not null, $"{match.Value} is not in {sheet.ToJson()}");
        if (float.IsNaN(fact.Value)) return fact.Text;
        var value = fact.Value + (match.Groups[3].Success ? float.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
        var tenths = (int)MathF.Round(value * 10);
        if (fact.Kind == FactKind.LapTime) return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
        return match.Groups[2].Success ? MathF.Round(value).ToString("0", CultureInfo.InvariantCulture) : MathF.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
    });
}
