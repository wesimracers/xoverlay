using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class NumbersTests
{
    [Fact]
    public void Every_number_of_a_sentence_is_found_and_nothing_else()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("numbers.txt"))
        {
            var wanted = line.Length > 2 && line[2].Length > 0 ? line[2].Split(", ") : [];
            var found = Find(Languages.Parse(line[0]), line[1]);
            // "Lap twelve two stops" is one row of numbers with two parts.
            if (found.Count < wanted.Length) found = [.. found.SelectMany(number => number.Parts.Count > 0 ? number.Parts : [number])];
            if (found.Count != wanted.Length || !wanted.Index().All(want => Means(found[want.Index], want.Item))) wrong.Add(line[1]);
        }
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void What_the_engineer_says_is_understood_as_the_same_value(Language language)
    {
        var speaker = Speaker.For(language);
        var wrong = new List<string>();
        void Try(string path, FactKind kind, float value, bool brief = false)
        {
            var fact = new Fact(path, kind, value, "", default);
            var said = speaker.Say(fact, brief)!;
            if (Find(language, said) is not [var number] || !number.Meanings.Any(meaning => Matching.Fits(meaning, fact, number.Limit, out _))) wrong.Add($"{value}: {said}");
        }
        for (var i = 1; i < 700; i++) Try("ahead.gap_s", FactKind.Seconds, i / 10f);
        for (var i = 1; i < 60; i++) Try("ahead.gap_change_s_per_lap", FactKind.SecondsPerLap, i / 20f);
        for (var i = 450; i < 1900; i += 3) Try("me.last_lap_time", FactKind.LapTime, i / 10f, brief: i % 2 == 0);
        for (var i = 1; i < 240; i++) Try("fuel.left_laps", FactKind.Laps, i / 2f);
        for (var i = 1; i < 400; i++) Try("fuel.left_l", FactKind.Litres, i / 4f);
        for (var i = 100; i < 450; i += 3) Try("fuel.use_l_per_lap", FactKind.LitresPerLap, i / 100f);
        for (var i = 1; i <= 100; i++) Try("tyres.lf_tread_pct", FactKind.Percent, i);
        for (var i = 1; i < 900; i += 7) Try("session.left_min", FactKind.Minutes, i);
        for (var i = 1; i < 130; i++) Try("stop.on_lap", FactKind.LapNumber, i);
        for (var i = 1; i < 70; i++) Try("me.place", FactKind.Place, i);
        for (var i = 1; i < 30; i++) Try("me.gained", FactKind.Places, i);
        for (var i = 1; i < 30; i++) Try("limits.points", FactKind.Points, i);
        for (var i = -9; i < 60; i++) Try("weather.track_c", FactKind.Celsius, i);
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Car_numbers_keep_their_digits(Language language)
    {
        foreach (var number in Enumerable.Range(0, 1000).Select(number => number.ToString()).Concat(["007", "00", "01", "066"]))
            Assert.Equal(number, Assert.Single(Find(language, Speaker.For(language).CarNumber(number))).Digits);
    }

    private static List<FoundNumber> Find(Language language, string text)
    {
        var lexicon = Lexicon.For(language);
        return new NumberFinder(lexicon, Token.Split(text, lexicon)).Find();
    }

    /// <summary>"2.3 Seconds": a number without a unit can be seconds too. "any" = no unit was said.</summary>
    private static bool Means(FoundNumber found, string wanted)
    {
        var (value, name) = wanted.Split(' ') is [var left, var right] ? (left, right) : throw new FormatException(wanted);
        if (name == "Name") return found.Digits == value && found.Can(FactKind.Name);
        FactKind? kind = name switch { "any" => null, "Stops" => FactKind.Count, _ => Enum.Parse<FactKind>(name) };
        return found.Meanings.Any(meaning => Math.Abs(meaning.Value - double.Parse(value)) < 0.0001
            && (kind is null || meaning.Kind == kind || (kind == FactKind.Seconds && meaning.Kind is null or FactKind.SecondsPerLap)));
    }
}
