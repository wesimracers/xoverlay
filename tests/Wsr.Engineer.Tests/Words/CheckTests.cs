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

    [Fact]
    public void Flags_stops_places_weather_and_damage_are_never_made_up()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("claims.txt"))
        {
            var sheet = SampleFacts.For(new Phrases.Case(line[1].Split(' '), []), 0, new Units(true, true));
            var result = new SentenceCheck(Languages.Parse(line[0]), sheet).Check(line[3]);
            if (result.Ok != (line[2] == "yes")) wrong.Add($"{line[1]}: {line[3]} {result.Complaint}");
        }
        Assert.Empty(wrong);
    }

    /// <summary>The words that say the opposite of what a sentence relies on.</summary>
    private static readonly Dictionary<string, string> Opposites = new()
    {
        ["closing"] = "growing", ["growing"] = "closing", ["me"] = "him", ["him"] = "me", ["drying"] = "wetter", ["dry"] = "very wet", ["no"] = "yes", ["box"] = "stay_out", ["stay_out"] = "box",
    };

    /// <summary>An answer in the words an AI finds, with the facts it speaks of.</summary>
    private sealed record Answer(Language Language, string Question, string Written, FactSheet Sheet, IReadOnlyDictionary<string, string> Needs, int Seed)
    {
        public List<Fact> Facts { get; } = [.. SampleFacts.Paths(Written).Distinct().Select(path => Sheet.Facts.First(fact => fact.Path == path))];

        public bool Passes(string text, FactSheet? sheet = null) => new SentenceCheck(Language, sheet ?? Sheet, Question).Check(text).Ok;

        /// <summary>With the numbers in words, one of them changed.</summary>
        public string Spoken(Fact? changed = null, float value = 0)
        {
            var text = Written;
            foreach (var fact in Facts) text = text.Replace($"{{{fact.Path}}}", Speaker.For(Language).Say(changed?.Path == fact.Path ? fact with { Value = value } : fact));
            return text;
        }
    }

    /// <summary>All of a language, on another race picture each.</summary>
    private static IEnumerable<Answer> Answers(Language language)
    {
        var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        var seeds = new Random(5);
        foreach (var line in Picture.Lines("sentences.txt").Where(line => line[0] == language.Code()))
        {
            var needs = line[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(need => need.Split('=')[0], need => need.Split('=')[1]);
            var seed = seeds.Next();
            var sheet = Picture.Random(new Random(seed), needs);
            yield return new Answer(language, line[1], phrases.Agree(line[3], sheet), sheet, needs, seed);
        }
    }

    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void True_answers_pass(Language language)
    {
        var answers = Answers(language).ToList();
        Assert.True(answers.Count > 300);
        Assert.Empty(answers.Where(answer => !answer.Passes(answer.Written)).Select(answer => answer.Written));
        Assert.Empty(answers.Where(answer => !answer.Passes(answer.Spoken())).Select(answer => answer.Spoken()));
    }

    /// <summary>The number or the {path} of something else, and a number that is a little off. The prototype let 7 of 100 through, in far simpler sentences.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Wrong_numbers_are_caught(Language language)
    {
        var random = new Random(5);
        var speaker = Speaker.For(language);
        var (others, near) = (0, 0);
        List<string> otherPassed = [], pathPassed = [], nearPassed = [];
        foreach (var answer in Answers(language))
        {
            var numbers = answer.Facts.Where(fact => !float.IsNaN(fact.Value)).ToList();
            if (numbers.Count == 0) continue;
            var one = numbers[random.Next(numbers.Count)];
            var strangers = answer.Sheet.Facts.Where(fact => fact.Kind == one.Kind && fact.Value > 0.35f && !IsRight(fact.Value)).ToList();
            if (strangers.Count > 0)
            {
                others++;
                var other = strangers[random.Next(strangers.Count)];
                if (answer.Passes(answer.Spoken(one, other.Value))) otherPassed.Add(answer.Spoken(one, other.Value));
                var swapped = answer.Written.Replace($"{{{one.Path}}}", $"{{{other.Path}}}");
                if (answer.Passes(swapped)) pathPassed.Add(swapped);
            }
            // "Four seconds" for 3.7 is only rounded, "four point four" is wrong.
            var off = one.Value + one.Kind switch
            {
                FactKind.LapTime or FactKind.Seconds or FactKind.SecondsPerLap or FactKind.LitresPerLap when one.Value is < 9 or > 80 => MathF.Round(one.Value + 0.3f, 1) % 1 == 0 ? 0.7f : 0.3f,
                FactKind.Place or FactKind.LapNumber or FactKind.Count or FactKind.Points or FactKind.Places => 1,
                _ => MathF.Ceiling(3 + (one.Value * 0.13f)),
            };
            if (IsRight(off)) continue;
            near++;
            if (answer.Passes(answer.Spoken(one, off))) nearPassed.Add(answer.Spoken(one, off));

            // A tenth is only rounded; how fast a gap changes and who is faster by how much is the same to the driver.
            bool IsRight(float value) => answer.Sheet.Facts.Any(fact => Same(fact.Path) == Same(one.Path) && (Math.Abs(value - fact.Value) < 0.11f || speaker.Say(fact with { Value = value }) == speaker.Say(fact)));
        }
        AssertFew(otherPassed, others);
        AssertFew(pathPassed, others);
        AssertFew(nearPassed, near);

        static string Same(string path) => path.Replace("gap_change", "faster_by");
    }

    /// <summary>"Closing" while the gap grows, "box" when the call is to stay out.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Wrong_directions_are_caught(Language language)
    {
        var passed = new List<string>();
        var turned = 0;
        foreach (var answer in Answers(language))
        {
            var other = answer.Needs.ToDictionary(need => need.Key, need => Opposites.GetValueOrDefault(need.Value, need.Value));
            if (answer.Needs.All(need => other[need.Key] == need.Value)) continue;
            turned++;
            if (answer.Passes(answer.Written, Picture.Random(new Random(answer.Seed), other))) passed.Add(answer.Written);
        }
        Assert.True(turned > 50);
        AssertFew(passed, turned);
    }

    /// <summary>One of forty may pass: what is ambiguous to a listener, or right when rounded.</summary>
    private static void AssertFew(List<string> passed, int all) => Assert.True(passed.Count <= all / 40, $"{passed.Count} of {all}: {string.Join(" / ", passed)}");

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

    [Fact]
    public void The_drivers_own_class_names_no_other_car()
    {
        var sheet = new FactSheet(new Units(true, true), true).Block("me").Word("class", "GTP").Add("place", 4, FactKind.Place)
            .Block("ahead").Word("car", "8").Word("class", "GTP").Add("gap", 3.8f, FactKind.Seconds, 1);
        Assert.True(new SentenceCheck(Language.English, sheet).Check("You're P4 in GTP.").Ok);
        Assert.False(new SentenceCheck(Language.English, sheet).Check("You're P3 in GTP.").Ok);
    }

    [Theory]
    [InlineData("P four, six point one ahead of Ruiz.", "me.place behind.gap_s")]
    [InlineData("Copy.", "")]
    public void The_facts_a_sentence_rests_on_are_kept_for_the_proof(string sentence, string paths) =>
        Assert.Equal(paths, string.Join(' ', new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Facts.Select(fact => fact.Path)));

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
    public void What_the_engineer_must_not_say_is_refused_by_its_reason(string sentence, ProblemKind kind) =>
        Assert.Contains(new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Problems, problem => problem.Kind == kind);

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
