using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>What the director hands in: said at the moment, by whoever is ready, and never over the driver.</summary>
public sealed class TalkVoiceTests
{
    private const string Copy = "Copy.", Spare = "Radio change. This is the backup voice.";

    [Fact]
    public void A_call_is_said_by_the_chosen_voice_when_that_is_quick_enough()
    {
        var stage = new TalkStage();
        var call = new Call("answer.gap-ahead", stage.Facts, Room: 3);
        stage.Radio.Say(call);
        // Nobody may begin to speak from this moment on, although nothing was heard yet.
        Assert.Equal(LineState.Speaking, stage.Radio.State);
        stage.UntilSilent();

        Assert.Single(stage.Speaker.Said);
        Assert.Equal((1, 1), (stage.Mouth.Made.Count, stage.Windows.Made.Count));
        Assert.InRange(stage.Speaker.Words[0].At, 0.4, 0.6);
        Assert.Same(call, stage.Radio.Last!.Call);
        Assert.True(stage.Radio.Last.Whole);
        Assert.Equal(stage.Speaker.Said[0], stage.Radio.Last.Text);
        Assert.NotEmpty(stage.Radio.Last.Facts);
        // Nobody was asked for that, and no line was opened.
        Assert.Equal((0, 0), (stage.Brain.Started, stage.Voice.Sessions.Count));
    }

    [Theory]
    [InlineData("box.now", 0.35, 0.5)]
    [InlineData("answer.position", 1.1, 1.3)]
    [InlineData("fuel.good", 0.2, 0.9)]
    public void When_the_chosen_voice_is_late_Windows_says_it(string name, double from, double to)
    {
        var stage = new TalkStage();
        stage.Mouth.FirstSound = 3;
        stage.Facts.Block("stop").Word("call", "box");
        stage.Radio.Say(new Call(name, SampleFacts.For(name, 0, new(true, true))[0], Room: 4));
        stage.UntilSilent();
        Assert.Single(stage.Speaker.Said);
        Assert.InRange(stage.Speaker.Words[0].At, from, to);
        // It was only late, so nobody is told of another voice.
        Assert.DoesNotContain(Spare, stage.Speaker.Said);
        // And next time the same sentence is there at once.
        stage.Run(4);
        var before = stage.Speaker.Words.Count;
        var now = stage.Now;
        stage.Radio.Say(new Call(name, SampleFacts.For(name, 0, new(true, true))[0], Line: new Line(name, 0, stage.Mouth.Made[0], [], 1)));
        stage.UntilSilent();
        Assert.InRange(stage.Speaker.Words[before].At - now, 0, 0.05);
    }

    [Fact]
    public void What_was_prepared_starts_at_once()
    {
        var stage = new TalkStage();
        stage.Mouth.FirstSound = 5;
        var call = new Call("answer.gap-ahead", stage.Facts, Room: 6);
        stage.Radio.Prepare(call);
        stage.Run(6);
        Assert.Equal(LineState.Silent, stage.Radio.State);

        // The director has less room now, but the clip still fits.
        stage.Radio.Say(call with { Room = 5 });
        stage.UntilSilent();
        Assert.InRange(stage.Speaker.Words[0].At, 6, 6.05);
        Assert.Equal((1, 0), (stage.Mouth.Made.Count, stage.Windows.Made.Count));
    }

    [Fact]
    public void What_cannot_wait_for_a_better_place_uses_the_clip_that_is_on_its_way()
    {
        var stage = new TalkStage();
        stage.Mouth.FirstSound = 1.5;
        var call = new Call("box.now", stage.Facts, Room: 0, Line: new Line("box.now", 0, "Box this lap. Fuel and tyres.", [], 2));
        stage.Radio.Prepare(call);
        stage.Run(1.3);
        stage.Radio.Say(call);
        stage.UntilSilent();
        Assert.InRange(stage.Speaker.Words[0].At, 1.5, 1.6);
        Assert.Single(stage.Mouth.Made);
    }

    /// <summary>"Go" half a second late costs half a second, and in a long race its clip was forgotten long before the stop.</summary>
    [Fact]
    public void What_cannot_wait_is_made_when_he_drives_and_never_again()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-clips-").FullName;
        try
        {
            var stage = new TalkStage(prepare: stage => stage.Store = new ClipStore(folder, RunAtOnce.Instance));
            Rest(stage, 5);
            Assert.Empty(stage.Mouth.Made);
            stage.Radio.InCar = true;
            // In the middle of it the service breaks down for a while.
            stage.Mouth.OnSentence = () => stage.Mouth.Made.Count == 9 ? Trouble.Hangs : Trouble.None;
            Rest(stage, 120);
            Assert.InRange(stage.Mouth.Made.Distinct().Count(), 20, 40);
            Assert.Equal(stage.Mouth.Made.Distinct().Count(), Directory.GetFiles(folder).Length);
            Assert.DoesNotContain(stage.Mouth.Made, text => text.Contains('{'));
            // Many other sentences later.
            for (var i = 0; i < 30; i++)
            {
                stage.Radio.Prepare(new Call("answer.gap-ahead", new FactSheet(new(true, true), true), Line: new Line("answer.gap-ahead", 3, $"This is sentence number {(char)('a' + i)}.", [], 2)));
                stage.Run(1);
            }
            Go(stage);

            // The next evening everything is there already.
            var next = new TalkStage(prepare: stage => stage.Store = new ClipStore(folder, RunAtOnce.Instance));
            // The sound of a text carries its number.
            next.Texts.AddRange(stage.Texts);
            next.Radio.InCar = true;
            Rest(next, 2);
            Go(next);
            Assert.Empty(next.Mouth.Made);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>It is quick, but after half a minute without work Windows lets go of its voice, and a long stop takes longer than that.</summary>
    [Fact]
    public void The_voice_of_Windows_does_not_have_to_wake_up_for_go()
    {
        var stage = new TalkStage(new() { Voice = new() { Provider = "windows" } });
        stage.Windows.FirstSound = 0.5;
        stage.Radio.InCar = true;
        Rest(stage, 30);
        Go(stage);
    }

    /// <summary>The crew counts him in and waves him off, and every word is there at its moment.</summary>
    private static void Go(TalkStage stage)
    {
        var (words, windows) = (stage.Speaker.Words.Count, stage.Windows.Made.Count);
        foreach (var (name, count) in (ReadOnlySpan<(string, int)>)[("stop.count", 3), ("stop.go", 0)])
        {
            stage.Radio.Say(new Call(name, new FactSheet(new(true, true), true).Block("stop").Add("count", count, FactKind.Count)));
            var at = stage.Now;
            stage.UntilSilent();
            Assert.InRange(stage.Speaker.Words[words].At - at, 0, 0.03);
            words = stage.Speaker.Words.Count;
        }
        Assert.Equal(["Three.", "Go, go, go."], stage.Speaker.Said.TakeLast(2));
        Assert.Equal(windows, stage.Windows.Made.Count);
    }

    [Fact]
    public void A_sentence_that_this_voice_cannot_say_is_tried_once_and_not_all_evening()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-clips-").FullName;
        var stage = new TalkStage(prepare: stage => (stage.Store, stage.Mouth.Exact) = (new ClipStore(folder, RunAtOnce.Instance), false));
        stage.Mouth.OnSentence = () => Trouble.Lies;
        stage.Radio.InCar = true;
        Rest(stage, 200);
        Directory.Delete(folder, recursive: true);
        Assert.Equal(2, stage.Mouth.Made.Count(text => text == "Three."));
        // It costs money, so a service that is down is left alone after some tries.
        var down = new TalkStage(prepare: stage => stage.Store = new ClipStore(folder, RunAtOnce.Instance));
        down.Mouth.OnSentence = () => Trouble.Fails;
        down.Radio.InCar = true;
        Rest(down, 600);
        Assert.InRange(down.Mouth.Made.Count, 3, 6);
    }

    private static void Rest(TalkStage stage, int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            stage.Radio.Tick();
            stage.Run(1);
        }
    }

    /// <summary>Over the line of a voice that says exactly what it is given the first sound is there before a whole clip could be.</summary>
    [Fact]
    public void What_nobody_could_foresee_goes_over_the_open_line_of_an_exact_voice()
    {
        var stage = new TalkStage(prepare: stage => (stage.Voice.Exact, stage.Voice.Bills) = (true, false));
        stage.Radio.Tick();
        stage.Run(1);
        var since = stage.Now;
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
        stage.UntilSilent();
        Assert.InRange(stage.Speaker.Words[0].At - since, stage.Voice.Begins, stage.Voice.Begins + 0.1);
        Assert.Empty(stage.Windows.Made);

        // Later than the moment allows: Windows says it, once and as a whole, and nobody speaks of a fault.
        stage.Voice.Begins = 5;
        stage.Radio.Say(new Call("answer.gap-behind", stage.Facts));
        stage.UntilSilent();
        Assert.Equal(2, stage.Speaker.Said.Count);
        Assert.Equal([stage.Speaker.Said[1]], stage.Windows.Made);
        Assert.Null(stage.Radio.VoiceFault);

        // And the next one goes over the line again.
        stage.Voice.Begins = 0.2;
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
        stage.UntilSilent();
        Assert.Equal((3, 1, 1), (stage.Speaker.Said.Count, stage.Windows.Made.Count, stage.Voice.Sessions.Count));
    }

    [Fact]
    public void A_shorter_form_than_the_prepared_one_is_said_as_it_is()
    {
        var stage = new TalkStage();
        var line = new Line("fuel.short", 2, "This is the long form of the sentence, with everything in it.", [], 5);
        var call = new Call("fuel.short", stage.Facts, Room: 6, Line: line);
        stage.Radio.Prepare(call);
        stage.Run(2);
        stage.Radio.Say(call with { Room = 2, Line = line with { Text = "The short one.", Seconds = 1 } });
        stage.UntilSilent();
        Assert.Equal(["The short one."], stage.Speaker.Said);
    }

    [Fact]
    public void A_voice_that_may_change_words_is_checked_before_anybody_hears_it()
    {
        var stage = new TalkStage(prepare: stage => stage.Mouth.Exact = false);
        var call = new Call("answer.gap-ahead", stage.Facts, Room: 6);
        stage.Radio.Prepare(call);
        stage.Run(4);
        stage.Radio.Say(call);
        stage.UntilSilent();
        Assert.Equal((1, 1, 0), (stage.Ears.Asked, stage.Mouth.Made.Count, stage.Windows.Made.Count));
        Assert.Contains("three point eight", stage.Speaker.Said.Single(), StringComparison.Ordinal);

        // It lies both times, so Windows says it.
        stage.Mouth.OnSentence = () => Trouble.Lies;
        var next = new Call("answer.gap-behind", new FactSheet(new(true, true), true), Room: 6, Line: new Line("answer.gap-behind", 3, "Gap behind three point four.", [], 2));
        stage.Radio.Prepare(next);
        stage.Run(8);
        stage.Radio.Say(next);
        stage.UntilSilent();
        Assert.Contains("three point four", stage.Speaker.Said[^1], StringComparison.Ordinal);
        Assert.Single(stage.Windows.Made);
        Assert.All(stage.Speaker.Said, said => Assert.DoesNotContain("seven", said, StringComparison.Ordinal));
        // Without time for a check it is never tried.
        stage.Radio.Say(new Call("radio.marked", stage.Facts));
        stage.UntilSilent();
        Assert.Equal((3, 2), (stage.Mouth.Made.Count, stage.Windows.Made.Count));
    }

    [Fact]
    public void A_call_that_can_wait_may_be_said_in_his_own_words()
    {
        var stage = new TalkStage();
        var facts = new FactSheet(new(true, true), true).Block("ahead").Add("gap", 3.8f, FactKind.Seconds, 1).Word("gap_trend", "closing").Add("gap_change", 0.2f, FactKind.SecondsPerLap, 1);
        stage.Brain.Script.Enqueue(["You are catching him, {ahead.gap_s} to go."]);
        var call = new Call("answer.gap-ahead", facts, Room: 6, Free: true, Line: new Line("answer.gap-ahead", 3, "Gap ahead three point eight, closing.", [.. facts.Facts.Where(fact => fact.Path == "ahead.gap_s")], 3));
        stage.Radio.Prepare(call);
        stage.Run(4);
        stage.Radio.Say(call);
        stage.UntilSilent();
        Assert.Equal(["You are catching him, three point eight to go."], stage.Speaker.Said);

        // A wrong one, one that leaves the number out, one that comes too late: then it is the fixed sentence.
        foreach (var words in (string[][])[["You are catching him, two seconds to go."], ["You are catching him."]])
        {
            stage.Brain.Script.Enqueue(words);
            var again = call with { Facts = new FactSheet(new(true, true), true).Join(facts) };
            stage.Radio.Prepare(again);
            stage.Run(4);
            stage.Radio.Say(again);
            stage.UntilSilent();
            Assert.Equal("Gap ahead three point eight, closing.", stage.Speaker.Said[^1]);
        }
        stage.Brain.OnRun = () => Trouble.Hangs;
        var late = call with { Facts = new FactSheet(new(true, true), true).Join(facts) };
        stage.Radio.Prepare(late);
        stage.Run(1);
        stage.Radio.Say(late);
        stage.UntilSilent();
        Assert.Equal("Gap ahead three point eight, closing.", stage.Speaker.Said[^1]);
        Assert.Equal(stage.Brain.Started, stage.Brain.Paid);
    }

    private const string Box = "Box this lap.";

    /// <summary>In whatever words it is his turn to say it.</summary>
    private static string BoxIs(string said) => said.Contains("ox this lap", StringComparison.Ordinal) ? Box : said;

    [Fact]
    public void What_cannot_wait_cuts_an_answer_short_and_the_rest_is_not_wanted_any_more()
    {
        var stage = new TalkStage();
        stage.Brain.Answers = _ => ["You are {me.place} at the moment. Fuel for {fuel.left_laps}, so that is fine."];
        stage.Ask("How does our race look like?").Until(() => stage.Speaker.Words.Count == 3, "three words");
        stage.Radio.Say(new Call("box.now", new FactSheet(new(true, true), true).Block("stop").Word("call", "box"), Room: 2));
        stage.UntilSilent();
        stage.Run(5);
        Assert.Equal(["You are P ...", Box], stage.Speaker.Said.Select(BoxIs));
    }

    [Fact]
    public void What_cannot_wait_is_said_while_he_thinks_and_the_answer_follows()
    {
        var stage = new TalkStage();
        stage.Brain.FirstWord = 1.5;
        stage.Ask("How does our race look like?").Until(() => stage.Brain.Started == 1, "thinking");
        stage.Radio.Say(new Call("box.now", new FactSheet(new(true, true), true).Block("stop").Word("call", "box"), Room: 2));
        stage.UntilSilent();
        Assert.Equal([Box, "Fuel for eleven and a half laps."], stage.Speaker.Said.Select(BoxIs));
    }

    [Fact]
    public void What_cannot_wait_is_not_cut_off_by_an_excuse()
    {
        var stage = new TalkStage(prepare: stage => stage.HasOther = false);
        (stage.Brain.FirstWord, stage.Brain.OnRun) = (1, () => Trouble.Fails);
        stage.Ask("How does our race look like?").Until(() => stage.Brain.Started == 1, "thinking").Run(0.4);
        stage.Radio.Say(new Call("box.now", new FactSheet(new(true, true), true).Block("stop").Word("call", "box"), Room: 2));
        stage.UntilSilent();
        Assert.Equal([Box, "The AI isn't answering. I keep going with the basics."], stage.Speaker.Said.Take(2).Select(BoxIs));
    }

    [Fact]
    public void While_the_driver_talks_only_what_cannot_wait_is_kept_for_him()
    {
        var stage = new TalkStage();
        stage.Down("I think the rear is");
        stage.Run(0.5);
        var useful = new Call("answer.gap-ahead", stage.Facts);
        stage.Radio.Say(useful);
        stage.Settle();
        Assert.Equal(("", false), (stage.Radio.Last!.Text, stage.Radio.Last.Whole));
        Assert.Same(useful, stage.Radio.Last.Call);
        stage.Radio.Say(new Call("box.now", new FactSheet(new(true, true), true).Block("stop").Word("call", "box"), Room: 2));
        stage.Run(1);
        Assert.Empty(stage.Speaker.Said);
        Assert.Equal(LineState.Listening, stage.Radio.State);
        stage.Up();
        stage.UntilSilent();
        Assert.Equal([Box, "Fuel for eleven and a half laps."], stage.Speaker.Said.Select(BoxIs));
    }

    [Fact]
    public async Task What_was_kept_for_later_is_not_said_after_he_was_switched_off()
    {
        var stage = new TalkStage();
        stage.Down("I think the rear is");
        stage.Run(1).Radio.Say(new Call("box.now", new FactSheet(new(true, true), true).Block("stop").Word("call", "box")));
        stage.Run(0.1);
        var ending = stage.Radio.DisposeAsync().AsTask();
        stage.Run(3);
        await ending;
        Assert.Empty(stage.Speaker.Said);
        Assert.Empty(stage.Windows.Made);
    }

    [Fact]
    public void What_is_old_by_the_time_it_could_be_said_is_not_said()
    {
        var stage = new TalkStage();
        stage.Run(1).Radio.Say(new Call("answer.gap-ahead", stage.Facts, Until: 0.5));
        stage.UntilSilent();
        Assert.Empty(stage.Speaker.Said);
        Assert.False(stage.Radio.Last!.Whole);
    }

    [Fact]
    public void Stop_is_silence_at_once_and_it_is_known_what_was_heard()
    {
        var stage = new TalkStage();
        var call = new Call("answer.gap-ahead", stage.Facts, Line: new Line("answer.gap-ahead", 3, "One two three four five six seven eight nine ten.", [], 4));
        stage.Radio.Say(call);
        stage.Until(() => stage.Speaker.Words.Count == 6, "six words").Run(0.05);
        stage.Radio.Stop();
        stage.Settle();
        Assert.Equal(LineState.Silent, stage.Radio.State);
        Assert.False(stage.Speaker.IsPlaying);
        Assert.Equal(("One two three four five", false), (stage.Radio.Last!.Text, stage.Radio.Last.Whole));
        stage.Run(3);
        Assert.Equal(["One two three four five six ..."], stage.Speaker.Said);
        // With nothing on the air it means nothing.
        stage.Radio.Stop();
        stage.Run(0.1);
        Assert.Equal("One two three four five", stage.Radio.Last.Text);
    }

    [Fact]
    public void What_he_really_heard_is_there_before_he_is_silent()
    {
        var stage = new TalkStage();
        var call = new Call("answer.gap-ahead", stage.Facts);
        stage.Radio.Say(call);
        while (stage.Radio.State != LineState.Silent)
        {
            Assert.Null(stage.Radio.Last);
            stage.Run(TalkStage.Step);
        }
        Assert.Same(call, stage.Radio.Last!.Call);
    }

    [Fact]
    public void A_driver_who_only_reads_gets_everything_on_the_card()
    {
        var stage = new TalkStage(prepare: stage => stage.Writes = true);
        stage.Radio.Say(new Call("radio.copy", stage.Facts));
        stage.Run(0.1);
        Assert.Equal((Copy, "ENGINEER"), (stage.Radio.Card.Text, stage.Radio.Card.Speaker));
        Assert.Equal((Copy, true, LineState.Silent), (stage.Radio.Last!.Text, stage.Radio.Last.Whole, stage.Radio.State));
        Assert.Empty(stage.Speaker.Said);
        Assert.Empty(stage.Windows.Made);
    }

    [Fact]
    public void On_a_PC_without_any_voice_the_card_has_the_words_and_nobody_thinks_they_were_heard()
    {
        var stage = new TalkStage(new() { Voice = new() { Provider = "windows" } });
        stage.Windows.OnSentence = () => Trouble.Fails;
        stage.Windows.Error = new AiError(AiErrorKind.Unknown, "no-voice", "Windows has no voice for this language.", null, false);
        stage.Radio.Say(new Call("radio.copy", stage.Facts));
        stage.UntilSilent();
        Assert.Equal(("", false), (stage.Radio.Last!.Text, stage.Radio.Last.Whole));
        Assert.Equal(Copy, stage.Radio.Card.Text);
        Assert.Equal("Windows has no voice for this language.", stage.Radio.VoiceFault!.Message);
    }

    [Fact]
    public void A_voice_that_fails_is_replaced_and_he_says_once_that_it_is_him()
    {
        var stage = new TalkStage();
        stage.Mouth.OnSentence = () => Trouble.Fails;
        for (var i = 0; i < 3; i++)
        {
            stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
            stage.UntilSilent();
        }
        Assert.Equal(4, stage.Speaker.Said.Count);
        Assert.Equal(Spare, stage.Speaker.Said[1]);
        // For a minute nobody waits for it any more.
        Assert.Equal(2, stage.Mouth.Made.Count);
        Assert.NotNull(stage.Radio.VoiceFault);

        stage.Run(60);
        stage.Mouth.OnSentence = () => Trouble.None;
        stage.Radio.Say(new Call("answer.gap-behind", stage.Facts));
        stage.UntilSilent();
        Assert.Null(stage.Radio.VoiceFault);
        Assert.Equal(5, stage.Speaker.Said.Count);
    }

    [Fact]
    public void That_it_is_another_voice_is_told_only_when_there_is_time_for_it()
    {
        var stage = new TalkStage();
        stage.Mouth.OnSentence = () => Trouble.Fails;
        // The box is called for, or a corner comes.
        stage.Radio.Say(new Call("box.now", new FactSheet(new(true, true), true).Block("stop").Word("call", "box")));
        stage.UntilSilent();
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts, Room: 5));
        stage.UntilSilent();
        Assert.Equal(2, stage.Speaker.Said.Count);
        Assert.DoesNotContain(Spare, stage.Speaker.Said);
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts, Room: 9));
        stage.UntilSilent();
        Assert.Equal(Spare, stage.Speaker.Said[^1]);
    }

    [Fact]
    public void An_answer_to_a_spoken_question_comes_in_the_live_voice_and_a_button_is_answered_by_Windows_at_once()
    {
        var stage = new TalkStage(prepare: stage => stage.Mouth.Exact = false);
        stage.Direct = (heard, _) =>
        {
            stage.Radio.Say(new Call("answer." + heard.Topic, stage.Facts));
            return true;
        };
        stage.Ask("What's the gap ahead?").UntilSilent();
        Assert.Single(stage.Speaker.Said);
        Assert.Empty(stage.Windows.Made);

        stage.Radio.Say(new Call("answer.fuel", stage.Facts));
        stage.UntilSilent();
        Assert.Single(stage.Windows.Made);
        // The live voice is told, or it would say the same again.
        Assert.Equal([stage.Speaker.Said[^1]], stage.Voice.Sessions[0].Told);
        Assert.Empty(stage.Mouth.Made.Intersect(stage.Speaker.Said));
    }

    /// <summary>A quick voice says it in half the time. Only when its line breaks is a short sentence a broken one.</summary>
    [Fact]
    public void A_quick_voice_is_not_taken_for_one_that_broke_off()
    {
        const string first = "Fuel for eleven and a half laps.", second = "That is enough to the end of the race.";
        var stage = new TalkStage();
        var speech = new Speech(stage.Speaker, new SpeakingTime(Language.English), 0);
        speech.Given.AddRange([first, second]);
        speech.Begin();
        foreach (var sentence in speech.Given)
        {
            speech.Said(sentence + " ");
            speech.Words(sentence + " ");
            speech.Sound(stage.SoundOf(sentence, count: 3), StageSpeaker.Rate);
        }
        Assert.Empty(speech.Unsaid());
        Assert.Equal([second], speech.BreakOff(Language.English).Again);
    }

    [Theory]
    [InlineData("Fuel for eleven and a half laps. The car behind is six", "The car behind is six point one away. Think of it.", false)]
    [InlineData("Fuel for twelve laps. The car behind", "Fuel for eleven and a half laps. The car behind is six point one away. Think of it.", true)]
    [InlineData("Fuel for twelve", "Fuel for eleven and a half laps. The car behind is six point one away. Think of it.", true)]
    [InlineData("", "Fuel for eleven and a half laps. The car behind is six point one away. Think of it.", false)]
    public void What_a_live_voice_said_before_its_line_broke_is_looked_at_too(string said, string again, bool isWrong)
    {
        var stage = new TalkStage();
        var speech = new Speech(stage.Speaker, new SpeakingTime(Language.English), 0) { Line = new Link(stage.Voice, new LiveVoiceRequest("", "", "en", "", "", [])) };
        speech.Given.AddRange(["Fuel for eleven and a half laps.", "The car behind is six point one away.", "Think of it."]);
        speech.Begin();
        foreach (var word in said.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            speech.Said(word + " ");
            speech.Words(word + " ");
            speech.Sound(stage.SoundOf(word), StageSpeaker.Rate);
        }
        var missed = speech.BreakOff(Language.English);
        Assert.Equal((again, isWrong), (string.Join(' ', missed.Again), missed.IsWrong));
    }

    /// <summary>"Correction" behind a right number would make him doubt it.</summary>
    [Theory]
    [InlineData("Fuel for 11.5 laps. The car behind you is 6.1 away. Think of it.", "", false)]
    [InlineData("You've got eleven and a half laps of fuel, and he is behind you by six point one.", "", false)]
    [InlineData("Fuel for eleven and a half laps.", "The car behind is six point one away. Think of it.", false)]
    [InlineData("Fuel for eleven and a half laps. The car behind is", "The car behind is six point one away. Think of it.", false)]
    [InlineData("Fuel for eleven and a half laps. The car behind is six point", "The car behind is six point one away. Think of it.", false)]
    [InlineData("", "Fuel for eleven and a half laps. The car behind is six point one away. Think of it.", false)]
    [InlineData("Fuel for eleven and a half laps. The car behind is seven point one away. Think of it.", "The car behind is six point one away.", true)]
    [InlineData("Fuel for eleven and a half laps. The car ahead is six point one away. Think of it.", "The car behind is six point one away.", true)]
    [InlineData("Fuel for twelve laps.", "Fuel for eleven and a half laps. The car behind is six point one away. Think of it.", true)]
    public void What_a_live_voice_has_left_out_is_said_again_and_only_what_was_wrong_is_corrected(string said, string again, bool isWrong)
    {
        var speech = new Speech(new TalkStage().Speaker, new SpeakingTime(Language.English), 0);
        speech.Given.AddRange(["Fuel for eleven and a half laps.", "The car behind is six point one away.", "Think of it."]);
        speech.Said(said);
        var missed = speech.Missed(Language.English);
        Assert.Equal((again, isWrong), (string.Join(' ', missed.Again), missed.IsWrong));
    }

    [Fact]
    public void A_voice_that_stops_in_the_middle_without_a_word_is_helped_out_by_Windows()
    {
        var stage = new TalkStage();
        stage.Voice.OnSentence = () => Trouble.Stops;
        stage.Ask("Can we make it to the end without another stop?").UntilSilent();
        Assert.Equal(["Fuel for eleven ...", "Fuel for eleven and a half laps."], stage.Speaker.Said);
        Assert.True(stage.Radio.Last!.Whole);
    }

    [Fact]
    public void What_is_ready_is_said_without_waking_the_voice_of_Windows()
    {
        var stage = new TalkStage();
        var call = new Call("answer.gap-ahead", stage.Facts, Line: new Line("answer.gap-ahead", 3, "Gap is two seconds.", [], 2));
        stage.Radio.Prepare(call);
        stage.Run(3).Radio.Say(call);
        stage.UntilSilent();
        Assert.Equal(["Gap is two seconds."], stage.Speaker.Said);
        Assert.Empty(stage.Windows.Made);
    }

    [Fact]
    public void An_answer_the_director_gives_after_the_corner_still_comes_in_the_live_voice()
    {
        var stage = new TalkStage(prepare: stage => stage.Mouth.Exact = false);
        stage.Direct = (_, _) => true;
        stage.Ask("What's the gap ahead?").Until(() => stage.Handled.Count == 1, "the director has it").Run(2.5);
        Assert.Equal(LineState.Silent, stage.Radio.State);
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
        stage.UntilSilent();
        Assert.Empty(stage.Windows.Made);
        Assert.Single(stage.Speaker.Said);
    }

    [Fact]
    public void What_he_says_to_himself_is_recorded_without_any_service()
    {
        var stage = new TalkStage(prepare: stage => stage.HasVoice = false);
        var note = (Pcm: Array.Empty<byte>(), Rate: 0);
        stage.Radio.Noted += (pcm, rate) => note = (pcm.ToArray(), rate);
        stage.Radio.IsForHimself = () => true;
        stage.Ask("Brake earlier into turn one", held: 3).UntilSilent();
        Assert.Equal(16_000, note.Rate);
        Assert.InRange(note.Pcm.Length, 155 * 640, 161 * 640);
        // Too long, or the button sticks: twenty seconds are kept.
        stage.Ask("and so on and on", held: 25).UntilSilent();
        Assert.InRange(note.Pcm.Length, 1000 * 640, 1015 * 640);
        Assert.Equal((0, 0, 0), (stage.Voice.Sessions.Count, stage.Brain.Started, stage.Speaker.Said.Count));
    }

    [Fact]
    public void His_own_voice_follows_the_sentence_and_both_are_one()
    {
        var stage = new TalkStage();
        var note = new VoiceNote("", stage.SoundOf("Brake a little earlier into turn one."), StageSpeaker.Rate);
        var call = new Call("note.play", stage.Facts, Line: new Line("note.play", 3, "From you, in March.", [], 2), Note: note);
        stage.Radio.Say(call);
        stage.UntilSilent();
        Assert.Equal(["From you, in March.", "Brake a little earlier into turn one."], stage.Speaker.Said);
        Assert.Equal(("From you, in March.", true), (stage.Radio.Last!.Text, stage.Radio.Last.Whole));

        stage.Radio.Say(call);
        stage.Until(() => stage.Speaker.Said.Count == 4, "his own voice").Run(0.7).Radio.Stop();
        stage.Settle();
        Assert.Equal(("From you, in March.", false), (stage.Radio.Last!.Text, stage.Radio.Last.Whole));
        Assert.False(stage.Speaker.IsPlaying);
    }

    [Fact]
    public void How_long_a_sentence_takes_is_told_without_the_wait_before_it()
    {
        var stage = new TalkStage();
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts, Line: new Line("answer.gap-ahead", 3, "One two three four five.", [], 2)));
        stage.UntilSilent();
        Assert.Equal(1.5f, stage.Radio.Last!.Seconds, 0.05f);
    }

    [Fact]
    public void The_settings_page_lets_him_say_hello_in_the_chosen_voice_however_long_that_takes()
    {
        var stage = new TalkStage(prepare: stage => stage.Mouth.Exact = false);
        stage.Mouth.FirstSound = 6;
        stage.Radio.Hello();
        stage.Run(0.1).UntilSilent();
        Assert.Equal(["Radio check. If I'm quiet, all is fine."], stage.Speaker.Said);
        Assert.Equal((1, 1), (stage.Mouth.Made.Count, stage.Ears.Asked));
    }

    /// <summary>The workshop has a question. It is read to him as it is, and stands in the story, so that "the second one" means something.</summary>
    [Fact]
    public void What_the_app_has_for_him_is_read_as_it_is_and_can_be_answered()
    {
        const string question = "O INT com duas casas em todas as classes, ou só na sua?";
        var stage = new TalkStage();
        stage.Radio.Read(question);
        stage.Run(0.1).UntilSilent();
        Assert.Equal([question], stage.Speaker.Said);
        Assert.Equal(question, stage.Radio.Last!.Text);
        stage.Ask("In all of them, please").UntilSilent();
        Assert.Contains(stage.Brain.Requests[^1].History, item => item is EngineerSaid said && said.Text.Contains(question, StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_speaker_nobody_thinks_that_he_was_heard()
    {
        var stage = new TalkStage();
        stage.Speaker.Dead = true;
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
        stage.UntilSilent(5);
        Assert.False(stage.Radio.Last!.Whole);
        Assert.Equal("", stage.Radio.Last.Text);
    }
}
