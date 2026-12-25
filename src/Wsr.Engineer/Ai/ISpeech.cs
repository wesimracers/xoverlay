namespace Wsr.Engineer.Ai;

public sealed record VoiceInfo(string Name, string Title, IReadOnlyList<string> Languages);

public interface ISpeechToText
{
    string Provider { get; }
    int SampleRate { get; }

    Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop);
}

public interface ISpeechToTextSession : IAsyncDisposable
{
    /// <summary>Called on the audio thread: copies the sound, never waits, never throws.</summary>
    void Send(ReadOnlySpan<byte> pcm);

    Task<string> FinishAsync(CancellationToken stop);

    /// <summary>After that, 0 to 1: how sure the words are. NaN when these ears do not say.</summary>
    float Certainty => float.NaN;

    /// <summary>After that: what was written down before anything in it was put right or thrown away. Empty = it is the same.</summary>
    string Raw => "";

    /// <summary>After that: what may have been said instead, as it was written down. Empty = there is no second guess.</summary>
    string Other => "";
}

public interface ITextToSpeech
{
    string Provider { get; }
    int SampleRate { get; }
    IReadOnlyList<VoiceInfo> Voices { get; }

    /// <summary>False = it may change words (OpenAI): make the whole clip first, have it checked by a recogniser, then play it.</summary>
    bool Exact { get; }

    /// <summary>The driver has pressed the button, so in a few seconds something will be said: open the line now. Returns at once, costs nothing, never fails.</summary>
    void GetReady(string voice, string language)
    {
    }

    /// <summary>Every piece is only valid until the next one is read.</summary>
    IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, CancellationToken stop);
}
