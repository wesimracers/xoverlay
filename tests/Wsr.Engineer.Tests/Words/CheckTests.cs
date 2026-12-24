using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class CheckTests
{
    [Fact]
    public void True_sentences_pass_and_wrong_ones_do_not()
    {
        var sheet = Picture.Fixed();
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("right-and-wrong.txt"))
        {
            var result = new SentenceCheck(Languages.Parse(line[0]), sheet, line.ElementAtOrDefault(3) ?? "").Check(line[2]);
            if (result.Ok != (line[1] == "yes")) wrong.Add($"{line[2]} {result.Complaint}");
        }
        Assert.Empty(wrong);
    }

    /// <summary>
    /// 775 answers in the words an AI finds, with right and wrong values. The prototype let 7 of 100 numbers through that belonged to
    /// something else; its own ten sentences are among these.
    /// </summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Wrong_numbers_are_caught_and_right_ones_pass(Language language)
    {
        var random = new Random(5);
        var speaker = Speaker.For(language);
        var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        var (sentences, others, near, slotRefused, wordsRefused, otherPassed, nearPassed) = (0, 0, 0, 0, 0, 0, 0);
        foreach (var line in Picture.Lines("sentences.txt").Where(line => line[0] == language.Code()))
        {
            var needs = line[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(need => need.Split('=')[0], need => need.Split('=')[1]);
            var sheet = Picture.Random(random, needs);
            var written = phrases.Agree(line[3], sheet);
            var facts = SampleFacts.Paths(written).Distinct().Select(path => sheet.Facts.First(fact => fact.Path == path)).ToList();
            sentences++;
            if (!Passes(written)) slotRefused++;
            if (!Passes(With(null, 0))) wordsRefused++;
            var numbers = facts.Where(fact => !float.IsNaN(fact.Value)).ToList();
            if (numbers.Count == 0) continue;
            // One value of the sentence becomes that of another fact, then it is a little off.
            var one = numbers[random.Next(numbers.Count)];
            var strangers = sheet.Facts.Where(fact => fact.Kind == one.Kind && fact.Path != one.Path && fact.Value > 0.35f && !SoundsLike(one, fact.Value)).ToList();
            if (strangers.Count > 0)
            {
                others++;
                if (Passes(With(one, strangers[random.Next(strangers.Count)].Value))) otherPassed++;
            }
            var off = one.Value + (one.Kind is FactKind.LapTime or FactKind.Seconds or FactKind.SecondsPerLap or FactKind.LitresPerLap && one.Value is < 10 or > 80 ? 0.3f : one.Kind is FactKind.Place or FactKind.LapNumber or FactKind.Count or FactKind.Points or FactKind.Places ? 1 : MathF.Ceiling(3 + (one.Value * 0.13f)));
            if (SoundsLike(one, off)) continue;
            near++;
            if (Passes(With(one, off))) nearPassed++;

            bool Passes(string text) => new SentenceCheck(language, sheet, line[1]).Check(text).Ok;
            bool SoundsLike(in Fact fact, float value) => speaker.Say(fact with { Value = value }) == speaker.Say(fact);
            string With(Fact? changed, float value)
            {
                var text = written;
                foreach (var fact in facts) text = text.Replace($"{{{fact.Path}}}", speaker.Say(changed?.Path == fact.Path ? fact with { Value = value } : fact));
                return text;
            }
        }
        Assert.True(sentences > 50);
        Assert.Equal(0, slotRefused);
        Assert.InRange(wordsRefused, 0, sentences / 50);
        Assert.InRange(otherPassed, 0, others / 25);
        Assert.InRange(nearPassed, 0, near / 25);
    }

    [Fact]
    public void A_short_answer_is_about_what_was_asked()
    {
        Assert.True(Answer("How is fuel?", "Eleven laps."));
        Assert.False(Answer("How is fuel?", "Twenty-two laps."));
        Assert.True(Answer("Gap to the car behind?", "Six point one, and growing."));
        Assert.False(Answer("Gap to the car behind?", "Three point eight."));
        Assert.False(Answer("", "Three point eight."));

        static bool Answer(string question, string answer) => new SentenceCheck(Language.English, Picture.Fixed(), question).Check(answer).Ok;
    }

    [Fact]
    public void The_next_sentence_goes_on_about_the_same_car_and_a_refused_one_leaves_no_trace()
    {
        var check = new SentenceCheck(Language.English, Picture.Fixed());
        Assert.True(check.Check("Moreau is next.").Ok);
        Assert.False(check.Check("Ruiz is closing.").Ok);
        Assert.True(check.Check("Three point eight, and you're closing.").Ok);
    }

    [Theory]
    [InlineData("P four, six point one ahead of Ruiz.", "me.place behind.gap_s")]
    [InlineData("Copy.", "")]
    public void The_facts_a_sentence_rests_on_are_kept_for_the_proof(string sentence, string paths) => Assert.Equal(paths, string.Join(' ', new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Facts.Select(fact => fact.Path)));

    [Theory]
    [InlineData("Fourteen laps left in these tyres.", "About fourteen laps left in these tyres.")]
    [InlineData("I think the plan is lap seventy-one.", "I think the plan is lap seventy-one.")]
    [InlineData("The plan is lap seventy-one.", "The plan is lap seventy-one, I think.")]
    [InlineData("Front left, seventy-one percent.", "Front left, seventy-one percent, measured twenty-two laps ago.")]
    [InlineData("Front left was at seventy-one percent at the last stop.", "Front left was at seventy-one percent at the last stop.")]
    [InlineData("Gap ahead, three point eight.", "Gap ahead, three point eight.")]
    public void Forecasts_and_old_values_are_marked_but_not_twice(string written, string spoken) => Assert.Equal(spoken, new SentenceCheck(Language.English, Picture.Fixed()).Check(written).Text);

    [Theory]
    [InlineData("The new wing is definitely faster.", ProblemKind.TooSure)]
    [InlineData("Lower the rear pressures by one psi.", ProblemKind.Pressure)]
    [InlineData("He took you out, that was his fault.", ProblemKind.Crash)]
    [InlineData("Hamilburg is behind you.", ProblemKind.Name)]
    [InlineData("Car 63 is closing.", ProblemKind.Name)]
    [InlineData("An LMP3 is coming.", ProblemKind.Name)]
    [InlineData("Box this lap.", ProblemKind.Claim)]
    [InlineData("It's raining.", ProblemKind.Claim)]
    [InlineData("Gap ahead, three point nine.", ProblemKind.Number)]
    public void What_the_engineer_must_not_say_is_refused_by_its_reason(string sentence, ProblemKind kind) => Assert.Contains(new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Problems, problem => problem.Kind == kind);

    [Fact]
    public void The_complaint_names_the_words_and_the_right_fact()
    {
        var complaint = new SentenceCheck(Language.English, Picture.Fixed()).Check("Car behind, three point eight.").Complaint;
        Assert.Contains("\"three point eight\"", complaint);
        Assert.Contains("ahead.gap_s", complaint);
        Assert.Contains("behind", complaint);
    }

    [Fact]
    public void Proven_may_be_said_once_it_is()
    {
        var sheet = new FactSheet(new Units(true, true), true).Block("test").Word("verdict", "proven").Add("better_by", 0.3f, FactKind.SecondsPerLap, 1);
        Assert.True(new SentenceCheck(Language.English, sheet).Check("Proven better, about three tenths a lap.").Ok);
    }
}
