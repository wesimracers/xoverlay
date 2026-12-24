using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// One conversation over GPT-Live, whatever happens to the connection below it. Everything is decided on one loop: calls,
/// messages and the clock post their work to it, so nothing here needs a lock.
/// <para>GPT-Live knows no "button up" and no "stop", and cannot be told how much of an answer was heard: it hears silence
/// and draws its own conclusions. So this decides when the driver has finished, and <see cref="LiveSpeech"/> which of the
/// model's sound may be heard.</para>
/// </summary>
internal sealed class LiveTalk : ILiveVoiceSession
{
    // In seconds. Start values, to be measured with a real key.
    /// <summary>OpenAI refuses more than five seconds of sound at once, and more than 1.2 seconds per second after that.</summary>
    private const double MostAtOnce = 4, CatchUp = 1.15;
    /// <summary>The last words come a little after the sound: so long after the model has handed the question over, or when it has not.</summary>
    private const double LateWords = 0.25, LateWordsAlone = 0.8;
    private const double NothingHeard = 2.5, NoStart = 2.5;
    /// <summary>Without any sign of life: words may still be on their way, or never come.</summary>
    private const double Stuck = 0.5, Dead = 1.5;
    /// <summary>Facts from the race are old after this time, and so is the patience of the driver.</summary>
    private const double TooOld = 6, TooLong = 15;
    /// <summary>For clips: until it begins, and the longest pause inside. One with a hole in it is worth nothing.</summary>
    private const double TooOldForReading = 12, Hole = 2;
    private const double WarnBefore = 180;
    /// <summary>Safely below the 500 tokens that OpenAI takes in one command.</summary>
    private const int MostPerCommand = 1000;
    private const int MostTurns = 8, MostPerTurn = 600;
    /// <summary>For events that belong to no speech and no question.</summary>
    private const int Always = -1;

    private static readonly AiError
        NothingUnderstood = new(AiErrorKind.Unknown, "nothing_heard", "Nothing was heard. Please ask again, or check the microphone.", null, true),
        DriverTalks = new(AiErrorKind.Unknown, "driver_talks", "This was not said, because the driver was talking.", null, true),
        NotSpoken = new(AiErrorKind.Timeout, "not_spoken", "OpenAI's voice did not say this in time.", null, true),
        Unclear = new(AiErrorKind.Unknown, "unclear_voice", "OpenAI's voice said something that nobody asked for, so it was cut off.", null, true);

    private readonly GptLiveVoice _voice;
    private readonly LiveVoiceRequest _request;
    private readonly bool _reading;
    private readonly TimeProvider _clock;
    private readonly long _born;
    private readonly Channel<Action> _work = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Channel<(int Turn, LiveVoiceEvent Event)> _events = Channel.CreateUnbounded<(int, LiveVoiceEvent)>();
    private readonly CancellationTokenSource _stop = new();
    private readonly MicRing _ring = new();
    private readonly ITimer _beat;
    /// <summary>Goes up when the driver presses the button or wants silence: from then on nothing older is delivered.</summary>
    private int _turn;
    private volatile bool _listening;

    // From here on only the loop reads and writes.
    private readonly List<(bool Driver, string Text)> _turns = [];
    private readonly LiveSpeech _speech;
    private LiveLine? _line;
    private Question? _question;
    private AiError _noLine = OpenAiErrors.NoConnection;
    private bool _building, _down, _warned, _repeated;
    private int _now, _numbers;
    /// <summary>Lines in a row that could not be built or died young.</summary>
    private int _failures;
    /// <summary>Place in the ring up to which the line has got the sound.</summary>
    private long _sent;
    private double _lineSince, _fedUntil, _tryAgain, _expected, _released = double.NegativeInfinity, _credit, _fedAt;

    /// <summary>What the driver says between button down and button up.</summary>
    private sealed class Question(string id, long from, double now)
    {
        public readonly string Id = id;
        /// <summary>Where its sound begins in the ring.</summary>
        public readonly long From = from;
        public readonly double Pressed = now;
        public double Released = double.PositiveInfinity;
        /// <summary>Waiting for late words counts from here: the release, the last word, or a new line that hears everything again.</summary>
        public double Changed = now;
        public bool HandedOver, Asked, SentAgain;
        public string? Delegation;
        public string Text = "";
    }

    /// <param name="reading">Reads texts word for word instead of talking with somebody.</param>
    public LiveTalk(GptLiveVoice voice, LiveVoiceRequest request, bool reading, TimeProvider clock)
    {
        (_voice, _request, _reading, _clock, _born) = (voice, request, reading, clock, clock.GetTimestamp());
        _speech = new LiveSpeech(reading, Spoken);
        // Builds the line at once, the driver is about to talk.
        _expected = 10;
        _beat = clock.CreateTimer(_ => Post(Beat), null, TimeSpan.Zero, TimeSpan.FromSeconds(LiveLine.Step));
        _ = RunAsync();
    }

    private double Now => _clock.GetElapsedTime(_born).TotalSeconds;

    public ValueTask BeginListenAsync(TimeSpan heard, CancellationToken stop)
    {
        var turn = Interlocked.Increment(ref _turn);
        var from = _ring.Head;
        _listening = true;
        Post(now => Pressed(turn, from, now));
        return default;
    }

    public void Send(ReadOnlySpan<byte> pcm)
    {
        if (_listening) _ring.Write(pcm);
    }

    public ValueTask EndListenAsync(bool answer, CancellationToken stop)
    {
        _listening = false;
        Post(now => Released(answer, now));
        return default;
    }

    public ValueTask SayAsync(string text, string? questionId, CancellationToken stop)
    {
        var turn = Volatile.Read(ref _turn);
        Post(now => Say(turn, text.Trim(), questionId, now));
        return default;
    }

    public ValueTask AddSaidAsync(string text, CancellationToken stop)
    {
        Post(_ =>
        {
            Remember(driver: false, text);
            // As a fact, not as an order: there may be names in it.
            _line?.Append("thinking", NextId(), null, $"You have just said this to the driver, so do not repeat it: \"{GptLiveVoice.Cut(text, MostPerCommand)}\"");
        });
        return default;
    }

    public ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop)
    {
        var turn = Interlocked.Increment(ref _turn);
        Post(now =>
        {
            _now = turn;
            Interrupt("Stop talking now. Speak again when you get the next text.", now);
        });
        return default;
    }

    public async IAsyncEnumerable<LiveVoiceEvent> EventsAsync([EnumeratorCancellation] CancellationToken stop)
    {
        await foreach (var (turn, happened) in _events.Reader.ReadAllAsync(stop))
            if (turn == Always || turn == Volatile.Read(ref _turn)) yield return happened;
    }

    /// <summary>Returns at once. The line says goodbye in the background, so that its last seconds are counted too.</summary>
    public ValueTask DisposeAsync()
    {
        _listening = false;
        Post(_ => Finish());
        return default;
    }

    /// <summary>The time is taken now, not when the loop gets to it.</summary>
    private bool Post(Action<double> work)
    {
        var now = Now;
        return _work.Writer.TryWrite(() => work(now));
    }

    private async Task RunAsync()
    {
        await foreach (var work in _work.Reader.ReadAllAsync())
        {
            try
            {
                work();
            }
            catch (Exception error)
            {
                // One bad step must not leave the driver without an engineer.
                Log.Error("live voice", error);
            }
        }
    }

    private void Beat(double now)
    {
        KeepLine(now);
        if (_line is { } line)
        {
            Feed(line, now);
            WarnBeforeTheEnd(line);
            // The connection itself notices this only after minutes.
            if (StandsStill(line, Dead) && IsNeeded(now)) LoseLine(line, now);
        }
        WatchQuestion(now);
        WatchSpeech(now);
    }

    private void Emit(LiveVoiceEvent happened) => _events.Writer.TryWrite((_now, happened));

    /// <summary>What <see cref="LiveSpeech"/> lets through.</summary>
    private void Spoken(LiveVoiceEvent happened)
    {
        if (happened is LiveSilent)
        {
            Remember(driver: false, _speech.Text);
            _expected = 0;
        }
        Emit(happened);
    }

    private string NextId() => $"wsr-{++_numbers}";

    // ---------- the line ----------

    /// <summary>There is a line whenever one is needed, and no attempts to build one when not.</summary>
    private void KeepLine(double now)
    {
        if (_line is not null || _building || now < _tryAgain || !IsNeeded(now)) return;
        _building = true;
        _ = BuildLineAsync(GptLiveVoice.Start(_request, _reading, _turns));
    }

    /// <summary>Only a line that also sends silence shows this.</summary>
    private bool StandsStill(LiveLine line, double since) => _speech.SendsSilence && line.Quiet >= since;

    private bool IsNeeded(double now) => _down || _speech.Owes || _question is { Asked: false } || now < _expected;

    private async Task BuildLineAsync(ReadOnlyMemory<byte> start)
    {
        AiError error;
        try
        {
            var line = await _voice.BuildLineAsync(_request, start, _stop.Token);
            if (!Post(now => LineBuilt(line, now))) GoodBye(line);
            return;
        }
        catch (AiException fault)
        {
            error = fault.Error;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception fault)
        {
            Log.Error("live voice", fault);
            error = OpenAiErrors.CutOff;
        }
        Post(now => LineFailed(error, now));
    }

    /// <summary>Nobody wants it any more, but it costs money until it is closed.</summary>
    private static void GoodBye(LiveLine line)
    {
        line.Listen(_ => { });
        line.Close();
    }

    private void LineBuilt(LiveLine line, double now)
    {
        if (_stop.IsCancellationRequested)
        {
            GoodBye(line);
            return;
        }
        (_line, _building, _warned, _lineSince, _fedUntil, _credit) = (line, false, false, now, now, MostAtOnce);
        _speech.NewLine();
        line.Listen(news => Post(at => Arrived(line, news, at)));
        _sent = _ring.Head;
        if (_question is { } question)
        {
            // The new line knows nothing of it, so it hears the whole question from the beginning.
            question.Delegation = null;
            if (!question.Asked) (_sent, question.Text, question.HandedOver, question.Changed) = (_ring.Oldest(question.From), "", false, now);
        }
        foreach (var wish in _speech.Owed()) Put(line, wish);
    }

    private void LineFailed(AiError error, double now)
    {
        (_building, _noLine) = (false, error);
        if (!error.Retryable)
        {
            End(error);
            return;
        }
        _failures++;
        _tryAgain = now + (error.RetryAfter?.TotalSeconds ?? Math.Min(8, 0.25 * (1 << Math.Min(_failures, 5))));
        if (_failures % 3 != 0) return;
        // Enough waiting for this question. One that was passed on already still gets its answer, if that comes later.
        if (!_down && _question is { Asked: false }) _question = null;
        Abort(error, now);
    }

    private void LineEnded(AiError? error, double now)
    {
        // The next one at once, but not one after the other without end.
        _failures = now - _lineSince < 5 ? _failures + 1 : 0;
        (_line, _tryAgain) = (null, _failures > 1 ? now + 1 : now);
        if (error?.Kind == AiErrorKind.Refused)
        {
            // Whatever the filter did not like must not go into the next line.
            Abort(error, now);
            _turns.Clear();
            if (_question is { Asked: false }) _question = null;
        }
        else if (_speech.Running) Abort(OpenAiErrors.CutOff, now);
        KeepLine(now);
    }

    /// <summary>For a line that seems to be dead, or that talks on by itself.</summary>
    private void LoseLine(LiveLine line, double now)
    {
        line.Close();
        LineEnded(OpenAiErrors.CutOff, now);
    }

    /// <summary>For faults that no waiting will heal.</summary>
    private void End(AiError error)
    {
        _events.Writer.TryComplete(new AiException(error));
        Finish();
    }

    private void Finish()
    {
        if (_stop.IsCancellationRequested) return;
        _listening = false;
        _beat.Dispose();
        _stop.Cancel();
        _line?.Close();
        _line = null;
        _events.Writer.TryComplete();
        _work.Writer.TryComplete();
    }

    /// <summary>Sound must flow all the time or the model freezes: the microphone while there is something from it, else silence.</summary>
    private void Feed(LiveLine line, double now)
    {
        var head = _ring.Head;
        _credit = Math.Min(MostAtOnce, _credit + ((now - _fedAt) * CatchUp));
        _fedAt = now;
        if (_sent < head)
        {
            Span<byte> piece = stackalloc byte[4800];
            while (_sent < head && _credit > 0)
            {
                var part = piece[..(int)Math.Min(piece.Length, head - _sent)];
                _ring.Read(_sent, part);
                line.Hear(part);
                _sent += part.Length;
                _credit -= part.Length / (double)LiveLine.BytesPerSecond;
            }
            _fedUntil = now;
        }
        // A microphone that has not started yet, or stumbles, gets a moment: silence in the middle of a word makes it hard to understand.
        else if (!_down || now - _fedUntil > 0.3)
        {
            for (_fedUntil = Math.Max(_fedUntil, now - 1); now - _fedUntil > LiveLine.Step - 0.001; _fedUntil += LiveLine.Step) line.HearSilence();
        }
    }

    private void WarnBeforeTheEnd(LiveLine line)
    {
        if (_warned || line.EndsAt is not { } end || end - _clock.GetUtcNow() is not { TotalSeconds: > 0 and < WarnBefore } left) return;
        _warned = true;
        _events.Writer.TryWrite((Always, new LiveEndsSoon(left)));
    }

    private void Arrived(LiveLine line, LineEvent news, double now)
    {
        if (line != _line) return;
        switch (news.Kind)
        {
            case LineNews.Sound:
                if (!_speech.Sound(news.Sound, news.Bytes, now)) Abort(Unclear, now);
                break;
            case LineNews.Said: _speech.Words(news.Text); break;
            case LineNews.Heard: Heard(news.Text, now); break;
            case LineNews.Delegated: HandedOver(line, news.Text, now); break;
            case LineNews.Trouble: Trouble(news.Text, news.Error!, now); break;
            case LineNews.Ended: LineEnded(news.Error, now); break;
        }
    }

    // ---------- the driver ----------

    private void Pressed(int turn, long from, double now)
    {
        (_now, _down, _sent) = (turn, true, from);
        Interrupt("The driver wants to talk. Stop talking now and listen.", now);
        _question = new Question($"q{++_numbers}", from, now);
        // After an outage this must not wait for the slow rhythm of the tries before.
        (_failures, _tryAgain) = (0, now);
        KeepLine(now);
    }

    private void Released(bool answer, double now)
    {
        (_down, _released) = (false, now);
        if (!answer) (_question, _sent) = (null, _ring.Head);
        else if (_question is { Asked: false } question) (question.Released, question.Changed) = (now, now);
    }

    private void Heard(string words, double now)
    {
        if (_question is not { } question) return;
        // Nobody is understood this quickly after the press: these are late words of a question that has just ended.
        if (now - question.Pressed < 0.3 && question.Pressed - _released < 1.5) return;
        (question.Text, question.Changed) = (question.Text + words, now);
        if (question.Text.Trim() is { Length: > 0 } text) Emit(new LiveHeard(text));
    }

    private void HandedOver(LiveLine line, string delegation, double now)
    {
        // Empty on purpose: it only cancels the automatic "let me check".
        line.Append("thinking", NextId(), delegation, "");
        if (_question is not { } question) return;
        question.Delegation = delegation;
        // While the button is down the model can only guess that this was all.
        if (!question.Asked && !_down) (question.HandedOver, question.Changed) = (true, now);
    }

    /// <summary>The question goes out once, when the button is up and no more words are coming.</summary>
    private void WatchQuestion(double now)
    {
        if (_question is not { Asked: false } question || _down) return;
        // The line has not heard all of it yet, or its words are on the way.
        if (_line is not null && (_sent < _ring.Head || !_line.HasSentAll || StandsStill(_line, Stuck))) question.Changed = now;
        var waited = now - question.Changed;
        if (now - question.Released >= TooLong) GiveUpQuestion(_noLine);
        else if (_line is not { } line)
        {
            if (waited >= TooOld) GiveUpQuestion(_noLine);
        }
        else if (question.Text.Trim() is { Length: > 0 } text)
        {
            if (waited < (question.HandedOver ? LateWords : LateWordsAlone)) return;
            question.Asked = true;
            // An answer will follow, so a lost line is replaced already now.
            _expected = now + 20;
            Remember(driver: true, text);
            Emit(new LiveQuestion(question.Id, text));
        }
        else if (waited >= NothingHeard)
        {
            if (line.Quiet < NothingHeard || question.SentAgain) GiveUpQuestion(NothingUnderstood);
            else
            {
                question.SentAgain = true;
                LoseLine(line, now);
            }
        }
    }

    private void GiveUpQuestion(AiError why)
    {
        _question = null;
        Emit(new LiveFailed(why));
    }

    /// <summary>For the next line, if this one is lost.</summary>
    private void Remember(bool driver, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _turns.Add((driver, GptLiveVoice.Cut(text, MostPerTurn)));
        if (_turns.Count > MostTurns) _turns.RemoveAt(0);
    }

    // ---------- the engineer ----------

    private void Say(int turn, string text, string? questionId, double now)
    {
        var wish = new Wish(NextId(), text, questionId is not null);
        // Nothing but signs, or an answer to something the driver has already moved on from.
        if (wish.Words.Length == 0 || turn != _now || (wish.Answer && questionId != _question?.Id)) return;
        if (_down)
        {
            Emit(new LiveFailed(DriverTalks));
            return;
        }
        var babbles = _speech.Babbles(now);
        _speech.Ask(wish, now);
        _repeated = false;
        if (_line is not { } line) KeepLine(now);
        // The rest of an interrupted answer, or something made up. Nobody can tell where that ends and ours begins, but a new line starts in silence.
        else if (babbles) LoseLine(line, now);
        else Put(line, wish);
    }

    private void Put(LiveLine line, Wish wish)
    {
        foreach (var piece in Pieces(wish.Text))
        {
            if (_reading) line.Append("instructions", wish.Id, null, $"Read this aloud once, word for word: {Marked(piece)}");
            else if (wish.Answer && _question?.Delegation is { } delegation) line.Append("commentary", wish.Id, delegation, piece);
            else line.Append("commentary", wish.Id, null, $"Say this to the driver now, word for word: {piece}");
        }
    }

    /// <summary>GPT-Live reads what stands between these marks. A name from the race must not be able to end them.</summary>
    private static string Marked(string text) => $"<say>{text.Replace('<', ' ').Replace('>', ' ')}</say>";

    /// <summary>Cuts a long text between two sentences, never inside a number.</summary>
    internal static IEnumerable<string> Pieces(string text)
    {
        while (text.Length > MostPerCommand)
        {
            var end = MostPerCommand;
            while (end > MostPerCommand / 2 && !(text[end] == ' ' && text[end - 1] is '.' or '!' or '?')) end--;
            if (end == MostPerCommand / 2) end = text.LastIndexOf(' ', MostPerCommand) is > 0 and var space ? space : MostPerCommand;
            yield return text[..end];
            text = text[end..].TrimStart();
        }
        yield return text;
    }

    private void WatchSpeech(double now)
    {
        _speech.Watch(now);
        if (!_speech.Owes) return;
        var waited = now - _speech.WaitingSince;
        if (waited >= (!_reading ? TooOld : _speech.Running ? Hole : TooOldForReading)) Abort(_line is null ? _noLine : NotSpoken, now);
        else if (_line is { } line && !_repeated && Math.Min(waited, now - _lineSince) >= NoStart)
        {
            _repeated = true;
            if (line.Quiet >= NoStart) LoseLine(line, now);
            else if (!_reading)
            {
                var missing = GptLiveVoice.Cut(string.Join(' ', _speech.Owed().Select(wish => wish.Text)), MostPerCommand);
                line.Append("instructions", NextId(), null, $"Say this to the driver now, unless you have just said it: {Marked(missing)}");
            }
        }
    }

    /// <param name="command">The refused one, empty when it was none of ours.</param>
    private void Trouble(string command, AiError error, double now)
    {
        if (error.Kind is AiErrorKind.BadKey or AiErrorKind.NoCredit or AiErrorKind.LimitReached) End(error);
        else if (_speech.Withdraw(command)) Emit(new LiveFailed(error));
        // A filter has cut off what was being said. Anything else is about sound or notes and does not touch the answer.
        else if (error.Kind == AiErrorKind.Refused && _speech.Owes) Abort(error, now);
    }

    /// <summary>What was to be said is lost. The talk loop finds another way.</summary>
    private void Abort(AiError error, double now)
    {
        if (_speech.Running && !_reading) Emit(new LiveSilent());
        Hush("Stop talking now. Speak again when you get the next text.", now);
        _expected = 0;
        Emit(new LiveFailed(error));
    }

    /// <summary>GPT-Live has no "stop", but it obeys when told. Until it does, its sound is thrown away.</summary>
    private void Hush(string order, double now)
    {
        if (_speech.Owes || _speech.IsLoud(now)) _line?.Append("instructions", NextId(), null, order);
        Remember(driver: false, _speech.Text.Length > 0 ? $"{_speech.Text} (interrupted)" : "");
        _speech.Forget();
    }

    /// <summary>
    /// The driver wants nothing more of it. What it was already given to say could still come in the middle of the next answer, and only a
    /// new line knows nothing of it. That one is built while he talks.
    /// </summary>
    private void Interrupt(string order, double now)
    {
        var owes = _speech.Owes;
        Hush(order, now);
        if (owes && _line is { } line) LoseLine(line, now);
    }
}
