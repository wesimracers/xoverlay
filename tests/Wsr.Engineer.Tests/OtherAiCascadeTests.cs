using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.Google;
using Wsr.Engineer.Ai.XAi;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>The voice made of ears and mouth, with actors that do exactly what the test wants.</summary>
public sealed class OtherAiCascadeTests
{
    private const string One = "The first sentence of the answer.", Two = "And here is the second sentence.", Three = "The third one is the last of them.";
    private static readonly byte[] Sound = new byte[320];
    private readonly Ears _ears = new();
    private readonly Mouth _mouth = new();

    [Fact]
    public async Task A_question_is_heard_and_its_answer_spoken_sentence_by_sentence()
    {
        await using var talk = await TalkAsync();

        var id = await talk.AskAsync("What is the gap?");
        await talk.Session.SayAsync($"{One} It is 1.5 seconds. {Two}", id, default);

        Assert.Equal(["heard What is the gap?", "question What is the gap?"], talk.Take(2));
        Assert.Equal([$"said {One} ", $"sound {One}", $"said It is 1.5 seconds. {Two} ", $"sound It is 1.5 seconds. {Two}", "silent"], await talk.NextAsync(5));
        Assert.Equal((320, "gemini-ears", "en"), (_ears.Sessions.Single().Received, _ears.Model, _ears.Language));
        Assert.Equal(("model", "Kore", "en"), (_mouth.Model, _mouth.Voice, _mouth.Language));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Sentences_come_out_in_their_order_whichever_is_ready_first(int atOnce)
    {
        await using var talk = await TalkAsync(atOnce);
        _mouth.Hold = text => text == One;

        await talk.Session.SayAsync($"{One} {Two} {Three}", null, default);
        // With a second place the others are ready long before the first one.
        await OtherAi.Until(() => _mouth.Begun.Count == (atOnce == 1 ? 1 : 3) && _mouth.Running == 1, "every place is used");
        _mouth.LetGo();

        Assert.Equal([$"said {One} ", $"sound {One}", $"said {Two} ", $"sound {Two}", $"said {Three} ", $"sound {Three}", "silent"], await talk.NextAsync(7));
        Assert.InRange(_mouth.MostAtOnce, 1, atOnce);
    }

    [Fact]
    public async Task Pressing_the_button_at_any_moment_leaves_nothing_of_the_old_speech()
    {
        for (var moment = 0; moment < 12; moment++)
        {
            await using var talk = await TalkAsync(atOnce: 2);
            var id = await talk.AskAsync("Old question?");
            _mouth.Pace = TimeSpan.FromMilliseconds(1);
            await talk.Session.SayAsync($"{One} {Two} {Three}", id, default);
            await Task.Delay(moment);

            await talk.Session.BeginListenAsync(default, default);
            var before = talk.Count;
            await talk.Session.SayAsync("This is late and belongs to the old answer.", id, default);
            talk.Session.Send(Sound);
            await talk.Session.EndListenAsync(true, default);
            await talk.Session.SayAsync("This is even later than that one.", id, default);
            await talk.UntilAsync("question New question?", () => _ears.Say("New question?"));

            Assert.DoesNotContain(talk.All.Skip(before + 1), line => line.StartsWith("sound", StringComparison.Ordinal) || line.StartsWith("said", StringComparison.Ordinal) || line == "silent");
            await OtherAi.Until(() => _mouth.Running == 0, "the old sentences are not made any further");
        }
    }

    [Fact]
    public async Task Pressing_the_button_after_a_failure_leaves_nothing_of_the_old_speech_either()
    {
        var session = await new CascadeVoice(_ears, "", _mouth).ConnectAsync(new LiveVoiceRequest("", "", "en", "", "", []), default);
        _mouth.Broken = text => text == Two;
        await session.SayAsync($"{One} {Two}", null, default);
        // Nobody has listened yet, for example because the car is in a corner.
        await OtherAi.Until(() => _mouth.Begun.Count == 3 && _mouth.Running == 0, "the second sentence has failed twice");
        await Task.Delay(20);

        await session.BeginListenAsync(default, default);

        await using var talk = new Talk(session);
        await Task.Delay(50);
        Assert.Empty(talk.All);
    }

    [Fact]
    public async Task A_question_thrown_away_is_never_answered()
    {
        await using var talk = await TalkAsync();
        await talk.Session.BeginListenAsync(default, default);
        talk.Session.Send(Sound);
        await OtherAi.Until(() => _ears.Sessions.Count == 1, "listening");

        await talk.Session.EndListenAsync(answer: false, default);

        await OtherAi.Until(() => _ears.Sessions.Single().Closed, "nobody listens any more");
        _ears.Say("Never mind.");
        await talk.Session.SayAsync(One, null, default);
        Assert.Equal([$"said {One} ", $"sound {One}", "silent"], await talk.NextAsync(3));
    }

    [Fact]
    public async Task Pressing_twice_quickly_answers_only_the_second_question()
    {
        await using var talk = await TalkAsync();
        await talk.Session.BeginListenAsync(default, default);
        talk.Session.Send(Sound);
        await talk.Session.EndListenAsync(true, default);
        await OtherAi.Until(() => _ears.Sessions.Count == 1 && _ears.Sessions.First().Finishing, "the first question is being understood");
        var first = _ears.Sessions.First();

        await talk.Session.BeginListenAsync(default, default);
        first.Say("First?");
        talk.Session.Send(Sound);
        await talk.Session.EndListenAsync(true, default);
        await talk.UntilAsync("question Second?", () => _ears.Say("Second?"));

        Assert.Equal(["heard Second?", "question Second?"], talk.All);
        Assert.True(first.Closed);
    }

    [Fact]
    public async Task What_the_driver_says_before_the_line_is_open_is_not_lost()
    {
        await using var talk = await TalkAsync();
        _ears.Opening = new TaskCompletionSource();
        await talk.Session.BeginListenAsync(default, default);
        for (var i = 0; i < 5; i++) talk.Session.Send(Sound);
        await talk.Session.EndListenAsync(true, default);
        talk.Session.Send(Sound);
        _ears.Opening.SetResult();

        await talk.UntilAsync("question Hello?", () => _ears.Say("Hello?"));

        Assert.Equal(5 * 320, _ears.Sessions.Single().Received);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_line_breaks_the_question_is_sent_again_and_the_driver_notices_nothing(bool whileOpening)
    {
        await using var talk = await TalkAsync();
        if (whileOpening) _ears.FailOpening = 1;
        else _ears.FailFinishing = 1;

        await talk.Session.BeginListenAsync(default, default);
        for (var i = 0; i < 5; i++) talk.Session.Send(Sound);
        await talk.Session.EndListenAsync(true, default);
        await talk.UntilAsync("question Fuel?", () => _ears.Say("Fuel?"));

        Assert.Equal(["heard Fuel?", "question Fuel?"], talk.All);
        Assert.Equal(5 * 320, _ears.Sessions.Last().Received);
    }

    [Fact]
    public async Task A_line_that_is_down_when_he_presses_and_back_before_he_has_finished_costs_nothing()
    {
        await using var talk = await TalkAsync();
        _ears.FailOpening = 3;

        await talk.Session.BeginListenAsync(default, default);
        for (var i = 0; i < 5; i++) talk.Session.Send(Sound);
        await OtherAi.Until(() => _ears.Sessions.Count == 1, "the fourth try works");
        await talk.Session.EndListenAsync(true, default);
        await talk.UntilAsync("question Fuel?", () => _ears.Say("Fuel?"));

        Assert.Equal(["heard Fuel?", "question Fuel?"], talk.All);
        Assert.Equal(5 * 320, _ears.Sessions.Last().Received);
    }

    [Fact]
    public async Task A_line_that_stays_broken_is_said_once_and_the_next_question_works()
    {
        await using var talk = await TalkAsync();
        _ears.FailOpening = int.MaxValue;
        await talk.Session.BeginListenAsync(default, default);
        await Task.Delay(50);
        // Not into his own words.
        Assert.Empty(talk.All);
        await talk.Session.EndListenAsync(true, default);
        Assert.Equal(["failed No connection to Google."], await talk.NextAsync(1));
        _ears.FailOpening = 0;

        await talk.AskAsync("And now?");

        Assert.Equal(["heard And now?", "question And now?"], talk.Take(2));
    }

    [Fact]
    public async Task A_question_that_takes_too_long_to_understand_is_given_up()
    {
        await using var talk = await TalkAsync(longestWait: 0.05);
        await talk.Session.BeginListenAsync(default, default);
        // As long as the button is down, time does not matter.
        await Task.Delay(100);
        talk.Session.Send(Sound);
        await talk.Session.EndListenAsync(true, default);

        Assert.Equal(["failed Google did not answer in time."], await talk.NextAsync(1));
        Assert.True(_ears.Sessions.Single().Closed);
    }

    [Fact]
    public async Task The_question_does_not_wait_until_the_line_of_the_ears_is_closed()
    {
        await using var talk = await TalkAsync();
        _ears.Goodbye = new TaskCompletionSource();

        await talk.AskAsync("Fuel?");

        Assert.False(_ears.Sessions.Single().Closed);
        _ears.Goodbye.SetResult();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" . ")]
    public async Task Silence_is_no_question(string understood)
    {
        await using var talk = await TalkAsync();
        await talk.Session.BeginListenAsync(default, default);
        await talk.Session.EndListenAsync(true, default);

        await talk.UntilAsync("failed I did not hear anything.", () => _ears.Say(understood));

        Assert.Single(talk.All);
    }

    [Fact]
    public async Task Without_ears_the_button_says_what_to_do_and_the_voice_still_speaks()
    {
        await using var talk = await TalkAsync(withEars: false);

        await talk.Session.BeginListenAsync(default, default);
        talk.Session.Send(Sound);
        Assert.Equal(["failed Nobody can hear you yet. The page Engineer shows what to do."], await talk.NextAsync(1));
        await talk.Session.EndListenAsync(true, default);
        await talk.Session.SayAsync(One, null, default);

        Assert.Equal([$"said {One} ", $"sound {One}", "silent"], await talk.NextAsync(3));
    }

    [Fact]
    public async Task A_voice_that_could_hear_by_itself_only_speaks_when_somebody_else_shall_listen()
    {
        var itsOwn = new Ears();
        var voice = new OtherEars(new CascadeVoice(itsOwn, "", _mouth), _ears, "gemini-ears");
        await using var talk = new Talk(await voice.ConnectAsync(new LiveVoiceRequest("model", "Kore", "en", "", "", []), default)) { Heard = _ears.Say };

        var id = await talk.AskAsync("What is the gap?");
        await talk.Session.SayAsync(One, id, default);
        Assert.Equal(["heard What is the gap?", "question What is the gap?", $"said {One} ", $"sound {One}", "silent"], await talk.NextAsync(5));

        // While he talks nothing is said, and afterwards nothing that belongs to an older question.
        await talk.Session.BeginListenAsync(default, default);
        await talk.Session.SayAsync("This is late.", id, default);
        await talk.Session.SayAsync("Box this lap, box this lap.", null, default);
        Assert.Equal(["failed This was not said, because the driver was talking."], await talk.NextAsync(1));
        talk.Session.Send(Sound);
        await talk.Session.EndListenAsync(true, default);
        await talk.Session.SayAsync("This is even later.", id, default);
        await talk.UntilAsync("question And now?", () => _ears.Say("And now?"));
        await talk.Session.SayAsync(Two, null, default);
        Assert.Equal(["heard And now?", "question And now?", $"said {Two} ", $"sound {Two}", "silent"], await talk.NextAsync(5));

        Assert.Empty(itsOwn.Sessions);
        Assert.Equal((2, "gemini-ears"), (_ears.Sessions.Count, _ears.Model));
    }

    [Fact]
    public async Task What_cannot_be_said_because_the_driver_talks_is_reported()
    {
        await using var talk = await TalkAsync();
        var old = await talk.AskAsync("Old question?");
        talk.Take(2);
        await talk.Session.BeginListenAsync(default, default);

        await talk.Session.SayAsync("An answer to the old question.", old, default);
        await talk.Session.SayAsync("Box this lap, box this lap.", null, default);

        Assert.Equal(["failed This was not said, because the driver was talking."], await talk.NextAsync(1));
        Assert.Empty(_mouth.Begun);
        await talk.Session.EndListenAsync(false, default);
    }

    [Theory]
    [InlineData("Behind you is the fast red car of J. Smith, one second back. He pits next lap.", "Behind you is the fast red car of J. Smith, one second back.|He pits next lap.")]
    [InlineData("You lose 1.5 seconds per lap here! Yes. Stay on this line… And lift a little earlier?", "You lose 1.5 seconds per lap here!|Yes. Stay on this line… And lift a little earlier?")]
    public async Task Sentences_are_cut_where_a_speaker_would_breathe(string text, string expected)
    {
        await using var talk = await TalkAsync();

        await talk.Session.SayAsync(text, null, default);

        var sentences = expected.Split('|');
        await talk.NextAsync((sentences.Length * 2) + 1);
        Assert.Equal(sentences, _mouth.Begun);
    }

    [Fact]
    public async Task A_stuck_button_is_cut_off_after_a_minute()
    {
        await using var talk = await TalkAsync();
        await talk.Session.BeginListenAsync(default, default);
        var second = new byte[32_000];

        for (var i = 0; i < 300; i++) talk.Session.Send(second);
        await talk.Session.EndListenAsync(true, default);
        await talk.UntilAsync("question Hello?", () => _ears.Say("Hello?"));

        Assert.InRange(_ears.Sessions.Single().Received, 60 * 32_000, 62 * 32_000);
    }

    [Fact]
    public async Task A_sentence_that_fails_before_its_first_sound_is_made_again()
    {
        await using var talk = await TalkAsync();
        _mouth.FailEarly = 1;

        await talk.Session.SayAsync($"{One} {Two}", null, default);

        Assert.Equal([$"said {One} ", $"sound {One}", $"said {Two} ", $"sound {Two}", "silent"], await talk.NextAsync(5));
    }

    [Fact]
    public async Task A_voice_that_is_too_slow_is_not_asked_a_second_time()
    {
        await using var talk = await TalkAsync();
        (_mouth.Broken, _mouth.Fault) = (_ => true, AiErrorKind.Timeout);

        await talk.Session.SayAsync(One, null, default);

        Assert.Equal(["failed xAI did not answer in time."], await talk.NextAsync(1));
        Assert.Single(_mouth.Begun);
    }

    [Fact]
    public async Task A_lost_sentence_takes_the_rest_with_it_and_what_was_ready_is_still_heard()
    {
        await using var talk = await TalkAsync();
        _mouth.Broken = text => text == Two;

        await talk.Session.SayAsync($"{One} {Two} {Three}", null, default);
        await OtherAi.Until(() => talk.Written(5), "everything has happened before anybody listens");

        Assert.Equal([$"said {One} ", $"sound {One}", "silent", "failed xAI is overloaded at the moment."], await talk.NextAsync(4));
        // Another way of saying it works at once.
        await talk.Session.SayAsync(Three, null, default);
        Assert.Equal([$"said {Three} ", $"sound {Three}", "silent"], await talk.NextAsync(3));
    }

    [Fact]
    public async Task A_mouth_that_makes_no_sound_is_a_failure_and_not_a_silent_success()
    {
        await using var talk = await TalkAsync();
        _mouth.Mute = true;

        await talk.Session.SayAsync(One, null, default);

        Assert.Equal(["failed xAI has a problem at the moment."], await talk.NextAsync(1));
        Assert.Equal(2, _mouth.Begun.Count);
    }

    [Fact]
    public async Task Stopping_the_voice_drops_this_speech_but_not_the_question()
    {
        await using var talk = await TalkAsync();
        var id = await talk.AskAsync("Tyres?");
        _mouth.Hold = _ => true;
        await talk.Session.SayAsync(One, id, default);
        await OtherAi.Until(() => _mouth.Begun.Count == 1, "speaking");

        await talk.Session.StopSpeakingAsync(default, default);
        _mouth.Hold = _ => false;
        _mouth.LetGo();
        await talk.Session.SayAsync(Two, id, default);

        Assert.Equal(["heard Tyres?", "question Tyres?", $"said {Two} ", $"sound {Two}", "silent"], [.. talk.Take(2), .. await talk.NextAsync(3)]);
    }

    [Fact]
    public async Task Text_without_words_is_not_spoken()
    {
        await using var talk = await TalkAsync();

        await talk.Session.SayAsync(" ... ", null, default);
        await talk.Session.SayAsync("", null, default);
        await talk.Session.SayAsync($"{One} …", null, default);

        Assert.Equal([$"said {One} ", $"sound {One}", "silent"], await talk.NextAsync(3));
    }

    [Fact]
    public async Task Closing_in_the_middle_of_everything_leaves_nothing_running()
    {
        var talk = await TalkAsync();
        var id = await talk.AskAsync("Who?");
        _mouth.Hold = _ => true;
        await talk.Session.SayAsync($"{One} {Two}", id, default);
        await OtherAi.Until(() => _mouth.Begun.Count == 1, "speaking");

        await talk.DisposeAsync();
        await talk.Session.BeginListenAsync(default, default);
        talk.Session.Send(Sound);
        await talk.Session.SayAsync(Three, null, default);
        await talk.Session.EndListenAsync(true, default);

        await talk.Ended;
        await OtherAi.Until(() => _mouth.Running == 0, "the mouth is quiet");
        Assert.All(_ears.Sessions, session => Assert.True(session.Closed));
        Assert.Equal((1, 1), (_ears.Sessions.Count, _mouth.Begun.Count));
    }

    [Fact]
    public async Task Google_hears_and_XAi_speaks_with_their_real_messages()
    {
        var web = new FakeWeb();
        var till = new FakeSpending();
        var hearing = web.Live("wss://generativelanguage.googleapis.com/");
        var speaking = web.Live("wss://api.grok.com/v1/tts");
        hearing.Arrive("""{"setupComplete":{}}""");
        var voice = new CascadeVoice(new GeminiEars(web, new OtherAiKeys(), till), "", new GrokMouth(web, new OtherAiKeys(), till), atOnce: 2);
        await using var talk = new Talk(await voice.ConnectAsync(new LiveVoiceRequest("", "leo", "pt-PT", "", "", []), default));

        await talk.Session.BeginListenAsync(default, default);
        talk.Session.Send(new byte[3200]);
        await talk.Session.EndListenAsync(true, default);
        await OtherAi.Until(() => hearing.TrySent(out var sent) && sent.Contains("activityEnd", StringComparison.Ordinal), "the end of the question is sent");
        hearing.Arrive("""{"serverContent":{"inputTranscription":{"text":"Paro agora?"},"turnComplete":true}}""");
        await talk.UntilAsync("question Paro agora?", () => { });
        await talk.Session.SayAsync("Fica mais duas voltas.", "q1", default);
        speaking.Arrive("""{"type":"audio.delta","delta":"AQID"}""");
        speaking.Arrive("""{"type":"audio.done"}""");

        Assert.Equal(["heard Paro agora?", "question Paro agora?", "said Fica mais duas voltas. ", "sound \u0001\u0002", "silent"], [.. talk.Take(2), .. await talk.NextAsync(3)]);
        Assert.Contains("language=pt-PT", speaking.Address, StringComparison.Ordinal);
        await OtherAi.Until(() => till.All.Count == 2, "both are paid");
        Assert.Equal((16_000, 24_000, true, false), (voice.Traits.SampleRateIn, voice.Traits.SampleRateOut, voice.Traits.SpeaksExactly, voice.Traits.BillsWhileOpen));
    }

    private async Task<Talk> TalkAsync(int atOnce = 1, bool withEars = true, double longestWait = 10) =>
        new(await new CascadeVoice(withEars ? _ears : null, "gemini-ears", _mouth, atOnce) { LongestWait = TimeSpan.FromSeconds(longestWait) }.ConnectAsync(new LiveVoiceRequest("model", "Kore", "en", "", "", []), default)) { Heard = _ears.Say };

    /// <summary>Notes everything the voice reports, one line per event.</summary>
    private sealed class Talk : IAsyncDisposable
    {
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private readonly ConcurrentQueue<string> _all = new();
        private readonly TaskCompletionSource _listening = new();

        public Talk(ILiveVoiceSession session)
        {
            Session = session;
            Ended = Task.Run(ListenAsync);
        }

        public ILiveVoiceSession Session { get; }
        public Task Ended { get; }
        public Action<string> Heard { get; init; } = _ => { };
        public IReadOnlyList<string> All => [.. _all];
        public int Count => _all.Count;

        /// <summary>That much has been reported, whether or not the test has looked at it.</summary>
        public bool Written(int most) => _all.Count >= most || _all.Any(line => line.StartsWith("failed", StringComparison.Ordinal));

        public async Task<string> AskAsync(string question)
        {
            await Session.BeginListenAsync(default, default);
            Session.Send(Sound);
            await Session.EndListenAsync(true, default);
            await UntilAsync($"question {question}", () => Heard(question));
            return _id;
        }

        public async Task UntilAsync(string line, Action meanwhile)
        {
            for (var i = 0; i < 1000 && !_all.Contains(line); i++)
            {
                meanwhile();
                await Task.Delay(5);
            }
            Assert.Contains(line, _all);
        }

        public List<string> Take(int count)
        {
            var next = _all.Skip(_taken).Take(count).ToList();
            _taken += count;
            return next;
        }

        public async Task<List<string>> NextAsync(int count)
        {
            await OtherAi.Until(() => _all.Count >= _taken + count, $"{count} more events");
            return Take(count);
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            await Ended;
        }

        private string _id = "";
        private int _taken;

        private async Task ListenAsync()
        {
            await foreach (var happened in Session.EventsAsync(default))
            {
                if (happened is LiveQuestion asked) _id = asked.Id;
                _all.Enqueue(happened switch
                {
                    LiveHeard heard => $"heard {heard.Text}",
                    LiveQuestion question => $"question {question.Text}",
                    LiveSaid said => $"said {said.Delta}",
                    LiveSound sound => $"sound {Encoding.UTF8.GetString(sound.Pcm.Span)}",
                    LiveSilent => "silent",
                    LiveFailed failed => $"failed {failed.Error.Message}",
                    _ => happened.ToString(),
                });
            }
        }
    }

    private sealed class Ears : ISpeechToText
    {
        public string Provider => "google";
        public int SampleRate => 16_000;
        public ConcurrentQueue<Hearing> Sessions { get; } = new();
        public TaskCompletionSource? Opening { get; set; }
        public int FailOpening { get; set; }
        public int FailFinishing { get; set; }
        /// <summary>Closing a line takes until then.</summary>
        public TaskCompletionSource? Goodbye { get; set; }
        public string Model { get; private set; } = "";
        public string Language { get; private set; } = "";

        /// <summary>What the question was that is being listened to.</summary>
        public void Say(string text)
        {
            if (Sessions.LastOrDefault() is { Finishing: true } last) last.Say(text);
        }

        public async Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
        {
            (Model, Language) = (model, language);
            if (Opening is { } opening) await opening.Task.WaitAsync(stop);
            if (FailOpening-- > 0) throw AiFaults.New(AiErrorKind.Network, "google", "test");
            var session = new Hearing(FailFinishing-- > 0, Goodbye?.Task ?? Task.CompletedTask);
            Sessions.Enqueue(session);
            return session;
        }
    }

    private sealed class Hearing(bool fails, Task goodbye) : ISpeechToTextSession
    {
        private readonly TaskCompletionSource<string> _text = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public long Received { get; private set; }
        public bool Finishing { get; private set; }
        public bool Closed { get; private set; }

        public void Say(string text) => _text.TrySetResult(text);

        public void Send(ReadOnlySpan<byte> pcm) => Received += pcm.Length;

        public Task<string> FinishAsync(CancellationToken stop)
        {
            if (fails) throw AiFaults.New(AiErrorKind.Network, "google", "test");
            Finishing = true;
            return _text.Task.WaitAsync(stop);
        }

        public async ValueTask DisposeAsync()
        {
            await goodbye;
            Closed = true;
        }
    }

    /// <summary>Its sound is the text itself, so that a test can read what is heard.</summary>
    private sealed class Mouth : ITextToSpeech
    {
        private TaskCompletionSource _go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _running;

        public string Provider => "xai";
        public int SampleRate => 24_000;
        public IReadOnlyList<VoiceInfo> Voices { get; } = [new("Kore", "Kore", [])];
        public bool Exact => true;

        public ConcurrentQueue<string> Begun { get; } = new();
        public int Running => Volatile.Read(ref _running);
        public int MostAtOnce { get; private set; }
        /// <summary>These sentences wait until <see cref="LetGo"/>.</summary>
        public Func<string, bool> Hold { get; set; } = _ => false;
        public Func<string, bool> Broken { get; set; } = _ => false;
        public AiErrorKind Fault { get; set; } = AiErrorKind.Overloaded;
        public TimeSpan Pace { get; set; }
        public int FailEarly { get; set; }
        public bool Mute { get; set; }
        public string Model { get; private set; } = "";
        public string Voice { get; private set; } = "";
        public string Language { get; private set; } = "";

        public void LetGo()
        {
            _go.SetResult();
            _go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
        {
            (Model, Voice, Language) = (model, voice, language);
            Begun.Enqueue(text);
            var running = Interlocked.Increment(ref _running);
            lock (Begun) MostAtOnce = Math.Max(MostAtOnce, running);
            try
            {
                if (Hold(text)) await _go.Task.WaitAsync(stop);
                if (Broken(text)) throw AiFaults.New(Fault, "xai", "test");
                if (FailEarly-- > 0) throw AiFaults.New(AiErrorKind.Network, "xai", "test");
                if (Mute) yield break;
                if (Pace > TimeSpan.Zero)
                    for (var i = 0; i < 3; i++)
                    {
                        await Task.Delay(Pace, stop);
                        yield return "~"u8.ToArray();
                    }
                yield return Encoding.UTF8.GetBytes(text);
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }
}
