using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class PhrasesTests
{
    private static readonly Units Metric = new(true, true);

    /// <summary>What the engineer says by himself goes through the same check as the words of an AI, with several sets of values.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Every_fixed_sentence_is_true_when_its_facts_are(Language language)
    {
        var agree = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        var wrong = new List<string>();
        var number = 0;
        foreach (var call in Phrases.Calls)
            foreach (var part in Phrases.Find(call).Cases)
                foreach (var wording in part.Wordings.Where(wording => Enum.GetValues<Character>().Any(character => Phrases.IsFor(wording, language, character))))
                    foreach (var text in new[] { wording.Short, wording.Long }.Distinct())
                    {
                        // Another one of the six sets for every sentence.
                        var sheet = SampleFacts.For(part, number++ % SampleFacts.Sets, Metric);
                        var result = new SentenceCheck(language, sheet, isOurs: true).Check(agree.Agree(text, sheet), brief: text == wording.Short);
                        if (!result.Ok) wrong.Add($"{call}: {text} {result.Complaint}");
                    }
        Assert.True(number > 400);
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void Every_call_speaks_all_languages_in_all_characters()
    {
        var missing = from call in Phrases.Calls
                      from part in Phrases.Find(call).Cases
                      from language in Enum.GetValues<Language>()
                      from character in Enum.GetValues<Character>()
                      where !part.Wordings.Exists(wording => Phrases.IsFor(wording, language, character))
                      select $"{call} {language} {character}";
        Assert.True(!missing.Any(), string.Join('\n', missing));
    }

    [Fact]
    public void What_cannot_wait_is_short_and_the_same_from_every_character()
    {
        foreach (var call in Phrases.Calls.Select(Phrases.Find).Where(call => call.Urgency == 0))
            foreach (var wording in call.Cases.SelectMany(part => part.Wordings))
            {
                Assert.Equal("any", wording.Character);
                Assert.InRange(wording.Long.Split(' ').Length, 1, 9);
            }
    }

    /// <summary>The quiet stretches of a lap last 6 to 8 seconds, and the driver should have time to think too.</summary>
    [Fact]
    public void The_short_form_fits_a_straight()
    {
        var tooLong = new List<string>();
        foreach (var language in Enum.GetValues<Language>())
            foreach (var call in Phrases.Calls.Where(call => !call.StartsWith("sum.", StringComparison.Ordinal))) // these are only read
                foreach (var sheet in SampleFacts.For(call, 0, Metric))
                    if (new Phrases(language, Character.Motivator, new SpeakingTime(language)).Say(call, sheet, room: 0) is { Seconds: > 5.5f } line) tooLong.Add($"{line.Text} {line.Seconds:0.0} s");
        Assert.True(tooLong.Count == 0, string.Join('\n', tooLong));
    }

    [Fact]
    public void There_is_a_long_form_when_there_is_room_and_a_short_one_when_not()
    {
        var sheet = SampleFacts.For("fuel.short", 0, Metric)[0];
        Assert.Equal("Faltam onze voltas e meia de combustível.", Say(3));
        Assert.Equal("Faltam onze voltas e meia de combustível. Tira o pé um pouco antes nas freadas fortes.", Say(8));

        string Say(float room) => new Phrases(Language.Brazil, Character.CalmPro, new SpeakingTime(Language.Brazil)).Say("fuel.short", sheet, room)!.Text;
    }

    [Fact]
    public void Characters_use_other_words_for_the_same_facts()
    {
        var sheet = SampleFacts.For("fuel.short", 0, Metric)[0];
        var lines = Enum.GetValues<Character>().Select(character => new Phrases(Language.English, character, new SpeakingTime(Language.English)).Say("fuel.short", sheet, room: 0)!).ToList();
        Assert.Equal(3, lines.Select(line => line.Text).Distinct().Count());
        Assert.All(lines, line => Assert.Equal(["fuel.short_laps"], line.Facts.Select(fact => fact.Path)));
    }

    [Theory]
    [InlineData("place.gained")]
    [InlineData("place.lost")]
    [InlineData("fuel.short")]
    [InlineData("limits.count")]
    [InlineData("praise.clean")]
    public void What_comes_often_does_not_always_sound_the_same(string call)
    {
        var sheet = SampleFacts.For(call, 0, Metric)[0];
        foreach (var language in Enum.GetValues<Language>())
            foreach (var character in Enum.GetValues<Character>())
            {
                var phrases = new Phrases(language, character, new SpeakingTime(language));
                Assert.NotEqual(phrases.Say(call, sheet)!.Text, phrases.Say(call, sheet)!.Text);
            }
    }

    /// <summary>What a driver hears on every lap: four ways to say it, one after the other, in whatever language, and none of them twice in a row where there is only room for the short form.</summary>
    [Theory]
    [InlineData("lap.time")]
    [InlineData("tip.what")]
    [InlineData("tip.now")]
    [InlineData("tip.better")]
    [InlineData("tip.same")]
    [InlineData("gap.ahead")]
    [InlineData("gap.behind")]
    [InlineData("coach.leaders")]
    public void What_comes_on_every_lap_has_four_wordings(string call)
    {
        const float endless = 1000;
        foreach (var sheet in SampleFacts.For(call, 0, Metric))
            foreach (var language in Enum.GetValues<Language>())
                foreach (var character in Enum.GetValues<Character>())
                {
                    string[] Four(float room)
                    {
                        var phrases = new Phrases(language, character, new SpeakingTime(language));
                        return [.. Enumerable.Range(0, 4).Select(_ => phrases.Say(call, sheet, room)!.Text)];
                    }
                    Assert.True(Four(endless).Distinct().Count() == 4, $"{call} {language} {character}: {string.Join(" / ", Four(endless))}");
                    // The time of a lap alone is the shortest there is.
                    if (call != "lap.time") Assert.All(Four(0).Zip(Four(0).Skip(1)), two => Assert.NotEqual(two.First, two.Second));
                }
    }

    [Fact]
    public void Nothing_is_said_without_its_facts()
    {
        var phrases = new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English));
        var empty = new FactSheet(Metric, true);
        Assert.Null(phrases.Say("fuel.short", empty));
        Assert.Equal("I don't have fuel numbers yet.", phrases.Say("answer.fuel", empty)!.Text);
    }

    [Theory]
    [InlineData(1, "Falta uma volta de combustível.")]
    [InlineData(2, "Faltam duas voltas de combustível.")]
    [InlineData(0.5f, "Falta meia volta de combustível.")]
    public void The_verb_agrees_with_the_number(float laps, string spoken)
    {
        var sheet = new FactSheet(Metric, true).Block("fuel").Add("short", laps, FactKind.Laps, 1);
        Assert.Equal(spoken, new Phrases(Language.Brazil, Character.CalmPro, new SpeakingTime(Language.Brazil)).Say("fuel.short", sheet, room: 0)!.Text);
    }
}
