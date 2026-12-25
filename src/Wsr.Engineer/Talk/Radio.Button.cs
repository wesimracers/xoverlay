using Wsr.Core.Race;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>The talk button, the microphone, and the line to the service that listens.</summary>
public sealed partial class Radio
{
    // In seconds.
    /// <summary>A shorter press is no question.</summary>
    private const double Touch = 0.25;
    /// <summary>The last syllable is often said while the finger is on its way up. Who presses again within this time goes on with his question.</summary>
    private const double Tail = 0.25;
    /// <summary>A button that is stuck.</summary>
    private const double LongestPress = 60;
    /// <summary>A little longer than the services are patient themselves.</summary>
    private const double LongestWaitForWords = 16;
    private const int MostNames = 20, NoteRate = 16_000;

    private Press? _press;
    /// <summary>How often he has pressed. What he wanted to know before the last time is of no interest any more.</summary>
    private int _presses;
    private Question? _question;
    private Link? _link;
    private Task _closing = Task.CompletedTask;

    private sealed class Press(double since)
    {
        private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public double Since => since;
        public IDisposable? Recording { get; set; }
        /// <summary>What was said before there was a line, or into his own note.</summary>
        public List<byte[]> Early { get; } = [];
        public bool IsNote { get; init; }
        /// <summary>All of it once more for the debug book, null while nobody keeps one. And how many samples a second has.</summary>
        public List<byte[]>? Kept { get; init; }
        public int Rate { get; init; }
        public Link? Line { get; set; }
        public bool IsHeard { get; set; }
        /// <summary>So many seconds the microphone has needed to wake up. What he has said until then is lost.</summary>
        public double Deaf { get; set; }
        /// <summary>Why nobody can understand him. Known already while he talks, and told when he is done.</summary>
        public AiError? Fault { get; set; }
        public bool IsUp { get; set; }
        /// <summary>Goes up with every move of the button.</summary>
        public int Moves { get; set; }
        public Task Over => _over.Task;
        public void End() => _over.TrySetResult();
    }

    /// <param name="since">When the driver has let go of the button.</param>
    private sealed class Question(Link line, double since)
    {
        public Link Line => line;
        public double Since => since;
        /// <summary>The service's name for it. Empty until it was understood.</summary>
        public string Id { get; init; } = "";
        public string Text { get; init; } = "";
        /// <summary>What the ears have written down, before the app put it right. Empty = the same.</summary>
        public string AsHeard { get; init; } = "";
        /// <summary>What they may have heard instead.</summary>
        public string Other { get; init; } = "";
        /// <summary>0 to 1, NaN when the ears do not say.</summary>
        public float Certainty { get; init; } = float.NaN;
        /// <summary>The ears were certain of it, or do not say how certain they are.</summary>
        public bool IsSure => Noise.IsSure(Certainty);
        /// <summary>The text for a brain. Where the ears were in doubt it learns that, because it knows best what makes sense.</summary>
        public string ForBrain
        {
            get
            {
                const float clear = 0.9f;
                var others = new[] { AsHeard, Other }.Where(guess => guess.Length > 0 && guess != Text).Select(guess => $"\"{guess}\"").ToList();
                var doubt = $"{(Certainty is > 0 and < clear ? $", {Certainty * 100:0} % certain" : "")}{(others.Count > 0 ? $", it may have been {string.Join(" or ", others)}" : "")}";
                return doubt.Length > 0 ? $"{Text} [not heard clearly{doubt}]" : Text;
            }
        }
        public CancellationTokenSource Stop { get; } = new();
        /// <summary>What a brain says to it.</summary>
        public Speech? Speech { get; set; }
        /// <summary>He has said something to it, if only that he cannot answer.</summary>
        public bool IsAnswered { get; set; }
        /// <summary>It is about a setting that changes because of it.</summary>
        public bool IsChange { get; set; }
        /// <summary>What has changed because of it, in the words of the app. Empty = nothing.</summary>
        public string Changed { get; set; } = "";
    }

    /// <summary>The talk button goes down. Whatever he is saying ends at once.</summary>
    public void Down() => Post(() =>
    {
        if (_press is { } again)
        {
            // A second button, or the finger has slipped off for a moment.
            (again.IsUp, again.Moves) = (false, again.Moves + 1);
            return;
        }
        Interrupt();
        GiveUp();
        TakeNext();
        _promised = null;
        _presses++;
        _talk = LastTalk.None;
        var isNote = IsForHimself();
        var press = _press = new Press(Now) { IsNote = isNote, Rate = isNote ? NoteRate : _setup.Line?.Traits.SampleRateIn ?? 0, Kept = Book.IsOn ? [] : null };
        Settle();
        if (press.Rate > 0)
        {
            press.Recording = _microphone.Record(_setup.Settings.Microphone, press.Rate, sound =>
            {
                var copy = sound.ToArray();
                Post(() => Heard(press, copy));
            });
        }
        Go(() => ListenAsync(press));
    });

    public void Up() => Post(() =>
    {
        if (_press is { IsUp: false } press) LetGo(press);
    });

    private async Task ListenAsync(Press press)
    {
        if (press.IsNote)
        {
            await Wait(VoiceNotes.LongestSeconds);
            if (_press == press && !press.IsUp) LetGo(press);
            return;
        }
        var words = _setup.Line is null ? Task.FromResult<IReadOnlyList<string>>([]) : _race.AskAsync(Names, _gone.Token);
        await Wait(Touch);
        // Until now it could have been a touch only. A line is not opened for that.
        if (_press != press) return;
        if (_setup.Line is not { } voice)
        {
            // He hears it now, and not when he has told his whole question to nobody.
            End(press);
            Book.Say(You, "(nobody can hear him)", _setup.Parts.Ears.Missing);
            await FixedAsync("radio.no-hearing", _setup.Parts.Ears.Missing);
            return;
        }
        var line = press.Line = _link is { IsClosed: false } open ? open : OpenLine(voice, words.IsCompletedSuccessfully ? words.Result : []);
        Go(() => _thinker.WarmUpAsync(_story, _gone.Token));
        _moment ??= MakeMoment();
        line.Do(session => session.BeginListenAsync(TimeSpan.Zero, default));
        foreach (var sound in press.Early) Send(line, sound);
        press.Early.Clear();
        await Wait(LongestPress);
        if (_press == press && !press.IsUp) LetGo(press);
    }

    private void Heard(Press press, byte[] sound)
    {
        if (_press != press) return;
        // The knock says: now I hear you. Some microphones take half a second to wake up.
        if (!press.IsHeard)
        {
            _speaker.Click(down: true);
            press.Deaf = Math.Max(0, Now - press.Since - (sound.Length / 2.0 / press.Rate));
        }
        press.IsHeard = true;
        press.Kept?.Add(sound);
        if (press.Line is { } line) Send(line, sound);
        else press.Early.Add(sound);
    }

    private static void Send(Link line, byte[] sound) => line.Do(session =>
    {
        session.Send(sound);
        return default;
    });

    private void LetGo(Press press)
    {
        (press.IsUp, press.Moves) = (true, press.Moves + 1);
        if (Now - press.Since < Touch)
        {
            End(press);
            Book.Say(You, "(a short tap)");
            Tapped?.Invoke();
            return;
        }
        if (press.IsHeard) _speaker.Click(down: false);
        Go(async () =>
        {
            var moves = press.Moves;
            await Wait(Tail);
            if (_press != press || press.Moves != moves) return;
            if (press.Line is { } line) line.Do(session => session.EndListenAsync(answer: true, default));
            End(press);
            KeepSound(press);
            if (press.IsNote)
            {
                Noted?.Invoke(press.Early.SelectMany(sound => sound).ToArray(), NoteRate);
                return;
            }
            if (press.Line is null) return;
            var question = _question = new Question(press.Line, Now);
            Settle();
            Go(() => CalmAsync(question.Since));
            // The line may have broken for good while he was talking.
            if (press.Fault is null && !press.Line.IsClosed) await Wait(_setup.Parts.Listener == LocalEars.Id ? LocalEars.Patience + 5 : LongestWaitForWords);
            if (_question == question) NotHeard(question, press.Fault ?? (press.Line.IsClosed ? await press.Line.Ended : null) ?? AiFaults.New(AiErrorKind.Timeout, press.Line.Voice.Provider, "no_words").Error);
        });
    }

    private void End(Press press)
    {
        _press = null;
        press.Recording?.Dispose();
        press.End();
        Settle();
    }

    /// <summary>The driver goes on to something else: his last question needs no answer any more.</summary>
    private void GiveUp()
    {
        if (_question is not { } question) return;
        _question = null;
        if (question.Id.Length == 0) Book.Say(You, "(he went on before it was understood)", _kept.TrimStart(' ', ';'));
        question.Stop.CancelSoon();
        if (question.Speech is not { Begun: false } waiting) return;
        waiting.Line?.Hush(waiting, _speaker.Heard);
        waiting.End();
    }

    // ---- the line ----

    private Link OpenLine(ILiveVoice voice, IReadOnlyList<string> names)
    {
        var (settings, parts) = (_setup.Settings, _setup.Parts);
        IReadOnlyList<string> words = [.. names, .. _setup.Knows.Words().Select(own => own.Word), .. Hearing.RacingWords(_language)];
        var line = _link = new Link(voice, new LiveVoiceRequest(parts.Voice.Model, parts.VoiceName, settings.Language, Rules.OfTheVoice(settings.Character), _story.ForVoice(), words));
        Go(async () =>
        {
            var why = await line.Open(news => Happened(line, news));
            if (_link == line) _link = null;
            if (why is not null) Lost(line, why);
            else _lineLostAt = double.NegativeInfinity;
        });
        return line;
    }

    private void CloseLine()
    {
        if (_link is not { } line) return;
        _link = null;
        line.Close();
        _closing = line.Ended;
    }

    /// <summary>What a recogniser would not expect: corners, classes, and of the rivals those who are nearest to him. On the race thread.</summary>
    private IReadOnlyList<string> Names(RaceState race)
    {
        var words = new List<string>();
        var rivals = new List<(int Away, string Name)>();
        foreach (var corner in race.Track.Corners)
            foreach (var name in (ReadOnlySpan<string>)[corner.Own, corner.Name]) if (name.Length > 0 && !words.Contains(name)) words.Add(name);
        foreach (var driver in race.Info.Drivers)
        {
            if (driver is not { IsPaceCar: false, IsSpectator: false }) continue;
            if (driver.ClassName.Length > 0 && !words.Contains(driver.ClassName)) words.Add(driver.ClassName);
            if (_setup.Rules.Names && driver.CarIndex != race.Me && race.SameClass(driver.CarIndex, race.Me))
                rivals.Add((Math.Abs(race.Standings.PlaceOf(driver.CarIndex) - race.Standings.PlaceOf(race.Me)), driver.Name));
        }
        return [.. words, .. rivals.OrderBy(rival => rival.Away).Select(rival => rival.Name).Take(MostNames)];
    }

    private void Happened(Link line, LiveVoiceEvent news)
    {
        var question = _question?.Line == line ? _question : null;
        switch (news)
        {
            case LiveHeard heard when _press is not null || question is { Id.Length: 0 }:
                _talk = _talk with { Heard = heard.Text };
                Show(heard.Text, Driver);
                break;
            case LiveHeard heard when question is { Speech: null or { Sentences.Count: 0 } } && heard.Text.Length > question.Text.Length + 2:
                // He has said more than was understood at first, and nothing was answered yet.
                GiveUp();
                Answer(new Question(line, question.Since) { Id = question.Id, Text = heard.Text });
                break;
            case LiveQuestion asked when question is { Id.Length: 0 }: Answer(new Question(line, question.Since) { Id = asked.Id, Text = asked.Text, AsHeard = asked.AsHeard, Other = asked.Other, Certainty = asked.Certainty }); break;
            case LiveSaid said when line.Speech is { } speech:
                speech.Said(said.Delta);
                speech.Words(said.Delta);
                line.Fed = Now;
                break;
            case LiveSound sound when line.Speech is { } speech:
                Sound(speech, sound.Pcm.Span, line.Voice.Traits.SampleRateOut);
                line.Fed = Now;
                break;
            case LiveSilent when line.Speech is { } speech: HasSaid(line, speech); break;
            // Before that the voice has reported the end of what can be heard, so nobody may think that this was all.
            case LiveFailed failed when line.Speech is { } speech: ByOthers(speech, failed.Error); break;
            // What passes by itself may still pass while he talks.
            case LiveFailed { Error.Retryable: false } failed when _press is { } press && press.Line == line: press.Fault = failed.Error; break;
            case LiveFailed failed when question is { Id.Length: 0 }: NotHeard(question, failed.Error); break;
            case LiveEndsSoon: line.EndsSoon = true; break;
        }
    }

    /// <summary>The line is gone for good, with whatever was on its way.</summary>
    private void Lost(Link line, AiError why)
    {
        // What does not pass by itself is tried again when he talks, or when he changes something.
        _lineLostAt = why.Retryable ? Now : double.PositiveInfinity;
        if (_question is { Id.Length: 0 } question && question.Line == line) NotHeard(question, why);
        // What is on the air, and an answer that still waits for it.
        else foreach (var speech in (Speech?[])[_onAir, _question?.Speech]) if (speech is { Owed: > 0 } && speech.Line == line) ByOthers(speech, why);
    }

    private void Answer(Question question)
    {
        _question = question;
        Go(() => AnswerAsync(question));
    }

    private void NotHeard(Question question, AiError why)
    {
        if (_question != question) return;
        _question = null;
        // A dead microphone explains all the rest.
        var isSilent = why.Code == "nothing_heard";
        Book.Say(You, "(nothing was understood)", $"{(isSilent && _microphone.Problem.Length > 0 ? _microphone.Problem : why.Message)}{_kept}");
        if (isSilent && _microphone.Problem.Length > 0) Go(() => FixedAsync("radio.no-sound", _microphone.Problem));
        else if (isSilent) Go(() => FixedAsync("radio.say-again"));
        else Go(() => FixedAsync(why.Code switch { "own_limit" => "radio.limit", "no_ears" or "no_key" or "ears_off" => "radio.no-hearing", LocalEars.Lost => "radio.ears-lost", _ => "radio.offline" }, why.Message));
        Settle();
    }
}
