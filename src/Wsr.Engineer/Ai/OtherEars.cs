using System.Runtime.CompilerServices;

namespace Wsr.Engineer.Ai;

/// <summary>A voice that could hear by itself, for a driver who wants somebody else to listen: nothing he says goes to it. It only speaks.</summary>
public sealed class OtherEars(ILiveVoice voice, ISpeechToText ears, string earsModel) : ILiveVoice
{
    private readonly CascadeVoice _listener = new(ears, earsModel, new NoMouth());

    public string Provider => voice.Provider;
    public LiveVoiceTraits Traits { get; } = voice.Traits with { SampleRateIn = ears.SampleRate };

    public async Task<ILiveVoiceSession> ConnectAsync(LiveVoiceRequest request, CancellationToken stop) =>
        new Session(await voice.ConnectAsync(request, stop).ConfigureAwait(false), await _listener.ConnectAsync(request, stop).ConfigureAwait(false));

    private sealed class Session(ILiveVoiceSession speaks, ILiveVoiceSession listens) : ILiveVoiceSession
    {
        private volatile bool _listening;
        /// <summary>Only answers to the latest question are spoken.</summary>
        private volatile string _question = "";

        public async ValueTask BeginListenAsync(TimeSpan heard, CancellationToken stop)
        {
            (_listening, _question) = (true, "");
            await speaks.StopSpeakingAsync(heard, stop).ConfigureAwait(false);
            await listens.BeginListenAsync(heard, stop).ConfigureAwait(false);
        }

        public void Send(ReadOnlySpan<byte> pcm) => listens.Send(pcm);

        public ValueTask EndListenAsync(bool answer, CancellationToken stop)
        {
            _listening = false;
            return listens.EndListenAsync(answer, stop);
        }

        public ValueTask AddSaidAsync(string text, CancellationToken stop) => speaks.AddSaidAsync(text, stop);
        public ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop) => speaks.StopSpeakingAsync(heard, stop);

        /// <summary>Who listens knows how to refuse it while the driver talks. The voice has heard no question, so to it every answer is something we say by ourselves.</summary>
        public ValueTask SayAsync(string text, string? questionId, CancellationToken stop) =>
            _listening ? listens.SayAsync(text, questionId, stop) : questionId is null || questionId == _question ? speaks.SayAsync(text, null, stop) : default;

        /// <summary>One event at a time, because the sound in it is only valid until the next one is asked for.</summary>
        public async IAsyncEnumerable<LiveVoiceEvent> EventsAsync([EnumeratorCancellation] CancellationToken stop)
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var sides = new[] { speaks, listens }.Select(side => side.EventsAsync(over.Token).GetAsyncEnumerator(over.Token)).ToArray();
            var next = sides.Select(side => side.MoveNextAsync().AsTask()).ToArray();
            try
            {
                while (true)
                {
                    var at = Array.IndexOf(next, await Task.WhenAny(next).ConfigureAwait(false));
                    if (!await next[at].ConfigureAwait(false)) yield break;
                    if (sides[at].Current is LiveQuestion asked) _question = asked.Id;
                    yield return sides[at].Current;
                    next[at] = sides[at].MoveNextAsync().AsTask();
                }
            }
            finally
            {
                await over.CancelAsync().ConfigureAwait(false);
                await ((Task)Task.WhenAll(next)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                foreach (var side in sides) await side.DisposeAsync().ConfigureAwait(false);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await speaks.DisposeAsync().ConfigureAwait(false);
            await listens.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>For whoever only listens: a driver who wants to read, or a voice that speaks for itself.</summary>
internal sealed class NoMouth : ITextToSpeech
{
    public string Provider => "none";
    public int SampleRate => 24_000;
    public IReadOnlyList<VoiceInfo> Voices => [];
    public bool Exact => true;

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        await Task.CompletedTask;
        yield break;
    }
}
