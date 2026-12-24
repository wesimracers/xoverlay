using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

public sealed class DirectorCheckTests
{
    private static readonly PaceGoal Push = new(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 9, 1, float.NaN, 1), Hold = new(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 1);
    private static readonly AppCommand Talk = new(CommandKind.Talk);

    private static DirectorRace OnTrack(Action<AppSettings>? set = null, DemoScript? script = null)
    {
        var race = new DirectorRace(script, set);
        race.To(5, 0.05f);
        Assert.True(race.Until(() => race.Race.Track is { Load: 0, SecondsSinceExit: > 1 }));
        return race;
    }

    private static int Behind(DirectorRace race) => race.Race.Standings.Mine!.Rows.ToArray().SkipWhile(row => row.Car != race.Race.Me).Skip(1).First().Car;

    [Fact]
    public void S1_a_word_about_a_corner_points_at_no_car()
    {
        var race = new DirectorRace(set: settings => settings.Engineer.TalkLevel = TalkLevel.Talkative);
        race.To(6, 0.05f);
        var pointed = new List<int>();
        race.Then = _ => { if (race.Director.Pointed.Car >= 0) pointed.Add(race.Director.Pointed.Car); };
        race.Modules = state =>
        {
            var corner = state.Track.Corners.First(one => state.Track.PlaceAt(one.Apex).Kind == PlaceKind.Turn);
            Planted.Set(state.Driving, nameof(DrivingAnalysis.Corners), (IReadOnlyList<CornerSummary>)new[] { new CornerSummary(corner.Number, 6, 5, 4.7f, 0.1f, 0.3f, 2, 0, 0) });
        };
        race.Until(() => race.Times("coach") > 0, 400);
        race.Run(5);
        Assert.Contains("coach", race.Said);
        Assert.Empty(pointed);
    }

    [Fact]
    public void S2_nobody_is_called_into_closed_pits()
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Game = frame => frame.PitsOpen = false;
        race.Stops(5);
        race.To(6, 0.02f);
        Assert.DoesNotContain(race.Said, call => call.StartsWith("box.", StringComparison.Ordinal));
    }

    [Fact]
    public void S3_say_again_repeats_the_sentence_he_was_just_cut_off_in()
    {
        var race = OnTrack();
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race);
        race.Run(8);
        race.Goal = Push;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking && race.Director.Calls.All.Any(remark => remark is { Call: "goal.push", Fate: Fate.Speaks })), race.Story());
        race.Run(1.2);
        race.Game = frame => frame.Player.Brake = 1;
        race.Run(0.3);
        race.Game = null;
        race.Run(3);
        race.Director.Handle(new AppCommand(CommandKind.RepeatLast), race.Race);
        race.Run(6);
        Assert.StartsWith("Push", race.Line.Heard[^1].Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.4)]
    public void S4_a_touch_while_he_says_press_confirm_confirms(double after)
    {
        var race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Director.Calls.All.Any(remark => remark is { Call: "pit.ask", Fate: Fate.Speaks })), race.Story());
        race.Run(race.Line.Lead + after);
        Assert.Equal("confirm", race.Director.Tap);
        race.Line.Stop();
        race.Run(0.1);
        Assert.True(race.Director.Handle(Talk, race.Race, tapped: true));
        race.Run(0.2);
        Assert.Equal(PitDeskState.Set, race.Desk.State);
        Assert.DoesNotContain("radio.not-again", race.Said);
    }

    [Fact]
    public void S5_whoever_holds_the_button_while_he_still_asks_for_a_note_leaves_one()
    {
        var folder = Path.Combine(Path.GetTempPath(), "wsr-check-" + Guid.NewGuid().ToString("N"));
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 3 }, notes: new VoiceNotes(folder, RunAtOnce.Instance));
        race.Until(() => race.Race.Laps[race.Race.Me].Finished, 600, 0.25);
        race.Run(10);
        race.Game = frame => frame.Player.Driving = false;
        Assert.True(race.Until(() => race.Director.Calls.All.Any(remark => remark is { Call: "note.ask", Fate: Fate.Speaks }), 60), race.Story());
        race.Run(2);
        // He holds the button at the word "button".
        Assert.True(race.Director.ListensForNote);
        race.Line.Stop();
        race.Line.Listening = true;
        race.Run(0.5);
        Assert.True(race.Director.ListensForNote);
    }

    [Fact]
    public void S6_an_order_is_told_although_he_has_asked_for_the_same_before()
    {
        var race = OnTrack();
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "fuel"), race.Race);
        race.Run(8);
        Assert.Contains("answer.fuel", race.Said);
        Assert.True(race.Race.Orders.Add(new Order(OrderWhen.InMinutes, 0.3f, "fuel")));
        race.Run(110);
        Assert.True(2 == race.Times("answer.fuel"), race.Story() + string.Join('/', race.Said));
    }

    [Fact]
    public void S8_in_practice_nobody_fights()
    {
        var race = new DirectorRace();
        race.Info = race.Info with { Sessions = [race.Info.Sessions[0] with { Kind = SessionKind.Practice }] };
        race.To(5, 0.05f);
        var near = race.Race.Relative.Ahead.ToArray().Concat(race.Race.Relative.Behind.ToArray()).Take(4).Select(row => row.Car).ToList();
        var rival = Enumerable.Range(0, race.Race.Frame.CarCount).First(car => car != race.Race.Me && race.Race.SameClass(car, race.Race.Me) && !near.Contains(car));
        race.Game = frame =>
        {
            ref var me = ref frame.PlayerCar;
            var place = me.LapFraction + 0.007f;
            (frame.Cars[rival].LapFraction, frame.Cars[rival].LapsCompleted, frame.Cars[rival].Lap) = (place - MathF.Floor(place), me.LapsCompleted + (int)MathF.Floor(place), me.Lap + (int)MathF.Floor(place));
            (frame.Cars[rival].Spot, frame.Cars[rival].OnPitRoad) = (TrackSpot.OnTrack, false);
        };
        race.Run(6);
        race.Modules = state => Planted.Set(state.Weather, nameof(WeatherTrend.Track), TrackTrend.Drying);
        race.Race.Events.Add(RaceEventKind.PersonalBest, race.Race.Me, value: 95, before: 96);
        race.Run(45);
        Assert.DoesNotContain(race.Director.Calls.All, remark => remark.Why == "he was in a fight");
    }

    [Fact]
    public void S9_a_penalty_at_the_start_is_told_on_the_first_lap()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Sim = Sim.LeMansUltimate }, settings => settings.Engineer.LeaveFlagsToGame = false);
        race.Until(() => race.Race.Session.Phase == SessionPhase.Racing, 300);
        race.Run(5);
        var given = false;
        race.Game = frame =>
        {
            if (given) return;
            given = true;
            frame.Report(new GameReport(GameReportKind.PenaltyGiven, frame.PlayerIndex, Penalty: PenaltyKind.DriveThrough, Reason: PenaltyReason.JumpStart));
        };
        race.To(2, 0.3f);
        Assert.True(race.Said.Contains("penalty.given"), race.Story());
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void S10_an_open_penalty_is_called_in_again_on_the_next_lap_in_every_game(Sim sim)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Sim = sim }, settings => settings.Engineer.LeaveFlagsToGame = false);
        race.To(4, 0.2f);
        var given = false;
        race.Game = frame =>
        {
            frame.PlayerCar.Flags |= CarFlags.Black;
            if (sim != Sim.IRacing) frame.PlayerCar.PenaltyCount = 1;
            if (given || sim == Sim.IRacing) return;
            given = true;
            frame.Report(new GameReport(GameReportKind.PenaltyGiven, frame.PlayerIndex, Penalty: PenaltyKind.DriveThrough, Reason: PenaltyReason.PitSpeeding));
        };
        race.To(5, 0.95f);
        Assert.Contains("penalty.given", race.Said);
        Assert.True(race.Line.Heard.Any(heard => heard.Text.Contains("Box this lap", StringComparison.Ordinal)), race.Story());
    }

    [Fact]
    public void S11_the_end_of_wet_tyres_is_told()
    {
        var race = new DirectorRace();
        race.Game = frame => (frame.Weather.Wetness, frame.Weather.DeclaredWet, frame.Known) = (4, true, frame.Known | KnownFacts.WetDeclared);
        race.To(5, 0.05f);
        race.Game = frame => (frame.Weather.Wetness, frame.Weather.DeclaredWet, frame.Known) = (2, false, frame.Known | KnownFacts.WetDeclared);
        race.Run(150);
        Assert.True(race.Said.Contains("weather.declared"), race.Story());
    }

    [Fact]
    public void S18_whoever_has_set_the_stop_himself_is_not_asked_to_press()
    {
        var race = new DirectorRace();
        race.To(5, 0.02f);
        race.Game = frame => frame.Player.Beside = SideBySide.Left;
        race.Stops(6);
        Assert.True(race.Until(() => race.Desk.State == PitDeskState.Waiting, 60));
        race.Game = frame =>
        {
            frame.Known |= KnownFacts.PitRequest;
            (frame.Player.PitRequest, frame.Player.PitFuelRequest) = (PitService.AllTyres | PitService.Fuel, 40);
        };
        race.Run(60);
        Assert.Equal((PitDeskState.Nothing, 0), (race.Desk.State, race.Times("pit.ask")));
    }

    [Fact]
    public void S19_a_switch_that_was_forgotten_after_the_stop_is_asked_about_once()
    {
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.6f, RaceSeconds = 7200, Plants = [new(PlantKind.Control, 1480, 7200, Car: DirectorRace.Calm.Player, Place: (float)InCarControl.TractionControl, Strength: 7)] });
        race.Modules = Planted.Strategy;
        // Without a shelf every setup counts as a bought one. He may speak of it when nobody outside of this PC hears it.
        race.Director.StaysHere = true;
        Assert.True(race.Until(() => race.Times("cockpit.forgotten") == 1, 4000, 0.25), race.Story());
        Assert.Equal("Traction control is on seven. Normally four.", race.Line.Heard[^1].Text);
        race.Run(600);
        Assert.Equal(1, race.Times("cockpit.forgotten"));
    }

    [Fact]
    public void S20_gallons_stay_gallons_in_everything_he_says_on_his_own()
    {
        var race = new DirectorRace(set: settings => settings.Look.MetricUnits = false);
        race.To(5, 0.05f);
        race.Stops(6);
        Assert.True(race.Until(() => race.Times("pit.ask") == 1));
        Assert.Matches("^Eleven gallons", race.Line.Heard[^1].Text);
        race.Director.Handle(new AppCommand(CommandKind.Confirm), race.Race);
        Assert.True(race.Until(() => race.Times("pit.set") == 1, 60), race.Story());
        Assert.Matches("eleven gallons", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void S21_after_a_drive_through_the_window_is_not_told_again()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Plants = [new(PlantKind.Penalty, 500, 520, Car: DirectorRace.Calm.Player, Place: (float)PenaltyReason.PitSpeeding)] }) { Window = (4, 16) };
        race.Stops(16);
        Assert.True(race.Until(() => race.Times("penalty.served") == 1, 1200), race.Story());
        race.Run(300);
        Assert.True(race.Times("window.any") == 1, race.Story());
    }

    [Fact]
    public void S22_what_was_that_explains_a_blue_flag_that_is_gone_again()
    {
        var race = OnTrack();
        race.Game = frame => frame.PlayerCar.ClassPosition = 1;
        race.Run(70);
        race.Game = frame => (frame.Flags, frame.PlayerCar.ClassPosition) = (frame.Flags | TrackFlags.Blue, 1);
        race.Run(2);
        race.Game = frame => frame.PlayerCar.ClassPosition = 1;
        race.Run(10);
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "what-was-that"), race.Race);
        race.Run(8);
        Assert.Equal("A blue flag, for a faster car.", race.Line.Heard[^1].Text);
        // It happens fifty times in a race: a touch of the button keeps its other meanings.
        Assert.NotEqual("what was that", race.Director.Tap);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void S23_the_proof_of_a_sentence_without_a_number(bool empty)
    {
        var race = new DirectorRace(empty ? DirectorRace.Calm with { FuelAtStart = 0.22f } : null);
        if (empty) race.Stops(20);
        else race.To(5, 0.05f);
        if (!empty) race.Goal = Push;
        Assert.True(race.Until(() => race.Line.Last is { Whole: true, Call.Name: "box.empty" or "goal.push" }, 900), race.Story());
        race.Director.Handle(new AppCommand(CommandKind.ProveIt), race.Race);
        Assert.Matches(empty ? "^fuel left [0-9.]+ laps$" : "^~net gap ahead 9 s$", race.Director.Proof[0]);
    }

    [Fact]
    public void S24_what_was_that_is_about_the_last_thing_and_not_about_an_old_penalty()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Plants = [new(PlantKind.Penalty, 300, 330, Car: DirectorRace.Calm.Player, Place: (float)PenaltyReason.PitSpeeding)] });
        Assert.True(race.Until(() => race.Times("penalty.served") == 1, 900), race.Story());
        race.Game = frame => frame.PlayerCar.ClassPosition = 2;
        race.Run(200);
        race.Game = frame => frame.PlayerCar.ClassPosition = 4;
        race.Run(6);
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "what-was-that"), race.Race);
        race.Run(8);
        Assert.StartsWith("You lost", race.Line.Heard[^1].Text, StringComparison.Ordinal);
        // Ten minutes later that is no news either.
        race.Run(600);
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "what-was-that"), race.Race);
        race.Run(8);
        Assert.Equal("Nothing happened that I know of.", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void S25_a_place_that_he_has_won_back_needs_no_explanation()
    {
        var race = OnTrack();
        race.Game = frame => frame.PlayerCar.ClassPosition = 2;
        race.Run(70);
        race.Game = frame => frame.PlayerCar.ClassPosition = 3;
        race.Run(8);
        race.Game = frame => frame.PlayerCar.ClassPosition = 2;
        race.Run(8);
        Assert.NotEqual("what was that", race.Director.Tap);
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "what-was-that"), race.Race);
        race.Run(8);
        Assert.Equal("Nothing happened that I know of.", race.Line.Heard[^1].Text);
    }

    [Theory]
    [InlineData(10, "")]
    [InlineData(70, "tyres.switch")]
    public void S26_faster_tyres_are_told_only_when_they_pay_for_the_stop_they_need(float toGo, string call)
    {
        // No stop is planned any more: changing costs a whole one.
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(5, 0.05f);
        race.Modules = state =>
        {
            Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), toGo);
            Planted.Set(state.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Better = TyreKind.Wet, Gain = 1.2f, Cars = 4, Trust = Trust.Measured });
        };
        race.Run(200);
        Assert.Equal(call, string.Join(" ", race.Said.Where(said => said.StartsWith("tyres.", StringComparison.Ordinal))));
    }

    [Fact]
    public void S13_the_note_is_read_once_and_not_with_every_new_text_of_the_game()
    {
        var folder = Path.Combine(Path.GetTempPath(), "wsr-check-" + Guid.NewGuid().ToString("N"));
        var notes = new VoiceNotes(folder, RunAtOnce.Instance);
        var race = new DirectorRace(DirectorRace.Calm with { Formation = 400 }, notes: notes) { Game = frame => (frame.Phase, frame.Player.Speed) = (SessionPhase.Garage, 0) };
        notes.Keep(race.Info, new byte[16000 * 2 * 20], 16000, new DateTime(2026, 12, 1, 21, 0, 0));
        race.Run(3);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++)
        {
            race.Info = race.Info with { Version = race.Info.Version + 1 };
            race.Run(1.1);
        }
        var used = GC.GetAllocatedBytesForCurrentThread() - before;
        Directory.Delete(folder, true);
        Assert.True(used < 4_000_000, $"{used / 1000} kB for twenty new texts");
    }

    [Fact]
    public void S14_say_again_waits_for_a_free_hand_too()
    {
        var race = OnTrack();
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race);
        race.Run(8);
        race.Game = frame => frame.Player.Brake = 0.8f;
        race.Run(0.3);
        race.Director.Handle(new AppCommand(CommandKind.RepeatLast), race.Race);
        race.Run(1);
        Assert.Equal(LineState.Silent, race.Line.State);
        race.Run(3);
        Assert.Equal(LineState.Speaking, race.Line.State);
    }

    [Fact]
    public void S15_he_who_was_not_told_of_a_stop_does_not_hear_of_him()
    {
        var race = OnTrack();
        var rival = Behind(race);
        // Something is beside the driver as long as the rival is in the pits: he hears nothing of the stop.
        race.Game = frame =>
        {
            frame.Player.Beside = SideBySide.Left;
            (frame.Cars[rival].OnPitRoad, frame.Cars[rival].Spot, frame.Cars[rival].Speed) = (true, TrackSpot.PitStall, 0);
        };
        race.Run(20);
        race.Game = null;
        race.Run(60);
        Assert.DoesNotContain(race.Line.Heard, heard => heard.Text.StartsWith("He is", StringComparison.Ordinal));
    }

    [Fact]
    public void S16_a_forecast_that_was_proven_wrong_is_not_told()
    {
        var race = OnTrack();
        race.Modules = state =>
        {
            Planted.Set(state.Weather, nameof(WeatherTrend.Forecast), new[] { new RainPoint(state.Frame.SessionTime + 700, state.Frame.SessionTime + 2000, 0.8f, 0.5f, true) });
            Planted.Set(state.Weather, nameof(WeatherTrend.ForecastAt), state.Now - 2400);
        };
        Assert.Equal(Trust.Old, race.Run(1).Race.Weather.ForecastTrust);
        race.Run(200);
        Assert.DoesNotContain("rain.coming", race.Said);
    }

    [Fact]
    public void S17_in_the_box_he_has_time_for_the_race()
    {
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.22f }).Stops(5);
        race.Until(() => race.Race.Pits.Mine.Step == StopStep.Work, 900);
        race.Plan = new StopOption();
        var before = race.Line.Heard.Count;
        race.Until(() => race.Race.Pits.Mine.Step != StopStep.Work, 120);
        Assert.Equal(LineState.Silent, race.Line.State);
        Assert.Equal(["missed.stops", "answer.laps"], race.Said.Skip(before));
    }
}

public sealed class DirectorGarbageTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Every frame of a race in which something always goes on: how many bytes does a look cost when nothing is said or decided in it?</summary>
    [Theory]
    [InlineData("trouble")]
    [InlineData("orders")]
    [InlineData("rules")]
    [InlineData("neutral")]
    public void G_frames_without_news_cost_nothing(string scene)
    {
        var script = scene == "trouble" ? Planted.Trouble : DirectorRace.Calm;
        var race = new DirectorRace(script, settings => settings.Engineer.TalkLevel = TalkLevel.Talkative) { Alone = false };
        var bytes = new List<(long Bytes, double At, string What)>();
        race.Modules = state =>
        {
            if (scene == "trouble") Planted.Strategy(state);
            if (scene == "orders" && state.Me >= 0 && state.Session.Phase == SessionPhase.Racing && state.Orders.Open.Count < 4)
            {
                state.Orders.Add(new Order(OrderWhen.CanDrink));
                state.Orders.Add(new Order(OrderWhen.EveryLaps, 1, "gap-behind", Side.Behind, 9));
                state.Orders.Add(new Order(OrderWhen.AtTurn, 5));
                state.Orders.Add(new Order(OrderWhen.GapUnder, 20, "gap-ahead", Side.Ahead));
            }
            if (scene == "rules" && state.Settings.OwnRules.Count == 0) state.Settings = new RaceSettings { OwnRules = [new OwnRule { Kind = OwnRuleKind.LeaveRoomAtTurn, Value = 6 }, new OwnRule { Kind = OwnRuleKind.CalmUntilLap, Value = 90 }] };
            var (said, held, prepared) = (race.Line.Heard.Count, race.Director.Calls.All.Count, race.Line.Prepared.Count);
            race.Line.Step(state.Now);
            var fates = race.Director.Calls.All.Sum(remark => (int)remark.Fate);
            var before = GC.GetAllocatedBytesForCurrentThread();
            race.Director.Watch(state);
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            if (used > 0 && said == race.Line.Heard.Count && held == race.Director.Calls.All.Count && prepared == race.Line.Prepared.Count && fates == race.Director.Calls.All.Sum(remark => (int)remark.Fate))
                bytes.Add((used, state.Now, $"lap {(state.Me < 0 ? -1 : state.Frame.PlayerCar.Lap)} waits {string.Join(',', race.Director.Calls.All.Where(remark => remark.Fate == Fate.Waits).Select(remark => remark.Call + "/" + remark.Why))}"));
        };
        if (scene == "neutral") race.Game = frame => { if (race.Truth.Time > 400) frame.Flags |= TrackFlags.Caution; };
        race.Run(scene == "trouble" ? 2350 : 900, 0.1);
        output.WriteLine($"{bytes.Count} frames, {bytes.Sum(one => one.Bytes)} bytes");
        foreach (var group in bytes.GroupBy(one => (one.Bytes / 64, one.What.Split(" waits ")[1])).OrderByDescending(group => group.Sum(one => one.Bytes)).Take(25))
            output.WriteLine($"{group.Count(),6} x {group.First().Bytes,7} bytes, first at {group.First().At:0.0}: {group.First().What}");
        Assert.Empty(bytes);
    }
}

public sealed class DirectorGarbageByNoticeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void H_which_notice_costs_memory()
    {
        var race = new DirectorRace(Planted.Trouble, settings => settings.Engineer.TalkLevel = TalkLevel.Talkative) { Alone = false };
        var notices = (Notice[])Planted.Inside(race.Director, "_notices");
        var (bytes, frames) = (new Dictionary<string, (long Bytes, int Times)>(), 0);
        race.Then = state =>
        {
            Planted.Strategy(state);
            if (state.Settings.OwnRules.Count == 0) state.Settings = new RaceSettings { OwnRules = [new OwnRule { Kind = OwnRuleKind.LeaveRoomAtTurn, Value = 6 }, new OwnRule { Kind = OwnRuleKind.CalmUntilLap, Value = 90 }] };
            frames++;
            foreach (var notice in notices)
            {
                var waits = notice.Waits;
                var before = GC.GetAllocatedBytesForCurrentThread();
                notice.Look(state);
                var used = GC.GetAllocatedBytesForCurrentThread() - before;
                if (used == 0 || !ReferenceEquals(waits, notice.Waits)) continue;
                var (all, times) = bytes.GetValueOrDefault(notice.Kind);
                bytes[notice.Kind] = (all + used, times + 1);
            }
            Measure("log", () => race.Director.Calls.Judge(state));
            var eye = typeof(Director).GetMethod("KeepAnEye", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.CreateDelegate<Action<RaceState>>(race.Director);
            Measure("eye", () => eye(state));
        };
        race.Run(2350, 0.1);
        foreach (var (kind, (all, times)) in bytes) output.WriteLine($"{kind,-22}{times,7} of {frames} looks, {all / times} bytes each");

        void Measure(string name, Action work)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            work();
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            if (used == 0) return;
            var (all, times) = bytes.GetValueOrDefault(name);
            bytes[name] = (all + used, times + 1);
        }
    }
}
