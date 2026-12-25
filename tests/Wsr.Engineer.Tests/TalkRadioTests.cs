using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>The conversation, in the situations of an ordinary evening.</summary>
public sealed class TalkRadioTests
{
    private const string Hard = "Can we make it to the end without another stop?", Fuel = "Fuel for eleven and a half laps.";

    [Fact]
    public void A_question_is_heard_and_answered_and_then_the_line_is_closed()
    {
        var stage = new TalkStage();

        stage.Ask(Hard).UntilSilent();

        Assert.Equal([Fuel], stage.Speaker.Said);
        Assert.Equal([true, false], stage.Speaker.Clicks);
        Assert.Equal((Fuel, true), (stage.Radio.Last!.Text, stage.Radio.Last.Whole));
        Assert.Equal(["fuel.left_laps"], stage.Radio.Last.Facts.Select(fact => fact.Path));
        Assert.Contains(stage.Cards, card => card is { Speaker: "YOU", Text: Hard });
        Assert.Equal(("Fuel for 11.5 laps.", "ENGINEER", false, false), (stage.Radio.Card.Text, stage.Radio.Card.Speaker, stage.Radio.Card.Listening, stage.Radio.Card.Thinking));
        Assert.Equal((0, 1), (stage.Microphone.Open, stage.Voice.Open));
        Rest(stage, 15);
        Assert.Equal(0, stage.Voice.Open);
    }

    [Fact]
    public void The_button_silences_him_at_once_and_nothing_of_the_old_answer_is_heard_after_it()
    {
        var stage = new TalkStage();
        stage.Ask(Hard).Until(() => stage.Speaker.Words.Count == 4, "four words");

        stage.Quick.Answers = _ => ["You are {me.place}."];
        stage.Down("And where are we?");
        var pressed = stage.Now;
        Assert.False(stage.Speaker.IsPlaying);
        Assert.Equal(LineState.Listening, stage.Radio.State);
        stage.Run(1).Up();
        stage.UntilSilent();

        Assert.Equal(["Fuel for eleven and ...", "You are P four."], stage.Speaker.Said);
        Assert.All(stage.Speaker.Words, word => Assert.True(stage.Texts[word.Text] == Fuel ? word.At <= pressed : word.At > pressed + 1));
        // The brain knows how far he came. The fourth word had only just begun.
        Assert.Contains(stage.Quick.Requests[^1].History, item => item is RaceFacts { Json: """{"you_were_interrupted_he_heard_only":"Fuel for eleven"}""" });
    }

    [Fact]
    public void While_the_driver_speaks_to_his_chat_it_is_as_if_he_spoke_to_the_engineer()
    {
        var (stage, dictates) = (new TalkStage(), false);
        stage.Radio.IsTaken = () => dictates;
        Assert.Equal(LineState.Silent, stage.Radio.State);
        dictates = true;
        Assert.Equal(LineState.Listening, stage.Radio.State);
        // His own microphone stays closed.
        Assert.Equal(0, stage.Microphone.Open);
    }

    [Fact]
    public void Pressing_again_while_he_thinks_answers_only_the_second_question()
    {
        var stage = new TalkStage();
        stage.Ask(Hard).Until(() => stage.Quick.Started == 1, "thinking");
        stage.Quick.Answers = _ => ["You are {me.place}."];

        stage.Ask("And where are we?").UntilSilent();

        Assert.Equal(["You are P four."], stage.Speaker.Said);
        Assert.Equal((2, 2), (stage.Quick.Started, stage.Quick.Paid));
        Assert.Equal([Hard, "And where are we?"], stage.Quick.Requests[^1].History.OfType<DriverSaid>().Select(said => said.Text));
    }

    /// <summary>"How are my gunners": the PC cannot know that he meant his tyres, and a brain can when it sees both.</summary>
    [Fact]
    public void What_the_ears_were_not_sure_of_only_the_brain_gets_to_know()
    {
        var stage = new TalkStage();
        (stage.Voice.Certainty, stage.Voice.Other) = (0.72f, "How are my tyres?");
        stage.Ask("How are my gunners?").UntilSilent();
        Assert.Equal("How are my gunners? [not heard clearly, 72 % certain, it may have been \"How are my tyres?\"]", Told());
        Assert.Equal("How are my gunners?", stage.Radio.Talk.Heard);
        // A repair of our own is a guess too, whose certainty nobody knows.
        (stage.Voice.Certainty, stage.Voice.AsHeard, stage.Voice.Other) = (0, "Box this level, and what then?", "Fox this level, and what then?");
        stage.Ask("Box this lap, and what then?").UntilSilent();
        Assert.Equal("Box this lap, and what then? [not heard clearly, it may have been \"Box this level, and what then?\" or \"Fox this level, and what then?\"]", Told());
        (stage.Voice.Certainty, stage.Voice.AsHeard, stage.Voice.Other) = (0.97f, "", "");
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(Hard, Told());

        string Told() => stage.Quick.Requests[^1].History.OfType<DriverSaid>().Last().Text;
    }

    [Fact]
    public void A_touch_of_the_button_is_no_question()
    {
        var stage = new TalkStage();
        stage.Ask("", held: 0.15).Run(3);

        Assert.Equal((1, 0, 0, 1), (stage.Taps, stage.Voice.Sessions.Count, stage.Microphone.Open, stage.Microphone.Opened));
        Assert.Equal(LineState.Silent, stage.Radio.State);
        Assert.Empty(stage.Speaker.Said);
    }

    [Fact]
    public void A_finger_that_slips_off_for_a_moment_does_not_end_the_question()
    {
        var stage = new TalkStage();
        stage.Down(Hard);
        stage.Run(1).Up();
        stage.Run(0.1).Down(Hard);
        stage.Run(1);
        Assert.Equal(LineState.Listening, stage.Radio.State);
        stage.Up();
        stage.UntilSilent();

        Assert.Equal([Fuel], stage.Speaker.Said);
        Assert.Equal((1, 1), (stage.Quick.Started, stage.Microphone.Opened));
    }

    [Fact]
    public void A_button_that_sticks_counts_as_let_go_after_a_minute()
    {
        var stage = new TalkStage();
        stage.Down(Hard);
        stage.Run(62).UntilSilent();

        Assert.Equal([Fuel], stage.Speaker.Said);
        Assert.Equal(0, stage.Microphone.Open);
        // When it comes free at last, nothing happens, and the next press works.
        stage.Up();
        stage.Run(1).Ask(Hard).UntilSilent();
        Assert.Equal(2, stage.Speaker.Said.Count);
    }

    [Fact]
    public void Nothing_is_lost_of_what_he_says_before_the_line_is_open_and_while_he_lets_go()
    {
        var stage = new TalkStage();
        stage.Voice.Opens = 2;
        stage.Ask(Hard, held: 1).UntilSilent();

        // The microphone wakes up after 0.05 s; then 1.2 s of sound in pieces of 20 ms.
        Assert.InRange(stage.Voice.Sessions[0].Heard, 58 * 640, 61 * 640);
        Assert.Equal([Fuel], stage.Speaker.Said);
    }

    [Fact]
    public void When_nobody_can_hear_him_he_says_so_and_the_card_explains_it()
    {
        var stage = new TalkStage(prepare: stage => stage.HasVoice = false);
        stage.Down(Hard);
        stage.Run(1);
        // At once, and not when he has told a whole question to nobody.
        Assert.Equal(LineState.Speaking, stage.Radio.State);
        Assert.False(stage.Radio.Card.Listening);
        stage.Run(4);
        stage.Up();
        stage.UntilSilent();

        Assert.Equal(["I can't hear you yet. My page shows the next step."], stage.Speaker.Said);
        Assert.Equal(("To hear you, the engineer needs a key.", ""), (stage.Radio.Card.Text, stage.Radio.Card.Speaker));
        Assert.Equal(new LastTalk("", "I can't hear you yet. My page shows the next step.", "To hear you, the engineer needs a key."), stage.Radio.Talk);
        Assert.Equal(0, stage.Microphone.Opened);

        // The ears have come: what was missing is no news any more.
        stage.HasVoice = true;
        stage.Radio.Use(stage.Setup);
        stage.Run(0.1);
        Assert.Equal(LastTalk.None, stage.Radio.Talk);
    }

    [Fact]
    public void A_dead_microphone_is_named_as_the_reason()
    {
        var stage = new TalkStage();
        stage.Microphone.WakesUpAfter = 100;
        stage.Ask(Hard).UntilSilent();
        Assert.Equal("Say again?", stage.Speaker.Said[^1]);

        stage.Microphone.Problem = "The microphone is silent.";
        stage.Ask(Hard).UntilSilent();
        Assert.Equal("I can't hear you. Check your microphone.", stage.Speaker.Said[^1]);
        Assert.Equal("The microphone is silent.", stage.Radio.Card.Text);
        Assert.Equal(("", "The microphone is silent."), (stage.Radio.Talk.Heard, stage.Radio.Talk.Trouble));
        Assert.Equal(0, stage.Quick.Started);

        // The next press is a new one, and nothing of the old trouble stands there any more.
        stage.Down(Hard);
        stage.Run(0.1);
        Assert.Equal(LastTalk.None, stage.Radio.Talk);
    }

    /// <summary>His page shows it without a game: what was understood, and what he has answered.</summary>
    [Fact]
    public void The_last_talk_is_kept_for_his_page_and_his_own_calls_do_not_belong_to_it()
    {
        var stage = new TalkStage();
        stage.Ask(Hard).UntilSilent();
        var talk = stage.Radio.Talk;
        Assert.Equal((Hard, ""), (talk.Heard, talk.Trouble));
        Assert.True(talk.Answer.Length > 0);
        stage.Radio.Say(new Call("flag.last-lap", new FactSheet(default, sendNames: false).Block("session").Word("last_lap", "yes")));
        stage.UntilSilent();
        stage.Radio.Hello();
        stage.UntilSilent();
        Assert.Equal(talk, stage.Radio.Talk);
    }

    /// <summary>"One, two, three" is no question, but he has heard it: "I didn't get that" would send him looking for a fault that is not there.</summary>
    [Fact]
    public void Without_a_game_he_says_that_he_hears_the_driver_also_when_he_does_not_know_an_answer()
    {
        var stage = new TalkStage(prepare: stage => (stage.HasQuick, stage.HasDeep, stage.Race.Runs) = (false, false, false));
        stage.Ask("One, two, three.").UntilSilent();
        Assert.StartsWith("I hear you, but I don't know that.", Assert.Single(stage.Speaker.Said), StringComparison.Ordinal);
        Assert.Equal("One, two, three.", stage.Radio.Talk.Heard);
    }

    [Fact]
    public void What_needs_no_brain_is_answered_without_one()
    {
        var stage = new TalkStage();
        stage.Direct = (heard, _) =>
        {
            stage.Radio.Say(new Call("answer." + heard.Topic, stage.Facts));
            return true;
        };
        stage.Ask("What's the gap ahead?").UntilSilent();

        Assert.Equal([new Heard(HeardKind.Question, "gap-ahead") { Said = "What's the gap ahead?" }], stage.Handled);
        Assert.StartsWith("Gap ahead three point eight.", stage.Speaker.Said.Single(), StringComparison.Ordinal);
        Assert.Equal(0, stage.Quick.Started);
        // Later the brain knows that this was asked and answered.
        stage.Direct = (_, _) => false;
        stage.Ask(Hard).UntilSilent();
        Assert.Equal("What's the gap ahead?", stage.Quick.Requests[0].History.OfType<DriverSaid>().First().Text);
        Assert.StartsWith("Gap ahead three point eight.", stage.Quick.Requests[0].History.OfType<EngineerSaid>().Single().Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_service_that_fails_gets_one_honest_sentence_and_the_answer_comes_from_this_PC()
    {
        var stage = new TalkStage(prepare: stage => stage.HasDeep = false);
        stage.Quick.OnRun = () => Trouble.Fails;
        stage.Direct = (heard, _) =>
        {
            if (heard.Topic != "fuel") return false;
            stage.Radio.Say(new Call("answer.fuel", stage.Facts));
            return true;
        };
        stage.Ask("Is our fuel use normal for this kind of car?").UntilSilent();

        Assert.Equal("The AI isn't answering. I keep going with the basics.", stage.Speaker.Said[0]);
        Assert.StartsWith("Fuel for eleven", stage.Speaker.Said[1], StringComparison.Ordinal);
        Assert.Contains(stage.Cards, card => card.Text == stage.Quick.Error.Message);
    }

    [Theory]
    [InlineData("own_limit", "Your spending limit is reached. I keep going with the basics.")]
    [InlineData("test", "The AI isn't answering. I keep going with the basics.")]
    public void The_reason_is_told_in_his_words(string code, string said)
    {
        var stage = new TalkStage(prepare: stage => stage.HasDeep = false);
        stage.Quick.OnRun = () => Trouble.Fails;
        stage.Quick.Error = new AiError(AiErrorKind.LimitReached, code, "The reason.", null, false);
        stage.Ask(Hard).UntilSilent();
        Assert.Equal([said], stage.Speaker.Said);
    }

    [Fact]
    public void A_brain_that_hangs_is_given_up_after_twelve_seconds()
    {
        var stage = new TalkStage();
        stage.Quick.OnRun = () => Trouble.Hangs;
        stage.Ask(Hard);
        var asked = stage.Now;
        stage.UntilSilent();

        Assert.Equal(["One moment.", "The AI isn't answering. I keep going with the basics."], stage.Speaker.Said.Select(said => said.Replace("Checking", "One moment", StringComparison.Ordinal)));
        Assert.InRange(stage.Now - asked, 12, 18);
        Assert.Equal(1, stage.Quick.Paid);
    }

    [Fact]
    public void A_question_the_service_does_not_want_is_forgotten_or_it_would_refuse_all_later_ones()
    {
        var stage = new TalkStage();
        stage.Quick.Ends = StopReason.Refused;
        stage.Quick.Answers = _ => [];
        stage.Ask("Something strange?").UntilSilent();
        Assert.Equal(["I don't know that."], stage.Speaker.Said);

        (stage.Quick.Ends, stage.Quick.Answers) = (StopReason.Finished, _ => ["Fuel for {fuel.left_laps}."]);
        stage.Ask(Hard).UntilSilent();
        Assert.Equal([Hard], stage.Quick.Requests[^1].History.OfType<DriverSaid>().Select(said => said.Text));
        Assert.Equal(Fuel, stage.Speaker.Said[^1]);
    }

    [Fact]
    public void A_wrong_sentence_is_never_spoken_and_he_gets_one_chance_to_say_it_right()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["You are {me.place} at the moment. The gap to the car behind is two seconds. He is closing."]);
        stage.Quick.Script.Enqueue(["The car behind is {behind.gap_s} away."]);
        stage.Ask(Hard).UntilSilent();

        Assert.Equal(["You are P four at the moment.", "The car behind is six point one away."], stage.Speaker.Said);
        var second = stage.Quick.Requests[1];
        Assert.False(second.MayLookUp);
        Assert.Contains("two seconds", second.History.OfType<RaceFacts>().Last().Json, StringComparison.Ordinal);
        Assert.IsType<OperatorNote>(second.History[^1]);
        // The wrong answer does not stay in the story.
        stage.Ask("And now?").UntilSilent();
        Assert.DoesNotContain(stage.Quick.Requests[2].History, item => item is BrainTurn { Text: var text } && text.Contains("two seconds", StringComparison.Ordinal));
        Assert.Equal("You are {me.place} at the moment. The car behind is {behind.gap_s} away.", stage.Quick.Requests[2].History.OfType<EngineerSaid>().Single().Text);
    }

    /// <summary>Who has no AI was often only misheard. Then he sees that, and does not think that he needs a key.</summary>
    [Fact]
    public void Without_a_brain_the_card_shows_what_was_heard_when_nothing_of_it_was_understood()
    {
        var stage = new TalkStage(prepare: stage => (stage.HasQuick, stage.HasDeep) = (false, false));
        stage.Ask("The flat gun is a hint.").UntilSilent();
        Assert.Equal(["I didn't get that."], stage.Speaker.Said);
        Assert.Equal("He has heard: \"The flat gun is a hint.\" No key yet.", stage.Radio.Card.Text);
    }

    [Fact]
    public void Who_is_wrong_twice_says_that_he_does_not_know()
    {
        var stage = new TalkStage();
        stage.Quick.Answers = _ => ["The gap is two seconds."];
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(["I don't know that."], stage.Speaker.Said);
        Assert.Equal(2, stage.Quick.Started);
    }

    [Fact]
    public void A_look_up_gives_its_facts_to_the_answer_and_to_the_check()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:get_car {\"car\":\"63\"}"]);
        stage.Quick.Script.Enqueue(["Car sixty-three is {car_63.gap_s} away."]);
        stage.Ask("How far is car sixty-three?").UntilSilent();

        Assert.Equal(["Car sixty-three is nine point four away."], stage.Speaker.Said);
        Assert.IsType<ToolAnswered>(stage.Quick.Requests[1].History[^1]);
    }

    [Fact]
    public void Where_only_the_deep_brain_works_it_gets_its_time_too()
    {
        var stage = new TalkStage(prepare: stage => (stage.HasQuick, stage.Deep.FirstWord) = (false, 20));
        stage.Deep.Answers = _ => ["Stay out. You keep {me.place}."];
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(["Checking.", "Stay out. You keep P four."], stage.Speaker.Said);
    }

    [Fact]
    public void A_question_that_needs_thought_goes_to_the_deep_brain_and_he_says_that_it_takes_a_moment()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:think_longer {\"about\":\"undercut\"}"]);
        (stage.Deep.FirstWord, stage.Deep.Answers) = (5, _ => ["Stay out. You keep {me.place}."]);
        stage.Ask("What if we try the undercut?").UntilSilent();

        Assert.Equal(["Checking.", "Stay out. You keep P four."], stage.Speaker.Said);
        // The question is his as it was asked, without the detour.
        Assert.IsType<DriverSaid>(stage.Deep.Requests[0].History[^1]);
        Assert.NotEqual(stage.Quick.Requests[0].CacheKey, stage.Deep.Requests[0].CacheKey);
    }

    [Fact]
    public void When_the_deep_brain_fails_the_quick_one_answers()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:think_longer {\"about\":\"undercut\"}"]);
        stage.Deep.OnRun = () => Trouble.Fails;
        stage.Ask("What if we try the undercut?").UntilSilent();
        Assert.Equal(Fuel, stage.Speaker.Said[^1]);
    }

    [Fact]
    public void A_reminder_goes_the_same_way_as_one_that_was_understood_without_a_brain()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:remind_me {\"when\":\"gap_under\",\"number\":2,\"car\":\"behind\",\"tell\":\"nothing\",\"for_laps\":0,\"words\":\"\"}"]);
        stage.Direct = (heard, _) =>
        {
            if (heard.Kind != HeardKind.Order) return false;
            stage.Radio.Say(new Call("order.set", new FactSheet(new(true, true), true).Block("order").Add("under", heard.Order!.Value, FactKind.Seconds).Word("side", "behind")));
            return true;
        };
        stage.Ask("Give me a shout when that guy gets inside two seconds, will you?").UntilSilent();

        Assert.Equal(new Order(OrderWhen.GapUnder, 2, "gap-behind", Side.Behind), stage.Handled.Single(heard => heard.Kind == HeardKind.Order).Order);
        Assert.Equal(["Copy. I'll tell you when he is within two seconds behind."], stage.Speaker.Said);
        Assert.Equal(1, stage.Quick.Started);
        // The next question works: the look-up has its answer in the story.
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(Fuel, stage.Speaker.Said[^1]);
    }

    /// <summary>The app reads it back and asks, so the brain has nothing more to say. And a yes can never come from a brain.</summary>
    [Fact]
    public void An_order_for_the_stop_that_only_a_brain_understands_is_read_back_like_every_other()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:order_for_the_stop {\"fuel\":\"litres\",\"number\":20,\"how\":\"exactly\",\"tyres\":\"none\",\"kind\":\"not_said\",\"windscreen\":\"not_said\",\"fast_repair\":\"not_said\"}"]);
        stage.Direct = (heard, _) =>
        {
            if (heard.Kind != HeardKind.PitOrder) return false;
            stage.Radio.Say(new Call("pit.order", new FactSheet(new(true, true), true).Block("pit").Outside("row", "twenty litres, no tyres", 60)));
            return true;
        };
        stage.Ask("Splash twenty in her and let the boots be, will you?").UntilSilent();
        var wish = stage.Handled.Single(heard => heard.Kind == HeardKind.PitOrder).Wish!;
        Assert.Equal((StopFuel.Amount, 20, StopUnit.Litres, PitService.None, null), (wish.Fuel, wish.Amount, wish.Unit, wish.Tyres, wish.Agrees));
        Assert.Equal(["Twenty litres, no tyres. Yes?"], stage.Speaker.Said);
        Assert.Equal(1, stage.Quick.Started);
    }

    /// <summary>A "yes" sets something in the game, so whoever takes it has to know how clearly it was heard.</summary>
    [Theory]
    [InlineData(float.NaN, true)]
    [InlineData(0.9f, true)]
    [InlineData(0.6f, false)]
    public void What_was_not_clearly_heard_is_marked(float certainty, bool isSure)
    {
        var stage = new TalkStage { Direct = (_, _) => true };
        stage.Voice.Certainty = certainty;
        stage.Ask("Yes").UntilSilent();
        Assert.Equal(isSure, stage.Handled.Single().IsSure);
    }

    /// <summary>"Copy, no more tyre talk", and three laps later he talks about tyres: a brain cannot promise that, but it can have it done.</summary>
    [Fact]
    public void What_he_does_not_want_to_hear_any_more_really_stops()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:remind_me {\"when\":\"no_more\",\"number\":0,\"car\":\"not_said\",\"tell\":\"tyres\",\"for_laps\":0,\"words\":\"\"}"]);
        stage.Direct = (heard, _) =>
        {
            if (heard.Kind != HeardKind.StopOrder) return false;
            stage.Radio.Say(new Call("order.stopped", new FactSheet(new(true, true), true)));
            return true;
        };
        stage.Ask("Mate, give it a rest with those tyres, will you?").UntilSilent();

        Assert.Equal("tyres", stage.Handled.Single(heard => heard.Kind == HeardKind.StopOrder).Topic);
        Assert.Equal(["Copy. I'll stop that."], stage.Speaker.Said);
        stage.Quick.Script.Enqueue(["Copy, no more tyre updates."]);
        stage.Quick.Script.Enqueue(["That one is yours."]);
        stage.Ask("Mate, give it a rest with those tyres, will you?").UntilSilent();
        Assert.Equal(["Copy. I'll stop that.", "That one is yours."], stage.Speaker.Said);
    }

    [Fact]
    public void A_forecast_he_reads_aloud_is_noted_read_back_and_can_be_taken_back()
    {
        var stage = new TalkStage();
        var weather = stage.Race.State.Weather;
        stage.Race.State.Frame.SessionTime = 1000;
        stage.Quick.Script.Enqueue(["tool:note_forecast {\"periods\":[{\"from_min\":0,\"to_min\":20,\"chance_pct\":0,\"rain\":\"none\"},{\"from_min\":20,\"to_min\":0,\"chance_pct\":60,\"rain\":\"light\"}]}"]);
        stage.Ask("The box says dry for twenty minutes, then sixty percent light rain").UntilSilent();

        Assert.Equal(["Noted. Rain in twenty minutes. Chance is sixty percent."], stage.Speaker.Said);
        Assert.Equal([new RainPoint(1000, 2200, 0, 0, true), new RainPoint(2200, 4000, 0.6f, 0.15f, true)], weather.Forecast);

        Assert.True(stage.Radio.TakeBack(stage.Race.State));
        stage.Settle();
        stage.UntilSilent();
        Assert.Empty(weather.Forecast);
        Assert.Equal("Copy.", stage.Speaker.Said[^1]);
        Assert.False(stage.Radio.TakeBack(stage.Race.State));
    }

    [Fact]
    public void Later_than_a_few_seconds_no_means_something_else()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:note_forecast {\"periods\":[{\"from_min\":5,\"to_min\":0,\"chance_pct\":100,\"rain\":\"heavy\"}]}"]);
        stage.Ask("It says heavy rain in five minutes").UntilSilent();
        stage.Run(16);
        Assert.False(stage.Radio.TakeBack(stage.Race.State));
        Assert.Single(stage.Race.State.Weather.Forecast);
    }

    [Fact]
    public void A_number_the_live_voice_has_changed_is_put_right_by_Windows()
    {
        var stage = new TalkStage();
        stage.Voice.OnSentence = () => Trouble.Lies;
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(["Fuel for twelve and a half laps.", "Correction. I got that wrong.", Fuel], stage.Speaker.Said);
        Assert.Contains("Correction. I got that wrong.", stage.Windows.Made);
    }

    /// <summary>Otherwise he goes on with twelve laps in his head, because the rest was all that Windows had to say.</summary>
    [Fact]
    public void A_wrong_number_is_put_right_also_when_the_line_breaks_after_it()
    {
        var stage = new TalkStage();
        var sentences = 0;
        stage.Voice.OnSentence = () => ++sentences switch { 1 => Trouble.Lies, 2 => Trouble.Breaks, _ => Trouble.None };
        stage.Quick.Answers = _ => ["We have fuel for {fuel.left_laps}. So that is fine for the whole of this race."];
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(["We have fuel for twelve and a half laps.", "So that is fine for ...", "Correction. I got that wrong.", "We have fuel for eleven and a half laps.", "So that is fine for the whole of this race."],
            stage.Speaker.Said.Take(5));
        Assert.True(stage.Radio.Last!.Whole);
    }

    [Fact]
    public void When_the_line_breaks_in_the_middle_Windows_says_the_rest()
    {
        var stage = new TalkStage();
        var sentences = 0;
        stage.Voice.OnSentence = () => ++sentences == 2 ? Trouble.Breaks : Trouble.None;
        stage.Quick.Answers = _ => ["You are {me.place} at the moment. Fuel for {fuel.left_laps}, so that is fine."];
        stage.Ask(Hard).UntilSilent();

        Assert.Equal("You are P four at the moment.", stage.Speaker.Said[0]);
        Assert.Equal("Fuel for eleven and a half laps, so that is fine.", stage.Speaker.Said[^2]);
        Assert.Equal("Radio change. This is the backup voice.", stage.Speaker.Said[^1]);
        Assert.Equal(["Fuel for eleven and a half laps, so that is fine.", "Radio change. This is the backup voice."], stage.Windows.Made);
        Assert.DoesNotContain(stage.Mouth.Made, text => text.Contains("Fuel", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void A_sentence_without_a_number_is_not_lost_either_when_the_voice_breaks_off(double stalls)
    {
        const string words = "Keep your eyes open and stay calm out there.";
        var stage = new TalkStage(prepare: stage => stage.Mouth.Exact = false);
        stage.Voice.Stalls = stalls;
        stage.Voice.OnSentence = () => Trouble.Breaks;
        stage.Direct = (_, _) =>
        {
            stage.Radio.Say(new Call("radio.copy", stage.Facts, Line: new Line("radio.copy", 1, words, [], 3)));
            return true;
        };
        stage.Ask("What's the gap ahead?").UntilSilent();

        Assert.Equal(["Keep your eyes open ...", words, "Radio change. This is the backup voice."], stage.Speaker.Said);
        Assert.True(stage.Radio.Last!.Whole);
    }

    [Theory]
    [InlineData("own_limit", "Your spending limit is reached. I keep going with the basics.")]
    [InlineData("no_key", "I can't hear you yet. My page shows the next step.")]
    [InlineData("ears_off", "I can't hear you yet. My page shows the next step.")]
    [InlineData("ears_lost", "I lost you there. Ask me again in a moment.")]
    public void What_keeps_him_from_listening_is_told_as_soon_as_the_driver_has_finished(string code, string said)
    {
        var stage = new TalkStage();
        stage.Voice.Deaf = new AiError(AiErrorKind.LimitReached, code, "The reason.", null, false);
        stage.Ask(Hard);
        var asked = stage.Now;
        stage.UntilSilent();

        Assert.Equal([said], stage.Speaker.Said);
        Assert.InRange(stage.Speaker.Words[0].At - asked, 0, 1.6);
        Assert.Equal("The reason.", stage.Radio.Card.Text);
        // The next question gets its own chance.
        stage.Voice.Deaf = null;
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(Fuel, stage.Speaker.Said[^1]);
    }

    /// <summary>The helper of the free ears may just be starting. A service that says nothing for so long is gone.</summary>
    [Theory]
    [InlineData("stage", "The AI isn't answering. I keep going with the basics.")]
    [InlineData("pc", Fuel)]
    public void For_the_free_ears_he_waits_longer(string ears, string said)
    {
        var stage = new TalkStage(prepare: stage => (stage.Voice.Provider, stage.Voice.Understands) = (ears, 40));
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(["Checking.", said], stage.Speaker.Said);
    }

    [Fact]
    public void A_line_that_breaks_while_the_answer_waits_for_a_free_hand_costs_no_time()
    {
        var stage = new TalkStage(prepare: stage => stage.Voice.Exact = true);
        (stage.Radio.InCar, stage.Radio.Busy) = (true, true);
        stage.Quick.Answers = _ => ["You are {me.place} at the moment. Fuel for {fuel.left_laps}, so that is fine."];
        stage.Ask(Hard).Until(() => stage.Quick.Paid == 1, "an answer").Run(1.2);
        stage.Voice.Sessions[0].Break();
        stage.Run(0.5).Radio.Busy = false;
        stage.UntilSilent();

        Assert.Equal("Fuel for eleven and a half laps, so that is fine.", stage.Speaker.Said[^2]);
        var gaps = stage.Speaker.Words.Zip(stage.Speaker.Words.Skip(1), (one, next) => next.At - one.At);
        Assert.InRange(gaps.Max(), 0, 1);
    }

    [Fact]
    public void A_fault_of_our_own_is_no_reason_to_stay_silent()
    {
        var stage = new TalkStage();
        stage.Quick.Script.Enqueue(["tool:get_car {\"car\":\"63\"}"]);
        stage.LookUp = _ => throw new InvalidOperationException("planted");
        stage.Ask("How far is car sixty-three?").UntilSilent();
        Assert.Equal(["I don't know that."], stage.Speaker.Said);
        stage.Ask(Hard).UntilSilent();
        Assert.Equal(Fuel, stage.Speaker.Said[^1]);
    }

    [Fact]
    public void An_answer_waits_for_the_end_of_the_corner_but_not_for_ever()
    {
        var stage = new TalkStage();
        (stage.Radio.InCar, stage.Radio.Busy) = (true, true);
        stage.Ask(Hard).Until(() => stage.Quick.Paid == 1, "an answer");
        stage.Run(2);
        Assert.Empty(stage.Speaker.Words);
        stage.Radio.Busy = false;
        stage.Until(() => stage.Speaker.Words.Count > 0, "his voice", 0.2);

        stage.UntilSilent().Radio.Busy = true;
        stage.Ask(Hard).Until(() => stage.Quick.Paid == 2, "an answer");
        var ready = stage.Now;
        stage.UntilSilent();
        Assert.InRange(stage.Speaker.Words[^7].At - ready, 2.8, 3.5);
        Assert.Equal([Fuel, Fuel], stage.Speaker.Said);
    }

    [Fact]
    public void Another_race_begins_with_a_fresh_story_and_a_fresh_line()
    {
        var stage = new TalkStage();
        stage.Ask(Hard).UntilSilent();
        stage.Radio.NewSession();
        Rest(stage, 1);
        Assert.Equal(0, stage.Voice.Open);
        stage.Ask("And now?").UntilSilent();
        Assert.Equal(["And now?"], stage.Quick.Requests[^1].History.OfType<DriverSaid>().Select(said => said.Text));
        Assert.NotEqual(stage.Quick.Requests[0].CacheKey, stage.Quick.Requests[^1].CacheKey);
    }

    /// <summary>The whole story goes along with every question. What was allowed a minute ago must not go out again when it is forbidden now.</summary>
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void What_he_has_just_forbidden_is_not_sent_once_more_with_the_next_question(bool namesNow, bool setupsNow, bool lapsNow)
    {
        var stage = new TalkStage { Allowed = (true, true, true) };
        stage.Radio.Use(stage.Setup);
        stage.Ask(Hard).UntilSilent();
        Assert.Contains("Moreau", Sent(), StringComparison.Ordinal);

        // Another language is no reason to forget what the two have talked about.
        stage.Settings = new() { Language = "es-ES", Voice = new() { Provider = "xai" } };
        stage.Radio.Use(stage.Setup);
        stage.Facts = new FactSheet(new Units(true, true), sendNames: false).Block("fuel").Add("left", 11.5f, FactKind.Laps, 1);
        stage.Ask("And now?").UntilSilent();
        Assert.Contains(Hard, Sent(), StringComparison.Ordinal);

        stage.Allowed = (namesNow, setupsNow, lapsNow);
        stage.Radio.Use(stage.Setup);
        stage.Ask("And now?").UntilSilent();
        Assert.DoesNotContain("Moreau", Sent(), StringComparison.Ordinal);
        Assert.Contains("left_laps", Sent(), StringComparison.Ordinal);

        string Sent() => string.Join('\n', stage.Quick.Requests[^1].History.Select(item => item.ToString()));
    }

    [Fact]
    public void A_long_conversation_goes_on_from_a_summary()
    {
        var stage = new TalkStage();
        stage.Facts.Block("notes").Word("long", new string('x', 9000));
        stage.Quick.Answers = request => request.Rules == Rules.Summary ? ["He wants to save tyres."] : ["Fuel for {fuel.left_laps}."];
        for (var i = 0; i < 10; i++)
        {
            stage.Ask($"Question number {(char)('a' + i)}?").UntilSilent();
            Rest(stage, 3);
        }
        var history = stage.Quick.Requests[^1].History;
        Assert.Contains(history, item => item is RaceFacts { Json: var json } && json.Contains("He wants to save tyres.", StringComparison.Ordinal));
        Assert.InRange(history.OfType<DriverSaid>().Count(), 5, 9);
        Assert.InRange(history.OfType<RaceFacts>().Sum(facts => facts.Json.Length), 9000, 50_000);
        Assert.Contains("Driver: Question number a?", stage.Quick.Requests.Single(request => request.Rules == Rules.Summary).History.OfType<RaceFacts>().Single().Json, StringComparison.Ordinal);
    }

    /// <summary>A call every four minutes, a question every ten. WSR_HOURS=24 plays the whole race.</summary>
    [Fact]
    public void In_a_long_race_every_question_is_answered_and_nothing_piles_up()
    {
        var hours = int.TryParse(Environment.GetEnvironmentVariable("WSR_HOURS"), out var chosen) ? chosen : 1;
        var stage = new TalkStage(new() { Voice = new() { Provider = "openai" } });
        stage.Facts.Block("notes").Word("long", new string('x', 3000));
        stage.Quick.Answers = request => request.Rules == Rules.Summary ? ["He wants to save tyres."] : ["Fuel for {fuel.left_laps}."];
        stage.Radio.InCar = true;
        var questions = 0;
        for (var minute = 1; minute <= hours * 60; minute++)
        {
            if (minute % 4 == 0) stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
            if (minute % 10 == 5)
            {
                stage.Ask(Hard).UntilSilent();
                Assert.Equal((Fuel, ++questions), (stage.Radio.Last!.Text, stage.Voice.Sessions.Count));
            }
            Rest(stage, 60);
            Assert.Equal((0, LineState.Silent), (stage.Voice.Open, stage.Radio.State));
        }
        Assert.InRange(stage.Quick.Requests.Max(request => request.History.OfType<RaceFacts>().Sum(facts => facts.Json.Length)), 3000, 90_000);
        // Nobody writes a summary of the same thing twice.
        Assert.InRange(stage.Quick.Requests.Count(request => request.Rules == Rules.Summary), questions / 30, (questions / 15) + 1);
    }

    [Fact]
    public void Who_wants_to_stay_connected_is_connected_while_he_drives()
    {
        var stage = new TalkStage(new() { StayConnected = true, Voice = new() { Provider = "xai" } });
        Rest(stage, 5);
        Assert.Empty(stage.Voice.Sessions);
        stage.Radio.InCar = true;
        Rest(stage, 60);
        Assert.Equal((1, 1), (stage.Voice.Sessions.Count, stage.Voice.Open));
        stage.Radio.InCar = false;
        Rest(stage, 590);
        Assert.Equal(1, stage.Voice.Open);
        Rest(stage, 20);
        Assert.Equal((1, 0), (stage.Voice.Sessions.Count, stage.Voice.Open));
    }

    [Fact]
    public void Behind_his_own_limit_nobody_stays_connected()
    {
        var stage = new TalkStage(new() { StayConnected = true, Voice = new() { Provider = "xai" } });
        stage.Radio.InCar = true;
        Rest(stage, 20);
        Assert.Equal(1, stage.Voice.Open);
        stage.MaySpend = false;
        Rest(stage, 60);
        Assert.Equal((1, 0), (stage.Voice.Sessions.Count, stage.Voice.Open));
    }

    [Theory]
    [InlineData(AiErrorKind.Network, 9, 10)]
    [InlineData(AiErrorKind.BadKey, 1, 1)]
    public void Who_stays_connected_knocks_again_only_where_somebody_may_open(AiErrorKind why, int least, int most)
    {
        var stage = new TalkStage(new() { StayConnected = true, Voice = new() { Provider = "xai" } });
        var knocks = 0;
        (stage.Voice.Error, stage.Voice.OnConnect) = (AiFaults.New(why, "stage", "test").Error, () =>
        {
            knocks++;
            return Trouble.Fails;
        });
        stage.Radio.InCar = true;
        Rest(stage, 300);
        Assert.InRange(knocks, least, most);

        // He has another key now.
        stage.Voice.OnConnect = () => Trouble.None;
        stage.Radio.Use(stage.Setup);
        Rest(stage, 5);
        Assert.Equal(1, stage.Voice.Open);
    }

    /// <summary>Of fifty cars it is the ones around him that he speaks of, and a list of all of them helps no recogniser.</summary>
    [Fact]
    public void Whoever_hears_him_is_told_the_names_of_those_who_are_near_and_his_own_words()
    {
        var stage = new TalkStage();
        var (race, simulator) = (stage.Race.State, new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gt3, 50)], Player = 25 }));
        var frame = new Frame();
        RaceInfo? field = null;
        simulator.RunUntil(300, 0.25, frame, now => race.Update(now, field ??= simulator.Info with { Drivers = [.. simulator.Info.Drivers.Select((driver, car) => driver! with { Name = $"Driver {car}" })] }));
        stage.OwnWords.Add(new OwnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere, 0));
        stage.Ask(Hard).UntilSilent();

        var words = stage.Voice.Sessions[0].Request.Words;
        Assert.Contains("sleepy", words);
        var rivals = race.Info.Drivers.Where(driver => driver!.CarIndex != race.Me).ToLookup(driver => words.Contains(driver!.Name), driver => Math.Abs(race.Standings.PlaceOf(driver!.CarIndex) - race.Standings.PlaceOf(race.Me)));
        Assert.Equal((20, 29), (rivals[true].Count(), rivals[false].Count()));
        Assert.True(rivals[true].Max() <= rivals[false].Min());
        Assert.DoesNotContain(race.Info.Driver(race.Me)!.Name, words);
        Assert.Contains("GT3", words);
    }

    [Fact]
    public void Another_voice_in_the_settings_ends_what_he_is_doing_and_leaves_nothing_open()
    {
        var stage = new TalkStage();
        stage.Ask(Hard).Until(() => stage.Speaker.Words.Count == 2, "two words");
        stage.Settings = new() { Voice = new() { Provider = "windows" }, Language = "pt-BR" };
        stage.Radio.Use(stage.Setup);
        stage.Run(1);
        Assert.Equal((LineState.Silent, 0, 0), (stage.Radio.State, stage.Voice.Open, stage.Microphone.Open));
        Assert.Equal(["Fuel for ..."], stage.Speaker.Said);

        stage.Voice.Exact = true;
        stage.Quick.Answers = _ => ["Combust\u00EDvel para {fuel.left_laps}."];
        stage.Ask("E agora, como ficamos com a estrat\u00E9gia?").UntilSilent();
        Assert.Equal("Combust\u00EDvel para onze voltas e meia.", stage.Speaker.Said[^1]);
        Assert.Contains("portugu\u00EAs do Brasil", stage.Quick.Requests[^1].Rules, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switching_him_off_in_the_middle_of_anything_closes_everything()
    {
        for (var moment = 0; moment < 40; moment++)
        {
            var stage = new TalkStage();
            stage.Down(Hard);
            stage.Run(0.1 + (moment * 0.13));
            stage.Up();
            stage.Run(0.1 + (moment * 0.07));
            var ending = stage.Radio.DisposeAsync().AsTask();
            stage.Run(0.5);
            await ending;
            Assert.False(stage.Speaker.IsPlaying);
            Assert.Equal((0, 0), (stage.Microphone.Open, stage.Voice.Open));
            Assert.Equal(stage.Quick.Started, stage.Quick.Paid);
            // Whatever is posted now is of no interest any more.
            stage.Radio.Down();
            stage.Radio.Say(new Call("radio.copy", stage.Facts));
            stage.Run(1);
            Assert.False(stage.Speaker.IsPlaying);
            Assert.Equal(0, stage.Microphone.Open);
        }
    }

    [Fact]
    public void While_he_drives_even_a_talkative_brain_is_kept_short()
    {
        var stage = new TalkStage();
        stage.Race.State.Update(new Frame { SessionId = 1, Player = { Driving = true } }, RaceInfo.Empty);
        stage.Quick.Answers = _ => [string.Join(' ', Enumerable.Repeat("This is a long story about nothing at all today.", 12))];
        stage.Ask(Hard).UntilSilent();
        Assert.InRange(stage.Speaker.Words.Count, 18, 36);
    }

    private static void Rest(TalkStage stage, int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            stage.Radio.Tick();
            stage.Run(1);
        }
    }
}
