using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>He writes down what he says, looks whether it came true, and stays calm when something breaks.</summary>
public sealed class DirectorLogTests
{
    private static readonly PaceGoal Push = new(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 9, 1, float.NaN, 1), Hold = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 1);

    /// <summary>Nothing but forecasts.</summary>
    private static readonly Action<AppSettings> NoPraise = settings => settings.Engineer.SilentKinds.Add("praise");

    // ---- right or wrong ----

    [Fact]
    public void A_forecast_that_is_right_in_six_of_ten_cases_falls_silent_until_it_is_right_in_three_of_four()
    {
        var race = new DirectorRace(set: NoPraise);
        race.To(5, 0.05f);
        var log = race.Director.Calls;
        for (var i = 0; i < 10; i++) log.Count("goal.hold", right: i % 5 < 3);
        race.Goal = Hold;
        race.Run(150);
        Assert.Empty(race.Said);
        Assert.Equal((Fate.HeldBack, "such forecasts have to prove themselves first"), (log.All[^1].Fate, log.All[^1].Why));
        // He goes on without words: right six times more, that is twelve of sixteen.
        for (var i = 0; i < 6; i++) log.Count("goal.hold", right: true);
        race.Goal = Push;
        race.Run(400);
        race.Goal = Hold;
        race.Run(600);
        Assert.Equal(["goal.push", "goal.hold"], race.Said);
    }

    [Fact]
    public void What_he_was_told_in_silence_is_judged_as_well_and_known_the_next_evening()
    {
        var shelf = new KeptKnowledge();
        var first = new DirectorRace(set: NoPraise, knowledge: shelf);
        first.To(5, 0.05f);
        for (var i = 0; i < 10; i++) first.Director.Calls.Count("goal.hold", right: false);
        first.Goal = Hold;
        Planted.Set(first.Race.Strategy, nameof(StrategyDesk.NetPosition), 3);
        // Ten laps later nobody has taken his place.
        first.Run(1300);
        Assert.Empty(first.Said);
        Assert.True(first.Director.Calls.All.Single(remark => remark.Call == "goal.hold").Right);

        var second = new DirectorRace(set: NoPraise, knowledge: shelf);
        second.To(5, 0.05f);
        second.Goal = Hold;
        second.Run(200);
        Assert.Empty(second.Said);
    }

    /// <summary>A later version shall be able to say who was right on an evening of today, the engineer or the driver.</summary>
    [Fact]
    public void An_advice_of_the_strategist_is_kept_with_what_it_was_made_from()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Race.Strategy.GetType().GetField("_input", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(race.Race.Strategy, new StrategyInput { Lap = 5 });
        race.Goal = Push;
        race.Race.Orders.Add(new Order(OrderWhen.InMinutes, 1, "fuel"));
        Assert.True(race.Until(() => race.Times("goal.push") == 1 && race.Times("answer.fuel") == 1), race.Story());
        // Only what is said is worth it, and only what comes from him.
        var kept = Assert.Single(race.Director.Calls.ForReview(), call => call.Reasons is not null);
        Assert.Contains("ehind", kept.Words, StringComparison.Ordinal);
        using var gzip = new GZipStream(new MemoryStream(kept.Reasons!), CompressionMode.Decompress);
        Assert.Equal(5, JsonSerializer.Deserialize(gzip, StrategyJson.Default.StrategyInput)!.Lap);
        // And it comes back out of the file of the evening.
        var record = new SessionRecord { Id = "261225-203015", Calls = race.Director.Calls.ForReview() };
        Assert.Equal(kept.Reasons, JsonSerializer.Deserialize(JsonSerializer.Serialize(record, HistoryJson.Default.SessionRecord), HistoryJson.Default.SessionRecord)!.Calls.Single(call => call.Reasons is not null).Reasons);
    }

    [Fact]
    public void After_an_update_of_the_game_the_old_count_is_worth_half()
    {
        var shelf = new KeptKnowledge();
        var first = new DirectorRace(knowledge: shelf);
        first.Info = first.Info with { GameBuild = "one" };
        first.Run(20);
        for (var i = 0; i < 10; i++) first.Director.Calls.Count("goal.hold", right: false);
        first.Run(2);
        var second = new DirectorRace(knowledge: shelf);
        second.Info = second.Info with { GameBuild = "the next one" };
        second.To(5, 0.05f);
        second.Goal = Hold;
        second.Run(200);
        // Five are no verdict yet.
        Assert.Equal(["goal.hold"], second.Said);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Hold_was_wrong_when_somebody_has_taken_his_place(int lost, bool right)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Goal = Hold;
        Planted.Set(race.Race.Strategy, nameof(StrategyDesk.NetPosition), 3);
        race.Run(300);
        Planted.Set(race.Race.Strategy, nameof(StrategyDesk.NetPosition), 3 + lost);
        race.Run(1000);
        Assert.Equal(right, race.Director.Calls.All.Single(remark => remark.Call == "goal.hold").Right);
    }

    // ---- the list ----

    [Fact]
    public void The_page_after_the_race_gets_his_words_and_why_he_kept_them()
    {
        var race = new DirectorRace(set: settings => settings.Engineer.SilentKinds.Add("stops"));
        race.To(5, 0.05f);
        race.Goal = Push;
        race.Stops(14).Window = (5, 14);
        race.Run(200);
        var notes = race.Director.Calls.ForReview();
        Assert.Contains(notes, note => note.HeldBack.Length == 0 && note.Words.StartsWith("Push", StringComparison.Ordinal) && note.Lap >= 5);
        Assert.Contains(notes, note => note is { HeldBack: "switched off by the driver", Words: "Stop any time from lap five to lap fourteen." });
    }

    [Fact]
    public void What_was_true_for_a_moment_only_is_not_written_down()
    {
        var race = new DirectorRace { Game = frame => frame.Player.Brake = 0.5f };
        race.To(5, 0.05f);
        for (var i = 0; i < 5; i++)
        {
            race.Goal = Push;
            race.Run(1);
            race.Goal = PaceGoal.None;
            race.Run(5);
        }
        Assert.DoesNotContain(race.Director.Calls.All, remark => remark.Call == "goal.push");
    }

    // ---- when something breaks ----

    [Fact]
    public void A_fault_in_one_kind_silences_only_that_kind()
    {
        var asked = 0;
        var race = new DirectorRace(facts: (call, state, rules, subject) =>
        {
            if (!call.StartsWith("goal.", StringComparison.Ordinal)) return RacePicture.For(call, state, rules, subject);
            asked++;
            throw new InvalidOperationException("planted");
        });
        race.To(5, 0.05f);
        race.Goal = Push;
        race.Stops(14).Window = (5, 14);
        race.Run(400);
        Assert.Equal(["window.any"], race.Said);
        Assert.Equal(3, asked);
    }

    [Fact]
    public void A_voice_that_does_not_come_does_not_block_him_and_a_missing_fact_only_costs_that_sentence()
    {
        var race = new DirectorRace(facts: (call, state, rules, subject) => call.StartsWith("goal.", StringComparison.Ordinal) ? new FactSheet(rules.Units, false) : RacePicture.For(call, state, rules, subject));
        race.To(5, 0.05f);
        race.Line.Broken = true;
        race.Goal = Push;
        race.Stops(14).Window = (5, 14);
        race.Run(120);
        Assert.Empty(race.Said);
        race.Line.Broken = false;
        race.Stops(8).Window = (5, 8);
        Assert.True(race.Until(() => race.Times("box.now") == 1, 400), race.Story());
    }

    [Fact]
    public void Another_session_begins_with_nothing_to_say()
    {
        var race = new DirectorRace { Game = frame => frame.Player.Beside = SideBySide.Left };
        race.To(5, 0.05f);
        race.Goal = Push;
        race.Run(5);
        Assert.Equal(Fate.Waits, race.Director.Calls.All[^1].Fate);
        race.Goal = PaceGoal.None;
        race.Info = race.Info with { SessionId = race.Info.SessionId + 1 };
        race.Game = frame => frame.SessionId++;
        race.Run(20);
        Assert.Empty(race.Director.Calls.All);
        Assert.Equal("", race.Director.Tap);
    }

    [Fact]
    public void Frames_without_news_cost_no_memory()
    {
        // Traffic, traps, own rules, orders and a stop to come: there is always something to look at.
        var race = new DirectorRace(Planted.Trouble) { Alone = false };
        race.Race.Settings = new RaceSettings { OwnRules = [new OwnRule { Kind = OwnRuleKind.LeaveRoomAtTurn, Value = 6 }, new OwnRule { Kind = OwnRuleKind.StopNoLaterThanLap, Value = 40 }] };
        race.To(5, 0.05f);
        race.Race.Orders.Add(new Order(OrderWhen.CanDrink));
        var (frames, dear) = (0, 0);
        race.Modules = state =>
        {
            Planted.Strategy(state);
            race.Line.Step(state.Now);
            var (known, heard, prepared) = (race.Director.Calls.All.Count, race.Line.Heard.Count, race.Line.Prepared.Count);
            var before = GC.GetAllocatedBytesForCurrentThread();
            race.Director.Watch(state);
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            // Whoever finds something to say builds a sentence.
            if (race.Director.Calls.All.Count != known || race.Line.Heard.Count != heard || race.Line.Prepared.Count != prepared) return;
            (frames, dear) = (frames + 1, dear + (used > 0 ? 1 : 0));
        };
        race.Run(700, 0.1);
        Assert.True(frames > 6000 && dear < frames / 100, $"{dear} of {frames} frames");
    }

    [Fact]
    public void The_last_words_belong_to_whoever_is_in_the_car()
    {
        // He is out of the car: a teammate drives, or he is towed.
        var race = new DirectorRace { Game = frame => frame.Player.Driving = false };
        race.Run(400);
        race.Goal = Push;
        race.Stops(4).Window = (3, 4);
        race.Run(300);
        Assert.DoesNotContain(race.Said, call => call.StartsWith("goal.", StringComparison.Ordinal) || call.StartsWith("box.", StringComparison.Ordinal));
    }
}
