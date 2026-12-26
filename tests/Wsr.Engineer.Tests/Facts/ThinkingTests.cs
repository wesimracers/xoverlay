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
        foreach (var question in ExamPaper.Thinking.Concat(ExamPaper.Driver))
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
        Assert.True(sentences.Count >= 2150, $"{sentences.Count} sentences");
        Assert.True(refused.Count * 100 <= sentences.Count, string.Join('\n', refused));
    }

    [Fact]
    public void Nothing_wrong_is_spoken_as_it_stands()
    {
        var (tried, passed) = (0, new List<string>());
        foreach (var question in ExamPaper.Thinking.Concat(ExamPaper.Driver))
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
        Assert.True(tried >= 480, $"{tried} tried");
        Assert.Empty(passed);
    }

    /// <summary>The whole class stands in the data, and a wrong number about the last of them is as wrong as one about the next.</summary>
    [Fact]
    public void Also_of_a_car_far_away_a_wrong_number_is_put_right()
    {
        var sheet = SheetOf(ExamPaper.Find("stop-or-stay"));
        var row = sheet.Facts.Last(fact => fact.Path.StartsWith("field_", StringComparison.Ordinal)).Path.Split('.')[0];
        var name = sheet.Text(row + ".name")!.Split(' ')[^1];
        Assert.Equal("behind", sheet.Text(row + ".side"));
        foreach (var (language, right, wrong) in ((Language, string, string)[])[(Language.English, "{0} is {1} s behind you.", "{0} is 2 s behind you."), (Language.Brazil, "O {0} está a {1} s, atrás de você.", "O {0} está a 2 s, atrás de você."), (Language.Spain, "{0} va a {1} s por detrás.", "{0} va a 2 s por detrás.")])
        {
            var check = new SentenceCheck(language, sheet, "");
            // From ten seconds on nobody counts tenths.
            var gap = MathF.Round(sheet.Value(row + ".gap_s"));
            Assert.True(check.Check(string.Format(CultureInfo.InvariantCulture, right, name, gap)).Ok);
            var put = check.Check(string.Format(CultureInfo.InvariantCulture, wrong, name));
            Assert.True(put.Problems.Count == 1 && put.Facts.Any(fact => fact.Path == row + ".gap_s"), $"{language.Code()}: {put.Text} {put.Complaint}");
            Assert.Equal(check.Check(string.Format(CultureInfo.InvariantCulture, right, name, gap)).Text, put.Text);
        }
    }

    /// <summary>What the AI is held against in the app: the picture of now, and what seldom changes.</summary>
    internal static FactSheet SheetOf(ExamQuestion question)
    {
        var (race, rules) = (ExamScenes.Get(question.Scene).Race, ExamScenes.Get(question.Scene).Rules);
        var sheet = RacePicture.Whole(race, rules);
        sheet.Join(RacePicture.Seldom(race, rules));
        return sheet;
    }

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
