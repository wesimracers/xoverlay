using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>Writes down what the driver says, for one answer. The app lends the chat the ears of the engineer.</summary>
public interface IChatEars
{
    /// <summary>Opens the microphone. Throws <see cref="ChatException"/> when nobody can listen, with the reason.</summary>
    Task<IChatRecording> ListenAsync(CancellationToken stop);
}

/// <summary>Disposing it without <see cref="FinishAsync"/> throws the recording away.</summary>
public interface IChatRecording : IAsyncDisposable
{
    /// <summary>Closes the microphone and returns what was said, empty when nothing was understood.</summary>
    Task<string> FinishAsync(CancellationToken stop);
}

/// <summary>Reads aloud with a voice of Windows: free, and nothing leaves this PC. It never talks over the engineer.</summary>
public interface IChatVoice
{
    /// <summary>Throws <see cref="ChatException"/> when this PC has no voice that works, with the reason.</summary>
    /// <param name="begins">Called once, when the first sound leaves.</param>
    /// <returns>False when it may not talk now or was cut off.</returns>
    Task<bool> SayAsync(string text, Action begins, CancellationToken stop);
}

/// <summary>Everything the chat needs from the rest of the app. The three "show" actions are called from any thread.</summary>
public sealed record ChatSurroundings
{
    public required IWeb Web { get; init; }
    public required ISecretStore Secrets { get; init; }
    /// <summary>For the count of YouTube units.</summary>
    public required string Folder { get; init; }
    /// <summary>Opens a page in the user's browser.</summary>
    public required Action<string> OpenLink { get; init; }
    public Action<ChatPanel> ShowPanel { get; init; } = _ => { };
    public Action<HeartRate> ShowHeart { get; init; } = _ => { };
    /// <summary>Null = this PC cannot talk to straps.</summary>
    public IStrapRadio? Straps { get; init; }
    /// <summary>The widget with which Overlay Manager shows his pulse, out of its settings. Empty = none. Asked at most once.</summary>
    public Func<string> OldWidget { get; init; } = () => "";
    /// <summary>It was asked: that is remembered for good.</summary>
    public Action SawOldWidget { get; init; } = () => { };
    /// <summary>A few words on the screen for two seconds.</summary>
    public Action<string> ShowNotice { get; init; } = _ => { };
    /// <summary>Null = no dictation.</summary>
    public IChatEars? Ears { get; init; }
    /// <summary>Null = no reading aloud.</summary>
    public IChatVoice? Voice { get; init; }
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public string TwitchClient { get; init; } = ClientIds.Twitch;
}
