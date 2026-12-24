using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>How much he says, and what he keeps to himself.</summary>
public sealed class DirectorBudgetTests
{
    private static readonly PaceGoal Push = new(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 9, 1, float.NaN, 1), Hold = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 1);

    /// <summary>One notice after another has something to say, all the time.</summary>
    private static DirectorRace Chatterbox(TalkLevel level)
    {
        var race = new DirectorRace(set: settings => settings.Engineer.TalkLevel = level);
        race.Modules = state =>
        {
            if (state.Me < 0) return;
            var lap = state.Frame.PlayerCar.Lap;
            race.Goal = lap / 3 % 2 == 0 ? Push : Hold;
            Planted.Set(state.Strategy, nameof(StrategyDesk.Doors), new[] { new Door((DoorKind)(lap / 4 % 4), lap + 1, 20, 0.03f, -1) });
            Planted.Set(state.Strategy, nameof(StrategyDesk.Next), new[] { new NextMark(NextKind.LowSun, lap + 1, lap + 5, -1) });
            Planted.Set(state.Weather, nameof(WeatherTrend.Track), lap / 5 % 2 == 0 ? TrackTrend.Drying : TrackTrend.GettingWetter);
        };
        race.Game = frame => frame.Weather.Wetness = 3;
        return race;
    }

    [Theory]
    [InlineData(TalkLevel.Talkative, 1)]
    [InlineData(TalkLevel.Normal, 2)]
    [InlineData(TalkLevel.Quiet, 5)]
    public void He_has_his_share_of_calls_and_never_much_more(TalkLevel level, int lapsPerCall)
    {
        var race = Chatterbox(level).Run(1500);
        var laps = race.Race.Frame.PlayerCar.LapsCompleted;
        var counted = race.Line.Heard.Where(heard => !heard.Call.Name.StartsWith("flag.", StringComparison.Ordinal)).ToList();
        Assert.True(counted.Count <= (laps / lapsPerCall) + 2, $"{counted.Count} calls in {laps} laps\n{race.Story()}");
        if (level != TalkLevel.Quiet) Assert.True(counted.Count >= laps / lapsPerCall / 2, $"{counted.Count} calls in {laps} laps\n{race.Story()}");
        // Ears need time: twenty seconds between two things that can wait.
        for (var i = 1; i < counted.Count; i++) Assert.True(counted[i].From - counted[i - 1].Until > 7.9, race.Story());
    }

    [Fact]
    public void The_same_word_is_said_once()
    {
        var race = new DirectorRace();
        race.To(4, 0.05f);
        race.Goal = Push;
        race.Stops(20).Window = (15, 20);
        race.Run(1100);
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
