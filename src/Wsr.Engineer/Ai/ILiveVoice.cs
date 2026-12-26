namespace Wsr.Engineer.Ai;

/// <param name="BillsWhileOpen">Every open second costs money, silence included.</param>
public sealed record LiveVoiceTraits(int SampleRateIn, int SampleRateOut, bool SpeaksExactly, bool BillsWhileOpen);

public sealed record LiveVoiceRequest(string Model, string Voice, string Language, string Rules, string Story, IReadOnlyList<string> Words);

public abstract record LiveVoiceEvent;

/// <summary>Sound to play. The memory is only valid until the next event is read.</summary>
public sealed record LiveSound(ReadOnlyMemory<byte> Pcm) : LiveVoiceEvent;

/// <summary>Everything heard since the button went down: it replaces the text before, it is not added to it.</summary>
public sealed record LiveHeard(string Text) : LiveVoiceEvent;

/// <summary>The next words of the running speech, to be added.</summary>
public sealed record LiveSaid(string Delta) : LiveVoiceEvent;

/// <summary>The driver has asked something. Comes once per question, after the button is up and the text is complete.</summary>
public sealed record LiveQuestion(string Id, string Text) : LiveVoiceEvent
{
    /// <summary>See <see cref="ISpeechToTextSession.Certainty"/>.</summary>
    public float Certainty { get; init; } = float.NaN;
    /// <summary>See <see cref="ISpeechToTextSession.AsHeard"/>.</summary>
    public string AsHeard { get; init; } = "";
    /// <summary>See <see cref="ISpeechToTextSession.Other"/>.</summary>
    public string Other { get; init; } = "";
}

/// <summary>A speech is over. All its sound and all its words came before this.</summary>
public sealed record LiveSilent : LiveVoiceEvent;

/// <summary>One answer or command failed, the session goes on: say it another way.</summary>
public sealed record LiveFailed(AiError Error) : LiveVoiceEvent;

public sealed record LiveEndsSoon : LiveVoiceEvent;

public interface ILiveVoice
{
    string Provider { get; }
    LiveVoiceTraits Traits { get; }

    Task<ILiveVoiceSession> ConnectAsync(LiveVoiceRequest request, CancellationToken stop);
}

public interface ILiveVoiceSession : IAsyncDisposable
{
    /// <summary>
    /// The button went down: be silent and listen. From here on nothing of an older speech or question is delivered any more.
    /// </summary>
    /// <param name="heard">How much of the running speech was heard, from <see cref="Audio.ISpeaker.Stop"/>; zero when it was silent.</param>
    ValueTask BeginListenAsync(TimeSpan heard, CancellationToken stop);

    /// <summary>Called on the audio thread: copies the sound, never waits, never throws, does nothing when not listening.</summary>
    void Send(ReadOnlySpan<byte> pcm);

    ValueTask EndListenAsync(bool answer, CancellationToken stop);

    /// <summary>The driver just heard this from another voice: remember it, do not repeat it.</summary>
    ValueTask AddSaidAsync(string text, CancellationToken stop);

    /// <summary>
    /// Returns before it is spoken. Whole sentences, one or more: call it again while the brain still writes the next one.
    /// Nothing is said while the driver talks: that comes back as <see cref="LiveFailed"/> with the code "driver_talks".
    /// </summary>
    /// <param name="questionId">From <see cref="LiveQuestion"/>. Null = on our own initiative.</param>
    ValueTask SayAsync(string text, string? questionId, CancellationToken stop);

    ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop);

    /// <summary>Ends when the session is disposed. Throws an <see cref="AiException"/> when it is over for good: a refused key, no credit, a limit.</summary>
    IAsyncEnumerable<LiveVoiceEvent> EventsAsync(CancellationToken stop);
}
