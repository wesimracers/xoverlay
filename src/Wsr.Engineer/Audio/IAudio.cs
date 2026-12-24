namespace Wsr.Engineer.Audio;

public sealed record AudioDevice(string Id, string Name, bool Default);

public interface IMicrophone
{
    IReadOnlyList<AudioDevice> Devices { get; }

    /// <summary>
    /// Records 16-bit mono PCM until disposed; <paramref name="onSound"/> gets about 20 ms at a time on an audio thread.
    /// The device is opened here and closed on dispose: nothing is captured while the talk button is up.
    /// </summary>
    IDisposable Record(string deviceId, int sampleRate, Action<ReadOnlyMemory<byte>> onSound);
}

/// <summary>Plays one voice at a time. Sound may arrive faster than it is played.</summary>
public interface ISpeaker
{
    IReadOnlyList<AudioDevice> Devices { get; }

    /// <summary>Volume 0..1 and the sound of a team radio.</summary>
    void Configure(string deviceId, float volume, bool radio);

    /// <summary>Adds 16-bit mono PCM to the end of what is playing.</summary>
    void Play(ReadOnlySpan<byte> pcm, int sampleRate);

    /// <summary>Silence at once; forgets everything not played yet and returns how much was heard since the queue was last empty.</summary>
    TimeSpan Stop();

    bool Playing { get; }

    /// <summary>Completes when everything handed in so far has been played or stopped.</summary>
    Task WhenSilentAsync(CancellationToken stop);

    /// <summary>A short radio click: down = listening, up = understood.</summary>
    void Click(bool down);
}

/// <summary>The voices built into Windows: free, private, work without internet.</summary>
public interface ILocalVoice : Ai.ITextToSpeech;
