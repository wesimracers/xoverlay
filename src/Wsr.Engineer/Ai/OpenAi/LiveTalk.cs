using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// One conversation over GPT-Live, whatever happens to the connection below it. Everything is decided on one loop: calls,
/// messages and the clock post their work to it, so nothing here needs a lock.
/// <para>GPT-Live knows no "button up" and no "stop": it hears silence and draws its own conclusions. So we decide when the
/// driver has finished, and which of its sound is let through.</para>
/// </summary>
internal sealed class LiveTalk : ILiveVoiceSession
{
    /// <summary>In seconds. Start values from research/05 and 23, to be measured with a real key.</summary>
    private const double
        MostAtOnce = 4,
        LateWords = 0.25, LateWordsAlone = 0.8, NothingHeard = 2.5,
        SpeechPause = 0.7, NothingArrives = 1.5, OldSpeechOver = 0.2, LongestPause = 3,
        NoStart = 2.5, TooOld = 6, TooOldForReading = 12,
        WithoutWords = 2.5,
        WarnBefore = 180;
    /// <summary>Of full scale. Silence is zeros, speech is at least ten times louder than this.</summary>
    private const double Audible = 0.001;
    private const int Always = -1, MostPerCommand = 1200, MostTurns = 8;

    private static readonly AiError
        NothingHeardError = new(AiErrorKind.Unknown, "nothing_heard", "Nothing was heard. Please ask again, or check the microphone.", null, true),
        DriverTalks = new(AiErrorKind.Unknown, "driver_talks", "This was not said, because the driver was talking.", null, true),
        NotSpoken = new(AiErrorKind.Timeout, "not_spoken", "OpenAI's voice did not start to speak in time.", null, true),
        Unclear = new(AiErrorKind.Unknown, "unclear_voice", "OpenAI's voice said something that nobody asked for, so it was cut off.", null, true);

    private readonly GptLiveVoice _voice;
    private readonly LiveVoiceRequest _request;
    private readonly bool _narrator;
    private readonly TimeProvider _clock;
    private readonly long _born;
    private readonly Channel<Action> _work = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Channel<(int Turn, LiveVoiceEvent Event)> _events = Channel.CreateUnbounded<(int, LiveVoiceEvent)>();
    private readonly CancellationTokenSource _stop = new();
    private readonly MicRing _ring;
    private readonly ITimer _beat;
    /// <summary>Goes up when the driver presses the button or wants silence: from then on nothing older is delivered.</summary>
    private int _turn;
    private volatile bool _listening;

    // From here on only the loop reads and writes.
    private readonly List<(bool Driver, string Text)> _turns = [];
    private readonly List<Wish> _wishes = [];
    private readonly List<byte[]> _pause = [];
    private readonly StringBuilder _said = new(), _early = new();
    private LiveLine? _line;
    private Question? _question;
    private AiError _noLine = OpenAiErrors.NoConnection;
    private bool _building, _down, _warned, _open, _speaking, _repeated;
    private int _now, _numbers, _failures;
    private long _sent;
    private double _lineSince, _fedUntil, _tryAgain, _expected, _wishedAt, _lastLoud = -1, _lastSound, _quiet, _wordless, _spoken;

    /// <summary>What the driver says between button down and button up.</summary>
    private sealed class Question(string id, long from, double now)
    {
        public readonly string Id = id;
        /// <summary>Where its sound begins in the ring.</summary>
        public readonly long From = from;
        public readonly double Pressed = now;
        public readonly List<(string Text, double At)> Words = [];
        public double Released = double.PositiveInfinity;
        /// <summary>Waiting for late words counts from here: the release, the last word, or a new line that hears everything again.</summary>
        public double Changed = now;
        public bool HandedOver, Asked, SentAgain;
        public string? Delegation;
        public string Text => string.Concat(Words.Select(word => word.Text)).Trim();
    }

    /// <summary>A text that shall be spoken.</summary>
    private sealed record Wish(string Id, string Text, bool Answer)
    {
        public int Words { get; } = CountWords(Text);
        public double Seconds { get; } = 0.3 + (Text.Length * 0.055);
    }

    public LiveTalk(GptLiveVoice voice, LiveVoiceRequest request, bool narrator, TimeProvider clock)
    {
        (_voice, _request, _narrator, _clock, _born, _ring) = (voice, request, narrator, clock, clock.GetTimestamp(), voice.TakeRing());
        _beat = clock.CreateTimer(_ => Post(Beat), null, TimeSpan.Zero, TimeSpan.FromSeconds(LiveLine.Step));
        _expected = 10;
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
            _line?.Append("thinking", NextId(), null, $"You have just said this to the driver: \"{text}\" Do not repeat it.");
        });
        return default;
    }

    public ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop)
    {
        var turn = Interlocked.Increment(ref _turn);
        Post(now =>
        {
            _now = turn;
            Hush("Stop talking now. Speak again when you get the next text.", now);
        });
        return default;
    }

    public async IAsyncEnumerable<LiveVoiceEvent> EventsAsync([EnumeratorCancellation] CancellationToken stop)
    {
        await foreach (var (turn, happened) in _events.Reader.ReadAllAsync(stop).ConfigureAwait(false))
            if (turn == Always || turn == Volatile.Read(ref _turn)) yield return happened;
    }

    /// <summary>Returns at once. The connection says goodbye in the background, so that the last seconds are counted too.</summary>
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
        await foreach (var work in _work.Reader.ReadAllAsync().ConfigureAwait(false))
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

    private void Emit(LiveVoiceEvent happened) => _events.Writer.TryWrite((_now, happened));

    private string NextId() => $"wsr-{++_numbers}";

    private void Beat(double now)
    {
        KeepLine(now);
        if (_line is { } line)
        {
            Feed(line, now);
            WarnBeforeTheEnd(line);
        }
        WatchQuestion(now);
        WatchSpeech(now);
    }

    // ---------- the line ----------

    private bool Needed(double now) => _down || _wishes.Count > 0 || _question is { Asked: false } || now < _expected;

    /// <summary>There is a line whenever one is needed, and no attempts to build one when not.</summary>
    private void KeepLine(double now)
    {
        if (_line is not null || _building || now < _tryAgain || !Needed(now)) return;
        _building = true;
        _ = BuildLineAsync(GptLiveVoice.Start(_request, _narrator, _turns));
    }

    private async Task BuildLineAsync(ReadOnlyMemory<byte> start)
    {
        AiError error;
        try
        {
            var line = await _voice.BuildLineAsync(_request, start, _stop.Token).ConfigureAwait(false);
            if (Post(now => LineBuilt(line, now))) return;
            line.Listen(_ => { });
            line.Close();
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

    private void LineBuilt(LiveLine line, double now)
    {
        (_line, _building, _failures, _warned, _lineSince, _fedUntil, _lastSound) = (line, false, 0, false, now, now, now);
        line.Listen(news => Post(at => Arrived(line, news, at)));
        _sent = _ring.Head;
        if (_question is { } question) question.Delegation = null;
        if (_question is { Asked: false } open)
        {
            // The new line has heard nothing of it. Sound older than it takes at once is left out, but not the words understood from it.
            _sent = Math.Max(open.From, _ring.Head - (long)(MostAtOnce * LiveLine.BytesPerSecond));
            var heardAgainFrom = Math.Min(now, open.Released) - ((_ring.Head - _sent) / (double)LiveLine.BytesPerSecond);
            open.Words.RemoveAll(word => word.At > heardAgainFrom);
            (open.Changed, open.HandedOver) = (now, false);
        }
        foreach (var wish in _wishes.Skip(Covered())) Put(line, wish);
    }

    private void LineFailed(AiError error, double now)
    {
        (_building, _noLine) = (false, error);
        if (!error.Retryable)
        {
            _events.Writer.TryComplete(new AiException(error));
            Finish();
            return;
        }
        _failures++;
        _tryAgain = now + (error.RetryAfter?.TotalSeconds ?? Math.Min(8, 0.25 * (1 << Math.Min(_failures, 5))));
        if (_failures % 3 != 0) return;
        // Enough waiting for this question. The next one starts afresh.
        if (!_down) _question = null;
        Abort(error);
    }

    private void LineEnded(AiError? error, double now)
    {
        (_line, _tryAgain) = (null, now);
        if (error?.Kind == AiErrorKind.Refused)
        {
            // Whatever the filter did not like must not go into the next line.
            _turns.Clear();
            _question = null;
            Abort(error);
        }
        else if (_speaking) Abort(OpenAiErrors.CutOff);
        KeepLine(now);
    }

    private void Finish()
    {
        _listening = false;
        _beat.Dispose();
        _stop.Cancel();
        _line?.Close();
        _line = null;
        _events.Writer.TryComplete();
        _work.Writer.TryComplete();
        _voice.GiveBack(_ring);
    }

    /// <summary>Sound must flow all the time or the model freezes: the microphone while there is something from it, else silence.</summary>
    private void Feed(LiveLine line, double now)
    {
        var head = _ring.Head;
        if (_sent < head)
        {
            _sent = Math.Max(_sent, head - (long)(MostAtOnce * LiveLine.BytesPerSecond));
            Span<byte> piece = stackalloc byte[4800];
            while (_sent < head)
            {
                var part = piece[..(int)Math.Min(piece.Length, head - _sent)];
                _ring.Read(_sent, part);
                line.Hear(part);
                _sent += part.Length;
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
            case LineNews.Sound: Sound(news.Sound, news.Bytes, now); break;
            case LineNews.Said: Said(news.Text); break;
            case LineNews.Heard: Heard(news.Text, now); break;
            case LineNews.Delegated: HandedOver(line, news.Text, now); break;
            case LineNews.Trouble: Trouble(line, news.Text, news.Error!); break;
            case LineNews.Ended: LineEnded(news.Error, now); break;
        }
    }

    // ---------- the driver ----------

    private void Pressed(int turn, long from, double now)
    {
        (_now, _down, _sent) = (turn, true, from);
        Hush("The driver wants to talk. Stop talking now and listen.", now);
        _question = new Question($"q{++_numbers}", from, now);
        KeepLine(now);
    }

    private void Released(bool answer, double now)
    {
        if (!_down || _question is not { } question) return;
        _down = false;
        if (answer) (question.Released, question.Changed) = (now, now);
        else (_question, _sent) = (null, _ring.Head);
    }

    private void Heard(string words, double now)
    {
        // Nobody is understood this quickly after the press: these are late words of the question before.
        if (_question is not { } question || now - question.Pressed < 0.3) return;
        question.Words.Add((words, now));
        question.Changed = now;
        if (question.Text is { Length: > 0 } text) Emit(new LiveHeard(text));
    }

    private void HandedOver(LiveLine line, string delegation, double now)
    {
        // Empty on purpose: it only cancels the automatic "let me check".
        line.Append("thinking", NextId(), delegation, "");
        if (_question is not { } question) return;
        question.Delegation = delegation;
        if (question.Asked || _down) return;
        (question.HandedOver, question.Changed) = (true, now);
    }

    /// <summary>The question goes out once, when the button is up and no more words are coming.</summary>
    private void WatchQuestion(double now)
    {
        if (_question is not { Asked: false } question || _down) return;
        var waited = now - question.Changed;
        if (_line is not { } line)
        {
            if (waited < TooOld) return;
            _question = null;
            Emit(new LiveFailed(_noLine));
        }
        else if (question.Text is { Length: > 0 } text)
        {
            if (waited < (question.HandedOver ? LateWords : LateWordsAlone)) return;
            question.Asked = true;
            _expected = now + 20;
            Remember(driver: true, text);
            Emit(new LiveQuestion(question.Id, text));
        }
        else if (waited >= NothingHeard)
        {
            if (line.Quiet >= NothingHeard && !question.SentAgain)
            {
                question.SentAgain = true;
                LoseLine(line, now);
                return;
            }
            _question = null;
            Emit(new LiveFailed(NothingHeardError));
        }
    }

    /// <summary>Not even silence arrives any more. The line may not know yet that it is dead; waiting for it could take minutes.</summary>
    private void LoseLine(LiveLine line, double now)
    {
        line.Dispose();
        LineEnded(OpenAiErrors.CutOff, now);
    }

    private void Remember(bool driver, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _turns.Add((driver, text.Length > MostPerCommand ? text[..MostPerCommand] : text));
        if (_turns.Count > MostTurns) _turns.RemoveAt(0);
    }

    // ---------- the engineer ----------

    private void Say(int turn, string text, string? questionId, double now)
    {
        // An answer to something the driver has already moved on from.
        if (text.Length == 0 || turn != _now || (questionId is not null && questionId != _question?.Id)) return;
        if (_down)
        {
            Emit(new LiveFailed(DriverTalks));
            return;
        }
        var wish = new Wish(NextId(), text, questionId is not null);
        _wishes.Add(wish);
        (_wishedAt, _repeated) = (now, false);
        if (_line is { } line)
        {
            Put(line, wish);
            OpenWhenQuiet(now);
        }
        else KeepLine(now);
    }

    private void Put(LiveLine line, Wish wish)
    {
        foreach (var piece in Pieces(wish.Text))
        {
            if (_narrator) line.Append("instructions", wish.Id, null, $"Read this aloud once, word for word: <say>{Unmarked(piece)}</say>");
            else if (wish.Answer && _question?.Delegation is { } delegation) line.Append("commentary", wish.Id, delegation, piece);
            else line.Append("commentary", wish.Id, null, $"Say this to the driver now, word for word: {piece}");
        }
    }

    /// <summary>Text from the race must not be able to end the marks around it.</summary>
    private static string Unmarked(string text) => text.Replace('<', ' ').Replace('>', ' ');

    /// <summary>A command takes 500 tokens. Cut between two sentences, never inside a number.</summary>
    private static IEnumerable<string> Pieces(string text)
    {
        while (text.Length > MostPerCommand)
        {
            var end = MostPerCommand - 1;
            while (end > MostPerCommand / 2 && !(text[end] == ' ' && text[end - 1] is '.' or '!' or '?')) end--;
            if (end <= MostPerCommand / 2) end = text.LastIndexOf(' ', MostPerCommand - 1) is > 0 and var space ? space : MostPerCommand - 1;
            yield return text[..end];
            text = text[end..].TrimStart();
        }
        yield return text;
    }

    private void Sound(byte[]? sound, int bytes, double now)
    {
        var seconds = bytes / (double)LiveLine.BytesPerSecond;
        _lastSound = now;
        if (sound is null || Loudness(sound) < Audible)
        {
            _quiet += seconds;
            if (!_speaking)
            {
                // The very beginning of a word can be this quiet.
                _pause.Clear();
                if (sound is not null) _pause.Add(sound);
                return;
            }
            _pause.Add(sound ?? new byte[bytes & ~1]);
            if (_quiet >= LongestPause || (_quiet >= SpeechPause && (!_narrator || Covered() == _wishes.Count))) SpeechEnds(now);
            return;
        }
        OpenWhenQuiet(now);
        _lastLoud = now;
        if (_open)
        {
            if (_speaking) _spoken += _quiet;
            _speaking = true;
            if (_early.Length > 0)
            {
                Tell(_early.ToString());
                _early.Clear();
            }
            // Short pauses belong to the melody. The one at the end is left out, so that the sound card can rest.
            foreach (var quiet in _pause) Emit(new LiveSound(quiet));
            Emit(new LiveSound(sound));
            _spoken += seconds;
            _wordless += seconds;
        }
        _pause.Clear();
        _quiet = 0;
        // A known fault of 1.2: after an interruption it makes something up, for up to eleven seconds and without any words.
        if (_wordless > WithoutWords || _spoken > (_wishes.Sum(wish => wish.Seconds) * 1.6) + 4) Abort(Unclear);
    }

    private void Said(string words)
    {
        if (!_open) return;
        _wordless = 0;
        // Words can run ahead of their sound, or limp behind it. Both go with the next sound.
        if (_speaking) Tell(words);
        else _early.Append(words);
    }

    private void Tell(string words)
    {
        _said.Append(words);
        Emit(new LiveSaid(words));
    }

    /// <summary>
    /// Lets sound through once something shall be said and the model is quiet. Until then it is the rest of an interrupted
    /// speech, or something of its own that nobody has checked.
    /// </summary>
    private void OpenWhenQuiet(double now) => _open |= _wishes.Count > 0 && (_quiet >= OldSpeechOver || now - _lastLoud >= SpeechPause);

    private void WatchSpeech(double now)
    {
        if (_speaking && now - _lastSound >= NothingArrives) SpeechEnds(now);
        if (_speaking) return;
        if (_wishes.Count == 0)
        {
            // Whatever it says from now on is its own idea.
            if (_open && now - _lastLoud >= NoStart) Forget();
            return;
        }
        if (_line is not null) OpenWhenQuiet(now);
        if (now - _wishedAt >= (_narrator ? TooOldForReading : TooOld)) Abort(_line is null ? _noLine : NotSpoken);
        else if (_line is { } line && !_repeated && now - Math.Max(Math.Max(_wishedAt, _lineSince), _lastLoud) >= NoStart)
        {
            _repeated = true;
            if (line.Quiet >= NoStart) LoseLine(line, now);
            else if (!_narrator) line.Append("instructions", _wishes[^1].Id, null, $"Say this to the driver now, unless you have already said it: <say>{Unmarked(Pieces(string.Join(' ', _wishes.Skip(Covered()).Select(wish => wish.Text))).First())}</say>");
        }
    }

    private void SpeechEnds(double now)
    {
        (_speaking, _wishedAt, _wordless) = (false, now, 0);
        _pause.Clear();
        Emit(new LiveSilent());
        if (Covered() < _wishes.Count)
        {
            if (_narrator) Abort(NotSpoken);
            return;
        }
        // The gate stays open for a moment, in case this was only a long breath.
        Remember(driver: false, _said.ToString());
        _said.Clear();
        _wishes.Clear();
        (_spoken, _expected) = (0, now);
    }

    /// <summary>
    /// How many of the texts have been spoken by now. One speech can hold several of them, and one can come in several
    /// speeches, so words or length only have to fit roughly.
    /// </summary>
    private int Covered()
    {
        var words = CountWords(_said.ToString());
        int asked = 0, done = 0;
        var seconds = 0.0;
        for (var i = 0; i < _wishes.Count; i++)
        {
            asked += _wishes[i].Words;
            seconds += _wishes[i].Seconds;
            if (words >= asked * 0.7 || _spoken >= seconds * 0.7) done = i + 1;
        }
        return done;
    }

    private static int CountWords(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <param name="command">The refused one, or empty: then a filter cut off what was being said.</param>
    private void Trouble(LiveLine line, string command, AiError error)
    {
        if (error.Kind is AiErrorKind.BadKey or AiErrorKind.NoCredit or AiErrorKind.LimitReached)
        {
            _events.Writer.TryComplete(new AiException(error));
            Finish();
        }
        else if (_wishes.Find(wish => wish.Id == command) is { } wish)
        {
            _wishes.Remove(wish);
            Emit(new LiveFailed(error));
        }
        else if (command.Length == 0 && (_speaking || _wishes.Count > 0)) Abort(error);
    }

    /// <summary>What was to be said is lost. The talk loop finds another way.</summary>
    private void Abort(AiError error)
    {
        if (_speaking) Emit(new LiveSilent());
        Forget();
        _expected = 0;
        Emit(new LiveFailed(error));
    }

    /// <summary>GPT-Live has no "stop", but it obeys when told. Until it does, its sound is thrown away.</summary>
    private void Hush(string order, double now)
    {
        if (_wishes.Count > 0 || (_lastLoud >= 0 && now - _lastLoud < SpeechPause)) _line?.Append("instructions", NextId(), null, order);
        Forget();
    }

    private void Forget()
    {
        Remember(driver: false, _said.Length > 0 ? $"{_said} (interrupted)" : "");
        _wishes.Clear();
        _pause.Clear();
        _said.Clear();
        _early.Clear();
        (_open, _speaking, _repeated, _wordless, _spoken) = (false, false, false, 0, 0);
    }

    private static double Loudness(ReadOnlySpan<byte> sound)
    {
        var samples = MemoryMarshal.Cast<byte, short>(sound);
        long sum = 0;
        foreach (var sample in samples) sum += sample * sample;
        return samples.Length == 0 ? 0 : Math.Sqrt((double)sum / samples.Length) / 32768;
    }
}
