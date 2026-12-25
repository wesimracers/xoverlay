using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Wsr.Core.Util;
using Wsr.Engineer.Ears;

namespace Wsr.Engineer.Ai;

/// <summary>
/// A voice made of separate ears and mouth: Gemini, Grok, Windows' own voice, in any combination. It thinks nothing
/// itself and says exactly the words it is given. <see cref="LiveSilent"/> comes whenever nothing is left to be spoken,
/// so more than once when an answer arrives slowly.
/// </summary>
/// <param name="ears">Null = nobody can listen. The voice speaks all the same.</param>
/// <param name="atOnce">How many sentences the mouth may make at the same time. Two hide the wait after a short sentence.</param>
public sealed class CascadeVoice(ISpeechToText? ears, string earsModel, ITextToSpeech mouth, int atOnce = 1) : ILiveVoice
{
    /// <summary>In seconds. A button that sticks must not fill the memory or cost money all evening.</summary>
    private const int LongestQuestion = 60;

    /// <summary>From the moment the button is up. An answer to something from two corners ago helps nobody. Only the free ears may just be waking up.</summary>
    internal TimeSpan LongestWait { get; init; } = TimeSpan.FromSeconds(ears?.Provider == LocalEars.Id ? LocalEars.Patience : 10);

    public string Provider => mouth.Provider;

    public LiveVoiceTraits Traits { get; } = new(ears?.SampleRate ?? 16_000, mouth.SampleRate, mouth.Exact, BillsWhileOpen: false);


    /// <summary>Opens nothing yet. The lines are opened when somebody talks.</summary>
    public Task<ILiveVoiceSession> ConnectAsync(LiveVoiceRequest request, CancellationToken stop) => Task.FromResult<ILiveVoiceSession>(new Session(ears, earsModel, mouth, atOnce, LongestWait, request));

    /// <summary>One question, or everything said between two of them. Once the driver has interrupted it, nothing of it is delivered any more.</summary>
    private abstract class Run
    {
        private volatile bool _dropped;

        public CancellationTokenSource Stop { get; protected set; } = new();
        public Task Work { get; set; } = Task.CompletedTask;
        public bool Dropped => _dropped;

        public void Drop()
        {
            _dropped = true;
            _ = Stop.CancelAsync();
        }
    }

    private sealed class Hearing : Run
    {
        public Channel<byte[]> Sound { get; } = Channel.CreateUnbounded<byte[]>();
        /// <summary>In bytes.</summary>
        public long Length { get; set; }
    }

    private sealed class Speech : Run
    {
        /// <summary>Sentences that are not out yet.</summary>
        public int Waiting { get; set; }
        /// <summary>Something was said since it was silent the last time.</summary>
        public bool Begun { get; set; }

        /// <summary>Forgets the sentences that are not out yet. What is out can still be heard.</summary>
        public void GiveUp()
        {
            _ = Stop.CancelAsync();
            (Stop, Work, Waiting) = (new(), Task.CompletedTask, 0);
        }
    }

    private sealed class Session(ISpeechToText? ears, string earsModel, ITextToSpeech mouth, int atOnce, TimeSpan longestWait, LiveVoiceRequest request) : ILiveVoiceSession
    {
        private readonly Channel<(Run Of, LiveVoiceEvent Event)> _events = Channel.CreateUnbounded<(Run, LiveVoiceEvent)>();
        private readonly SemaphoreSlim _makers = new(atOnce);
        private readonly Lock _gate = new();
        private volatile Hearing _hearing = new();
        private Speech _speech = new();
        private volatile bool _listening;
        private bool _closed;
        /// <summary>Only answers to the latest question are spoken.</summary>
        private string _question = "";
        private int _questions;

        public ValueTask BeginListenAsync(TimeSpan heard, CancellationToken stop)
        {
            lock (_gate)
            {
                if (_closed) return default;
                var hearing = Renew(speech: true);
                hearing.Work = Task.Run(() => HearAsync(hearing), CancellationToken.None);
                _listening = true;
            }
            mouth.GetReady(request.Voice, request.Language);
            return default;
        }

        public void Send(ReadOnlySpan<byte> pcm)
        {
            var hearing = _hearing;
            if (!_listening || hearing.Length > LongestQuestion * 2L * (ears?.SampleRate ?? 0)) return;
            hearing.Length += pcm.Length;
            hearing.Sound.Writer.TryWrite(pcm.ToArray());
        }

        public ValueTask EndListenAsync(bool answer, CancellationToken stop)
        {
            lock (_gate)
            {
                _listening = false;
                if (!answer) Renew(speech: false);
                _hearing.Sound.Writer.TryComplete();
                _hearing.Stop.CancelAfter(longestWait);
            }
            return default;
        }

        /// <summary>There is no brain in here that would have to remember it.</summary>
        public ValueTask AddSaidAsync(string text, CancellationToken stop) => default;

        /// <summary>Answers to a question before the latest one are left out.</summary>
        public ValueTask SayAsync(string text, string? questionId, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_closed || !HasWords(text) || (questionId is not null && questionId != _question)) return default;
                if (_listening) Post(_speech, new LiveFailed(new AiError(AiErrorKind.Unknown, "driver_talks", "This was not said, because the driver was talking.", null, Retryable: true)));
                else foreach (var sentence in SentencesOf(text).Where(HasWords))
                {
                    _speech.Waiting++;
                    _speech.Work = DeliverAsync(_speech, _speech.Work, sentence, Make(sentence, _speech.Stop.Token), _speech.Stop.Token);
                }
            }
            return default;
        }

        public ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop)
        {
            lock (_gate)
            {
                _speech.Drop();
                _speech = new Speech();
            }
            return default;
        }

        public async IAsyncEnumerable<LiveVoiceEvent> EventsAsync([EnumeratorCancellation] CancellationToken stop)
        {
            await foreach (var (of, happened) in _events.Reader.ReadAllAsync(stop))
                if (!of.Dropped) yield return happened;
        }

        public async ValueTask DisposeAsync()
        {
            Task[] last;
            lock (_gate)
            {
                last = [_hearing.Work, _speech.Work];
                Renew(speech: true);
                (_closed, _listening) = (true, false);
            }
            _events.Writer.TryComplete();
            await Task.WhenAll(last);
        }

        /// <summary>Forgets the question that is being understood or answered, and with <paramref name="speech"/> also what is being said.</summary>
        private Hearing Renew(bool speech)
        {
            _hearing.Drop();
            (_hearing, _question) = (new Hearing(), "");
            if (speech)
            {
                _speech.Drop();
                _speech = new Speech();
            }
            return _hearing;
        }

        /// <summary>
        /// The sound is kept until the text is there. When the line breaks, everything goes out once more on a new one, and
        /// the driver does not have to ask again.
        /// </summary>
        private async Task HearAsync(Hearing hearing)
        {
            try
            {
                if (ears is null) throw new AiException(new AiError(AiErrorKind.BadKey, "no_ears", "Nobody can hear you yet. The page Engineer shows what to do.", null, Retryable: false));
                var all = new List<byte[]>();
                for (var tries = 0; ; tries++)
                {
                    try
                    {
                        await UnderstandAsync(ears, hearing, all);
                        return;
                    }
                    // As long as he is still talking there is time, and the line may come back.
                    catch (AiException error) when (error.Error.Retryable && (tries == 0 || _listening))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(1, 0.25 * tries)), hearing.Stop.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // It took too long. When the driver has thrown it away himself, nobody gets to see this.
                Post(hearing, new LiveFailed(AiFaults.New(AiErrorKind.Timeout, ears!.Provider, ears.Provider == LocalEars.Id ? LocalEars.Lost : "too_late").Error));
            }
            catch (Exception error)
            {
                Post(hearing, new LiveFailed(ErrorOf(error, ears?.Provider ?? "", "listening")));
            }
        }

        private async Task UnderstandAsync(ISpeechToText ears, Hearing hearing, List<byte[]> all)
        {
            var stop = hearing.Stop.Token;
            await using var session = await ears.OpenAsync(earsModel, request.Language, request.Words, stop);
            foreach (var piece in all) session.Send(piece);
            await foreach (var piece in hearing.Sound.Reader.ReadAllAsync(stop))
            {
                all.Add(piece);
                session.Send(piece);
            }
            var text = await session.FinishAsync(stop);
            // The question goes out before the line is closed, because saying goodbye can take a second.
            lock (_gate)
            {
                if (hearing.Dropped) return;
                if (!HasWords(text))
                {
                    Post(hearing, new LiveFailed(new AiError(AiErrorKind.Unknown, "nothing_heard", "I did not hear anything.", null, Retryable: true)));
                    return;
                }
                _question = $"q{++_questions}";
                Post(hearing, new LiveHeard(text));
                Post(hearing, new LiveQuestion(_question, text));
            }
        }

        /// <summary>Begins to make the sound of a sentence. It waits in the channel until the sentences before it are out.</summary>
        private ChannelReader<byte[]> Make(string sentence, CancellationToken stop)
        {
            var sound = Channel.CreateUnbounded<byte[]>();
            // Gets its place in the queue here and not in the task, or a later sentence could be made first.
            var turn = _makers.WaitAsync(stop);
            _ = Task.Run(MakeAsync, CancellationToken.None);
            return sound.Reader;

            async Task MakeAsync()
            {
                try
                {
                    await turn;
                    try
                    {
                        if (!await TryAsync(last: false)) await TryAsync(last: true);
                    }
                    finally
                    {
                        _makers.Release();
                    }
                    sound.Writer.Complete();
                }
                catch (Exception error)
                {
                    sound.Writer.TryComplete(error);
                }
            }

            // Tried again only as long as nothing was heard: a sentence that starts from the beginning in the middle is worse
            // than none. And not after a long wait: whoever is that slow is not needed, another voice is.
            async Task<bool> TryAsync(bool last)
            {
                // The place in the queue may have come free just because everything was stopped.
                stop.ThrowIfCancellationRequested();
                var silent = true;
                try
                {
                    await foreach (var piece in mouth.SpeakAsync(sentence, request.Model, request.Voice, request.Language, stop))
                    {
                        if (piece.Length == 0) continue;
                        silent = false;
                        sound.Writer.TryWrite(piece.ToArray());
                    }
                    if (silent) throw AiFaults.New(AiErrorKind.Unknown, mouth.Provider, "no_sound");
                    return true;
                }
                catch (AiException error) when (!last && silent && error.Error is { Retryable: true, Kind: not (AiErrorKind.Timeout or AiErrorKind.RateLimited) })
                {
                    return false;
                }
            }
        }

        private async Task DeliverAsync(Speech speech, Task before, string sentence, ChannelReader<byte[]> sound, CancellationToken stop)
        {
            // Not before SayAsync is through with all of its sentences: a lost one takes the rest with it.
            await before.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            try
            {
                var begun = false;
                await foreach (var piece in sound.ReadAllAsync(stop))
                {
                    if (!begun) Post(speech, new LiveSaid(sentence + " "));
                    begun = speech.Begun = true;
                    Post(speech, new LiveSound(piece));
                }
                lock (_gate)
                    if (--speech.Waiting == 0) EndSpeech(speech);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                // What was made before is still heard. The sentences behind the lost one make no sense alone.
                lock (_gate)
                {
                    if (stop.IsCancellationRequested) return;
                    EndSpeech(speech);
                    Post(speech, new LiveFailed(ErrorOf(error, mouth.Provider, "speaking")));
                    speech.GiveUp();
                }
            }
        }

        private void EndSpeech(Speech speech)
        {
            if (speech.Begun) Post(speech, new LiveSilent());
            speech.Begun = false;
        }

        private void Post(Run of, LiveVoiceEvent happened) => _events.Writer.TryWrite((of, happened));

        private static AiError ErrorOf(Exception error, string provider, string what)
        {
            if (error is AiException known) return known.Error;
            Log.Error(what, error);
            return AiFaults.New(AiErrorKind.Unknown, provider, error.GetType().Name).Error;
        }

        private static bool HasWords(string text) => text.Any(char.IsLetterOrDigit);

        /// <summary>The first sentence can be heard while the others are being made. A short one stays with the next, alone it sounds chopped off.</summary>
        private static IEnumerable<string> SentencesOf(string text)
        {
            var from = 0;
            for (var i = 0; i < text.Length - 1; i++)
            {
                // "1.5" has no space behind the point, and "J. Smith" is one name.
                if (text[i] is not ('.' or '!' or '?' or '…') || !char.IsWhiteSpace(text[i + 1]) || i - from < 25 || (char.IsUpper(text[i - 1]) && !char.IsLetter(text[i - 2]))) continue;
                yield return text[from..(i + 1)].Trim();
                from = i + 1;
            }
            if (text[from..].Trim() is { Length: > 0 } rest) yield return rest;
        }
    }
}
