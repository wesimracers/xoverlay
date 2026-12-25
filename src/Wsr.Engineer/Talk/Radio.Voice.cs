using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>Everything that is said. Calls are clips, made early where that is possible; answers go over the line that has heard the question.</summary>
public sealed partial class Radio
{
    /// <summary>Headings on the card.</summary>
    private const string Engineer = "ENGINEER", Driver = "YOU";
    private const string Moment = "radio.checking", Hallo = "radio.hello";
    // In seconds.
    /// <summary>An answer waits at most so long for the end of a corner.</summary>
    private const double LongestHold = 3;
    /// <summary>So long a voice may take until its first sound. Windows' own may sleep deeply after the PC was started, and nobody else would be faster.</summary>
    private const double FirstSound = 4, FirstSoundOfWindows = 12;
    /// <summary>Nobody says a sentence this quickly: a live voice that reports silence sooner speaks of the sentence before.</summary>
    private const double TooSoon = 0.1;
    /// <summary>A voice that breaks off reports silence first and in the same breath why. Until then nobody knows whether this was all.</summary>
    private const double Afterwards = 0.05;
    /// <summary>For the sentence that this is another voice.</summary>
    private const float Introduction = 3;

    private Speech? _onAir;
    private Prepared? _prepared;
    /// <summary>Another voice needs other sounds.</summary>
    private CancellationTokenSource _stocking = new();
    private bool _toldOfSpare;

    private sealed class Prepared(Call call)
    {
        public Call Call => call;
        /// <summary>The fixed sentence, and what is said for it.</summary>
        public string Fixed { get; set; } = "";
        public Line? Line { get; set; }
        public Task<Clip?>? Clip { get; set; }
        public CancellationTokenSource Stop { get; } = new();
    }

    public void Prepare(Call call) => Post(() => Go(() => PrepareAsync(call)));

    public void Say(Call call)
    {
        // Counted before anybody works on it: from this moment on he is not silent any more.
        Interlocked.Increment(ref _asked);
        Post(() => Go(() => SayAsync(call)));
    }

    public void Stop() => Post(Interrupt);

    /// <summary>
    /// "Go" cannot wait, neither for the internet nor for Windows to wake up its voice: what is urgent and holds no number is made
    /// when he begins to drive, one sentence after the other. In the voice of a service it is kept for all later evenings.
    /// </summary>
    private Task StockAsync() => _clips.StockAsync(
        [.. ((float[])[3, 2, 1]).Select(count => _phrases.Say("stop.count", NoFacts.Block("stop").Add("count", count, FactKind.Count))!.Text), .. _phrases.CannotWait()], _stocking.Token);

    /// <summary>For the settings page: one sentence in the chosen voice, however long that takes.</summary>
    public void Hello() => Post(() => Go(() =>
    {
        var line = _phrases.Say(Hallo, NoFacts)!;
        return FixedAsync(line, patience: 25, ready: _setup.Speaks ? _clips.MakeAsync(line.Text, _gone.Token) : null);
    }));

    /// <summary>What the app has for him in words of his language: a question of the workshop, or what is different now. It stands in the story, so he can answer it.</summary>
    public void Read(string text) => Post(() => Go(() => FixedAsync(new Line("app.reads", 1, text, [], _time.Seconds(text)))));

    /// <summary>One of the sentences that need no facts: "radio.no-game".</summary>
    public void Tell(string call) => Post(() => Go(() => FixedAsync(call)));

    private async Task PrepareAsync(Call call)
    {
        _prepared?.Stop.CancelSoon();
        var prepared = _prepared = new Prepared(call);
        if ((call.Line ?? _phrases.Say(call.Name, call.Facts, call.Room)) is not { } line || !_setup.Speaks) return;
        prepared.Fixed = line.Text;
        var staysHere = call.Facts.StaysHere;
        if (call.Free && !staysHere && await _thinker.RewordAsync(call, line, call.Room, prepared.Stop.Token) is { } own) line = own;
        prepared.Clip = _setup.WindowsSpeaks || staysHere ? _clips.SpareAsync(line.Text, prepared.Stop.Token) : _clips.MakeAsync(line.Text, prepared.Stop.Token);
        prepared.Line = line;
    }

    /// <param name="shown">What stands on the card instead of the words.</param>
    /// <param name="patience">How long the chosen voice may take, NaN = as the call allows.</param>
    /// <param name="ready">Its clip, when somebody has made it.</param>
    private async Task SayAsync(Call call, string shown = "", double patience = double.NaN, Task<Clip?>? ready = null)
    {
        try
        {
            var since = Now;
            var urgency = call.Line?.Urgency ?? Phrases.Find(call.Name).Urgency;
            // What the director says while a question is being worked on is the answer to it, or reads back what a brain has noted.
            var question = _question is { Id.Length: > 0 } ? _question : urgency == 1 && _promised is { } promised && Now < promised.Until ? promised.Question : null;
            if (urgency == 1) _promised = null;
            if (!await HasTurnAsync(urgency, question))
            {
                Drop(call);
                return;
            }
            var prepared = _prepared is { } early && ReferenceEquals(early.Call.Facts, call.Facts) ? early : null;
            // The sentence that the director has chosen for this moment always fits, other words may be longer.
            var isReady = prepared is { Line: { } made, Clip: not null } && (call.Line is null || call.Line.Text == prepared.Fixed)
                && (call.Line?.Text == made.Text || made.Seconds <= call.Room + 0.3f);
            var line = isReady ? prepared!.Line : call.Line ?? _phrases.Say(call.Name, call.Facts, call.Room);
            if (line is null || _isOver || _race.Clock > call.Until || (urgency > 1 && (_onAir is not null || _question is not null)))
            {
                Drop(call);
                return;
            }
            if (prepared is not null) _prepared = null;
            if (isReady) ready = prepared!.Clip;
            else prepared?.Stop.CancelSoon();
            Interrupt();

            var speech = _onAir = new Speech(_speaker, _time, since, call)
            {
                Complete = true, Question = question?.Id, IsBeginning = true, IsUrgent = urgency == 0, HasRoom = urgency > 0 && call.Room - line.Seconds > Introduction,
            };
            speech.Sentences.Add(line.Text);
            speech.Facts.AddRange(line.Facts);
            speech.Begin();
            Show(shown.Length > 0 ? shown : line.Text, shown.Length > 0 ? "" : Engineer);
            // What belongs to the last press of the button: his answer, or why there is none.
            if (call.Name is not (Moment or Hallo) && (question is not null || call.Name.StartsWith("radio.", StringComparison.Ordinal))) _talk = _talk with { Answer = CardText.Of(line.Text, _language), Trouble = _talk.Heard.Length == 0 && IsDeaf(call.Name) ? shown : "" };
            Settle();
            // "Go" and "three, two, one" belong to their moment.
            if (double.IsNaN(patience)) patience = urgency switch { 0 => call.Name.StartsWith("stop.", StringComparison.Ordinal) ? 0 : 0.4, 1 => 1.2, _ => Math.Clamp(call.Room - line.Seconds, 0.2, 0.8) };
            if (urgency > 0 && ready is null && call is { Name: not Moment, Note: null, Facts.StaysHere: false }) speech.Line = LineFor(line.Text, question);
            // The driver waits for it, and over a line it is only the first sound that he waits for.
            if (urgency == 1 && speech.Line is not null) patience = FirstSound / 2;
            if (call.Note is not null) speech.Owed++;
            Give(speech, line.Text, ready, patience);
            // The driver's own voice belongs to it, and the button ends both.
            if (call.Note is { } note) speech.Making = DeliverAsync(speech, speech.Making, Task.FromResult<Clip?>(new Clip("", note.Pcm.ToArray(), note.SampleRate, Spare: false)), "");
            await speech.Over;
        }
        finally
        {
            Interlocked.Decrement(ref _asked);
        }
    }

    /// <summary>Waits for whatever comes first.</summary>
    /// <returns>False when the driver has gone on to something else.</returns>
    private async Task<bool> HasTurnAsync(int urgency, Question? question)
    {
        var presses = _presses;
        if (urgency == 1 && question?.Speech is { Sentences.Count: > 0 } answer) await answer.Over;
        // Nothing cuts off what cannot wait, and "one moment" is so short that it may come to its end, once a voice has begun with it.
        while (urgency == 1 && _onAir is { IsUrgent: true } or { Call.Name: Moment, HasSound: true }) await _onAir.Over;
        while (urgency == 0 && _press is { } press) await press.Over;
        return urgency == 0 || (_press is null && presses == _presses);
    }

    private FactSheet NoFacts => new(_setup.Rules.Units, sendNames: false);

    /// <summary>He has not heard the driver, and the reason is one that the driver can put right.</summary>
    private static bool IsDeaf(string call) => call is "radio.no-hearing" or "radio.no-sound" or "radio.ears-lost" or "radio.offline" or "radio.limit";

    /// <summary>One of the sentences about the radio itself.</summary>
    /// <param name="shown">What the card says instead: the reason, and what to do.</param>
    private Task FixedAsync(string name, string shown = "") => FixedAsync(_phrases.Say(name, NoFacts)!, shown);

    /// <summary>The driver waits for it, whatever it is otherwise.</summary>
    private Task FixedAsync(Line line, string shown = "", double patience = double.NaN, Task<Clip?>? ready = null)
    {
        Interlocked.Increment(ref _asked);
        return SayAsync(new Call(line.Call, NoFacts, Line: line with { Urgency = 1 }), shown, patience, ready);
    }

    /// <summary>Not said: too late, or somebody more important is talking.</summary>
    private void Drop(Call call)
    {
        KeepUnsaid(call, "too late, or somebody else was talking");
        _last = new Spoken("", call, Whole: false);
    }

    // ---- one speech ----

    /// <summary>
    /// Nobody has made a clip of it. Over a line its first sound is there before a whole clip could be: for an answer in the voice he is
    /// talking with, and for everything when that voice says exactly what it is given.
    /// </summary>
    /// <param name="question">The one it answers. While another one is still being understood the line is not free.</param>
    private Link? LineFor(string text, Question? question) => !_setup.WindowsSpeaks && _clips.Find(text) is null
        && Usable(question?.Line ?? (_question is null ? _link : null)) is { } line && (question is not null || line.Voice.Traits.SpeaksExactly) ? line : null;

    /// <summary>An exact voice that has just failed gets its rest here too, so that nobody waits for it again. OpenAI's line is another one than that of its clips.</summary>
    private Link? Usable(Link? line) => line is { IsClosed: false } && !(line.Voice.Traits.SpeaksExactly && _clips.Rests) ? line : null;

    /// <summary>Hands a sentence to whoever speaks it.</summary>
    /// <param name="ready">The clip, when it was made early.</param>
    /// <param name="patience">How long the chosen voice may take. 0: it is not even asked.</param>
    private void Give(Speech speech, string text, Task<Clip?>? ready = null, double patience = 1.2)
    {
        if (speech.IsOver) return;
        speech.Owed++;
        if (!_setup.Speaks)
        {
            speech.Words(text + " ");
            speech.Owed--;
            TryToEnd(speech);
        }
        else if (speech.Line is { IsClosed: false } line)
        {
            speech.Given.Add(text);
            speech.Making = OverLineAsync(line, speech, speech.Making, text, speech.Owed == 1 ? patience : 0);
        }
        else speech.Making = DeliverAsync(speech, speech.Making, speech.StaysHere ? ready ?? _clips.SpareAsync(text, speech.Stop) : ClipAsync(text, ready, patience, speech.Stop), text);
        if (speech.IsBeginning) return;
        speech.IsBeginning = true;
        Go(() => BeginAsync(speech));
    }

    /// <param name="patience">For the first sentence, 0 for those behind it.</param>
    private async Task OverLineAsync(Link line, Speech speech, Task before, string text, double patience)
    {
        await before;
        while (line.Owner is { IsOver: false } other && other != speech) await other.Over;
        if (speech.IsOver || speech.Line != line) return;
        line.Asked = Now;
        line.Say(speech, text, speech.Question);
        if (patience > 0) Go(() => WatchAsync(line, speech, patience));
    }

    /// <summary>The chosen voice when it is quick enough, else Windows. Late is better than never when Windows has no voice either.</summary>
    private async Task<Clip?> ClipAsync(string text, Task<Clip?>? ready, double patience, CancellationToken stop)
    {
        if (_clips.Find(text) is { } kept) return kept;
        if (_setup.WindowsSpeaks) return ready is not null ? await ready : await _clips.SpareAsync(text, stop);
        if (ready is { IsCompletedSuccessfully: true, Result: { } early }) return early;
        var spare = _clips.SpareAsync(text, stop);
        var own = ready ?? (patience > 0 && _setup.Parts.Mouth.Part!.Exact && !_clips.Rests ? _clips.MakeAsync(text, _gone.Token) : null);
        if (own is not null && await Task.WhenAny(own, Wait(patience)) == own && await own is { } clip) return clip;
        return await spare ?? await (own ?? _clips.MakeAsync(text, _gone.Token));
    }

    private async Task DeliverAsync(Speech speech, Task before, Task<Clip?> making, string text)
    {
        Clip? clip = null;
        try
        {
            clip = await making;
        }
        catch (Exception error)
        {
            if (error is not OperationCanceledException) Log.Error("voice of the engineer", error);
        }
        await before;
        if (speech.IsOver) return;
        if (clip is null) speech.IsLost = true;
        else
        {
            speech.Words(text + " ");
            Sound(speech, clip.Sound, clip.Rate);
            // Once is enough: he should know that it is still the same engineer. And again when his own voice has been back.
            if (!clip.Spare) _toldOfSpare = false;
            else if (!_setup.WindowsSpeaks && _clips.Fault is not null && !_toldOfSpare && speech is { HasRoom: true, Complete: true, Owed: 1 })
            {
                (_toldOfSpare, speech.IsLonger) = (true, true);
                Give(speech, _phrases.Say("radio.backup-voice", NoFacts)!.Text);
            }
        }
        speech.Owed--;
        TryToEnd(speech);
    }

    /// <summary>An answer begins when nobody else speaks and the driver has a hand free.</summary>
    private async Task BeginAsync(Speech speech)
    {
        var since = Now;
        while (!speech.IsOver)
        {
            if (_onAir is { Call.Name: Moment, HasSound: false } moment) CutOff(moment);
            else if (_onAir is { } other) await other.Over;
            else if (_busy && _inCar && Now - since < LongestHold) await Wait(0.05);
            else
            {
                _onAir = speech;
                speech.Begin();
                Sound(speech, [], 0);
                Settle();
                return;
            }
        }
    }

    private void Sound(Speech speech, ReadOnlySpan<byte> pcm, int rate)
    {
        speech.Sound(pcm, rate);
        if (double.IsNaN(speech.Began) && speech is { Begun: true, HasSound: true }) speech.Began = Now;
    }

    /// <summary>The line says that nothing is left to be spoken.</summary>
    private void HasSaid(Link line, Speech speech)
    {
        // It may have been on its way already when the next sentence was given. An exact voice tells word for word what it has said.
        if (line.Voice.Traits.SpeaksExactly ? speech.Unsaid().Count > 0 : Now - line.Asked < TooSoon) return;
        speech.Owed = 0;
        TryToEnd(speech);
    }

    /// <summary>A service that says nothing and no reason either. In a call the first sound is only late, and nobody has to hear of that.</summary>
    private async Task WatchAsync(Link line, Speech speech, double patience)
    {
        var longest = _setup.WindowsSpeaks ? FirstSoundOfWindows : FirstSound;
        while (!speech.IsOver && speech.Line == line && speech.Owed > 0)
        {
            await Wait(0.1);
            if (speech.Owed == 0) continue;
            var isLate = speech is { Call: not null, HasSound: false } && Now - line.Asked > patience;
            if (isLate || Now - Math.Max(line.Asked, line.Fed) > longest) ByOthers(speech, isLate ? null : AiFaults.New(AiErrorKind.Timeout, line.Voice.Provider, "not_spoken").Error);
        }
    }

    /// <summary>The line has let us down: what is missing is said by somebody else.</summary>
    /// <param name="why">Null when it was only late.</param>
    private void ByOthers(Speech speech, AiError? why)
    {
        if (speech.IsOver || speech.Line is not { } line) return;
        line.Hush(speech, _speaker.Heard);
        if (why is not null) _clips.Failed(why);
        SayAgain(speech, speech.BreakOff(_language));
        TryToEnd(speech);
    }

    /// <summary>What the live voice has left out or said wrong is said by Windows, as it is.</summary>
    private void SayAgain(Speech speech, (IReadOnlyList<string> Sentences, bool IsWrong) missed)
    {
        speech.IsLonger = speech.HasSound;
        if (missed.IsWrong) Give(speech, _phrases.Say("radio.correction", NoFacts)!.Text, patience: 0);
        foreach (var text in missed.Sentences) Give(speech, text, patience: 0);
    }

    private void TryToEnd(Speech speech)
    {
        if (!speech.Complete || speech.Owed > 0 || speech.IsEnding || speech.IsOver) return;
        speech.IsEnding = true;
        Go(() => EndAsync(speech));
    }

    private async Task EndAsync(Speech speech)
    {
        await speech.HasBegun;
        if (speech.Line is not null) await Wait(Afterwards);
        await _speaker.WhenSilentAsync(speech.Stop);
        speech.IsEnding = false;
        if (speech.IsOver || speech.Owed > 0) return;
        if (speech is { Line.Voice.Traits.SpeaksExactly: false } && speech.Missed(_language) is { Again.Count: > 0 } missed)
        {
            // He chose other words than ours and got a number wrong, or he stopped before the end.
            speech.Line = null;
            SayAgain(speech, missed);
            return;
        }
        Finish(speech, _speaker.Heard);
    }

    /// <summary>Silences what is on the air. Nobody wants the rest of an answer that was cut off.</summary>
    private void Interrupt()
    {
        if (_onAir is not { } speech) return;
        if (_question?.Speech == speech) GiveUp();
        CutOff(speech);
    }

    private void CutOff(Speech speech)
    {
        var heard = _speaker.Stop();
        speech.Line?.Hush(speech, heard);
        if (Finish(speech, heard) is not null and var words && speech.Call is null) _story.CutOff(words);
    }

    /// <returns>What was heard of it, null when that was all.</returns>
    private string? Finish(Speech speech, TimeSpan end)
    {
        var isWhole = speech.IsHeard;
        var heard = isWhole ? speech.Text : speech.HeardUntil(end);
        speech.Line?.Release(speech);
        speech.End();
        if (_onAir == speech) _onAir = null;
        // Neither what he said nor about whom: this diary may be sent with a report.
        var began = double.IsNaN(speech.Began) ? "never began" : $"began after {speech.Began - speech.Since:0.0} s";
        if (_setup.Speaks) Log.Info($"engineer: {speech.Call?.Name ?? "answer"}, {began}, {(isWhole ? "" : "cut off after ")}{speech.SecondsUntil(end):0.0} s");
        KeepSpeech(speech, heard, isWhole);
        _last = new Spoken(heard, speech.Call, isWhole)
        {
            Facts = heard.Length > 0 ? [.. speech.Facts.Distinct()] : [],
            Seconds = _setup.Speaks && heard.Length > 0 && speech is { IsLonger: false, Call.Note: null } ? speech.SecondsUntil(end) : float.NaN,
        };
        if (speech.StaysHere && heard.Length > 0) _story.SaidHere();
        else if (speech.Call?.Name != Moment)
        {
            _story.Said(heard, speech.IsKnown);
            // The voice shall not say again what the driver has heard from somebody else.
            if (speech.Line is null && heard.Length > 0 && _link is { IsClosed: false } open) open.Do(session => session.AddSaidAsync(heard, default));
        }
        Settle();
        return isWhole ? null : heard;
    }
}
