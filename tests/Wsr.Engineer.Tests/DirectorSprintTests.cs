using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>
/// A race of five minutes with four classes, on laps of 29 seconds. Whoever waits there for five clean laps, for ten minutes or for a plan says nothing at
/// all between the start and the flag. "wsr-lab engineer scene=short" prints it with everything he kept to himself.
/// </summary>
public sealed class DirectorSprintTests
{
    private const string Table =
        """
        0:51 P six after the start, one place up.
        3:17 GTP coming, two point seven.
        4:47 Two laps to go, P six.
        5:14 Last lap.
        5:32 That's the flag. We finish P seven.
        5:56 Four seconds behind the winner. Pace cost you the most, three seconds.
        """;

    /// <summary>When this table changes, read it like a driver: is every line worth hearing, right, short and said once?</summary>
    [Fact]
    public void Five_minutes_on_an_oval_from_the_start_to_the_flag()
    {
        var race = Play(TalkLevel.Normal);
        var said = new StringBuilder();
        foreach (var (from, _, text, _) in race.Line.Heard) said.AppendLine($"{TimeSpan.FromSeconds(from - Planted.ShortOval.Formation):m\\:ss} {text}");
        var table = said.ToString().ReplaceLineEndings("\n").TrimEnd();
        Assert.True(table == Table.ReplaceLineEndings("\n"), "This is what he says now. Would you leave him on?\n" + table + "\n\n" + race.Story());
    }

    /// <summary>Whoever he drives and whatever happens: he is not silent, he does not chatter, and he says nothing twice.</summary>
    [Theory]
    [InlineData(3, 1), InlineData(12, 2), InlineData(16, 3), InlineData(24, 1), InlineData(38, 3)]
    public void Everybody_hears_enough_and_nobody_too_much(int player, int seed)
    {
        foreach (var level in Enum.GetValues<TalkLevel>())
        {
            var race = Play(level, Planted.ShortOval with { Player = player, Seed = seed });
            var own = race.Line.Heard.Where(heard => heard.Until - heard.From > 1 && !heard.Call.Name.StartsWith("flag.", StringComparison.Ordinal) && heard.From < 360).ToList();
            Assert.True(race.Times("flag.last-lap") == 1 && race.Times("flag.finish") == 1, $"{level}: the end of the race is missing\n{race.Story()}");
            // One in two laps, and the one he may be ahead.
            Assert.True(own.Count <= 6, $"{level}: {own.Count} calls\n{race.Story()}");
            Assert.True(own.Count >= (level == TalkLevel.Quiet ? 0 : 2), $"{level}: {own.Count} calls\n{race.Story()}");
            for (var i = 1; i < own.Count; i++) Assert.True(own[i].From - own[i - 1].Until > 25, $"{level}: {own[i].Text} comes too soon\n{race.Story()}");
            Assert.Equal(own.Count, own.Select(heard => heard.Text).Distinct().Count());
        }
    }

    /// <summary>In his place he hears of the start and of the last laps, and at the quiet level only of what comes from behind.</summary>
    [Fact]
    public void Each_level_has_its_own_measure()
    {
        string[] Calls(TalkLevel level) => [.. Play(level).Said.Distinct()];
        Assert.DoesNotContain(Calls(TalkLevel.Quiet), name => name is "start.place" or "laps.left" or "race.close");
        Assert.Contains("traffic.first", Calls(TalkLevel.Quiet));
        Assert.Contains("start.place", Calls(TalkLevel.Normal));
        Assert.Contains("laps.left", Calls(TalkLevel.Normal));
    }

    /// <summary>
    /// The sentence waits up to 40 seconds for a quiet place. In a crowd of ten cars two others may be between them by then, or he has gone past.
    /// </summary>
    [Theory]
    [InlineData(5, 3), InlineData(38, 19), InlineData(24, 19), InlineData(38, 7)]
    public void The_rival_he_names_is_the_next_car_at_the_moment_he_says_it(int player, int seed)
    {
        var race = Stage(TalkLevel.Normal, Planted.ShortOval with { Player = player, Seed = seed });
        var past = new List<(double At, int[] Places, double[] Distances)>();
        race.Then = state => past.Add((state.Now, [.. Enumerable.Range(0, Frame.MaxCars).Select(state.Standings.PlaceOf)], [.. Enumerable.Range(0, Frame.MaxCars).Select(car => state.Frame.Cars[car].RaceDistance)]));
        race.Run(440, 0.2);
        foreach (var (from, _, text, call) in race.Line.Heard.Where(heard => heard.Call.Name == "race.close"))
        {
            var (_, places, distances) = past.FindLast(look => look.At <= from);
            var (mine, his, side) = (places[race.Race.Me], places[call.Car], distances[call.Car] < distances[race.Race.Me] ? "behind" : "ahead");
            var named = call.Line!.Facts.Single(fact => fact.Path == "fight.place").Value;
            Assert.True(Math.Abs(mine - his) == 1 && named == Math.Min(mine, his) && text.Contains(side, StringComparison.Ordinal), $"\"{text}\" at {from:f1}: he is P{his} and {side}, the driver P{mine}\n{race.Story()}");
        }
    }

    /// <summary>His log keeps what he did not say too. A reason that comes back every second would push out what he has said.</summary>
    [Theory]
    [InlineData(TalkLevel.Quiet), InlineData(TalkLevel.Normal), InlineData(TalkLevel.Talkative)]
    public void What_he_keeps_to_himself_does_not_come_again_and_again(TalkLevel level)
    {
        var race = Play(level);
        Assert.InRange(race.Director.Calls.All.Count(remark => remark.Call == "race.close"), 1, 4);
        Assert.InRange(race.Director.Calls.All.Count(), 6, 14);
    }

    /// <summary>The number is still right, but the words are not: the car behind has gone past while the sentence waited.</summary>
    [Fact]
    public void A_sentence_that_waits_is_made_again_when_its_words_are_not_right_any_more()
    {
        DirectorRace race = null!;
        race = Stage(TalkLevel.Normal, Planted.ShortOval with { Player = 24, Seed = 19 }, (call, state, rules, subject) => call != "race.close" ? RacePicture.For(call, state, rules, subject)
            : new FactSheet(rules.Units, false).Block("fight").Word("he_is", race.Line.Prepared.Exists(early => early.Name == call) ? "ahead" : "behind").Add("place", 3, FactKind.Place));
        race.Run(Planted.ShortOval.Formation + 130, 0.2);
        Assert.Equal("Car behind is your rival for P three.", race.Line.Prepared.First(early => early.Name == "race.close").Line!.Text);
        Assert.Equal("Car ahead is your rival for P three.", race.Line.Heard.First(heard => heard.Call.Name == "race.close").Text);
    }

    /// <summary>A longer race has enough to tell: strategy, stops, tyres. There nothing of this is said.</summary>
    [Fact]
    public void A_long_race_stays_as_it_was()
    {
        var race = new DirectorRace(DirectorRace.Calm).Run(3000);
        Assert.Empty(race.Said.Intersect(["start.place", "laps.left", "race.close", "traffic.first"]));
    }

    /// <summary>In an hour on the short oval he hears of the first two that come, and after that only of a whole group.</summary>
    [Fact]
    public void In_a_long_race_on_a_short_oval_the_first_faster_cars_are_told()
    {
        var race = Play(TalkLevel.Normal, Planted.ShortOval with { RaceSeconds = 3600, FuelAtStart = 1 }, 1500);
        var told = race.Line.Heard.Where(heard => heard.Call.Name is "traffic.first" or "traffic.group").ToList();
        Assert.Equal("traffic.first", told[0].Call.Name);
        Assert.True(told.Count >= 2, race.Story());
        Assert.All(told.Skip(2), heard => Assert.Contains("cars", heard.Text, StringComparison.Ordinal));
        Assert.Empty(race.Said.Intersect(["start.place", "laps.left", "race.close"]));
    }

    /// <summary>Whoever starts from the pits hears where he is when he drives out, and not "after the start".</summary>
    [Fact]
    public void Nobody_speaks_of_the_start_to_who_was_not_there()
    {
        var race = new DirectorRace(Planted.ShortOval, knowledge: new KeptKnowledge()) { Alone = false };
        race.Game = frame =>
        {
            Planted.Apart(frame, race.Info);
            if (frame.SessionTime < Planted.ShortOval.Formation + 25) (frame.Cars[16].OnPitRoad, frame.Cars[16].Spot, frame.Cars[16].Speed, frame.Player.Speed) = (true, TrackSpot.PitStall, 0, 0);
        };
        race.Run(200, 0.2);
        Assert.Equal(0, race.Times("start.place"));
    }

    private static DirectorRace Play(TalkLevel level, DemoScript? script = null, double seconds = 440) => Stage(level, script ?? Planted.ShortOval).Run(seconds, 0.2);

    private static DirectorRace Stage(TalkLevel level, DemoScript script, Func<string, RaceState, PictureRules, CallSubject, FactSheet>? facts = null)
    {
        var race = new DirectorRace(script, set: settings => settings.Engineer.TalkLevel = level, knowledge: new KeptKnowledge(), facts: facts) { Alone = false };
        race.Game = frame => Planted.Apart(frame, race.Info);
        return race;
    }
}
