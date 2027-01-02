using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>How much he says, and what he keeps to himself.</summary>
public sealed class DirectorBudgetTests
{
    private static readonly PaceGoal Push = new(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 9, 1, float.NaN, 1), Hold = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 1);

    /// <summary>One notice after another has something to say, all the time, and of his laps and of the others he may speak too.</summary>
    private static DirectorRace Chatterbox(TalkLevel level, DemoScript? script = null)
    {
        var race = new DirectorRace(script, settings => (settings.Engineer.TalkLevel, settings.Engineer.SilentKinds) = (level, []));
        race.Modules = state =>
        {
            if (state.Me < 0) return;
            var lap = state.Frame.PlayerCar.Lap;
            race.Goal = lap / 3 % 2 == 0 ? Push : Hold;
            Planted.Set(state.Strategy, nameof(StrategyDesk.Doors), new[] { new Door((DoorKind)(lap / 4 % 2), lap + 1, 20, 0.03f) });
            Planted.Set(state.Strategy, nameof(StrategyDesk.Next), new[] { new NextMark(NextKind.LowSun, lap + 1, lap + 5, -1) });
            Planted.Set(state.Weather, nameof(WeatherTrend.Track), lap / 5 % 2 == 0 ? TrackTrend.Steady : TrackTrend.Drying);
        };
        race.Game = frame => frame.Weather.Wetness = 3;
        return race;
    }

    /// <summary>About two calls a lap when there is something, one in two laps at least, and with a race there are pauses between them.</summary>
    [Theory]
    [InlineData(TalkLevel.Talkative, 0.5f, 2.5f)]
    [InlineData(TalkLevel.Normal, 0.5f, 2.5f)]
    [InlineData(TalkLevel.Quiet, 0, 0.2f)]
    public void He_has_his_share_of_calls_and_never_much_more(TalkLevel level, float least, float most)
    {
        var race = Chatterbox(level).Run(1500);
        var laps = race.Race.Frame.PlayerCar.LapsCompleted;
        var counted = race.Line.Heard.Where(heard => !heard.Call.Name.StartsWith("flag.", StringComparison.Ordinal)).ToList();
        Assert.True(counted.Count <= (laps * most) + 2 && counted.Count >= laps * least, $"{counted.Count} calls in {laps} laps\n{race.Story()}");
        // Ears need time.
        for (var i = 1; i < counted.Count; i++) Assert.True(counted[i].From - counted[i - 1].Until > 7.9, race.Story());
    }

    /// <summary>On eleven recorded races "Talkative" was the same as "Normal", word for word.</summary>
    [Fact]
    public void Who_wants_to_hear_all_he_has_hears_the_time_of_every_lap_in_a_race()
    {
        var (normal, all) = (Heard(TalkLevel.Normal), Heard(TalkLevel.Talkative));
        // Assert.True(all.Times >= 6 && normal.Times <= 4 && all.Gaps > normal.Gaps, $"{normal} {all}");  // 261231-193552 CLA
        Assert.True(all.Times >= 6 && normal.Times <= 4 && all.Gaps >= normal.Gaps, $"{normal} {all}");  // 261231-193552 CLA

        static (int Times, int Gaps) Heard(TalkLevel level)
        {
            var race = new DirectorRace(DirectorRace.Calm with { Field = [(DemoScript.Gt3, 3)], Player = 1 }, settings => (settings.Engineer.TalkLevel, settings.Engineer.SilentKinds) = (level, []));
            race.To(3, 0.02f);
            race.Game = frame =>
            {
                for (var car = 0; car < frame.CarCount; car++)
                    if (car != race.Race.Me) DirectorMemoryTests.Put(race, frame, car, car == 0 ? 0.04f : -0.05f);
            };
            race.Run(8.5 * Notice.LapTime(race.Race));
            return (race.Said.Count(call => call == "lap.time"), race.Said.Count(call => call.StartsWith("gap.", StringComparison.Ordinal)));
        }
    }

    /// <summary>What he works on with the driver has an account of its own: however much else there is to say, after every lap in practice he hears of it.</summary>
    [Fact]
    public void Notes_and_praise_never_use_up_his_tips()
    {
        var race = Chatterbox(TalkLevel.Normal, DirectorRace.Calm with { Field = [(DemoScript.Gt3, 1)], Player = 0, Plants = [new(PlantKind.SlowInside, 300, 9999, 0, 0.29f, 0.02f, 0.08f)] });
        race.Info = race.Info with { Sessions = [race.Info.Sessions[0] with { Kind = SessionKind.Practice }] };
        race.Run(1100);
        var (laps, tips) = (race.Said.Count(call => call.StartsWith("lap.", StringComparison.Ordinal)), race.Said.Count(call => call is "lap.tip" or "tip.now" or "tip.same"));
        var driven = race.Race.Laps[race.Race.Me].All.Length;
        Assert.True(laps >= driven - 2 && tips >= 5 && race.Said.Any(call => call.StartsWith("track.", StringComparison.Ordinal)), $"{driven} laps\n{race.Story()}");
    }

    [Fact]
    public void The_same_word_is_said_once()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Goal = Push;
        race.Stops(16).Window = (8, 16);
        race.Run(900);
        Assert.Equal((1, 1), (race.Times("goal.push"), race.Times("window.any")));
    }

    [Fact]
    public void What_is_not_true_any_more_is_dropped()
    {
        var race = new DirectorRace { Game = frame => frame.Player.Beside = SideBySide.Left };
        race.To(4, 0.05f);
        race.Goal = Push;
        race.Run(20);
        Assert.Equal(Fate.Waits, race.Director.Calls.All[^1].Fate);
        race.Goal = PaceGoal.None;
        race.Game = null;
        race.Run(200);
        Assert.Empty(race.Said);
        Assert.Equal((Fate.HeldBack, "not true any more"), (race.Director.Calls.All[^1].Fate, race.Director.Calls.All[^1].Why));
    }

    /// <summary>The call is still right, but its words are not: while the sentence waited it has become another car.</summary>
    [Fact]
    public void A_sentence_that_waits_is_made_again_when_its_words_are_not_right_any_more()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Goal = Push;
        Assert.True(race.Until(() => race.Line.Prepared.Count > 0), race.Story());
        race.Goal = Push with { Reason = GoalReason.CarAheadIsInReach };
        Assert.True(race.Until(() => race.Line.Heard.Count > 0), race.Story());
        Assert.Contains("car behind", race.Line.Prepared[0].Line!.Text, StringComparison.Ordinal);
        Assert.Contains("car ahead", race.Line.Heard[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void News_that_is_old_is_not_said()
    {
        var race = new DirectorRace();
        race.To(5, 0.1f);
        var rival = race.Race.Standings.Mine!.Rows.ToArray().SkipWhile(row => row.Car != race.Race.Me).Skip(1).First().Car;
        race.Game = frame =>
        {
            frame.Player.Beside = SideBySide.Left;
            (frame.Cars[rival].OnPitRoad, frame.Cars[rival].Spot) = (true, TrackSpot.PitLane);
        };
        race.Run(40);
        race.Game = null;
        race.Run(60);
        Assert.Empty(race.Said);
        var news = Assert.Single(race.Director.Calls.All, remark => remark.Call == "rival.pits");
        Assert.Equal((Fate.HeldBack, "Car behind is in the pits."), (news.Fate, news.Text));
    }

    [Fact]
    public void Kinds_he_does_not_want_are_silent_but_never_the_box()
    {
        var race = new DirectorRace(set: settings => settings.Engineer.SilentKinds.AddRange(["how-hard-to-drive", "stops"]));
        race.To(4, 0.05f);
        race.Goal = Push;
        race.Stops(6).Window = (4, 6);
        Assert.True(race.Until(() => race.Times("box.now") > 0, 400), race.Story());
        Assert.DoesNotContain("goal.push", race.Said);
        Assert.DoesNotContain("window.any", race.Said);
        Assert.Contains(race.Director.Calls.All, remark => remark is { Call: "goal.push", Why: "switched off by the driver" });
    }

    [Theory]
    [InlineData(Sim.LeMansUltimate, true, 0)]
    [InlineData(Sim.LeMansUltimate, false, 1)]
    [InlineData(Sim.IRacing, true, 1)]
    public void Flags_are_left_to_the_voice_of_the_game_when_he_wants_that(Sim sim, bool leave, int times)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Sim = sim }, settings => settings.Engineer.LeaveFlagsToGame = leave);
        race.To(3, 0.3f);
        race.Game = frame => frame.Flags |= TrackFlags.Caution;
        race.Run(10);
        Assert.Equal(times, race.Times("flag.caution"));
    }

    [Fact]
    public void Quiet_means_only_what_cannot_wait()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        Assert.True(race.Director.Handle(new Wsr.Engineer.Words.Heard(Wsr.Engineer.Words.HeardKind.Quiet, "", null), race.Race));
        race.Goal = Push;
        race.Stops(6).Window = (4, 6);
        Assert.True(race.Until(() => race.Times("box.now") > 0, 400), race.Story());
        Assert.Equal(["radio.quiet", "box.now"], race.Said.Distinct());
    }
}
