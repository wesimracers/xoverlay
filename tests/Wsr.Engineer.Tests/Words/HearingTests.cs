using Wsr.Core.Race;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class HearingTests
{
    [Fact]
    public void Short_questions_and_orders_are_understood_and_the_rest_is_left_to_the_AI()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("heard.txt"))
            if (Text(Hearing.Understand(line[1], Languages.Parse(line[0]))) is var heard && heard != line[2]) wrong.Add($"{line[0]} \"{line[1]}\" is {line[2]}, not {heard}");
        Assert.Empty(wrong);
    }

    [Fact]
    public void Every_topic_and_every_quick_button_has_an_answer()
    {
        var topics = Picture.Lines("heard.txt").Select(line => Hearing.Understand(line[1], Languages.Parse(line[0])))
            .Where(heard => heard.Kind == HeardKind.Question).Select(heard => heard.Topic).Distinct().ToList();
        Assert.True(topics.Count > 15);
        Assert.All(topics.Concat(["fuel", "gap-ahead", "gap-behind", "position", "last-lap", "tyres", "pit", "weather", "damage", "what-was-that", "what-did-i-miss"]),
            topic => Assert.Contains("answer." + topic, Phrases.Calls));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("the")]
    [InlineData("uh")]
    [InlineData("Which wing should I run in the rain with more fuel?")]
    public void What_makes_no_sense_or_is_too_much_is_not_answered(string said) => Assert.Equal(HeardKind.Unsure, Hearing.Understand(said, Language.English).Kind);

    [Fact]
    public void A_driver_who_mixes_in_English_is_understood_in_every_language()
    {
        foreach (var language in Enum.GetValues<Language>()) Assert.Equal(new Heard(HeardKind.Question, "gap-ahead"), Hearing.Understand("gap ahead?", language));
    }

    [Fact]
    public void The_recogniser_gets_the_racing_words_of_the_drivers_country()
    {
        Assert.All(Enum.GetValues<Language>(), language => Assert.InRange(Hearing.RacingWords(language).Distinct().Count(), 50, 100));
        Assert.Contains("freada", Hearing.RacingWords(Language.Brazil));
        Assert.Contains("travagem", Hearing.RacingWords(Language.Portugal));
    }

    /// <summary>"Order GapUnder 1.5 Behind", "fuel", "SayAgain", "Reply stay".</summary>
    private static string Text(Heard heard) => heard switch
    {
        { Kind: HeardKind.Question, Corner: > 0 } => $"{heard.Topic} {heard.Corner}",
        { Kind: HeardKind.Question } => heard.Topic,
        { Kind: HeardKind.StopOrder } => ("StopOrder " + heard.Topic).TrimEnd(),
        { Kind: HeardKind.Reply } => $"Reply {heard.Topic}",
        { Order: { } order } => $"Order {order.When} {order.Value:0.##} {order.Side}"
            + (order.Topic.Length > 0 && order.When is OrderWhen.EveryLaps or OrderWhen.InLaps or OrderWhen.OnLap or OrderWhen.InMinutes ? " " + order.Topic : "")
            + (order.ForLaps > 0 ? $" for{order.ForLaps}" : ""),
        _ => heard.Kind.ToString(),
    };
}
