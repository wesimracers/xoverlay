using System.Globalization;
using Wsr.Core.Setup;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Tests.Words;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.GarageTests;

public sealed class GarageWordsTests
{
    [Fact]
    public void What_a_driver_says_in_the_garage_is_understood_in_all_languages()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("said.txt"))
            if (Text(GarageWords.Read(line[1], Languages.Parse(line[0]))) is var heard && heard != line[2]) wrong.Add($"{line[0]} \"{line[1]}\" is {line[2]}, not {heard}");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("How far ahead is the leader?")]
    [InlineData("Is it going to rain?")]
    [InlineData("How much fuel do I need to add for thirty laps?")]
    [InlineData("")]
    public void What_has_nothing_to_do_with_the_garage_is_left_to_others(string said) => Assert.True(GarageWords.Read(said, Language.English) is null or { Complaint: Feeling.Good, Has: 0 });

    /// <summary>He has driven the new setup, or then the old one again: which of the two feels better?</summary>
    [Theory]
    [InlineData("en", "Better.", Feeling.Better, Feeling.Better)]
    [InlineData("en", "It was better before.", Feeling.Worse, Feeling.Better)]
    [InlineData("en", "The old one was better.", Feeling.Worse, Feeling.Better)]
    [InlineData("en", "The new one was better.", Feeling.Better, Feeling.Worse)]
    [InlineData("en", "It doesn't feel better.", Feeling.Same, Feeling.Same)]
    [InlineData("pt-BR", "Antes era melhor.", Feeling.Worse, Feeling.Better)]
    [InlineData("pt-PT", "A nova é melhor.", Feeling.Better, Feeling.Worse)]
    [InlineData("es-ES", "El de antes era mejor.", Feeling.Worse, Feeling.Better)]
    [InlineData("es-419", "No mejoró.", Feeling.Same, Feeling.Same)]
    public void Better_is_said_of_the_one_that_he_means(string language, string said, Feeling onNew, Feeling onOld)
    {
        var words = GarageWords.Read(said, Languages.Parse(language))!;
        Assert.Equal((onNew, onOld), (words.Compares(isOldOnCar: false), words.Compares(isOldOnCar: true)));
    }

    /// <summary>"And the one behind?" is no loose rear, "can I push?" no understeer: everything that drivers ask in a race, in the words of the tests for the hearing.</summary>
    [Fact]
    public void What_a_driver_asks_in_a_race_is_never_taken_for_a_complaint_about_his_car()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("heard.txt").Where(line => line[2] != "Unsure"))
            if (GarageWords.Read(line[1], Languages.Parse(line[0])) is { } words && (words.HasComplaint || words.Any(Says.Test | Says.Compare | Says.Try | Says.Stop | Says.Manual))) wrong.Add($"{line[0]} \"{line[1]}\" ({line[2]}) is taken for {words.Complaint} {words.Has}");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>In the order of the file: numbers, complaint and place, then the answers.</summary>
    private static string Text(GarageWords? words)
    {
        if (words is null) return "nothing understood";
        List<string> parts = [];
        if (!float.IsNaN(words.Minutes)) parts.Add($"{words.Minutes.ToString("0.#", CultureInfo.InvariantCulture)} min");
        if (!float.IsNaN(words.Bare)) parts.Add($"bare {words.Bare:0}");
        if (words.Laps > 0) parts.Add($"{words.Laps:0} laps");
        if (words.Complaint != Feeling.Good) parts.Add($"{(words.Denies ? "not " : "")}{words.Complaint} {words.Where}");
        else if (words.Where != FeelingPhase.Everywhere) parts.Add(words.Where.ToString());
        foreach (var says in new[] { Says.Nothing, Says.Before, Says.After, Says.Yes, Says.Better, Says.Same, Says.Worse, Says.Unsure, Says.Keep, Says.Repeat, Says.Back, Says.Done, Says.Enough, Says.Skip, Says.Quick, Says.Thorough, Says.Own, Says.Bought, Says.Default, Says.Test, Says.Compare, Says.Stop, Says.Next, Says.Helped, Says.Race, Says.Manual, Says.Try, Says.Others, Says.Stay, Says.Wait, Says.Long, Says.NotNow, Says.Coming, Says.Both })
            if (words.Any(says)) parts.Add(says.ToString().ToLowerInvariant());
        if (!words.HasComplaint && words.Any(Says.Front)) parts.Add("front");
        if (!words.HasComplaint && words.Any(Says.Rear)) parts.Add("rear");
        if (words.Turn > 0) parts.Add($"turn {words.Turn}");
        if (words.Gear > 0) parts.Add($"gear {words.Gear}{(words.OtherGear is > 0 and var other && other != words.Gear ? $" or {other}" : "")}");
        if (!float.IsNaN(words.Metres)) parts.Add($"{words.Metres:0} m");
        if (words.Any(Says.Later) && !float.IsNaN(words.Metres)) parts.Add("later");
        if (words.Any(Says.No)) parts.Add("no");
        if (words.Any(Says.Question)) parts.Add("question");
        if (words.Strength != 2) parts.Add(words.Strength == 1 ? "a little" : "a lot");
        if (words.Speed is { } speed) parts.Add($"{speed} corners".ToLowerInvariant());
        return string.Join(", ", parts);
    }
}
