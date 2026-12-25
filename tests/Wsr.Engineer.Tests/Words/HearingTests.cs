using Wsr.Core.Model;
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
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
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

    [Fact]
    public void What_a_driver_orders_for_his_stop_is_understood_in_all_languages()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("ordered.txt"))
            if (Text(Hearing.Understand(line[1], Languages.Parse(line[0])).Wish) is var heard && heard != line[2]) wrong.Add($"{line[0]} \"{line[1]}\" is {line[2]}, not {heard}");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>Nobody wants to hear "four new tyres, yes?" when he has asked something or speaks of his car.</summary>
    [Theory]
    [InlineData("said.txt")]
    [InlineData("puzzles.txt")]
    [InlineData("for-a-brain.txt")]
    public void What_he_asks_and_what_he_says_of_his_car_is_no_order(string file)
    {
        string[] orders = ["Fill her up at the next stop.", "Fill the tank.", "Fill it up.", "Put in a full tank.", "P\u00f5e um litro a mais."];
        var wrong = Picture.Lines(file).Where(line => !orders.Contains(line[1]) && Hearing.Understand(line[1], Languages.Parse(line[0])).Kind == HeardKind.PitOrder).Select(line => $"{line[0]} {line[1]}").ToList();
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>In the order of the file: fuel, tyres, windscreen, repair, answer.</summary>
    private static string Text(StopWish? wish)
    {
        if (wish is null) return "nothing";
        var tyres = wish.Tyres switch
        {
            null => "", PitService.None => "no tyres", PitService.AllTyres => "tyres",
            var some => "tyres" + string.Concat(new[] { (PitService.LeftFront, " lf"), (PitService.RightFront, " rf"), (PitService.LeftRear, " lr"), (PitService.RightRear, " rr") }.Where(wheel => (some & wheel.Item1) != 0).Select(wheel => wheel.Item2)),
        };
        string[] parts =
        [
            wish.Fuel switch
            {
                StopFuel.Unsaid => "", StopFuel.Nothing => "no fuel", StopFuel.ToTheEnd => "fuel to the end", StopFuel.FullTank => "full tank", StopFuel.Some => "some fuel",
                _ => $"{wish.Change switch { > 0 => "+", < 0 => "-", _ => "" }}{wish.Amount:0.##}{wish.Unit switch { StopUnit.Litres => " L", StopUnit.Gallons => " gal", StopUnit.Laps => " laps", StopUnit.Percent => " %", _ => "" }}",
            },
            tyres + (wish.Kind == '\0' ? "" : $" {wish.Kind}"), wish.IsTwo ? "which two" : "", wish.Keeps == 0 ? "" : "keeps" + string.Concat(new[] { (PitService.LeftFront, " lf"), (PitService.RightFront, " rf"), (PitService.LeftRear, " lr"), (PitService.RightRear, " rr") }.Where(wheel => (wish.Keeps & wheel.Item1) != 0).Select(wheel => wheel.Item2)),
            wish.Windscreen switch { true => "windscreen", false => "no windscreen", _ => "" }, wish.FastRepair switch { true => "repair", false => "no repair", _ => "" }, wish.Nothing ? "all off" : "",
            wish.Agrees switch { true => "yes", false => "no", _ => "" },
        ];
        return (wish.Names && !wish.IsOrder ? "open " : "") + string.Join(", ", parts.Where(part => part.Length > 0));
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
