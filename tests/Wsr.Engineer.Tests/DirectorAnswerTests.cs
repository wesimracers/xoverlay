using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What the driver wants from him: buttons, short touches, questions and orders. None of it needs an AI.</summary>
public sealed class DirectorAnswerTests
{
    private static readonly PaceGoal Push = new(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 9, 1, float.NaN, 1);
    private static readonly AppCommand Talk = new(CommandKind.Talk);

    private static bool Tap(DirectorRace race) => race.Director.Handle(Talk, race.Race, tapped: true);

    /// <summary>rFactor 2 says places as they are, so a test can give and take them by hand. In iRacing the road decides.</summary>
    private static readonly DemoScript GivesPlaces = DirectorRace.Calm with { Sim = Sim.RFactor2 };

    /// <summary>In the middle of the race, on a straight, and he has just said nothing.</summary>
    private static DirectorRace OnTrack(Action<AppSettings>? set = null, Wsr.Core.Knowledge.IKnowledge? knowledge = null, DemoScript? script = null)
    {
        var race = script is null ? new DirectorRace(set: set, knowledge: knowledge) : new DirectorRace(script, set: set, knowledge: knowledge);
        race.To(5, 0.05f);
        Assert.True(race.Until(() => race.Race.Track is { Load: 0, SecondsSinceExit: > 1 }));
        return race;
    }

    // ---- one touch ----

    [Fact]
    public void A_touch_means_what_the_panel_has_shown_for_a_second()
    {
        var race = OnTrack(script: GivesPlaces);
        race.Game = frame => frame.PlayerCar.ClassPosition = 2;
        race.Run(40);
        Assert.True(race.Until(() => race.Director.TapMeans.Length == 0));
        race.Run(1.2);
        Assert.False(Tap(race));
        // A place is lost and nobody has said why.
        race.Game = frame => frame.PlayerCar.ClassPosition = 4;
        Assert.True(race.Until(() => race.Director.TapMeans == "what was that", 10));
        // He has not said a word, so the card shows nothing.
        Assert.Equal("", race.Director.Tap);
        Assert.False(Tap(race));
        race.Run(1.2);
        Assert.True(Tap(race));
        Assert.True(race.Until(() => race.Said.Contains("answer.what-was-that"), 10), race.Story());
        // It is explained, so now a touch repeats it.
        race.Run(1.5);
        Assert.Equal("say again", race.Director.Tap);
        Assert.True(Tap(race));
        race.Run(8);
        Assert.Equal(race.Line.Heard[^2].Text, race.Line.Heard[^1].Text);
        race.Run(40);
        Assert.NotEqual("say again", race.Director.Tap);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.4)]
    public void A_touch_while_he_says_press_confirm_confirms(double after)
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
    public void A_place_that_he_has_won_back_needs_no_explanation()
    {
        var race = OnTrack();
        race.Game = frame => frame.PlayerCar.ClassPosition = 2;
        race.Run(70);
        race.Game = frame => frame.PlayerCar.ClassPosition = 3;
        race.Run(8);
        race.Game = frame => frame.PlayerCar.ClassPosition = 2;
        race.Run(8);
        Assert.NotEqual("what was that", race.Director.TapMeans);
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "what-was-that"), race.Race);
        race.Run(8);
        Assert.Equal("Nothing happened that I know of.", race.Line.Heard[^1].Text);
    }

    [Fact]
    public void After_a_stop_a_touch_asks_what_he_has_missed()
    {
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.22f }).Stops(5);
        race.Desk.Supported = false;
        race.Until(() => race.Race.Pits[race.Race.Me].InLane, 900);
        race.Plan = new StopOption();
        race.Until(() => !race.Race.Pits[race.Race.Me].InLane, 120);
        Assert.True(race.Until(() => race.Director.TapMeans == "what did I miss", 20), race.Director.TapMeans + race.Story());
        Assert.Equal("", race.Director.Tap);
        race.Run(1.2);
        Assert.True(Tap(race));
        Assert.True(race.Until(() => race.Said.Any(call => call is "answer.what-did-i-miss" or "missed.stops"), 15), race.Story());
    }

    [Theory]
    [InlineData(1.0, true)]
    [InlineData(2.6, false)]
    public void In_the_first_two_seconds_a_touch_means_not_this_again_and_later_only_stop(double after, bool forgets)
    {
        var race = OnTrack();
        race.Goal = Push;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking));
        race.Run(race.Line.Lead);
        Assert.Equal("not this again", race.Director.Tap);
        race.Run(after);
        Assert.Equal(forgets ? "not this again" : "stop", race.Director.Tap);
        // The press itself has silenced him; the release tells that it was a touch.
        race.Line.Stop();
        race.Run(0.1);
        Assert.True(Tap(race));
        race.Run(5);
        Assert.Equal(forgets, race.Said.Contains("radio.not-again"));
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 8);
        race.Run(700);
        Assert.Equal(forgets ? 0 : 1, race.Times("goal.hold"));
    }

    [Fact]
    public void Holding_the_button_is_a_question_and_forbids_nothing()
    {
        var race = OnTrack();
        race.Goal = Push;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking));
        race.Run(1);
        race.Line.Stop();
        race.Line.Listening = true;
        race.Run(3);
        race.Line.Listening = false;
        Assert.True(race.Director.Handle(new Heard(HeardKind.Question, "fuel"), race.Race));
        race.Run(8);
        Assert.Contains("answer.fuel", race.Said);
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 8);
        race.Run(700);
        Assert.Contains("goal.hold", race.Said);
    }

    [Fact]
    public void What_he_does_not_want_on_two_evenings_stays_off()
    {
        var (shelf, off) = (new KeptKnowledge(), new List<string>());
        for (var evening = 1; evening <= 2; evening++)
        {
            var race = new DirectorRace(knowledge: shelf);
            race.Director.SwitchedOff += off.Add;
            race.To(5, 0.05f);
            race.Goal = Push;
            Assert.True(race.Until(() => race.Line.State == LineState.Speaking), race.Story());
            race.Run(1);
            race.Line.Stop();
            race.Run(0.1);
            Tap(race);
            race.Run(2);
            Assert.Equal(evening - 1, off.Count);
        }
        Assert.Equal(["how-hard-to-drive"], off);
    }

    [Fact]
    public void The_call_to_the_box_cannot_be_forbidden()
    {
        var race = OnTrack().Stops(5);
        race.Desk.Supported = false;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking && race.Times("pit.tell") == 1), race.Story());
        race.Run(1);
        Assert.Equal("stop", race.Director.Tap);
        race.Line.Stop();
        race.Run(0.1);
        Assert.True(Tap(race));
        race.Stops(6);
        race.To(6, 0.95f);
        Assert.DoesNotContain("radio.not-again", race.Said);
        Assert.Contains(race.Line.Heard, heard => heard.Call.Name == "box.now" && heard.Text == heard.Call.Line!.Text);
    }

    // ---- questions ----

    [Fact]
    public void Every_question_on_a_button_gets_an_answer_at_once()
    {
        var race = OnTrack();
        foreach (var topic in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal)).Select(call => call[7..]))
        {
            var before = race.Line.Heard.Count;
            Assert.True(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: topic), race.Race));
            Assert.True(race.Until(() => race.Line.Heard.Count > before, 14), topic);
            Assert.InRange(race.Line.Heard[before].From, 0, race.Race.Now);
        }
        Assert.False(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "the-meaning-of-life"), race.Race));
    }

    /// <summary>Nobody can think: what he knows by heart has to do, one after the other, and "he" is the one that was spoken of last.</summary>
    [Fact]
    public void Ordinary_questions_are_answered_with_what_he_knows_by_heart()
    {
        var race = OnTrack();
        race.Run(5);
        Assert.Equal(["answer.position", "answer.gaps", "answer.pit"], Calls("update", 3));
        Assert.Equal(["answer.last-lap", "answer.losing-time"], Calls("pace", 2));
        Assert.Equal(["answer.gaps", "answer.fuel"], Calls("goal", 2));
        race.Goal = new PaceGoal(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 3, 2, float.NaN, race.Race.Frame.PlayerCar.Lap);
        race.Run(1);
        Assert.Equal(["goal.push"], Calls("goal", 1));
        Assert.Equal(["answer.no-traffic"], Calls("traffic", 1));
        // "Who is behind me?" "Is he faster than me?" "Has he stopped?"
        Assert.Equal(["answer.who-behind"], Calls("who-behind", 1));
        Assert.Equal(["answer.gap-behind"], Calls("gap-" + Hearing.Him, 1));
        Assert.Equal(["answer.stops-behind"], Calls("stops-" + Hearing.Him, 1));
        Assert.Equal("The car behind hasn't stopped yet.", race.Line.Heard[^1].Text);
        Assert.Equal(["answer.gap-leader"], Calls("gap-leader", 1));
        Assert.Equal(["answer.stops-leader"], Calls("stops-" + Hearing.Him, 1));
        Assert.Equal(["answer.pit-cost"], Calls("pit-cost", 1));
        Assert.Equal(["answer.pit-lane"], Calls("pit-lane", 1));
        Assert.Equal(["answer.fuel-use"], Calls("fuel-use", 1));
        Assert.Equal(["answer.which-tyre"], Calls("which-tyre", 1));
        Assert.Equal("The track is dry, no rain.", race.Line.Heard[^1].Text);
        Assert.Equal(["answer.penalty", "answer.incidents"], Calls("penalty", 2));
        Assert.Equal("No penalty.", race.Line.Heard[^2].Text);

        string[] Calls(string topic, int count) => CallsFor(race, topic, count);
    }

    /// <summary>"Is he faster than me?" means the one who was spoken of last, and "can I catch him?" never the one behind. After "3.8 ahead, 6.1 behind" it can be either of them: then he hears both.</summary>
    [Theory]
    [InlineData("who-ahead", "answer.faster-ahead", "answer.catch-ahead")]
    [InlineData("who-behind", "answer.faster-behind", "answer.catch-ahead")]
    [InlineData("gap-leader", "answer.gap-leader", "answer.gap-leader")]
    [InlineData("gaps", "answer.faster-ahead answer.faster-behind", "answer.catch-ahead")]
    [InlineData("fuel", "answer.faster-ahead answer.faster-behind", "answer.catch-ahead")]
    public void He_is_the_one_who_was_spoken_of_last(string about, string faster, string caught)
    {
        var race = OnTrack(script: DemoScript.Busy with { Player = 4 });
        race.Run(5);
        foreach (var (topic, answer) in new[] { ("faster-", faster), ("catch-", caught) })
        {
            CallsFor(race, about, 1);
            Assert.Equal(answer, string.Join(' ', CallsFor(race, topic + Hearing.Him, answer.Split(' ').Length)));
        }
        Assert.Equal(["answer.catch-behind"], CallsFor(race, "catch-behind", 1));
    }

    /// <summary>"The track is dry, no rain" is no answer to "how hot is the track?".</summary>
    [Fact]
    public void Who_asks_how_hot_the_track_is_hears_degrees()
    {
        var race = OnTrack();
        race.Game = frame => (frame.Weather.TrackTemp, frame.Weather.AirTemp) = (31, 22);
        race.Run(1);
        Assert.Equal(["answer.temperature"], CallsFor(race, Hearing.Understand("How hot is the track?", Language.English).Topic, 1));
        Assert.Equal("Track thirty-one degrees, air twenty-two degrees.", race.Line.Heard[^1].Text);
    }

    /// <summary>"Should I push?" After the flag he hears that it is over, and no gaps.</summary>
    [Fact]
    public void After_the_flag_nobody_is_told_to_push_or_to_save()
    {
        var race = OnTrack(script: DirectorRace.Calm with { RaceSeconds = 400 });
        Assert.True(race.Until(() => race.Race.Finish.Finished, 900));
        Assert.Equal(["answer.laps"], CallsFor(race, "goal", 1));
        Assert.Equal("The race is over.", race.Line.Heard[^1].Text);
    }

    private static string[] CallsFor(DirectorRace race, string topic, int count)
    {
        var before = race.Line.Heard.Count;
        Assert.True(race.Director.Handle(new Heard(HeardKind.Question, topic) { IsLast = true }, race.Race), topic);
        race.Until(() => race.Line.Heard.Count >= before + count, 60);
        return [.. race.Line.Heard.Skip(before).Take(count).Select(heard => heard.Call.Name)];
    }

    /// <summary>What he says to that question.</summary>
    private static string Answer(DirectorRace race, string topic)
    {
        var before = race.Line.Heard.Count;
        Assert.True(race.Director.Handle(new Heard(HeardKind.Question, topic), race.Race));
        Assert.True(race.Until(() => race.Line.Heard.Skip(before).Any(heard => heard.Call.Name == "answer." + topic), 20), race.Story());
        return race.Line.Heard.Skip(before).First(heard => heard.Call.Name == "answer." + topic).Text;
    }

    /// <summary>In two recorded races it was "no more stops" with a black flag to serve, and in every pit lane "I don't have a plan yet, I need a few clean laps".</summary>
    [Fact]
    public void Whoever_asks_for_the_next_stop_hears_of_the_penalty_first_and_in_the_pits_that_he_is_there()
    {
        var race = OnTrack();
        race.Plan = new StopOption();
        race.Run(1);
        Assert.StartsWith("No more stops.", Answer(race, "pit"), StringComparison.Ordinal);
        race.Game = frame => frame.PlayerCar.Flags |= CarFlags.Black;
        race.Run(5);
        Assert.Equal("Black flag. Box this lap.", Answer(race, "pit"));
        race.Game = frame => frame.PlayerCar.Flags |= CarFlags.Repair;
        race.Run(5);
        Assert.Equal("Repair flag. Box this lap.", Answer(race, "pit"));
        race.Game = null;
        race.Truth.Order(race.Race.Me, race.Race.Frame.PlayerCar.Lap, 40, TyreKind.Unknown);
        Assert.True(race.Until(() => race.Race.Pits[race.Race.Me].Standing, 400));
        Assert.Equal("We're in the pits now.", Answer(race, "pit"));
    }

    /// <summary>In his box before the start he has not come in: he wants to know the plan.</summary>
    [Fact]
    public void Before_the_race_he_hears_the_plan_also_while_he_stands_in_his_box()
    {
        var race = new DirectorRace().Stops(12);
        race.Game = static frame => frame.Phase = SessionPhase.Garage;
        race.Modules = static state => Planted.Set(state.Pits[state.Me], nameof(CarPits.InLane), true);
        race.Run(5);
        Assert.StartsWith("Plan is lap twelve.", Answer(race, "pit"), StringComparison.Ordinal);
    }

    /// <summary>In a recorded race "fuel for six and a half laps, box this lap" was the answer a second after he had driven out of the pits with a full tank.</summary>
    [Fact]
    public void Whoever_asks_for_his_fuel_right_after_a_stop_is_not_called_in_again()
    {
        var race = OnTrack();
        var lap = race.Race.Frame.PlayerCar.Lap;
        race.Truth.Order(race.Race.Me, lap, 40, TyreKind.Unknown);
        // As the strategist does it: until the stop is in the book it is the next one.
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = state.Pits[state.Me].Stops.Length == 0 ? [new PlannedStop(lap, 40, float.NaN, TyreMark.Unknown)] : [] });
        Assert.True(race.Until(() => race.Race.Pits[race.Race.Me].InLane, 400));
        Assert.True(race.Until(() => !race.Race.Pits[race.Race.Me].InLane, 200, 0.05));
        Assert.Equal(0, race.Race.Pits[race.Race.Me].Stops.Length);
        Assert.DoesNotContain("Box", Answer(race, "fuel"), StringComparison.Ordinal);
    }

    /// <summary>In five of ten recorded races somebody he asked for was in the pits just then: "I don't have the gap to the leader yet."</summary>
    [Theory]
    [InlineData("gap-ahead", -1, "Car ahead is in the pits.")]
    [InlineData("gap-behind", 1, "Car behind is in the pits.")]
    public void Whoever_asks_for_the_gap_to_a_car_in_the_pits_hears_that_it_is_there(string topic, int side, string answer)
    {
        var race = OnTrack(script: DirectorRace.Calm with { Player = 8 });
        race.Modules = state =>
        {
            var rows = state.Standings.Mine!.Rows;
            for (var i = 0; i < rows.Length; i++)
                if (rows[i].Car == state.Me && i + side >= 0 && i + side < rows.Length) Planted.Set(state.Pits[rows[i + side].Car], nameof(CarPits.InLane), true);
        };
        race.Run(1);
        Assert.Equal(answer, Answer(race, topic));
    }

    [Fact]
    public void Nobody_who_asks_is_left_without_an_answer_even_when_nothing_is_known()
    {
        var nothing = new DirectorRace(knowledge: new KeptKnowledge(), facts: (_, _, rules, _) => new FactSheet(rules.Units, false));
        nothing.Run(20);
        foreach (var topic in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal)).Select(call => call[7..]))
        {
            var before = nothing.Line.Heard.Count;
            nothing.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: topic), nothing.Race);
            Assert.True(nothing.Until(() => nothing.Line.Heard.Count > before, 14), topic);
        }
    }

    [Fact]
    public void An_answer_waits_for_a_free_hand_but_not_longer_than_three_seconds()
    {
        var race = OnTrack();
        race.Game = frame => frame.Player.Brake = 0.8f;
        race.Run(0.3);
        var asked = race.Race.Now;
        Assert.True(race.Director.Handle(new Heard(HeardKind.Question, "fuel"), race.Race));
        race.Run(2);
        Assert.Equal(LineState.Silent, race.Line.State);
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking, 5));
        Assert.InRange(race.Race.Now - asked, 2.9, 3.4);
    }

    [Fact]
    public void Say_again_gives_the_same_words_and_quiet_lasts_until_he_may_talk_again()
    {
        var race = OnTrack();
        race.Director.Handle(new AppCommand(CommandKind.RepeatLast), race.Race);
        race.Run(5);
        Assert.Equal("radio.nothing-said", race.Said.Last());
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race);
        race.Run(8);
        race.Director.Handle(new AppCommand(CommandKind.RepeatLast), race.Race);
        race.Run(8);
        Assert.Equal(race.Line.Heard[^2].Text, race.Line.Heard[^1].Text);

        race.Director.Handle(new AppCommand(CommandKind.QuietEngineer), race.Race);
        race.Goal = Push;
        race.Run(300);
        Assert.Equal("radio.quiet", race.Said.Last());
        race.Director.Handle(new Heard(HeardKind.Talk), race.Race);
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 8);
        race.Run(400);
        Assert.Equal("goal.hold", race.Said.Last());
    }

    [Fact]
    public void What_was_that_is_about_the_last_thing_and_not_about_an_old_penalty()
    {
        var race = new DirectorRace(GivesPlaces with { Plants = [new(PlantKind.Penalty, 300, 330, Car: DirectorRace.Calm.Player, Place: (float)PenaltyReason.PitSpeeding)] });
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
    public void What_was_that_explains_a_blue_flag_that_is_gone_again()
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
        Assert.NotEqual("what was that", race.Director.TapMeans);
    }

    [Fact]
    public void Say_again_repeats_the_sentence_he_was_just_cut_off_in()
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

    [Fact]
    public void A_question_whose_facts_go_wrong_gets_an_answer_too()
    {
        var race = new DirectorRace(facts: (call, state, rules, subject) => call == "answer.position" ? throw new InvalidOperationException("planted") : Engineer.Facts.RacePicture.For(call, state, rules, subject));
        race.To(5, 0.05f);
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race));
        race.Run(8);
        Assert.Equal(["radio.unknown"], race.Said);
    }

    [Fact]
    public void What_waits_is_said_in_the_language_he_has_just_chosen()
    {
        var race = OnTrack();
        Assert.True(race.Until(() => race.Race.Track.Load >= 3));
        race.Goal = Push;
        // It is ready, and its place comes in a few seconds.
        Assert.True(race.Until(() => race.Line.Prepared.Any(call => call.Name == "goal.push"), 300), race.Story());
        race.Settings.Engineer.Language = "es-ES";
        Assert.True(race.Until(() => race.Times("goal.push") == 1), race.Story());
        Assert.StartsWith("Aprieta", race.Line.Heard[^1].Text);
    }

    [Theory]
    // He holds the wheel in a long bend: he has asked and wants to know.
    [InlineData(2, SpeakPlace.AfterCorner, true)]
    [InlineData(3, SpeakPlace.AfterCorner, false)]
    [InlineData(3, SpeakPlace.Anywhere, true)]
    public void An_answer_waits_only_while_he_brakes_or_slides(byte load, SpeakPlace where, bool atOnce)
    {
        var race = OnTrack(settings => settings.Engineer.SpeakPlace = where);
        race.Modules = state => Planted.Set(Planted.Inside(state.Track, "_effort"), nameof(TrackModel.Load), load);
        race.Run(0.3);
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "position"), race.Race);
        race.Run(1);
        Assert.Equal(atOnce, race.Line.State == LineState.Speaking);
        race.Run(3);
        Assert.True(race.Line.State == LineState.Speaking || race.Times("answer.position") == 1);
    }

    [Fact]
    public void Say_again_waits_for_a_free_hand_too()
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_sentence_without_a_number_has_a_proof_too(bool empty)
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
    public void Prove_it_shows_what_the_last_sentence_rests_on_for_six_seconds()
    {
        var race = OnTrack();
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, Argument: "fuel"), race.Race);
        race.Run(8);
        Assert.Empty(race.Director.Proof);
        race.Director.Handle(new AppCommand(CommandKind.ProveIt), race.Race);
        Assert.InRange(race.Director.Proof.Count, 1, 3);
        Assert.All(race.Director.Proof, line => Assert.Matches("^~?fuel (left|short|spare|add) [0-9.]+ (laps|L)$", line));
        race.Run(5);
        Assert.NotEmpty(race.Director.Proof);
        race.Run(2);
        Assert.Empty(race.Director.Proof);
    }

    [Fact]
    public void The_car_he_speaks_of_gets_a_frame_for_three_seconds_but_not_while_the_driver_brakes()
    {
        var race = OnTrack();
        var rival = race.Race.Standings.Mine!.Rows.ToArray().SkipWhile(row => row.Car != race.Race.Me).Skip(1).First().Car;
        race.Goal = Push with { Car = rival };
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking));
        race.Run(0.1);
        Assert.Equal(rival, race.Director.Pointed.Car);
        Assert.InRange(race.Director.Pointed.Until - race.Race.Now, 2.5, 3);

        // Asked while he brakes hard: the frame waits three seconds and is then forgotten.
        race.Run(20);
        var until = race.Director.Pointed.Until;
        race.Game = frame => frame.Player.Brake = 0.8f;
        race.Run(1);
        race.Director.Handle(new AppCommand(CommandKind.RepeatLast), race.Race);
        race.Run(6);
        race.Game = null;
        race.Run(3);
        Assert.Equal(until, race.Director.Pointed.Until);
    }

    // ---- orders ----

    [Theory]
    [InlineData(4, " Most of them in turn ")]
    [InlineData(1, "left.")]
    public void Asked_about_his_points_he_names_the_corner_that_has_cost_most_of_them(int each, string words)
    {
        var race = OnTrack();
        var (here, there) = (race.Race.Track.Corners[0].Apex, race.Race.Track.Corners[2].Apex);
        race.Modules = state =>
        {
            Planted.Set(state.Incidents, nameof(IncidentBook.Points), 9);
            Planted.Set(state.Incidents, nameof(IncidentBook.NextPenaltyAt), 25);
            Planted.Set<IReadOnlyList<IncidentRecord>>(state.Incidents, nameof(IncidentBook.Session), [new() { Fraction = here, Points = each }, new() { Fraction = here, Points = each }, new() { Fraction = there, Points = 4 }]);
        };
        race.Run(1);
        Assert.True(race.Director.Handle(new Heard(HeardKind.Question, "incidents"), race.Race));
        race.Run(10);
        Assert.Contains(words, race.Line.Heard.Last(heard => heard.Call.Name == "answer.incidents").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_order_is_read_back_fires_and_is_gone()
    {
        var race = OnTrack();
        var lap = race.Race.Frame.PlayerCar.Lap;
        Assert.True(race.Director.Handle(new Heard(HeardKind.Order, "fuel", new Order(OrderWhen.OnLap, lap + 1, "fuel")), race.Race));
        race.Run(8);
        Assert.Equal("order.set", race.Said.Last());
        race.To(lap + 1, 0.5f);
        Assert.True(race.Times("answer.fuel") == 1, race.Story());
        race.To(lap + 2, 0.5f);
        Assert.Equal(1, race.Times("answer.fuel"));
        Assert.Empty(race.Race.Orders.Open);
    }

    [Fact]
    public void Whoever_wants_to_know_when_few_laps_are_left_hears_how_many_there_are_then()
    {
        var race = OnTrack();
        var left = (int)race.Race.Finish.LapsToGo;
        Assert.True(race.Director.Handle(Hearing.Understand($"Me avisa quando faltarem {left} voltas.", Language.Brazil), race.Race));
        race.Run(8);
        const string copied = "Copy. I'll tell you with ";
        var said = race.Line.Heard.Last(heard => heard.Call.Name == "order.set").Text;
        Assert.StartsWith(copied, said, StringComparison.Ordinal);
        race.To(race.Race.Frame.PlayerCar.Lap + 1, 0.5f);
        // The same number of laps as it was read back.
        Assert.Contains(said[copied.Length..^1], Assert.Single(race.Line.Heard, heard => heard.Call.Name == "answer.laps").Text, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(race.Race.Orders.Open);
    }

    [Fact]
    public void An_order_is_told_although_he_has_just_asked_for_the_same()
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
    public void An_order_and_the_news_about_the_same_car_are_one_sentence()
    {
        var race = OnTrack();
        var rival = race.Race.Standings.Mine!.Rows.ToArray().SkipWhile(row => row.Car != race.Race.Me).Skip(1).First().Car;
        Assert.True(race.Race.Orders.Add(new Order(OrderWhen.RivalPits, Side: Side.Behind)));
        race.Game = frame => (frame.Cars[rival].OnPitRoad, frame.Cars[rival].Spot) = (true, TrackSpot.PitLane);
        race.Run(60);
        Assert.Equal("Car behind is in the pits.", Assert.Single(race.Line.Heard, heard => heard.Call.Name == "rival.pits").Text);
    }

    [Fact]
    public void An_order_about_the_gap_without_a_side_is_asked_back()
    {
        var race = OnTrack();
        Assert.True(race.Director.Handle(new Heard(HeardKind.Order, "", new Order(OrderWhen.GapOver, 60)), race.Race));
        race.Run(5);
        Assert.Equal("order.which-side", race.Said.Last());
        Assert.True(race.Director.Handle(new Heard(HeardKind.Question, "gap-behind"), race.Race));
        race.Run(8);
        Assert.Equal("order.set", race.Said.Last());
        Assert.Equal((OrderWhen.GapOver, Side.Behind), (race.Race.Orders.Open[0].When, race.Race.Orders.Open[0].Side));
        // "No" takes back the newest one.
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Dismiss), race.Race));
        Assert.Empty(race.Race.Orders.Open);
        race.Run(5);
        Assert.False(race.Director.Handle(new AppCommand(CommandKind.Dismiss), race.Race));
    }

    [Fact]
    public void The_gap_every_lap_is_asked_back_too_and_both_are_two_orders_with_one_answer()
    {
        var race = OnTrack();
        Assert.True(race.Director.Handle(Hearing.Understand("Tell me the gap every lap", Language.English), race.Race));
        race.Run(5);
        Assert.Equal("order.which-side", race.Said.Last());
        Assert.True(race.Director.Handle(Hearing.Understand("Both", Language.English), race.Race));
        Assert.Equal(["gap-behind", "gap-ahead"], race.Race.Orders.Open.Select(order => order.Topic));
        race.Run(8);
        Assert.Equal(1, race.Times("order.set"));
        // Without such a question before it is one of its own.
        Assert.True(race.Director.Handle(Hearing.Understand("What's the gap?", Language.English), race.Race));
        race.Run(8);
        Assert.Equal("answer.gaps", race.Said.Last());
    }

    /// <summary>In the middle of a corner he says "not now". That is no wish for silence until the flag.</summary>
    [Fact]
    public void Not_now_is_quiet_for_three_minutes_and_not_for_the_rest_of_the_race()
    {
        foreach (var (after, times) in new[] { (5, 0), (185, 1) })
        {
            var race = OnTrack();
            Assert.True(race.Director.Handle(Hearing.Understand("Not now", Language.English), race.Race));
            race.Run(after);
            Assert.Equal(["radio.copy"], race.Said);
            race.Goal = Push;
            race.Run(60);
            Assert.True(times == race.Times("goal.push"), race.Story());
        }
    }

    [Fact]
    public void The_seventh_order_is_refused_with_words()
    {
        var race = OnTrack();
        for (var lap = 20; lap < 26; lap++) Assert.True(race.Director.Handle(new Heard(HeardKind.Order, "", new Order(OrderWhen.OnLap, lap)), race.Race));
        Assert.True(race.Director.Handle(new Heard(HeardKind.Order, "", new Order(OrderWhen.OnLap, 27)), race.Race));
        Assert.True(race.Until(() => race.Said.Contains("order.full"), 20), race.Story());
        Assert.Equal(OrderBook.Most, race.Race.Orders.Open.Count);
    }

    [Fact]
    public void Stop_telling_me_that_is_about_the_order_or_about_what_he_has_just_said()
    {
        var race = OnTrack();
        race.Race.Orders.Add(new Order(OrderWhen.EveryLaps, 1, "fuel", ForLaps: 5));
        Assert.True(race.Director.Handle(new Heard(HeardKind.StopOrder, "fuel"), race.Race));
        Assert.Empty(race.Race.Orders.Open);
        race.Run(5);
        Assert.Equal("order.stopped", race.Said.Last());
        race.Goal = Push;
        Assert.True(race.Until(() => race.Times("goal.push") == 1));
        Assert.True(race.Director.Handle(new Heard(HeardKind.StopOrder), race.Race));
        race.Run(5);
        Assert.Equal("radio.not-again", race.Said.Last());
    }

    [Theory]
    [InlineData("Stop the gap updates", "gap-behind")]
    [InlineData("No more gaps", "gap-ahead")]
    [InlineData("Stop telling me about the rain", "weather")]
    [InlineData("Stop telling me about the weather", "forecast")]
    public void Whatever_he_calls_it_the_reminders_about_it_end(string said, string topic)
    {
        var race = OnTrack();
        race.Race.Orders.Add(new Order(OrderWhen.EveryLaps, 1, topic, ForLaps: 9));
        race.Race.Orders.Add(new Order(OrderWhen.EveryLaps, 1, "fuel", ForLaps: 9));
        Assert.True(race.Director.Handle(Hearing.Understand(said, Language.English), race.Race));
        race.Run(5);
        Assert.Equal("order.stopped", race.Said.Last());
        Assert.Equal("fuel", Assert.Single(race.Race.Orders.Open).Topic);
    }

    /// <summary>He has never asked for them: then it is what the engineer says about it by himself. "There is nothing to stop" would be no answer.</summary>
    [Fact]
    public void No_more_about_the_tyres_silences_the_remarks_about_them_for_this_session_and_the_second_time_for_good()
    {
        var race = OnTrack();
        var forGood = new List<string>();
        race.Director.SwitchedOff += forGood.Add;
        for (var again = 0; again < 3; again++)
        {
            Assert.True(race.Director.Handle(Hearing.Understand("Stop telling me about the tyres", Language.English), race.Race));
            race.Run(8);
            Assert.Equal("order.stopped", race.Said.Last());
            Assert.Equal(["tyres"], race.Race.Orders.Muted);
            Assert.Empty(forGood);
        }
        race.Race.Orders.Reset();
        race.Director.Handle(Hearing.Understand("Stop telling me about the tyres", Language.English), race.Race);
        Assert.Equal(["tyres"], forGood);
        race.Run(8);
        // About the laps to go he says nothing by himself.
        race.Director.Handle(Hearing.Understand("Stop telling me the laps to go", Language.English), race.Race);
        race.Run(8);
        Assert.Equal("order.none", race.Said.Last());
    }

    /// <summary>"I'm coming in." "I don't know that."</summary>
    [Fact]
    public void Whoever_says_that_he_comes_in_hears_copy_and_after_our_own_call_nothing()
    {
        var race = OnTrack();
        Assert.True(race.Director.Handle(Hearing.Understand("I'm coming in", Language.English), race.Race));
        race.Run(5);
        Assert.Equal(["radio.copy"], race.Said);

        race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1), race.Story());
        Assert.True(race.Director.Handle(Hearing.Understand("I'm coming in", Language.English), race.Race));
        Assert.True(race.Director.Handle(Hearing.Understand("Copy, boxing this lap", Language.English), race.Race));
        race.Run(5);
        Assert.DoesNotContain("radio.copy", race.Said);
    }

    /// <summary>"¿Paro en esta vuelta?" comes out of the free ears as "vale en esta vuelta" now and then, and the question of every race got silence for an answer.</summary>
    [Theory]
    [InlineData("Vale en esta vuelta.", Language.Spain)]
    [InlineData("Bueno en esta vuelta", Language.LatinAmerica)]
    [InlineData("Ok, nessa volta.", Language.Brazil)]
    [InlineData("Okay, this lap.", Language.English)]
    public void An_okay_about_this_lap_says_that_he_has_heard_our_call_and_without_one_it_was_the_question(string said, Language language)
    {
        var race = OnTrack().Stops(12);
        Assert.True(race.Director.Handle(Hearing.Understand(said, language), race.Race));
        Assert.True(race.Until(() => race.Times("answer.pit") == 1, 20), race.Story());
        race.Run(5);
        // And now it is his answer to that.
        Assert.True(race.Director.Handle(Hearing.Understand(said, language), race.Race));
        race.Run(5);
        Assert.Equal(1, race.Times("answer.pit"));

        race = new DirectorRace();
        race.To(5, 0.05f);
        race.Stops(5);
        Assert.True(race.Until(() => race.Times("box.now") == 1), race.Story());
        Assert.True(race.Director.Handle(Hearing.Understand(said, language), race.Race));
        race.Run(5);
        Assert.DoesNotContain("answer.pit", race.Said);
    }

    /// <summary>"Last lap?" "Last lap, thirty-five two." With two laps to go he would take that for a yes.</summary>
    [Fact]
    public void Near_the_end_nobody_mistakes_his_last_lap_time_for_the_last_lap()
    {
        var race = OnTrack();
        race.Director.Handle(Hearing.Understand("Last lap?", Language.English), race.Race);
        race.Run(8);
        Assert.Equal(["answer.last-lap"], race.Said);
        race.Modules = now => Planted.Set(now.Finish, nameof(RaceFinish.LapsToGo), 2.4f);
        race.Run(1);
        race.Director.Handle(Hearing.Understand("Last lap?", Language.English), race.Race);
        race.Run(12);
        Assert.Equal(["answer.last-lap", "answer.laps", "answer.last-lap"], race.Said);
        Assert.Contains("laps to go", race.Line.Heard[^2].Text, StringComparison.Ordinal);
    }

    /// <summary>"Do I still have to stop?" is a question about the race, and he goes on speaking about stops afterwards.</summary>
    [Theory]
    [InlineData("Do I still have to stop?")]
    [InlineData("does he have to stop")]
    [InlineData("that's not good")]
    public void A_question_with_stop_in_it_silences_nothing(string said)
    {
        var race = OnTrack();
        race.Race.Orders.Add(new Order(OrderWhen.EveryLaps, 9, "fuel"));
        race.Goal = Push;
        Assert.True(race.Until(() => race.Times("goal.push") == 1));
        Assert.False(race.Director.Handle(Hearing.Understand(said, Language.English), race.Race));
        race.Run(5);
        Assert.Single(race.Race.Orders.Open);
        Assert.DoesNotContain("radio.not-again", race.Said);
    }

    [Fact]
    public void Stop_the_gap_updates_ends_both_gaps_and_nothing_else()
    {
        var race = OnTrack();
        foreach (var topic in (string[])["gap-ahead", "fuel", "gap-behind"]) Assert.True(race.Race.Orders.Add(new Order(OrderWhen.EveryLaps, 1, topic)));
        Assert.True(race.Director.Handle(new Heard(HeardKind.StopOrder, "gap"), race.Race));
        race.Run(5);
        Assert.Equal("order.stopped", race.Said.Last());
        Assert.Equal("fuel", Assert.Single(race.Race.Orders.Open).Topic);
    }

    [Fact]
    public void Stop_telling_me_that_means_what_he_has_just_heard_and_not_another_order()
    {
        var race = OnTrack();
        race.Race.Settings = new RaceSettings { TellMe = [new() { Kind = TellMeKind.FuelBelow, Value = 1 }, new() { Kind = TellMeKind.BehindEvery, Value = 1 }, new() { Kind = TellMeKind.AheadWithin, Value = 0.1f }] };
        Assert.True(race.Until(() => race.Times("answer.gap-behind") == 1), race.Story());
        // Without a word about it nobody can know what "no" would mean: it is the one he has just heard.
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Dismiss), race.Race));
        Assert.Equal([OrderWhen.FuelUnder, OrderWhen.GapUnder], race.Race.Orders.Open.Select(order => order.When));
        race.Run(5);
        Assert.Equal("order.stopped", race.Said.Last());
        // Now none of them was just heard, and he has given none himself.
        Assert.False(race.Director.Handle(new AppCommand(CommandKind.Dismiss), race.Race));

        // An order is open, but he has just heard something else.
        race.Goal = Push;
        Assert.True(race.Until(() => race.Times("goal.push") == 1), race.Story());
        Assert.True(race.Director.Handle(new Heard(HeardKind.StopOrder), race.Race));
        race.Run(5);
        Assert.Equal("radio.not-again", race.Said.Last());
        Assert.Equal(2, race.Race.Orders.Open.Count);

        // What he has just ordered himself is meant before what he heard earlier.
        Assert.True(race.Director.Handle(new Heard(HeardKind.Order, "", new Order(OrderWhen.OnLap, 40)), race.Race));
        Assert.True(race.Director.Handle(new Heard(HeardKind.StopOrder), race.Race));
        Assert.Equal(2, race.Race.Orders.Open.Count);
        Assert.Null(race.Race.Orders.Newest);
    }

    [Fact]
    public void A_button_asks_for_the_moment_to_drink()
    {
        var race = OnTrack();
        for (var presses = 0; presses < 2; presses++) Assert.True(race.Director.Handle(new AppCommand(CommandKind.QuickAsk, "drink"), race.Race));
        Assert.Equal(OrderWhen.CanDrink, Assert.Single(race.Race.Orders.Open).When);
        race.Run(5);
        Assert.Equal("order.set", race.Said.Last());
    }

    /// <summary>He dictates an answer for his chat: a word of the engineer would stand in it, and his strategy would be public.</summary>
    [Fact]
    public void While_the_driver_speaks_he_ends_his_sentence_and_begins_no_new_one()
    {
        var race = OnTrack();
        race.Goal = Push;
        Assert.True(race.Until(() => race.Line.State == LineState.Speaking, 200), race.Story());
        race.Run(0.5);
        race.Line.Listening = true;
        race.Run(0.2);
        Assert.False(race.Line.Heard[^1].Text == race.Line.Heard[^1].Call.Line!.Text, race.Story());
        var words = race.Line.Heard.Count;
        race.Director.Handle(new AppCommand(CommandKind.QuickAsk, "fuel"), race.Race);
        race.Run(20);
        Assert.Equal(words, race.Line.Heard.Count);
        // As soon as he has finished it goes on.
        race.Line.Listening = false;
        Assert.True(race.Until(() => race.Times("answer.fuel") == 1, 20), race.Story());
    }

    [Fact]
    public void His_own_rules_are_read_back_at_most_twice_and_only_where_he_made_them()
    {
        var race = OnTrack();
        race.Race.Settings = new RaceSettings
        {
            OwnRules = [new OwnRule { Kind = OwnRuleKind.CalmUntilLap, Value = 90, Track = "somewhere else" }, new OwnRule { Kind = OwnRuleKind.CalmUntilLap, Value = 90, Track = race.Info.Track.Key }],
        };
        race.Game = frame =>
        {
            if (frame.Tick % 1500 == 0) frame.Report(new GameReport(GameReportKind.Incident, frame.PlayerIndex, Value: 1, Cause: IncidentCause.OffTrack));
        };
        race.Run(2400);
        Assert.Equal(2, race.Times("rule.due"));
        Assert.All(race.Line.Heard.Where(heard => heard.Call.Name == "rule.due"), heard => Assert.Equal("Your rule: calm until lap ninety.", heard.Text));
    }
}
