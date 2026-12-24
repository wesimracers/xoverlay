using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>The driver sits in the garage, looks at a replay and asks. The answer is about the moment that he sees.</summary>
public sealed class DayOneAnswerTests
{
    private static readonly PictureRules Open = new(new Units(true, true), Names: true, BoughtSetups: true);

    /// <summary>The same race as the one that is running, a while before.</summary>
    private static RaceState Then(double seconds)
    {
        var (race, frame, simulator) = (new RaceState(NoKnowledge.Instance) { IsPast = true }, new Frame(), new RaceSimulator(DirectorRace.Calm));
        simulator.RunUntil(seconds, 0.1, frame, _ => race.Update(frame, simulator.Info));
        return race;
    }

    private static DirectorRace InReplay(out RaceState then)
    {
        var race = new DirectorRace();
        race.To(6, 0.5f);
        race.Game = frame => (frame.Player.InReplay, frame.Player.Driving) = (true, false);
        race.Run(2);
        race.Race.OnScreen = then = Then(330);
        Assert.True(then.Fuel.LapsLeft > race.Race.Fuel.LapsLeft + 1, $"{then.Fuel.LapsLeft} and {race.Race.Fuel.LapsLeft}");
        return race;
    }

    private static float Said(DirectorRace race, string topic, string path)
    {
        var before = race.Line.Heard.Count;
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: topic), race.Race));
        Assert.True(race.Until(() => race.Line.Heard.Count > before, 20), race.Story());
        return race.Line.Heard[^1].Call.Facts.Facts.Single(fact => fact.Path == path).Value;
    }

    [Fact]
    public void A_quick_question_beside_a_replay_is_answered_with_the_numbers_of_then()
    {
        var race = InReplay(out var then);
        Assert.Equal(then.Fuel.LapsLeft, Said(race, "fuel", "fuel.left_laps"), 0.2f);
        race.Race.OnScreen = race.Race;
        Assert.Equal(race.Race.Fuel.LapsLeft, Said(race, "fuel", "fuel.left_laps"), 0.2f);
    }

    [Fact]
    public async Task The_ai_gets_the_situation_of_then_and_is_told_that_it_is_over()
    {
        var race = InReplay(out var then);
        var picture = Knowledge.Everything.Picture(race.Race, Open);
        Assert.Equal(then.Fuel.LapsLeft, picture.Facts.Single(fact => fact.Path == "fuel.left_laps").Value, 0.2f);
        Assert.Contains("looking at a replay", picture.Facts.Single(fact => fact.Path == "me.driving").Text, StringComparison.Ordinal);
        var other = race.Info.Drivers.First(driver => driver is { IsPaceCar: false } && driver.CarIndex != race.Race.Me && race.Race.SameClass(driver.CarIndex, race.Race.Me))!;
        var car = await Knowledge.Everything.LookUpAsync(new ToolCall("1", "get_car", $$"""{"car":"{{other.CarNumber}}"}"""), race.Race, Open, default);
        Assert.Equal(await Lookup(then), car.ToJson());
        Assert.NotEqual(await Lookup(race.Race), car.ToJson());

        async Task<string> Lookup(RaceState state) => (await Lookups.AnswerAsync(new ToolCall("1", "get_car", $$"""{"car":"{{other.CarNumber}}"}"""), state, Open, default)).ToJson();
    }
}
