namespace Wsr.Engineer.Ai;

/// <param name="Name">What the service calls it.</param>
/// <param name="Languages">"en", "pt-BR" and so on; empty = speaks all.</param>
public sealed record VoiceInfo(string Name, string Title, IReadOnlyList<string> Languages, bool Feminine);

/// <summary>Turns the driver's speech into text. Sound is 16-bit mono PCM at <see cref="SampleRate"/>.</summary>
public interface ISpeechToText
{
    Vendor Vendor { get; }
    int SampleRate { get; }

    /// <param name="words">Racing words, corner and driver names that are easily misheard.</param>
    Task<ISpeechToTextSession> OpenAsync(string language, IReadOnlyList<string> words, CancellationToken stop);
}

public interface ISpeechToTextSession : IAsyncDisposable
{
    ValueTask SendAsync(ReadOnlyMemory<byte> pcm, CancellationToken stop);

    /// <summary>The button was released: returns everything that was said, empty when nothing was.</summary>
    Task<string> FinishAsync(CancellationToken stop);
}

/// <summary>Speaks exactly the words it is given. Sound comes back as 16-bit mono PCM at <see cref="SampleRate"/>.</summary>
public interface ITextToSpeech
{
    Vendor Vendor { get; }
    int SampleRate { get; }
    IReadOnlyList<VoiceInfo> Voices { get; }

    IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string voice, string language, CancellationToken stop);
}
