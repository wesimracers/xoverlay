namespace Wsr.Engineer.Ai;

/// <summary>What a live voice can do; the rest of the app adapts to it.</summary>
/// <param name="SpeaksExactly">Text in = the same words out.</param>
/// <param name="ThinksItself">It answers with its own model and our look-ups. Otherwise every question goes to a brain.</param>
/// <param name="BillsWhileOpen">Every open second costs money, silence included.</param>
public sealed record LiveVoiceTraits(int SampleRateIn, int SampleRateOut, bool SpeaksExactly, bool ThinksItself, bool BillsWhileOpen, TimeSpan? IdleLimit);

/// <param name="Rules">Character, language and manners. No race data.</param>
/// <param name="Story">The race so far in a few sentences, for a session that starts late or again.</param>
public sealed record LiveVoiceRequest(string Model, string Voice, string Language, string Rules, string Story, IReadOnlyList<ToolSpec> Tools, IReadOnlyList<string> Words);

public abstract record LiveVoiceEvent;

/// <summary>Sound to play. The memory is only valid until the next event is read.</summary>
public sealed record LiveSound(ReadOnlyMemory<byte> Pcm) : LiveVoiceEvent;

public sealed record LiveHeard(string Text, bool Final) : LiveVoiceEvent;

public sealed record LiveSaid(string Delta, bool Final) : LiveVoiceEvent;

/// <summary>The voice wants a look-up. Answer all of them.</summary>
public sealed record LiveToolCall(ToolCall Call) : LiveVoiceEvent;

/// <summary>The voice hands the driver's question to our brain. The question is in the transcript.</summary>
public sealed record LiveQuestion(string Id) : LiveVoiceEvent;

/// <summary>The voice has said what it wanted to say.</summary>
public sealed record LiveSilent : LiveVoiceEvent;

public sealed record LiveUsage(AiUsage Usage) : LiveVoiceEvent;

/// <summary>The session ends soon: open a new one at a quiet moment.</summary>
public sealed record LiveEndsSoon(TimeSpan Left) : LiveVoiceEvent;

public interface ILiveVoice
{
    Vendor Vendor { get; }
    LiveVoiceTraits Traits { get; }
    IReadOnlyList<VoiceInfo> Voices { get; }
    IReadOnlyList<string> Models { get; }

    Task<ILiveVoiceSession> ConnectAsync(LiveVoiceRequest request, CancellationToken stop);
}

/// <summary>
/// A running conversation by voice. Calls may come from any thread and keep their order. The events end when the session
/// ends; a broken one ends with an <see cref="AiException"/>.
/// </summary>
public interface ILiveVoiceSession : IAsyncDisposable
{
    /// <summary>The button went down: stop speaking and listen.</summary>
    ValueTask BeginListenAsync(CancellationToken stop);

    ValueTask SendAsync(ReadOnlyMemory<byte> pcm, CancellationToken stop);

    /// <param name="answer">False throws the recording away.</param>
    ValueTask EndListenAsync(bool answer, CancellationToken stop);

    /// <summary>Silent facts for later. Never makes it speak.</summary>
    ValueTask AddFactsAsync(string facts, CancellationToken stop);

    /// <summary>Speak now. Word for word when the voice can, otherwise as close as possible.</summary>
    ValueTask SayAsync(string text, string? questionId, CancellationToken stop);

    ValueTask AnswerToolAsync(ToolAnswered answer, CancellationToken stop);

    ValueTask StopSpeakingAsync(TimeSpan heard, CancellationToken stop);

    IAsyncEnumerable<LiveVoiceEvent> EventsAsync(CancellationToken stop);
}
