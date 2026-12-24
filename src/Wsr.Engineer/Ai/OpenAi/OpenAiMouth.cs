using System.Runtime.CompilerServices;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// Makes clips with the same voice that also talks with the driver: OpenAI's own text-to-speech ends on 6 January 2027. It
/// nearly always reads word for word, but not surely, so have every clip checked before it is played. A clip takes as long
/// to make as it is to hear; several can be made at the same time.
/// </summary>
public sealed class OpenAiMouth(IWeb web, ICredentials keys, ISpending spending, TimeProvider? clock = null) : ITextToSpeech
{
    private readonly GptLiveVoice _voice = new(web, keys, spending, clock);

    public string Provider => _voice.Provider;
    public int SampleRate => _voice.Traits.SampleRateOut;
    public IReadOnlyList<VoiceInfo> Voices => _voice.Voices;
    public bool Exact => false;
    /// <summary>For connecting, making, checking and one more try.</summary>
    public TimeSpan LeadTime { get; } = TimeSpan.FromSeconds(12);

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        await using var reader = _voice.Open(new LiveVoiceRequest(model, voice, language, Rules: "", Story: "", Words: []), narrator: true);
        await reader.SayAsync(text, null, stop).ConfigureAwait(false);
        await foreach (var happened in reader.EventsAsync(stop).ConfigureAwait(false))
        {
            if (happened is LiveSound sound) yield return sound.Pcm;
            else if (happened is LiveFailed failed) throw new AiException(failed.Error);
            else if (happened is LiveSilent) yield break;
        }
    }
}
